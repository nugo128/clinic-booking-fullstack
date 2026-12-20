// GitHub Pages serves 404.html for unknown paths; make it the app so deep links still boot.
import { copyFile } from 'node:fs/promises';
import { resolve } from 'node:path';
const dir = resolve(import.meta.dirname, '../dist/web/browser');
await copyFile(resolve(dir, 'index.html'), resolve(dir, '404.html'));
console.log('dist/web/browser/404.html written');
