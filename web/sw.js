// Lightweight PWA Service Worker for Android installability.
// Never intercepts /api/* or Server-Sent Events (/api/audio/stream).
self.addEventListener("install", function () {
  self.skipWaiting();
});

self.addEventListener("activate", function (event) {
  event.waitUntil(self.clients.claim());
});

self.addEventListener("fetch", function (event) {
  var req = event.request;
  if (!req || req.method !== "GET") return;
  var url = new URL(req.url);
  if (url.pathname.indexOf("/api/") === 0) return;
  event.respondWith(fetch(req));
});
