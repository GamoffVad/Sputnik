import assert from 'node:assert/strict';
import fs from 'node:fs';
import {buildGuide} from '../macos/build-guide.mjs';

// The bundled macOS manual must be built from the current Windows text and must not mention Windows-only things.
const built=buildGuide(fs.readFileSync('Workspace/WorkspaceGuide.cs','utf8').replace(/\r\n/g,'\n'));
assert.equal(fs.readFileSync('wwwroot/assets/guide.json','utf8').replace(/\r\n/g,'\n'),built,'guide.json is out of date: run node macos/build-guide.mjs');
const {chapters}=JSON.parse(built);
const titles=chapters.map(c=>c.title);
for(const expected of ['Напоминания','Инструменты','Дни рождения и даты','Календарь','Фокус'])assert.ok(titles.includes(expected),expected);
for(const missing of ['Быстрые команды','Синхронизация','Модули: погода и задачи'])assert.ok(!titles.includes(missing),missing);
const text=JSON.stringify(chapters);
for(const word of ['Ctrl','Windows','LOCALAPPDATA','Профили','Быстрых командах'])assert.ok(!text.includes(word),word);
assert.ok(chapters.every(c=>c.title&&c.text.length>0));
console.log('PASS manual: '+chapters.length+' macOS chapters in sync with the Windows manual.');
