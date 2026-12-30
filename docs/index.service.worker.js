// PROJECT LEGENDS 2.6
// 페이지는 항상 인터넷에서 먼저 받고(안 되면 저장본), 지문이 붙은 큰 파일만 저장해 두고 쓴다.
const C='legends-6593be17aed2-98dc4d5c6235-8a7c7d57f7da',KEEP=/\?v=/;
self.addEventListener('install',()=>self.skipWaiting());
self.addEventListener('activate',e=>e.waitUntil((async()=>{for(const k of await caches.keys())if(k!==C&&(k.startsWith('legends-')||k.startsWith('PROJECT: LEGENDS')))await caches.delete(k);await self.clients.claim();})()));
self.addEventListener('fetch',e=>{const r=e.request,u=new URL(r.url);if(r.method!=='GET'||u.origin!==location.origin||u.pathname.endsWith('version.json'))return;
e.respondWith((async()=>{const c=await caches.open(C);
if(KEEP.test(u.search)){const m=await c.match(r.url);if(m)return m;const n=await fetch(r.url);if(n.ok)c.put(r.url,n.clone());return n;}
try{const n=await fetch(r.url,{cache:'no-store'});if(n.ok)c.put(u.origin+u.pathname,n.clone());return n;}catch(x){const m=await c.match(u.origin+u.pathname);if(m)return m;throw x;}})());});
