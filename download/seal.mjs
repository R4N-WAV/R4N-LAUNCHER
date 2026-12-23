// Builds the password-protected download page: node download/seal.mjs <password> <out.html> [version] [size]
// Puts another published release on it, without the password: node download/seal.mjs --release <version> <size> <out.html>
// The download details (URL, version, file name, size) are encrypted with AES-256-GCM under a PBKDF2-SHA-256 key
// (600,000 iterations, random salt); only someone with the password can read the link.
import { readFileSync, writeFileSync } from 'node:fs';
import { webcrypto as crypto } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

if (process.argv[2] === '--release') {
  const [version, size, page] = process.argv.slice(3), line = /const RELEASE = \{.*\};/;
  if (!/^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$/.test(version || '') || !size || !page) { console.error('usage: node download/seal.mjs --release <version> <size> <out.html>'); process.exit(2); }
  const html = readFileSync(page, 'utf8');
  if (!line.test(html)) { console.error(`${page} is not a download page`); process.exit(1); }
  writeFileSync(page, html.replace(line, () => `const RELEASE = ${JSON.stringify({ version, size })};`));
  console.log(`${page} offers ${version}`); process.exit(0);
}
const [password, out, wanted, sizeText] = process.argv.slice(2);
if (!password || !out) { console.error('usage: node download/seal.mjs <password> <out.html>'); process.exit(2); }
const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, '..');
const version = wanted || JSON.parse(readFileSync(path.join(root, 'release.json'), 'utf8')).version;
const file = `4-Audio-Launcher-${version}-Windows-x64-Setup.exe`;
const details = {
  version, file, size: sizeText || process.env.SETUP_SIZE || 'about 55 MB',
  url: `https://github.com/R4N-WAV/R4N-LAUNCHER/releases/download/launcher-v${version}/${file}`,
};

const b64 = (u) => Buffer.from(u).toString('base64');
const salt = crypto.getRandomValues(new Uint8Array(16)), iv = crypto.getRandomValues(new Uint8Array(12)), iter = 600000;
const base = await crypto.subtle.importKey('raw', new TextEncoder().encode(password), 'PBKDF2', false, ['deriveKey']);
const key = await crypto.subtle.deriveKey({ name: 'PBKDF2', hash: 'SHA-256', salt, iterations: iter }, base,
  { name: 'AES-GCM', length: 256 }, false, ['encrypt']);
const data = new Uint8Array(await crypto.subtle.encrypt({ name: 'AES-GCM', iv }, key, new TextEncoder().encode(JSON.stringify(details))));
const sealed = JSON.stringify({ salt: b64(salt), iv: b64(iv), iter, data: b64(data) });

const html = readFileSync(path.join(here, 'page.template.html'), 'utf8')
  .replace('@@SEALED@@', sealed)
  .replace('@@RELEASE@@', JSON.stringify({ version, size: details.size }))
  .replaceAll('@@MARK@@', readFileSync(path.join(root, 'src/R4N.Launcher/Assets/4_white.png')).toString('base64'))
  .replace('@@FAVICON@@', readFileSync(path.join(root, 'web/icons/favicon.png')).toString('base64'));
writeFileSync(out, html);
console.log(`sealed ${details.url} -> ${out}`);
