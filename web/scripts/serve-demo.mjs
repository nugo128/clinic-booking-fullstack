// Serves the demo build exactly like GitHub Pages does: under /clinic-booking-fullstack/, 404.html fallback.
// Usage: node scripts/serve-demo.mjs [port]   (after `npm run build:demo`)
import { createServer } from 'node:http';
import { readFile, stat } from 'node:fs/promises';
import { extname, join, normalize, resolve } from 'node:path';

const root = resolve(import.meta.dirname, '../dist/web/browser');
const base = '/clinic-booking-fullstack/';
const port = Number(process.argv[2] ?? 4300);
const types = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.json': 'application/json', '.ico': 'image/x-icon', '.txt': 'text/plain' };

createServer(async (req, res) => {
  const url = new URL(req.url ?? '/', 'http://localhost');
  if (url.pathname === '/' ) { res.writeHead(302, { Location: base }); res.end(); return; }
  if (!url.pathname.startsWith(base)) { res.writeHead(404); res.end('Not found'); return; }
  const rel = normalize(decodeURIComponent(url.pathname.slice(base.length)) || 'index.html');
  let file = join(root, rel);
  if (!file.startsWith(root)) { res.writeHead(400); res.end(); return; }
  try {
    if ((await stat(file)).isDirectory()) file = join(file, 'index.html');
    const body = await readFile(file);
    res.writeHead(200, { 'Content-Type': types[extname(file)] ?? 'application/octet-stream', 'Cache-Control': 'no-store' });
    res.end(body);
  } catch {
    const fallback = await readFile(join(root, '404.html')).catch(() => readFile(join(root, 'index.html')));
    res.writeHead(404, { 'Content-Type': types['.html'] });
    res.end(fallback);
  }
}).listen(port, () => console.log(`Demo build on http://localhost:${port}${base}`));
