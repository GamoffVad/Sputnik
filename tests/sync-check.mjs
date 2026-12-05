import assert from 'node:assert/strict';
import {createHash} from 'node:crypto';
import {canonical,collect,hash,merge,plan,sha256,validateConfig,validateState} from '../wwwroot/components/sync-engine.js';

// SHA-256 matches the platform implementation, including multi-block and non-ASCII input.
for(const text of ['','abc','привет мир','x'.repeat(55),'x'.repeat(56),'x'.repeat(64),'y'.repeat(1000),'😀 emoji'])
  assert.equal(sha256(text),createHash('sha256').update(text,'utf8').digest('hex'));

// Canonical JSON, same as FolderSync.Canonical: ordinal key order and the .NET default escaping.
assert.equal(canonical({b:1,a:{d:2,c:[3,{z:1,y:2}]}}),'{"a":{"c":[3,{"y":2,"z":1}],"d":2},"b":1}');
assert.equal(canonical({B:1,a:2,_:3}),'{"B":1,"_":3,"a":2}');
assert.equal(canonical('Привет'),'"\\u041F\\u0440\\u0438\\u0432\\u0435\\u0442"');
assert.equal(canonical('a<b>&\'"+`\\'),'"a\\u003Cb\\u003E\\u0026\\u0027\\u0022\\u002B\\u0060\\\\"');
assert.equal(canonical('\n\t\r\u0001\u007f'),'"\\n\\t\\r\\u0001\\u007F"');
assert.equal(canonical('😀'),'"\\uD83D\\uDE00"');
assert.equal(canonical({x:null,y:true,z:[]}),'{"x":null,"y":true,"z":[]}');
assert.equal(canonical({a:1,b:2}),canonical({b:2,a:1}));

const task=(id,title,done=false)=>({id,title,done});
const A='a'.repeat(32),B='b'.repeat(32);
const idA=()=>A,idB=()=>B;

// Merge_PreservesOfflineDeletionAndCreatesConflictCopyOnConcurrentEdit
const t1=task('t1','Original'),t2=task('t2','Will delete');
const a1=merge(null,collect({tasks:[t1,t2]}),[],2026,idA);
assert.equal(a1.device,A);
assert.deepEqual(a1.records['tasks:t1'].clock,{[A]:1});
const b1=merge(null,collect({}),[a1],2026,idB);
assert.equal(b1.device,B);
assert.deepEqual(Object.keys(b1.records).sort(),['tasks:t1','tasks:t2']);
const a2=merge(a1,collect({tasks:[task('t1','Edited on A')]}),[],2026,idA);
assert.equal(a2.records['tasks:t2'].value,null);
assert.deepEqual(a2.records['tasks:t1'].clock,{[A]:2});
const merged=merge(b1,collect({tasks:[task('t1','Edited on B',true),t2]}),[a2],2026,idB);
assert.equal(merged.records['tasks:t2'].value,null,'a deletion made elsewhere beats an untouched copy');
const copies=Object.keys(merged.records).filter(key=>key.startsWith('tasks:t1-conflict-'));
assert.equal(copies.length,1);
const winner=merged.records['tasks:t1'].value,loser=merged.records[copies[0]].value;
assert.ok(winner.title.startsWith('Edited on'));
assert.match(loser.title,/ \(конфликт\)$/);
assert.equal(loser.id,copies[0].slice('tasks:'.length));
// The winner is the one with the larger hash on both sides, so the other device reaches the same state.
const first={id:'t1',title:'Edited on A',done:false},second={id:'t1',title:'Edited on B',done:true};
assert.equal(winner.title,hash(first)>hash(second)?'Edited on A':'Edited on B');
const mirror=merge(a2,collect({tasks:[task('t1','Edited on A')]}),[merged],2026,idA);
assert.equal(canonical(mirror.records['tasks:t1'].value),canonical(merged.records['tasks:t1'].value));
// Merging the result again changes nothing.
const again=merge(merged,collect({tasks:[winner,loser]}),[a2],2026,idB);
assert.equal(canonical(again.records),canonical(merged.records));

// A newer remote edit is taken over; an older one is ignored.
const c1=merge(null,collect({tasks:[t1]}),[],2026,idA);
const c2=merge(c1,collect({tasks:[task('t1','Newer')]}),[],2026,idA);
const d1=merge(null,collect({}),[c1],2026,idB);
assert.equal(merge(d1,collect({tasks:[t1]}),[c2],2026,idB).records['tasks:t1'].value.title,'Newer');
assert.equal(merge(c2,collect({tasks:[task('t1','Newer')]}),[c1],2026,idA).records['tasks:t1'].value.title,'Newer');

// plan(): lists to store, change detection, dates whose notifications must be dropped.
const date={id:'d1',name:'День',kind:'birthday',month:3,day:4,year:null,minute:540,leadDays:[0],leapRule:'feb28'};
const local=collect({tasks:[t1],dates:[date]});
const p0=plan(local,merge(null,local,[],2026,idA));
assert.equal(p0.changed,false);
const remote=merge(null,collect({tasks:[t1,t2],dates:[{...date,name:'Другой'}]}),[],2026,idB);
const own=merge(null,local,[remote],2026,idA);
const p1=plan(local,own);
assert.equal(p1.changed,true);
assert.deepEqual(p1.lists.tasks.map(x=>x.id).sort(),['t1','t2']);
assert.deepEqual(p1.modifiedDates,['d1']);
assert.ok(Object.keys(p1.backup).length===2);

// Notes of another platform are carried through untouched and never deleted by this device.
const noteBlock=text=>({Kind:'text',Inlines:[{Kind:'run',Text:text,Bold:false,Italic:false,Underline:false,Strike:false,Checked:false,Png:null,Mono:false,Size:null,Width:null}],Items:null,Numbered:false,Columns:0});
const winNote={Id:'n1',Content:[noteBlock('Windows note')],Left:1,Top:2,Color:'pink',Width:300,Height:200,Pinned:false,Ruled:true,FontSize:null,Created:1790000000000};
const fromWindows=merge(null,collect({}),[],2026,idB);
fromWindows.records['notes:n1']={value:winNote,clock:{[B]:1}};
const mac=merge(null,collect({tasks:[t1]}),[fromWindows],2026,idA);
assert.deepEqual(mac.records['notes:n1'].value,winNote);
const macLater=merge(mac,collect({tasks:[t1]}),[],2026,idA);
assert.deepEqual(macLater.records['notes:n1'],{value:winNote,clock:{[B]:1}});
assert.equal(plan(collect({tasks:[t1]}),mac).changed,false,'notes never count as a local change');
// With a native converter notes are synced like everything else: collected, merged and applied.
const macNote={...winNote,Id:'m1',Content:[noteBlock('Mac note')]};
const withNotes=merge(null,collect({notes:[macNote]}),[fromWindows],2026,idA,true);
assert.deepEqual(Object.keys(withNotes.records).filter(key=>key.startsWith('notes:')).sort(),['notes:m1','notes:n1']);
const notePlan=plan(collect({notes:[macNote]}),withNotes,true);
assert.equal(notePlan.changed,true,'the Windows note has to be applied here');
assert.deepEqual(notePlan.lists.notes.map(note=>note.Id).sort(),['m1','n1']);
const settled=merge(withNotes,collect({notes:[macNote,winNote]}),[],2026,idA,true);
assert.equal(plan(collect({notes:[macNote,winNote]}),settled,true).changed,false);
// Deleting a note here is remembered and sent on.
const afterDelete=merge(settled,collect({notes:[macNote]}),[],2026,idA,true);
assert.equal(afterDelete.records['notes:n1'].value,null);
assert.equal(plan(collect({notes:[macNote]}),afterDelete,true).lists.notes.length,1);
// Validation of notes.
for(const bad of [{...macNote,Color:'red'},{...macNote,Content:'x'},{...macNote,Width:1e9},{...macNote,Content:[{Kind:'video'}]},
  {...macNote,Content:[{Kind:'table',Items:[[]],Columns:2}]},{...macNote,Content:[{Kind:'text',Inlines:[{Kind:'image',Png:'AAAA'}]}]}])
  assert.throws(()=>collect({notes:[bad]}),undefined,JSON.stringify(bad).slice(0,60));
const png=Buffer.concat([Buffer.from([137,80,78,71,13,10,26,10,0,0,0,13,73,72,68,82]),Buffer.from([0,0,0,2,0,0,0,3,8,6,0,0,0])]).toString('base64');
collect({notes:[{...macNote,Content:[{Kind:'text',Inlines:[{Kind:'image',Png:png,Width:20}],Items:null,Numbered:false,Columns:0}]}]});
// A deleted note unlinks its reminder.
fromWindows.records['notes:n1']={value:null,clock:{[B]:2}};
fromWindows.records['reminders:r1']={value:{id:'r1',title:'Linked',due:1,noteId:'n1'},clock:{[B]:1}};
assert.equal(merge(null,collect({}),[fromWindows],2026,idA).records['reminders:r1'].value,null);

// Validation.
assert.throws(()=>validateState({format:'other',device:A,records:{}}),/формат/);
assert.throws(()=>validateState({format:'sputnik.sync.v1',device:'not-a-device',records:{}}),/формат/);
assert.throws(()=>validateState({format:'sputnik.sync.v1',device:A,records:{'tasks:t1':{value:t1,clock:{}}}}),/истори/);
assert.throws(()=>validateState({format:'sputnik.sync.v1',device:A,records:{'tasks:t1':{value:t1,clock:{bad:1}}}}),/версия/);
assert.throws(()=>validateState({format:'sputnik.sync.v1',device:A,records:{'tasks:t1':{value:task('other','x'),clock:{[A]:1}}}}),/ID/);
assert.throws(()=>validateState({format:'sputnik.sync.v1',device:A,records:{'secrets:t1':{value:null,clock:{[A]:1}}}}),/Неизвестная/);
assert.throws(()=>collect({tasks:[{id:'t',title:'',done:false}]}));
validateState(a2);

// Configuration written by either app.
validateConfig({enabled:true,mode:'folder',folder:'/Users/x/Sync'});
validateConfig({enabled:true,mode:'github',repo:'ivan/sputnik-data',branch:'main',path:'data'});
assert.throws(()=>validateConfig({mode:'github',repo:'broken',branch:'',path:''}),/владелец/);
assert.throws(()=>validateConfig({mode:'github',repo:'a/b',branch:'',path:'../x'}),/папка/);
assert.throws(()=>validateConfig({mode:'folder',folder:' '}),/папку/);
validateConfig({enabled:true,mode:'sftp',host:'78.17.130.38',port:22,user:'ivan',remote:'/home/ivan/sputnik',fingerprint:'SHA256:abc'});
validateConfig({enabled:false,mode:'sftp',host:'example.com',port:2222,user:'ivan',remote:'~/sputnik',fingerprint:''});
for(const [bad,message] of [[{host:'-oProxyCommand=x'},/адрес/],[{port:70000},/Порт/],[{port:'22'},/Порт/],[{user:'-a'},/логин/],[{remote:''},/папку/],[{remote:'../x'},/Недопустимый/],[{remote:'a"b'},/Недопустимый/],[{fingerprint:''},/отпечаток/]])
  assert.throws(()=>validateConfig({enabled:true,mode:'sftp',host:'h.example',port:22,user:'ivan',remote:'/r',fingerprint:'SHA256:abc',...bad}),message,JSON.stringify(bad));
console.log('sync checks passed');
