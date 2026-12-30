// Keeps a copy of the page so the installed app can open and show "Waiting for Wobbly Life…"
// before the game is running. Everything else always goes to the game.
const CACHE = 'wobbly-companion-page';
self.addEventListener('install', () => self.skipWaiting());
self.addEventListener('activate', e => e.waitUntil(self.clients.claim()));
self.addEventListener('fetch', e => {
  if (e.request.mode !== 'navigate') return;
  e.respondWith(
    fetch(e.request).then(r => {
      if (r.ok) { const copy = r.clone(); caches.open(CACHE).then(c => c.put('./', copy)); }
      return r;
    }).catch(() => caches.match('./').then(r => r || Response.error()))
  );
});
