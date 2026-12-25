// THIRD-PARTY-NOTICES.txt for the installer: the licence of every NuGet package that ships in a published app.
//   node tools/gen-notices.mjs <publish>/Fluxer.deps.json <publish>/THIRD-PARTY-NOTICES.txt
// build/pack.ps1 runs it on each build, so the file always matches the packages in it. A package brings its own
// licence files or names one of the texts in tools/licenses; anything else stops the build, so that somebody
// looks at a new licence before it ships.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

const [depsFile, outFile] = process.argv.slice(2);
if (!depsFile || !outFile) { console.error('usage: gen-notices.mjs <deps.json> <output>'); process.exit(1); }

const nuget = process.env.NUGET_PACKAGES || path.join(os.homedir(), '.nuget', 'packages');
const texts = path.join(import.meta.dirname, 'licenses');
const read = (file) => fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, '').replaceAll('\r\n', '\n').trim();

const deps = JSON.parse(read(depsFile));
const packages = Object.entries(deps.libraries)
  .filter(([, lib]) => lib.type === 'package' || lib.type === 'runtimepack')
  .map(([key]) => {
    const [name, version] = key.split('/');
    return { name: name.replace(/^runtimepack\./, ''), version };
  })
  .sort((a, b) => a.name.localeCompare(b.name, 'en'));

const summary = [];
const sections = new Map();     // text → the packages it belongs to (many share one)
const addText = (text, pkg) => sections.set(text, [...(sections.get(text) ?? []), pkg]);

for (const { name, version } of packages) {
  const dir = path.join(nuget, name.toLowerCase(), version.toLowerCase());
  if (!fs.existsSync(dir)) throw new Error(`${name} ${version} is not in ${nuget}`);
  const files = fs.readdirSync(dir);
  const spec = read(path.join(dir, files.find((f) => f.endsWith('.nuspec'))));
  const tag = (t) => spec.match(new RegExp(`<${t}[^>]*>([^<]*)</${t}>`))?.[1].trim().replaceAll('&amp;', '&');
  const expression = spec.match(/<license type="expression">([^<]*)</)?.[1].trim();
  const label = `${name} ${version}`;

  const own = files.filter((f) => /^(licen[cs]e|third-?party-?notices?)(\.(txt|md))?$/i.test(f));
  for (const f of own) addText(read(path.join(dir, f)), label);
  if (!own.some((f) => /^licen/i.test(f))) {
    const text = expression && path.join(texts, `${expression}.txt`);
    if (!text || !fs.existsSync(text)) throw new Error(`${label}: no licence file, and "${expression ?? 'no expression'}" is not in tools/licenses`);
    addText(read(text), `${label}: ${tag('copyright') || `Copyright (c) ${tag('authors')}`}`);
  }
  summary.push(`${label}  (${expression ?? 'see below'})  ${tag('projectUrl') ?? ''}`.trimEnd());
}

const rule = '='.repeat(80);
const out = [
  'Fluxer includes the following third-party software. Each part stays under its own licence, printed below.',
  'yt-dlp, deno and ffmpeg are not included: Fluxer downloads them from their own projects when they are needed.',
  '',
  ...summary,
];
for (const [text, owners] of sections) out.push('', rule, ...owners, rule, '', text);
fs.writeFileSync(outFile, out.join('\r\n').replace(/\r?\n/g, '\r\n') + '\r\n');
console.log(`${packages.length} packages, ${sections.size} licence texts → ${outFile}`);
