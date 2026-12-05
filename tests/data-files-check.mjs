import assert from 'node:assert/strict';
import {createPackage,fileName,mergeById,readPackage,settingsData,settingsPlan,validate} from '../wwwroot/components/data-files.js';

assert.equal(fileName('dates'),'dates.sputnik-dates.json');
const pack=createPackage('reminders',[],new Date(Date.UTC(2026,11,5)));
assert.deepEqual([pack.format,pack.version,pack.exportedAt],['sputnik.reminders',1,'2026-12-05T00:00:00.000Z']);

// Reminders: structure checks of DataTransfer.Validate.
const reminder={id:'r1',title:'Позвонить',due:1790000000000,repeat:'none',done:false};
readPackage('reminders',JSON.stringify(createPackage('reminders',[reminder])));
for(const bad of [{...reminder,title:' '},{...reminder,id:''},{...reminder,due:'x'},{...reminder,repeat:'monthly'},{...reminder,repeat:'custom'},{...reminder,done:'no'}])
  assert.throws(()=>validate('reminders',[bad]));
assert.throws(()=>validate('reminders',[reminder,reminder]),/ID/);
assert.deepEqual(validate('reminders',[{...reminder,repeat:'custom',repeatMinutes:90},{...reminder,id:'r2',repeat:'15'}]),undefined);

// Wrong type, version or broken file.
assert.throws(()=>readPackage('dates',JSON.stringify(pack)),/нужного типа/);
assert.throws(()=>readPackage('reminders',JSON.stringify({...pack,version:2})),/версии 1/);
assert.throws(()=>readPackage('reminders','{broken'),/повреждён/);
assert.throws(()=>readPackage('tasks','{}'),/неподдерживаем/);
assert.throws(()=>readPackage('reminders','x'.repeat(8_000_001)),/велик/);

// Notes use the Windows block format.
const block={Kind:'text',Inlines:[{Kind:'run',Text:'Текст',Bold:false,Italic:false,Underline:false,Strike:false,Checked:false,Png:null,Mono:false,Size:null,Width:null}],Items:null,Numbered:false,Columns:0};
const note={Id:'n1',Content:[block],Left:null,Top:null,Color:'blue',Width:300,Height:200,Pinned:false,Ruled:true,FontSize:null,Created:1};
readPackage('notes',JSON.stringify(createPackage('notes',[note])));
assert.throws(()=>validate('notes',[note,note]),/повторяются/);
assert.throws(()=>validate('notes',[{...note,Color:'red'}]));
assert.deepEqual(mergeById([{Id:'a',v:1}],[{Id:'a',v:2},{Id:'b',v:3}],'Id').items,[{Id:'a',v:2},{Id:'b',v:3}]);

// Dates go through the same validation as the dates screen.
const date={id:'d1',name:'Мама',kind:'birthday',month:3,day:4,year:null,minute:540,leadDays:[0],leapRule:'feb28'};
readPackage('dates',JSON.stringify(createPackage('dates',[date])));
assert.throws(()=>validate('dates',[{...date,month:13}]));

// Merge: same ID replaced, new added, the rest kept.
const merged=mergeById([{id:'a',v:1},{id:'b',v:1}],[{id:'b',v:2},{id:'c',v:2}]);
assert.deepEqual(merged.items,[{id:'a',v:1},{id:'b',v:2},{id:'c',v:2}]);
assert.equal(merged.count,2);

// Settings: round trip with a Windows-spelled file.
const state={active:'klyaksa',themed:true,font:'Helvetica Neue',windowGlass:true,windowTransparency:25,customTheme:{accent:'#a5e4f6',surface:'#23292f',background:'#181c20'},notes:[],reminders:[reminder]};
const data=settingsData(state,{url:'http://localhost:11434/v1',model:'llama3',hasKey:true},[{name:'Почта',template:'mailto:?body={text}'}]);
assert.deepEqual(Object.keys(data.workspace).sort(),['active','customTheme','font','themed','windowGlass','windowTransparency']);
assert.deepEqual(data.channels,[{Name:'Почта',Template:'mailto:?body={text}'}]);
assert.equal('hasKey' in data.model,false);
const file=readPackage('settings',JSON.stringify(createPackage('settings',data)));
const plan=settingsPlan(file.data,{petIds:['klyaksa'],fonts:['Helvetica Neue']});
assert.equal(plan.patch.themed,true);
assert.deepEqual(plan.model,{url:'http://localhost:11434/v1',model:'llama3'});
assert.deepEqual(plan.channels,[{name:'Почта',template:'mailto:?body={text}'}]);
assert.deepEqual(plan.skipped,[]);
const partial=settingsPlan({workspace:{active:'gone',font:'Segoe UI',themed:false}},{petIds:['klyaksa'],fonts:['Helvetica Neue']});
assert.deepEqual(partial.patch,{themed:false});
assert.equal(partial.skipped.length,2);
assert.equal(partial.model,null);
for(const bad of [{workspace:{animationSpeed:5}},{workspace:{petScale:10}},{workspace:{windowGlass:'yes'}},{workspace:{customTheme:{accent:'red',surface:'#000000',background:'#000000'}}},
  {workspace:{},model:{url:'ftp://x'}},{workspace:{},model:{url:'https://u:p@x.com/v1'}},{workspace:{},model:{url:'https://x.com/v1?key=1'}},{workspace:{},channels:[{Name:1,Template:'x'}]},{}])
  assert.throws(()=>validate('settings',bad),undefined,JSON.stringify(bad));
console.log('PASS data files: reminders, dates and settings packages match the Windows format and validation.');
