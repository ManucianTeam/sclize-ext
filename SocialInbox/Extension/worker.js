"use strict";

importScripts("sites.js");

const hostName = "vn.socialinbox.bridge";
const protocol = 2;
const retryAlarm = "social-inbox-retry";
const popupUrl = chrome.runtime.getURL("popup.html");
const recentWindow = 45000;
const maxQueue = 120;
const queueLifetime = 24 * 60 * 60 * 1000;
let jobs = Promise.resolve();

function serialize(operation) {
  const result = jobs.then(operation);
  jobs = result.catch(() => {});
  return result;
}

function text(value, limit) {
  if (typeof value !== "string") return "";
  return value.slice(0, limit * 2)
    .replace(/[\u0000-\u001f\u007f-\u009f\u061c\u200e\u200f\u2028-\u202e\u2066-\u2069]/gu, " ")
    .trim().slice(0, limit).replace(/[\ud800-\udfff]/gu, "\ufffd");
}

function makeEvent(site, kind, title, body) {
  return { id: crypto.randomUUID(), site, kind, title, body, time: new Date().toISOString() };
}

async function loadState() {
  const [settings, session] = await Promise.all([
    chrome.storage.local.get(["disabledSites", "keepContent"]),
    chrome.storage.session.get(["delivery"])
  ]);
  return {
    delivery: session.delivery ?? { queue: [], badges: {}, recent: [], retryAt: 0, failures: 0, connection: "unknown" },
    disabled: settings.disabledSites ?? [],
    keepContent: settings.keepContent === true
  };
}

async function save(delivery) {
  await chrome.storage.session.set({ delivery });
}

async function native(type, events) {
  const request = type === "ping" ? { type, version: protocol } : { type, version: protocol, events };
  const reply = await chrome.runtime.sendNativeMessage(hostName, request);
  if (!reply?.ok || reply.version !== protocol) throw new Error("Native messaging unavailable");
}

function failed(delivery) {
  delivery.failures = Math.min(delivery.failures + 1, 5);
  delivery.retryAt = Date.now() + Math.min(300000, 15000 * 2 ** (delivery.failures - 1));
  delivery.connection = "offline";
}

function connected(delivery) {
  delivery.failures = 0;
  delivery.retryAt = 0;
  delivery.connection = "online";
}

async function flush(delivery, force = false) {
  const timeLimit = Date.now() - queueLifetime;
  const queue = delivery.queue.filter(item => Date.parse(item.time) >= timeLimit);
  if (queue.length !== delivery.queue.length) {
    delivery.queue = queue;
    await save(delivery);
  }
  if (!force && Date.now() < delivery.retryAt) return;
  while (delivery.queue.length) {
    const batch = delivery.queue.slice(0, 12);
    try {
      await native("events", batch);
    } catch (_) {
      failed(delivery);
      await save(delivery);
      return;
    }
    delivery.queue.splice(0, batch.length);
    connected(delivery);
    await save(delivery);
  }
}

function enqueue(delivery, event) {
  delivery.queue.push(event);
  if (delivery.queue.length > maxQueue) delivery.queue.shift();
}

function admit(delivery, site, kind, key) {
  const now = Date.now();
  delivery.recent = delivery.recent.filter(item => now - item.time < recentWindow);
  const sourceEntries = delivery.recent.filter(item => item.site === site && item.kind === kind);
  if (delivery.recent.length >= 90 || sourceEntries.length >= 18 ||
      (key && sourceEntries.some(item => item.key === key))) return false;
  delivery.recent.push({ time: now, site, kind, key });
  return true;
}

function redact(event) {
  return { ...event, title: "Thông báo mới", body: "" };
}

async function popup(message, state) {
  const { delivery, disabled, keepContent } = state;
  if (message.type === "settings") {
    return { disabled, keepContent, queued: delivery.queue.length, connection: delivery.connection };
  }
  if (message.type === "toggle" && Object.hasOwn(SocialSites, message.site) && typeof message.enabled === "boolean") {
    const next = disabled.filter(site => site !== message.site);
    if (!message.enabled) {
      next.push(message.site);
      delivery.queue = delivery.queue.filter(item => item.site !== message.site);
    }
    delete delivery.badges[message.site];
    await save(delivery);
    await chrome.storage.local.set({ disabledSites: next });
    return { disabled: next };
  }
  if (message.type === "privacy" && typeof message.enabled === "boolean") {
    if (!message.enabled) {
      delivery.queue = delivery.queue.map(item => item.kind === "notice" ? redact(item) : item);
      delivery.recent = delivery.recent.filter(item => item.kind !== "notice");
      await save(delivery);
    }
    await chrome.storage.local.set({ keepContent: message.enabled });
    return { keepContent: message.enabled };
  }
  if (message.type === "demo" || message.type === "check") {
    try {
      if (message.type === "check") {
        await native("ping");
      } else {
        const item = makeEvent("system", "demo", "Kết nối thành công", "Tiện ích đã gửi được thông báo đến Social Inbox.");
        await native("events", [item]);
      }
      connected(delivery);
      await save(delivery);
      await flush(delivery, true);
      return { ok: true, connection: delivery.connection, queued: delivery.queue.length };
    } catch (_) {
      failed(delivery);
      await save(delivery);
      return { ok: false, connection: "offline", error: "Chưa kết nối được với cầu nối Social Inbox trên Windows." };
    }
  }
  return { ok: false };
}

async function receive(message, sender) {
  if (sender.id !== chrome.runtime.id) return { ok: false };
  if (sender.url === popupUrl && !sender.tab?.url?.startsWith("https://")) {
    return popup(message, await loadState());
  }
  if ((message.type !== "badge" && message.type !== "notice") || sender.frameId !== 0 ||
      !Number.isInteger(sender.tab?.id)) return { ok: false };
  const site = socialSource(sender.url);
  if (!site) return { ok: false };
  const { delivery, disabled, keepContent } = await loadState();
  if (disabled.includes(site)) return { ok: false };

  if (message.type === "badge") {
    const next = message.badge;
    const valid = next && Number.isInteger(next.count) && next.count >= 0 && next.count < 10000 &&
      typeof next.more === "boolean";
    const badge = valid ? { count: next.count, more: next.more } : { count: 0, more: false };
    const previous = delivery.badges[site] ?? { count: 0, more: false };
    if (previous.count === badge.count && previous.more === badge.more) return { ok: true };
    delivery.badges[site] = badge;
    if ((badge.count > previous.count || (badge.count === previous.count && badge.more && !previous.more))
        && admit(delivery, site, "badge", "")) {
      const label = badge.count + (badge.more ? "+" : "");
      enqueue(delivery, makeEvent(site, "badge", "Số chưa đọc tăng lên " + label,
        "Số hiển thị trên tiêu đề tab " + SocialSites[site].name + "."));
    }
  } else {
    const title = text(message.title, 160);
    const body = text(message.body, 600);
    if (!title && !body) return { ok: false };
    const fingerprint = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(JSON.stringify([title, body])));
    const key = Array.from(new Uint8Array(fingerprint), byte => byte.toString(16).padStart(2, "0")).join("");
    if (!admit(delivery, site, "notice", key)) return { ok: true };
    enqueue(delivery, keepContent ? makeEvent(site, "notice", title || SocialSites[site].name, body)
      : makeEvent(site, "notice", "Thông báo mới", ""));
  }

  await save(delivery);
  await flush(delivery);
  return { ok: true };
}

async function arm() {
  await chrome.storage.local.remove("delivery");
  if (!(await chrome.alarms.get(retryAlarm))) {
    await chrome.alarms.create(retryAlarm, { periodInMinutes: 1 });
  }
}

chrome.runtime.onInstalled.addListener(() => { arm().catch(() => {}); });
chrome.runtime.onStartup.addListener(() => { arm().catch(() => {}); });
chrome.alarms.onAlarm.addListener(alarm => {
  if (alarm.name !== retryAlarm) return;
  serialize(async () => {
    const { delivery } = await loadState();
    await flush(delivery);
  }).catch(() => {});
});
chrome.runtime.onMessage.addListener((message, sender, respond) => {
  if (!message || typeof message.type !== "string") return false;
  serialize(() => receive(message, sender))
    .then(respond, () => respond({ ok: false, error: "Không xử lý được yêu cầu." }));
  return true;
});
