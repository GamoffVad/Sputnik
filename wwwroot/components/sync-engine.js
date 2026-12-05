// Sync engine, mirrors Features/FolderSync.cs ("sputnik.sync.v1"): every device owns one snapshot of records, each record carries a
// vector clock, so offline deletions are kept and simultaneous edits become conflict copies. Canonical JSON and its SHA-256 are
// byte-for-byte what .NET produces, so Windows and macOS pick the same winner of a conflict.
// Notes travel in the Windows format (converted by the native app). Without `syncNotes` (no native converter) "notes:*" records are only
// carried through: never read, changed or applied here.
import {validateDates} from './personal-dates.js';
import {validateTasks} from './modules.js';

const fail=message=>{throw new Error(message);};
const plain=value=>value&&typeof value==='object'&&!Array.isArray(value);
export const FORMAT='sputnik.sync.v1';
export const FOLDER='Sputnik-sync-v1';
const KINDS=['notes','dates','reminders','favorites','tasks'];
const OWN_KINDS=['dates','reminders','favorites','tasks'];
const isDevice=value=>typeof value==='string'&&/^[0-9a-fA-F]{32}$/.test(value);
export const newDevice=()=>crypto.randomUUID().replace(/-/g,'');

// System.Text.Json default encoder: escapes everything outside printable ASCII and the HTML-sensitive characters "&'+<>` and \ and ".
function quote(text){
  let out='"';
  for(const ch of text){
    const code=ch.codePointAt(0);
    if(ch==='\n')out+='\\n';else if(ch==='\r')out+='\\r';else if(ch==='\t')out+='\\t';else if(ch==='\b')out+='\\b';else if(ch==='\f')out+='\\f';
    else if(ch==='\\')out+='\\\\';
    else if(code>=0x20&&code<0x7F&&!'"&\'+<>`'.includes(ch))out+=ch;
    else if(code>0xFFFF){const v=code-0x10000;out+=unit(0xD800+(v>>10))+unit(0xDC00+(v&0x3FF));}
    else out+=unit(code);
  }
  return out+'"';
}
const unit=code=>'\\u'+code.toString(16).toUpperCase().padStart(4,'0');
export function canonical(value){
  if(value===null||value===undefined)return 'null';
  if(typeof value==='string')return quote(value);
  if(typeof value==='number'){if(!Number.isFinite(value))fail('Некорректное число.');return JSON.stringify(value);}
  if(typeof value==='boolean')return value?'true':'false';
  if(Array.isArray(value))return '['+value.map(canonical).join(',')+']';
  return '{'+Object.keys(value).sort().map(key=>quote(key)+':'+canonical(value[key])).join(',')+'}';
}

// Synchronous SHA-256 (WebCrypto is async and not always available in the web view).
const K=new Uint32Array([0x428a2f98,0x71374491,0xb5c0fbcf,0xe9b5dba5,0x3956c25b,0x59f111f1,0x923f82a4,0xab1c5ed5,0xd807aa98,0x12835b01,0x243185be,0x550c7dc3,0x72be5d74,0x80deb1fe,0x9bdc06a7,0xc19bf174,0xe49b69c1,0xefbe4786,0x0fc19dc6,0x240ca1cc,0x2de92c6f,0x4a7484aa,0x5cb0a9dc,0x76f988da,0x983e5152,0xa831c66d,0xb00327c8,0xbf597fc7,0xc6e00bf3,0xd5a79147,0x06ca6351,0x14292967,0x27b70a85,0x2e1b2138,0x4d2c6dfc,0x53380d13,0x650a7354,0x766a0abb,0x81c2c92e,0x92722c85,0xa2bfe8a1,0xa81a664b,0xc24b8b70,0xc76c51a3,0xd192e819,0xd6990624,0xf40e3585,0x106aa070,0x19a4c116,0x1e376c08,0x2748774c,0x34b0bcb5,0x391c0cb3,0x4ed8aa4a,0x5b9cca4f,0x682e6ff3,0x748f82ee,0x78a5636f,0x84c87814,0x8cc70208,0x90befffa,0xa4506ceb,0xbef9a3f7,0xc67178f2]);
export function sha256(text){
  const data=new TextEncoder().encode(text),length=data.length;
  const padded=new Uint8Array(((length+9+63)>>6)<<6);
  padded.set(data);padded[length]=0x80;
  const view=new DataView(padded.buffer);
  view.setUint32(padded.length-8,Math.floor(length/0x20000000));view.setUint32(padded.length-4,(length<<3)>>>0);
  const h=new Uint32Array([0x6a09e667,0xbb67ae85,0x3c6ef372,0xa54ff53a,0x510e527f,0x9b05688c,0x1f83d9ab,0x5be0cd19]),w=new Uint32Array(64);
  const rotr=(x,n)=>(x>>>n)|(x<<(32-n));
  for(let offset=0;offset<padded.length;offset+=64){
    for(let i=0;i<16;i++)w[i]=view.getUint32(offset+i*4);
    for(let i=16;i<64;i++){
      const s0=rotr(w[i-15],7)^rotr(w[i-15],18)^(w[i-15]>>>3),s1=rotr(w[i-2],17)^rotr(w[i-2],19)^(w[i-2]>>>10);
      w[i]=(w[i-16]+s0+w[i-7]+s1)>>>0;
    }
    let [a,b,c,d,e,f,g,hh]=h;
    for(let i=0;i<64;i++){
      const t1=(hh+(rotr(e,6)^rotr(e,11)^rotr(e,25))+((e&f)^(~e&g))+K[i]+w[i])>>>0,t2=((rotr(a,2)^rotr(a,13)^rotr(a,22))+((a&b)^(a&c)^(b&c)))>>>0;
      hh=g;g=f;f=e;e=(d+t1)>>>0;d=c;c=b;b=a;a=(t1+t2)>>>0;
    }
    h[0]+=a;h[1]+=b;h[2]+=c;h[3]+=d;h[4]+=e;h[5]+=f;h[6]+=g;h[7]+=hh;
  }
  return [...h].map(x=>x.toString(16).padStart(8,'0')).join('');
}
export const hash=value=>sha256(canonical(value));

// Records of this device: {"kind:id": value}. Notes are never collected (see the header).
export function collect({favorites=[],reminders=[],dates=[],tasks=[],notes=[]},year=new Date().getFullYear()){
  const records={};
  const add=(kind,items)=>{for(const item of items)records[kind+':'+(plain(item)?item.id:'')]=item;};
  for(const note of notes)records['notes:'+(plain(note)?note.Id:'')]=note;
  add('dates',dates);add('reminders',reminders);add('favorites',favorites);add('tasks',tasks);
  validateValues(records,year);
  return records;
}
export function validateValues(values,year=new Date().getFullYear()){
  const keys=Object.keys(values);
  if(keys.length>16000)fail('Слишком много записей синхронизации.');
  const byKind=Object.fromEntries(KINDS.map(kind=>[kind,[]]));
  for(const key of keys){
    const parts=key.split(':');
    if(parts.length!==2||!KINDS.includes(parts[0])||parts[1].length<1||parts[1].length>120||/[\u0000-\u001f\u007f-\u009f]/.test(parts[1]))fail('Неизвестная запись синхронизации.');
    const value=values[key];
    if(value===null||value===undefined)continue;
    if(!plain(value)||String(value[parts[0]==='notes'?'Id':'id'])!==parts[1])fail('ID синхронизации не совпадает с записью.');
    byKind[parts[0]].push(value);
  }
  validateDates(byKind.dates,year);
  validateTasks(byKind.tasks);
  validateNotes(byKind.notes);
  for(const item of byKind.reminders)if(typeof item.title!=='string'||!Number.isFinite(item.due))fail('Повреждено напоминание в данных синхронизации.');
  for(const item of byKind.favorites)
    if(typeof item.target!=='string'||item.target.length<1||item.target.length>8000||!['site','app'].includes(item.kind))fail('Повреждено избранное в данных синхронизации.');
}
// Mirrors DataTransfer.Validate("notes").
export function validateNotes(notes){
  if(notes.length>1000)fail('В файле может быть не более 1000 заметок.');
  const png=text=>{
    if(typeof text!=='string'||text.length>11_000_000)fail('Изображение в заметке слишком большое.');
    let bytes;try{bytes=atob(text.slice(0,48));}catch{fail('Изображение должно быть в формате PNG.');}
    const sig=[137,80,78,71,13,10,26,10];
    if(bytes.length<24||sig.some((value,index)=>bytes.charCodeAt(index)!==value))fail('Изображение должно быть в формате PNG.');
    const at=offset=>(bytes.charCodeAt(offset)*16777216)+(bytes.charCodeAt(offset+1)<<16)+(bytes.charCodeAt(offset+2)<<8)+bytes.charCodeAt(offset+3);
    const width=at(16),height=at(20);
    if(!(width>0&&width<=4096&&height>0&&height<=4096))fail('Изображение в заметке слишком большое.');
  };
  for(const note of notes){
    if(!plain(note)||typeof note.Id!=='string'||note.Id.length<1||note.Id.length>120||!Array.isArray(note.Content))fail('Проверьте структуру заметок.');
    for(const key of ['Left','Top','Width','Height'])if(note[key]!=null&&(!Number.isFinite(note[key])||Math.abs(note[key])>100000))fail('Недопустимое положение или размер заметки.');
    if(note.FontSize!=null&&!(note.FontSize>=8&&note.FontSize<=48))fail('Недопустимый размер шрифта заметки.');
    if(note.Color!=null&&!['yellow','pink','green','blue','purple'].includes(note.Color))fail('Неизвестный цвет заметки.');
    let total=0;
    const blocks=(list,depth)=>{
      if(!Array.isArray(list)||depth>12||(total+=list.length)>10000)fail('Заметка слишком сложная.');
      for(const block of list){
        if(!plain(block)||!['text','list','table','code'].includes(block.Kind))fail('Неизвестный блок заметки.');
        if(block.Kind==='list'||block.Kind==='table'){
          if(!Array.isArray(block.Items))fail('Не заданы элементы списка.');
          if(block.Kind==='table'&&!(Number.isInteger(block.Columns)&&block.Columns>=1&&block.Columns<=30&&block.Items.length>0&&block.Items.length<=3000&&block.Items.length%block.Columns===0))fail('Повреждённая таблица.');
          for(const item of block.Items)blocks(item,depth+1);
        }else for(const inline of block.Inlines??[]){
          if(!plain(inline)||!['run','line','check','image'].includes(inline.Kind))fail('Неизвестный элемент заметки.');
          if(inline.Text!=null&&(typeof inline.Text!=='string'||inline.Text.length>200000))fail('Текст заметки слишком длинный.');
          if(inline.Size!=null&&!(inline.Size>=6&&inline.Size<=72))fail('Недопустимый размер текста в заметке.');
          if(inline.Width!=null&&!(inline.Width>0&&inline.Width<=100000))fail('Недопустимый размер изображения в заметке.');
          if(inline.Kind==='image')png(inline.Png);
        }
      }
    };
    blocks(note.Content,0);
  }
}
export function validateState(state,year=new Date().getFullYear()){
  if(!plain(state)||state.format!==FORMAT||!isDevice(state.device)||!plain(state.records))fail('Неизвестный формат синхронизации.');
  const values={};
  for(const [key,item] of Object.entries(state.records)){
    if(!plain(item)||!plain(item.clock)||Object.keys(item.clock).length<1||Object.keys(item.clock).length>100)fail('Повреждена история синхронизации.');
    for(const [device,version] of Object.entries(item.clock))
      if(!isDevice(device)||!Number.isInteger(version)||version<1||version>9e15)fail('Повреждена версия записи.');
    values[key]=item.value??null;
  }
  validateValues(values,year);
}

const clone=value=>value===null||value===undefined?null:JSON.parse(JSON.stringify(value));
// previous = this profile's stored state (or null), local = collect(), peers = other devices' snapshots. Returns the new state.
export function merge(previous,local,peers,year=new Date().getFullYear(),device=newDevice,syncNotes=false){
  const state=previous&&Object.keys(previous).length?clone(previous):{format:FORMAT,device:device(),records:{}};
  validateState(state,year);
  const records=state.records,id=state.device;
  for(const key of new Set([...Object.keys(local),...Object.keys(records)])){
    if(!syncNotes&&key.startsWith('notes:'))continue;
    const before=records[key],value=local[key]??null;
    if(before&&canonical(before.value)===canonical(value))continue;
    const clock=before?{...before.clock}:{};
    clock[id]=(clock[id]??0)+1;
    records[key]={value:clone(value),clock};
  }
  for(const peer of [...peers].sort((a,b)=>a.device<b.device?-1:a.device>b.device?1:0)){
    validateState(peer,year);
    for(const [key,incoming] of Object.entries(peer.records)){
      const current=records[key];
      if(!current){records[key]=clone(incoming);continue;}
      const a=current.clock,b=incoming.clock;
      let newer=false,older=false;
      for(const device of new Set([...Object.keys(a),...Object.keys(b)])){const av=a[device]??0,bv=b[device]??0;newer||=av>bv;older||=av<bv;}
      if(!older)continue;
      if(!newer){records[key]=clone(incoming);continue;}
      const clock={...a};
      for(const [device,version] of Object.entries(b))clock[device]=Math.max(clock[device]??0,version);
      let winner=current.value??null,loser=incoming.value??null;
      if(winner===null||loser!==null&&hash(loser)>hash(winner)){const swap=winner;winner=loser;loser=swap;}
      if(loser!==null&&canonical(winner)!==canonical(loser)){
        const [kind,original]=key.split(':');
        const copy=(original.length>65?original.slice(0,65):original)+'-conflict-'+hash(loser).slice(0,20);
        if(!records[kind+':'+copy]){
          const preserved=clone(loser);
          preserved[kind==='notes'?'Id':'id']=copy;
          for(const title of ['title','name'])if(preserved[title]!==undefined&&preserved[title]!==null){
            const label=String(preserved[title]);
            preserved[title]=(label.length>100?label.slice(0,100):label)+' (конфликт)';
          }
          records[kind+':'+copy]={value:preserved,clock:{...clock}};
        }
      }
      records[key]={value:clone(winner),clock};
    }
  }
  // A deleted note cannot leave an active link behind on another computer.
  for(const [key,entry] of Object.entries(records))
    if(key.startsWith('reminders:')&&entry.value&&typeof entry.value.noteId==='string'&&entry.value.noteId.length>0){
      const note=records['notes:'+entry.value.noteId];
      if(note&&(note.value===null||note.value===undefined))entry.value=null;
    }
  validateState(state,year);
  return state;
}

// What a merged state means for this device: the lists to store and whether anything differs from `local`.
export function plan(local,state,syncNotes=false){
  const incoming={},lists={dates:[],reminders:[],favorites:[],tasks:[],notes:[]};
  for(const [key,entry] of Object.entries(state.records)){
    const [kind]=key.split(':');
    if(entry.value===null||entry.value===undefined||kind==='notes'&&!syncNotes)continue;
    incoming[key]=entry.value;
    lists[kind].push(entry.value);
  }
  const own=Object.fromEntries(Object.entries(local).filter(([key])=>OWN_KINDS.includes(key.split(':')[0])||syncNotes&&key.startsWith('notes:')));
  const changed=canonical(own)!==canonical(incoming);
  const modifiedDates=Object.keys(own).filter(key=>key.startsWith('dates:')&&canonical(own[key])!==canonical(incoming[key]??null)).map(key=>key.slice(6));
  return {changed,lists,modifiedDates,backup:own};
}

// Which peer files to read from a remote or folder listing: the file of this device is skipped by the caller, not here.
export const peerFile=device=>device+'.json';
// Windows-compatible per-profile configuration ({enabled, folder, mode:'folder'} or {enabled, mode:'github', repo, branch, path}).
export function validateConfig(config){
  if(!plain(config))fail('Некорректные настройки синхронизации.');
  if(config.mode==='github'){
    if(!/^[A-Za-z0-9._-]{1,100}\/[A-Za-z0-9._-]{1,100}$/.test(String(config.repo??'').trim()))fail('Укажите репозиторий в виде владелец/название, например ivan/sputnik-data.');
    const branch=String(config.branch??'').trim(),folder=String(config.path??'').trim().replace(/^\/+|\/+$/g,'').replaceAll('\\','/');
    if(branch.length>0&&!/^[A-Za-z0-9._/-]{1,100}$/.test(branch))fail('Недопустимое имя ветки.');
    if(folder.includes('..')||/[\u0000-\u001f?#]/.test(folder))fail('Недопустимая папка в репозитории.');
  }else if(config.mode==='sftp'){
    if(!/^[A-Za-z0-9][A-Za-z0-9._:-]{0,252}$/.test(String(config.host??'').trim()))fail('Укажите адрес сервера, например 78.17.130.38.');
    if(!Number.isInteger(config.port)||config.port<1||config.port>65535)fail('Порт должен быть числом от 1 до 65535.');
    if(!/^[A-Za-z0-9_][A-Za-z0-9._-]{0,63}$/.test(String(config.user??'').trim()))fail('Укажите логин.');
    const remote=String(config.remote??'').trim();
    if(remote.length<1)fail('Укажите папку на сервере, например /home/user/sputnik.');
    if(remote.includes('..')||remote.includes('"')||/[ -]/.test(remote))fail('Недопустимый путь к папке на сервере.');
    if(config.enabled===true&&!config.fingerprint)fail('Подтвердите отпечаток ключа сервера: нажмите «Проверить подключение».');
  }else if(config.mode==='folder'){
    if(typeof config.folder!=='string'||config.folder.trim().length<1)fail('Выберите общую папку.');
  }else fail('Неизвестный способ синхронизации.');
}
