/**
 * Standard Notification API + Service Worker display.
 *
 * Microphone: getUserMedia is the OS/browser permission UI (speech.js
 * ensureMic). The native prompt appears only when this site is still
 * "prompt" and getUserMedia runs inside a user gesture. Granted origins
 * reuse the mic with no prompt.
 *
 * Notifications: requestPermission() must also start in that same gesture
 * turn — not after an await — or Safari/iOS silently ignores it.
 *
 * Showing: ServiceWorkerRegistration.showNotification is the PWA-standard
 * path (works when the tab is backgrounded). Falls back to `new Notification`.
 */
window.storytimePermissions = (() => {
  let notificationsRequested = false;

  function requestNotificationsIfNeeded() {
    if (notificationsRequested) return;
    if (typeof Notification === "undefined") return;
    if (Notification.permission !== "default") {
      notificationsRequested = true;
      return;
    }
    notificationsRequested = true;
    try { Notification.requestPermission(); } catch { /* ignore */ }
  }

  async function notify(title, body, url) {
    if (typeof Notification === "undefined") return false;
    if (Notification.permission !== "granted") return false;
    const options = {
      body: body || "",
      icon: "/icons/icon-192.png",
      badge: "/icons/icon-192.png",
      tag: "storytime-interview",
      renotify: true,
      data: { url: url || "/interview" }
    };
    try {
      if (navigator.serviceWorker) {
        const ready = navigator.serviceWorker.ready;
        const timeout = new Promise((_, reject) => setTimeout(() => reject(new Error("sw")), 800));
        const reg = await Promise.race([ready, timeout]);
        if (reg && typeof reg.showNotification === "function") {
          await reg.showNotification(title, options);
          return true;
        }
      }
    } catch { /* fall through */ }
    try {
      new Notification(title, options);
      return true;
    } catch {
      return false;
    }
  }

  function notifyIfHidden(title, body, url) {
    if (typeof document !== "undefined" && document.visibilityState === "visible")
      return Promise.resolve(false);
    return notify(title, body, url);
  }

  return { requestNotificationsIfNeeded, notify, notifyIfHidden };
})();
