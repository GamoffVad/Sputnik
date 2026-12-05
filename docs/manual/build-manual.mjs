// Builds docs/Sputnik-User-Guide.pdf from the in-app "Инструкция" text (Workspace/WorkspaceGuide.cs)
// and the screenshots in Guide/. Run from the repository root:  node docs/manual/build-manual.mjs
import { readFileSync, writeFileSync, existsSync } from 'node:fs';
import { pathToFileURL } from 'node:url';
import { execFileSync } from 'node:child_process';
import path from 'node:path';

const root = process.cwd();
const source = readFileSync('Workspace/WorkspaceGuide.cs', 'utf8');
const version = /<Version>([^<]+)<\/Version>/.exec(readFileSync('Sputnik.csproj', 'utf8'))[1];
const unescape = s => s.replace(/\\(["\\])/g, '$1');
const esc = s => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');

const block = source.slice(source.indexOf('Chapters ='), source.indexOf('public override void Show'));
const chapters = [];
for (const m of block.matchAll(/\("((?:[^"\\]|\\.)*)",\s*"([^"]*)",\s*\[([\s\S]*?)\]\),/g))
  chapters.push({ title: unescape(m[1]), picture: m[2], text: [...m[3].matchAll(/"((?:[^"\\]|\\.)*)"/g)].map(p => unescape(p[1])) });
if (chapters.length < 10) throw new Error('Could not read the chapters from WorkspaceGuide.cs');

// Installation chapter goes first; it is not part of the in-app text.
chapters.unshift({ title: 'Установка и первый запуск', picture: '', text: [
  '• Windows 10 / 11: скачайте установщик Sputnik-<версия>-Windows-10-11-x64.exe из последнего выпуска на GitHub, запустите его и следуйте мастеру. Интернет для установки не нужен, .NET встроен. Для Windows 7 SP1 есть отдельные установщики.',
  '• macOS 13 и новее: скачайте образ Sputnik-<версия>-macOS-Universal.dmg и перенесите «Спутник» в «Программы». Сборка подписана ad hoc: при первом запуске macOS может попросить подтвердить открытие в настройках безопасности.',
  'При первом запуске на рабочем столе появится питомец Клякса. Нажмите на него, чтобы открыть меню. Данные хранятся на вашем компьютере: в Windows в %LOCALAPPDATA%\\Sputnik, в macOS в ~/Library/Application Support/Sputnik.'] });

const inline = s => esc(s).replace(/«([^»]+)»/g, '<b>«$1»</b>');
const slug = i => 'c' + i;
const render = (c, i) => {
  const body = [];
  let list = [];
  const flush = () => { if (list.length) { body.push('<ul>' + list.map(x => `<li>${inline(x)}</li>`).join('') + '</ul>'); list = []; } };
  for (const p of c.text) { if (p.startsWith('•')) list.push(p.slice(1).trim()); else { flush(); body.push(`<p>${inline(p)}</p>`); } }
  flush();
  const shot = c.picture && existsSync(`Guide/${c.picture}.png`)
    ? `<figure><img src="${pathToFileURL(path.join(root, 'Guide', c.picture + '.png'))}" alt=""></figure>` : '';
  return `<section id="${slug(i)}"><h2><span class="n">${i + 1}</span>${esc(c.title)}</h2><div class="cols${shot ? ' with-shot' : ''}"><div class="text">${body.join('')}</div>${shot}</div></section>`;
};

const font = f => pathToFileURL(path.join(root, 'Fonts', f));
const banner = existsSync('docs/sputnik-banner.png') ? pathToFileURL(path.join(root, 'docs/sputnik-banner.png')) : '';
const today = new Date().toLocaleDateString('ru-RU', { year: 'numeric', month: 'long' });
const html = `<!doctype html><html lang="ru"><head><meta charset="utf-8"><title>Спутник — руководство пользователя</title><style>
@font-face{font-family:Inter;font-weight:400;src:url("${font('Inter-Regular.ttf')}")}
@font-face{font-family:Inter;font-weight:500;src:url("${font('Inter-Medium.ttf')}")}
@font-face{font-family:Inter;font-weight:600;src:url("${font('Inter-SemiBold.ttf')}")}
@font-face{font-family:Inter;font-weight:700;src:url("${font('Inter-Bold.ttf')}")}
:root{--ink:#1d1b2e;--muted:#6b6880;--accent:#6c5ce7;--soft:#f1effd;--line:#e3e0f3}
@page{size:A4;margin:18mm 16mm 20mm}
@page :first{margin:0}
@page{@bottom-center{content:counter(page);font:500 9pt Inter;color:#8b87a3}}
@page :first{@bottom-center{content:none}}
*{box-sizing:border-box}
body{font:400 10.5pt/1.55 Inter,sans-serif;color:var(--ink);margin:0}
.cover{height:297mm;background:linear-gradient(160deg,#1b1733 0%,#2b2352 55%,#4b3fa6 100%);color:#fff;padding:26mm 20mm;display:flex;flex-direction:column;page-break-after:always;position:relative}
.cover .tag{font-weight:600;letter-spacing:.14em;text-transform:uppercase;font-size:10pt;color:#c9c2ff}
.cover h1{font-size:46pt;line-height:1.05;margin:14mm 0 4mm;font-weight:700}
.cover h1 small{display:block;font-size:19pt;font-weight:500;color:#d9d4ff;margin-top:5mm}
.cover .banner{margin-top:auto;border-radius:14px;overflow:hidden;box-shadow:0 18px 40px rgba(0,0,0,.35)}
.cover .banner img{display:block;width:100%}
.cover .meta{margin-top:10mm;color:#c9c2ff;font-size:10pt}
.toc{page-break-after:always}
.toc h1,.lead h1{font-size:22pt;margin:0 0 6mm;font-weight:700}
.toc ol{list-style:none;margin:0;padding:0;columns:2;column-gap:12mm}
.toc li{break-inside:avoid;padding:2.2mm 0;border-bottom:1px solid var(--line);margin:0}
.toc li::before{display:none}
.toc a{color:var(--ink);text-decoration:none;display:flex;gap:3mm;align-items:baseline}
.toc .n{color:var(--accent);font-weight:700;min-width:7mm}
section{break-inside:avoid-page;margin:0 0 9mm}
h2{font-size:16pt;margin:0 0 3.5mm;display:flex;align-items:center;gap:3mm;font-weight:700}
h2 .n{background:var(--accent);color:#fff;border-radius:8px;min-width:9mm;height:9mm;display:inline-flex;align-items:center;justify-content:center;font-size:11pt}
.cols.with-shot{display:grid;grid-template-columns:1fr 74mm;gap:7mm;align-items:start}
p{margin:0 0 2.6mm}
ul{margin:0 0 2.6mm;padding:0;list-style:none}
li{position:relative;padding-left:5.5mm;margin:0 0 1.8mm}
li::before{content:"";position:absolute;left:1mm;top:.62em;width:2mm;height:2mm;border-radius:50%;background:var(--accent)}
b{font-weight:600;color:#3b2fb0}
figure{margin:0;border:1px solid var(--line);border-radius:12px;overflow:hidden;background:var(--soft);box-shadow:0 6px 18px rgba(60,40,160,.12)}
figure img{display:block;width:100%}
.tip{background:var(--soft);border-left:4px solid var(--accent);border-radius:8px;padding:3.5mm 5mm;margin-top:6mm}
</style></head><body>
<div class="cover"><div class="tag">Руководство пользователя</div>
<h1>Спутник<small>Питомец на рабочем столе: чат с ИИ, заметки, напоминания и синхронизация</small></h1>
${banner ? `<div class="banner"><img src="${banner}" alt=""></div>` : ''}
<div class="meta">Windows ${esc(version)} · macOS 13+ · ${esc(today)}</div></div>
<div class="toc"><h1>Содержание</h1><ol>${chapters.map((c, i) => `<li><a href="#${slug(i)}"><span class="n">${i + 1}</span>${esc(c.title)}</a></li>`).join('')}</ol>
<div class="tip"><b>Подсказка.</b> Это же руководство есть внутри приложения: «Настройки → Справка».</div></div>
${chapters.map(render).join('\n')}
</body></html>`;

writeFileSync('docs/manual/manual.html', html);
const edge = ['C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', 'C:/Program Files/Google/Chrome/Application/chrome.exe'].find(existsSync);
if (!edge) throw new Error('Edge or Chrome is required to print the PDF');
execFileSync(edge, ['--headless=new', '--disable-gpu', '--no-pdf-header-footer', '--print-to-pdf=' + path.join(root, 'docs/Sputnik-User-Guide.pdf'),
  pathToFileURL(path.join(root, 'docs/manual/manual.html')).href], { stdio: 'inherit' });
console.log('docs/Sputnik-User-Guide.pdf');
