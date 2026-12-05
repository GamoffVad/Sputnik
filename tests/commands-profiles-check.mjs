import assert from 'node:assert/strict';
import {parseQuickCommand,previewText} from '../wwwroot/components/quick-command.js';
import {loadProfiles,createProfile,renameProfile,deleteProfile,switchProfile,emptySnapshot,validateSnapshot} from '../wwwroot/components/profiles.js';

// Same cases as QuickCommand_ParsesNotesTimersAndReminders in the Windows unit tests.
const now=new Date(2026,10,30,10,0);
let c=parseQuickCommand('заметка: купить молоко',now);
assert.deepEqual([c.kind,c.text],['note','купить молоко']);
c=parseQuickCommand('фокус на 25 минут',now);
assert.deepEqual([c.kind,c.minutes],['focus',25]);
c=parseQuickCommand('таймер на 2 часа',now);assert.equal(c.minutes,120);
c=parseQuickCommand('напомни через 2 часа позвонить',now);
assert.deepEqual([c.kind,c.text,c.due],['reminder','позвонить',now.getTime()+2*3600000]);
c=parseQuickCommand('напомнить завтра в 09:30 проверить почту',now);
assert.deepEqual([c.kind,c.text],['reminder','проверить почту']);
assert.equal(c.due,new Date(2026,11,1,9,30).getTime());
assert.equal(previewText(c),'Напомнить 01.12.2026 в 09:30:\nпроверить почту');
assert.equal(parseQuickCommand('Напомни 05.12.2026 в 8 Позвонить',now).due,new Date(2026,11,5,8,0).getTime());
assert.equal(parseQuickCommand('напомни послезавтра в 10 купить\nхлеб',now).text,'купить\nхлеб');
for(const bad of ['напомни сегодня в 08:00 опоздал','напомни завтра в 25:00 неверно','непонятный текст','напомни 31.02.2027 в 10:00 х','таймер на 241 минуту','напомни через 0 минут х','','заметка'])
  assert.throws(()=>parseQuickCommand(bad,now),Error,bad);
assert.equal(previewText(parseQuickCommand('фокус на 5 минут',now)),'Запустить фокус на 5 мин.');

// Profiles: same flow as PersonalProfiles_SupportsCreateRenameSwitchAndProtectsActive.
const mine={...emptySnapshot(),tasks:[{id:'1',title:'Задача основного профиля',done:false}],favorites:[{id:'f',kind:'site',title:'a',target:'https://a.example'}],stickyNotes:[{id:'n'}]};
let list=loadProfiles(null,mine);
assert.equal(list.active,'default');
assert.equal(list.items[0].snapshot.tasks.length,1);
let made=createProfile(list,'Работа',false,mine);
list=made.value;const work=made.id;
list=renameProfile(list,work,' Рабочий ');
assert.equal(list.items[1].name,'Рабочий');
assert.throws(()=>renameProfile(list,'missing-id','Новое'));
assert.throws(()=>createProfile(list,'   ',false,mine));
let moved=switchProfile(list,work,mine);
assert.equal(moved.snapshot.tasks.length,0);assert.equal(moved.snapshot.favorites.length,0);
list=moved.value;
assert.throws(()=>deleteProfile(list,work));
const workState={...mine,tasks:[{id:'2',title:'Рабочая задача',done:false}],favorites:[]};
moved=switchProfile(list,'default',workState);
assert.equal(moved.snapshot.tasks[0].title,'Задача основного профиля');
assert.equal(moved.snapshot.stickyNotes.length,1);
assert.equal(moved.value.items.find(i=>i.id===work).snapshot.tasks[0].title,'Рабочая задача');
assert.equal(switchProfile(moved.value,'default',mine),null);
list=deleteProfile(moved.value,work);
assert.equal(list.items.length,1);
// Copying keeps current data; Windows-only keys of a snapshot survive a round trip.
const copied=createProfile(list,'Копия',true,mine);
assert.equal(copied.value.items[1].snapshot.tasks.length,1);
const fromWindows={...emptySnapshot(),notes:[{Id:'w'}],hotkeys:{chat:{modifiers:2,key:67}}};
let windowsList={active:'default',items:[{id:'default',name:'Основной',snapshot:emptySnapshot()},{id:'w',name:'Win',snapshot:fromWindows}]};
const there=switchProfile(windowsList,'w',mine);
const {notes:_n,hotkeys:_h,...macOnly}=emptySnapshot();   // what the app captures: no Windows-owned keys
const back=switchProfile(there.value,'default',{...macOnly,tasks:[]});
assert.deepEqual(back.value.items.find(i=>i.id==='w').snapshot.notes,[{Id:'w'}]);
assert.deepEqual(back.value.items.find(i=>i.id==='w').snapshot.hotkeys,{chat:{modifiers:2,key:67}});
// Damaged data is refused.
assert.throws(()=>loadProfiles({active:'x',items:[{id:'y',name:'y',snapshot:{}}]},mine),/Повреждён/);
assert.throws(()=>validateSnapshot({...emptySnapshot(),favorites:[{kind:'site',target:''}]},2026),/избранное/);
console.log('PASS quick commands and profiles: parser, preview, create/rename/switch/delete, Windows keys preserved.');
