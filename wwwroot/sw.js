/* Service worker used ONLY for push notifications. No caching. */
self.addEventListener('install', function () { self.skipWaiting(); });
self.addEventListener('activate', function (event) { event.waitUntil(self.clients.claim()); });

// Empty fetch handler: the browser handles every request normally.
self.addEventListener('fetch', function () { });

self.addEventListener('push', function (event) {
  var data = { title: 'New online order', body: 'A customer just placed an order.', url: '/Pos?tab=online' };
  try {
    if (event.data) {
      var parsed = event.data.json();
      if (parsed.title) data.title = parsed.title;
      if (parsed.body) data.body = parsed.body;
      if (parsed.url) data.url = parsed.url;
    }
  } catch (e) { }
  event.waitUntil(self.registration.showNotification(data.title, {
    body: data.body,
    icon: '/images/icon-192.png',
    badge: '/images/favicon.png',
    vibrate: [250, 120, 250, 120, 250],
    requireInteraction: true,
    tag: 'cnd-online-order',
    renotify: true,
    data: { url: data.url }
  }));
});

self.addEventListener('notificationclick', function (event) {
  event.notification.close();
  var url = (event.notification.data && event.notification.data.url) || '/Pos?tab=online';
  event.waitUntil(self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then(function (list) {
    for (var i = 0; i < list.length; i++) {
      var c = list[i];
      if (c.url.indexOf('/Pos') !== -1 && 'focus' in c) {
        if ('navigate' in c) { c.navigate(url); }
        return c.focus();
      }
    }
    if (self.clients.openWindow) return self.clients.openWindow(url);
  }));
});
