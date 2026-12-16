"use strict";

(() => {
  const send = message => {
    try { chrome.runtime.sendMessage(message).catch(() => {}); } catch (_) { /* Extension reloaded. */ }
  };
  let lastTitle = "";
  let titlePending = false;
  let noticeWindow = 0;
  let noticesInWindow = 0;
  function reportTitle() {
    const title = document.title;
    if (!title || lastTitle === title) return;
    lastTitle = title;
    send({ type: "badge", badge: socialBadge(title) });
  }

  function scheduleTitle() {
    if (titlePending) return;
    titlePending = true;
    setTimeout(() => {
      titlePending = false;
      reportTitle();
    }, 120);
  }

  function observeTitle() {
    const head = document.head;
    if (head) {
      new MutationObserver(scheduleTitle).observe(head, {
        subtree: true, childList: true, characterData: true
      });
      reportTitle();
    }
  }

  globalThis.addEventListener("social-inbox:web-notification", event => {
    try {
      if (typeof event.detail !== "string" || event.detail.length > 5000) return;
      const now = Date.now();
      if (now >= noticeWindow) {
        noticeWindow = now + 5000;
        noticesInWindow = 0;
      }
      if (noticesInWindow >= 24) return;
      noticesInWindow++;
      const data = JSON.parse(event.detail);
      send({ type: "notice", title: data.title, body: data.body });
    } catch (_) { /* Ignore invalid event data. */ }
  });

  if (document.head) observeTitle();
  else document.addEventListener("DOMContentLoaded", observeTitle, { once: true });
  document.addEventListener("visibilitychange", () => {
    if (!document.hidden) {
      lastTitle = "";
      reportTitle();
    }
  });
})();
