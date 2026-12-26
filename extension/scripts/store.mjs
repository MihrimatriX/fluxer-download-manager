// Finishes dist-store/, the Chrome Web Store / Edge Add-ons build without YouTube (src/youtube.ts): swaps the
// texts that name YouTube. It keeps the manifest's "key", so it can be loaded unpacked with the fixed ID to try
// it out; store-zip.mjs drops the key.
import fs from 'node:fs';
import path from 'node:path';
import { storeMessages } from './manifest.mjs';

const root = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '..');
const locales = path.join(root, 'dist-store', '_locales');
if (!fs.existsSync(locales)) { console.error('dist-store/ is missing: run npm run build first'); process.exit(1); }

for (const locale of fs.readdirSync(locales)) {
  const file = path.join(locales, locale, 'messages.json');
  fs.writeFileSync(file, JSON.stringify(storeMessages(JSON.parse(fs.readFileSync(file, 'utf8'))), null, 2));
}
console.log('dist-store/ (no YouTube)');
