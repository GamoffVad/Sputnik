import assert from 'node:assert/strict';
import {readStatus,syncNow,writeConfig} from '../wwwroot/components/sync-run.js';

// A shared folder and two devices, each with its own data directory behind a fake native bridge.
const shared=new Map();
function device(){
  const files=new Map(),backups=[];
  const workspace={favorites:[],reminders:[]},notes=[];
  const call=async(action,payload)=>{
    const values=structuredClone(payload);
    switch(action){
      case 'readData':return files.has(values)?structuredClone(files.get(values)):[];
      case 'writeData':files.set(values.name,structuredClone(values.value));return null;
      case 'syncFolderRead':return [...shared.entries()].filter(([key])=>key.startsWith(values.folder+'|')).map(([,value])=>structuredClone(value));
      case 'sftp':if(values.op==='download')return [...shared.entries()].filter(([key])=>key.startsWith('sftp:'+values.host+'|')).map(([,value])=>structuredClone(value));shared.set('sftp:'+values.host+'|'+values.device,structuredClone(values.state));return null;
      case 'syncFolderWrite':shared.set(values.folder+'|'+values.device,structuredClone(values.state));return null;
      case 'syncBackup':backups.push(values.value);return null;
      case 'notesExport':return structuredClone(notes);
      case 'notesApply':notes.length=0;notes.push(...values.notes);return null;
      default:throw new Error('unexpected '+action);
    }
  };
  const run=()=>syncNow({call,workspace:()=>workspace,applyWorkspace:async next=>{workspace.favorites=next.favorites;workspace.reminders=next.reminders;},now:()=>new Date(2026,11,5,9,7)});
  return {files,backups,workspace,notes,call,run};
}
const A=device(),B=device();

// Disabled by default.
assert.equal(await A.run(),'Синхронизация выключена.');
for(const d of [A,B])await writeConfig(d.call,'default',{enabled:true,mode:'folder',folder:'/shared'},true);

A.files.set('tasks.json',[{id:'t1',title:'Купить молоко',done:false},{id:'t2',title:'Удалить меня',done:false}]);
A.workspace.reminders.push({id:'r1',title:'Позвонить',due:1790000000000,repeat:'none',done:false});
A.workspace.favorites.push({id:'f1',kind:'site',title:'Сайт',target:'https://example.com'});
assert.equal(await A.run(),'Синхронизировано: 05.12 09:07');
assert.equal(await readStatus(A.call,'default'),'Синхронизировано: 05.12 09:07');
assert.equal(shared.size,1);

// B receives everything and keeps a backup of what it had.
assert.equal(await B.run(),'Синхронизировано: 05.12 09:07');
assert.deepEqual(B.files.get('tasks.json').map(t=>t.id).sort(),['t1','t2']);
assert.equal(B.workspace.reminders[0].title,'Позвонить');
assert.equal(B.workspace.favorites[0].target,'https://example.com');
assert.equal(B.backups.length,1);
assert.equal(shared.size,2);

// B deletes a task and edits a reminder; A gets both.
B.files.set('tasks.json',B.files.get('tasks.json').filter(t=>t.id!=='t2'));
B.workspace.reminders[0]={...B.workspace.reminders[0],done:true};
await B.run();
await A.run();
assert.deepEqual(A.files.get('tasks.json').map(t=>t.id),['t1']);
assert.equal(A.workspace.reminders[0].done,true);

// Simultaneous edits of one task keep both versions on both devices.
A.files.set('tasks.json',[{id:'t1',title:'Версия A',done:false}]);
B.files.set('tasks.json',[{id:'t1',title:'Версия B',done:false}]);
await A.run();await B.run();await A.run();
const titles=d=>d.files.get('tasks.json').map(t=>t.title).sort();
assert.equal(titles(A).length,2);
assert.deepEqual(titles(A),titles(B));
assert.ok(titles(A).some(t=>t.endsWith('(конфликт)')));

// A stale date notification disappears when the date is changed from elsewhere.
const date={id:'d1',name:'Мама',kind:'birthday',month:3,day:4,year:null,minute:540,leadDays:[0],leapRule:'feb28'};
A.files.set('dates.json',[date]);
await A.run();await B.run();
B.files.set('notifications.json',[{id:'date:d1:2027',done:false},{id:'date:d1:2026',done:true},{id:'other',done:false}]);
A.files.set('dates.json',[{...date,name:'Мама!'}]);
await A.run();await B.run();
assert.deepEqual(B.files.get('notifications.json').map(i=>i.id),['date:d1:2026','other']);

// Notes (Windows format) travel as well, deletions included.
const block=text=>({Kind:'text',Inlines:[{Kind:'run',Text:text,Bold:false,Italic:false,Underline:false,Strike:false,Checked:false,Png:null,Mono:false,Size:null,Width:null}],Items:null,Numbered:false,Columns:0});
const note=(id,text)=>({Id:id,Content:[block(text)],Left:null,Top:null,Color:null,Width:null,Height:null,Pinned:false,Ruled:true,FontSize:null,Created:1});
A.notes.push(note('n1','Первая'),note('n2','Вторая'));
await A.run();await B.run();
assert.deepEqual(B.notes.map(n=>n.Id).sort(),['n1','n2']);
B.notes.splice(0,1);
await B.run();await A.run();
assert.deepEqual(A.notes.map(n=>n.Id),['n2']);

// A server (SFTP) works like the folder: same snapshots, same merge.
const S1=device(),S2=device();
for(const d of [S1,S2])await writeConfig(d.call,'default',{enabled:true,mode:'sftp',host:'srv',port:22,user:'ivan',remote:'/r',fingerprint:'SHA256:x'},true);
S1.files.set('tasks.json',[{id:'s1',title:'С сервера',done:false}]);
await S1.run();await S2.run();
assert.deepEqual(S2.files.get('tasks.json').map(t=>t.id),['s1']);
assert.ok([...shared.keys()].every(key=>!key.startsWith('sftp:')||key.startsWith('sftp:srv|')));

// A broken configuration stops the pass and is reported in the status.
await writeConfig(A.call,'default',{enabled:true,mode:'github',repo:'broken'},false);
await assert.rejects(A.run(),/репозиторий/);
assert.match(await readStatus(A.call,'default'),/^Ошибка: /);

// Settings changed during the pass: nothing is applied.
const C=device();
await writeConfig(C.call,'default',{enabled:true,mode:'folder',folder:'/shared'},true);
const original=C.call;
let reads=0;
const racing=syncNow({call:async(action,payload)=>{
  if(action==='syncFolderRead'&&++reads===1)await writeConfig(original,'default',{enabled:true,mode:'folder',folder:'/other'},true);
  return original(action,payload);
},workspace:()=>C.workspace,applyWorkspace:async()=>{}});
assert.equal(await racing,'Настройки изменились. Повторите синхронизацию.');
console.log('sync run checks passed');
