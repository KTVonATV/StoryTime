const CACHE = "storytime-shell-v10";
const OFFLINE = "/offline.html";
const SHELL = ["/offline.html", "/favicon.png", "/icons/icon-192.png", "/icons/icon-512.png", "/apple-touch-icon.png"];

self.addEventListener("install", (event) => {
  event.waitUntil(caches.open(CACHE).then((cache) => cache.addAll(SHELL)));
  self.skipWaiting();
});

self.addEventListener("activate", (event) => {
  event.waitUntil(
    caches.keys().then((keys) =>
      Promise.all(keys.filter((k) => k !== CACHE).map((k) => caches.delete(k)))
    )
  );
  self.clients.claim();
});

self.addEventListener("notificationclick", (event) => {
  event.notification.close();
  const target = (event.notification && event.notification.data && event.notification.data.url) || "/";
  event.waitUntil(
    self.clients.matchAll({ type: "window", includeUncontrolled: true }).then((clients) => {
      for (const client of clients) {
        if ("focus" in client) {
          if (typeof client.navigate === "function") {
            try { client.navigate(target); } catch { /* ignore */ }
          }
          return client.focus();
        }
      }
      if (self.clients.openWindow) return self.clients.openWindow(target);
    })
  );
});

self.addEventListener("fetch", (event) => {
  if (event.request.method !== "GET") return;

  // Network-first for documents and styles so UI deploys are not stuck on old shells.
  const accept = event.request.headers.get("accept") || "";
  const isDocument = event.request.mode === "navigate" || accept.includes("text/html");
  const isStyleOrScript = /\.(css|js)(\?|$)/i.test(new URL(event.request.url).pathname);

  const isManifest = new URL(event.request.url).pathname.endsWith("manifest.webmanifest");
  if (isDocument || isStyleOrScript || isManifest) {
    event.respondWith(
      fetch(event.request)
        .then((response) => response)
        .catch(() =>
          caches.match(event.request).then((cached) => {
            if (cached) return cached;
            if (isDocument) return caches.match(OFFLINE);
            return undefined;
          })
        )
    );
    return;
  }

  event.respondWith(
    caches.match(event.request).then((cached) => cached || fetch(event.request))
  );
});
