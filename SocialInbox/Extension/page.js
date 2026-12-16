"use strict";

(() => {
  const eventName = "social-inbox:web-notification";
  const notify = (title, options) => {
    try {
      if (typeof title !== "string") return;
      const body = options && typeof options.body === "string" ? options.body : "";
      const detail = JSON.stringify({
        title: title.slice(0, 160),
        body: body.slice(0, 600)
      });
      globalThis.dispatchEvent(new CustomEvent(eventName, { detail }));
    } catch (_) { /* The site's notification API must retain its own behavior. */ }
  };

  if (typeof globalThis.Notification === "function") {
    const NotificationApi = globalThis.Notification;
    const replace = new Proxy(NotificationApi, {
      construct(target, args, newTarget) {
        const instance = Reflect.construct(target, args, newTarget);
        instance.addEventListener("show", () => notify(instance.title, instance), { once: true });
        return instance;
      }
    });
    try { globalThis.Notification = replace; } catch (_) { /* Read-only global. */ }
  }

  const prototype = globalThis.ServiceWorkerRegistration?.prototype;
  if (typeof prototype?.showNotification === "function") {
    const show = prototype.showNotification;
    try {
      prototype.showNotification = new Proxy(show, {
        apply(target, receiver, args) {
          const promise = Reflect.apply(target, receiver, args);
          promise.then(() => notify(args[0], args[1]), () => {});
          return promise;
        }
      });
    } catch (_) { /* Read-only prototype. */ }
  }
})();
