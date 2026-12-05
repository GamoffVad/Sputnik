// Builds wwwroot/assets/guide.json, the macOS "Инструкция", from the Windows in-app manual (Workspace/WorkspaceGuide.cs).
// Chapters and bullets about features that macOS does not have yet are left out and Windows-only wording is adapted.
// Run from the repository root:  node macos/build-guide.mjs          (writes the file)
//                                node macos/build-guide.mjs --check  (fails when the file is out of date)
import { readFileSync, writeFileSync, existsSync } from 'node:fs';
import { pathToFileURL } from 'node:url';

export const skippedChapters = [];
export const skippedBullets = [];
export const replacements = [
  ['Ctrl + два клика', '⌘ + два клика'], ['Ctrl + 2 клика', '⌘ + 2 клика'],
  ['%LOCALAPPDATA%\\Sputnik', '~/Library/Application Support/Sputnik'],
  ['Автозапуск вместе с Windows', 'Автозапуск при входе в macOS'],
  ['значок у часов', 'значок в строке меню'], ['значок «Спутник» рядом с часами', 'значок «Спутник» в строке меню'],
  ['Win ', '⌘ '],
];

// Paragraphs (matched by their start) that describe Windows behaviour: replaced with the macOS wording, or dropped when null.
export const paragraphOverrides = [
  ['• Синхронизация —', '• Синхронизация — данные на всех ваших компьютерах через GitHub, ваш сервер или общую папку.'],
  ['Синхронизация переносит', 'Синхронизация переносит заметки, избранное, даты, напоминания и задачи на все ваши компьютеры. Таблицы, списки и картинки из заметок с ПК на Mac сохраняются, но редактируются как обычный текст. Питомцы, чат, ключи и сочетания клавиш остаются на каждом компьютере свои. Откройте «Инструменты → Синхронизация», выберите, где хранить данные, и включите переключатель «Синхронизация включена».'],
  ['• GitHub — данные лежат', '• GitHub — данные лежат в вашем приватном репозитории. Укажите репозиторий (владелец/название) и токен с правом Contents: Read and write; токен хранится в связке ключей macOS.'],
  ['• Мой сервер —', '• Мой сервер — любой сервер с SSH (на Ubuntu он обычно уже включён). Укажите адрес, порт, логин и папку на сервере, нажмите «Проверить подключение» и подтвердите отпечаток ключа сервера, затем «Создать ключ и добавить на сервер»: ключ создаётся в приложении, пароль нужен один раз и не сохраняется.'],
  ['• Папка — одна и та же', '• Папка — одна и та же сетевая или облачная папка (iCloud Drive, Dropbox) на обоих компьютерах; выберите её кнопкой «Выбрать папку…».'],
  ['Кнопка «Проверить подключение» показывает', 'Кнопка «Проверить подключение» показывает результат под формой. При первом подключении к серверу приложение покажет отпечаток его ключа: сверьте его командой ssh-keygen -lf на сервере и подтвердите.'],
  ['Изменения проверяются раз в минуту', 'Пока открыто окно «Спутника», изменения проверяются раз в несколько минут и по кнопке «Синхронизировать сейчас». При одновременном редактировании сохраняется копия с пометкой «конфликт», удаления запоминаются для выключенных компьютеров, а перед применением чужих изменений копия данных сохраняется в папке sync-backups.'],
  ['• Перетаскивание — переместить питомца.', '• Перетаскивание — переместить питомца. Значок «Спутника» в строке меню открывает те же разделы.'],
  ['• Размер окна меняется уголком', null],
  ['Липкие заметки лежат поверх', 'Липкие заметки лежат поверх рабочего стола. Создайте новую через ⌘ + два клика по питомцу или в меню «Заметки». Заметка сохраняется сама, ей можно задать цвет и закрепить её поверх окон. Время создания видно в заголовке.'],
  ['Нажмите правую кнопку мыши в заметке', 'В заголовке заметки: новая заметка, цвет, закрепление поверх окон, копирование, «Поделиться», удаление и скрытие.'],
  ['«Поделиться выделенным»', '«Поделиться» отправляет в выбранный канал текст заметки.'],
  ['Напоминание можно создать и из заметки', 'Напоминание можно создать и из заметки (кнопка с колокольчиком в её заголовке), а также текстом в «Быстрых командах», например: напомни через 20 минут проверить духовку.'],
  ['• Сохранённый ключ показывается', '• Сохранённый ключ показывается в скрытом виде (видны последние четыре символа).'],
  ['• Корзина стирает', null],
  ['Ключ хранится в зашифрованном виде', 'Ключ хранится в связке ключей macOS и не покидает этот компьютер.'],
  ['Автозапуск при входе в macOS', 'Автозапуск при входе в macOS, назначение глобальных сочетаний клавиш, а также импорт и экспорт заметок, настроек, напоминаний и памятных дат в файлы JSON (формат общий с версией «Спутника» для ПК). Импорт добавляет записи и обновляет совпадающие по ID, перед ним сохраняется резервная копия. Настройки переносятся без API-ключа — на другом компьютере введите его заново. Сочетания клавиш и автозапуск не переносятся.'],
  ['• Питомец пропал?', '• Питомец пропал? Откройте значок «Спутник» в строке меню.'],
  ['• Данные лежат в', '• Данные лежат в ~/Library/Application Support/Sputnik.'],
  ['• Файл с повреждёнными данными', '• Файл с повреждёнными данными не удаляется: рядом сохраняется копия .corrupt.'],
];

export function buildGuide(source) {
  const unescape = s => s.replace(/\\(["\\])/g, '$1');
  const block = source.slice(source.indexOf('Chapters ='), source.indexOf('public override void Show'));
  const adapt = text => replacements.reduce((value, [from, to]) => value.split(from).join(to), text);
  const chapters = [];
  for (const m of block.matchAll(/\("((?:[^"\\]|\\.)*)",\s*"([^"]*)",\s*\[([\s\S]*?)\]\),/g)) {
    const title = unescape(m[1]);
    if (skippedChapters.includes(title)) continue;
    const text = [...m[3].matchAll(/"((?:[^"\\]|\\.)*)"/g)].map(p => unescape(p[1]))
      .filter(paragraph => !skippedBullets.some(prefix => paragraph.startsWith(prefix))).map(adapt)
      .map(paragraph => { const rule = paragraphOverrides.find(([start]) => paragraph.startsWith(start)); return rule ? rule[1] : paragraph; })
      .filter(paragraph => paragraph !== null);
    chapters.push({ title: adapt(title), text });
  }
  if (chapters.length < 10) throw new Error('Could not read the chapters from Workspace/WorkspaceGuide.cs');
  return JSON.stringify({ chapters }, null, 1) + '\n';
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) {
  const output = 'wwwroot/assets/guide.json';
  const built = buildGuide(readFileSync('Workspace/WorkspaceGuide.cs', 'utf8').replace(/\r\n/g, '\n'));
  if (process.argv.includes('--check')) {
    const current = existsSync(output) ? readFileSync(output, 'utf8').replace(/\r\n/g, '\n') : '';
    if (current !== built) { console.error('wwwroot/assets/guide.json is out of date: run node macos/build-guide.mjs'); process.exit(1); }
    console.log('guide.json is up to date');
  } else { writeFileSync(output, built); console.log('wrote ' + output); }
}
