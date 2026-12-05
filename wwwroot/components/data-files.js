// Import and export of reminders, dates and settings in the portable files of the Windows app (Features/DataTransfer.cs):
// {format:"sputnik.<kind>", version:1, exportedAt, data}. Notes are converted to the Windows format by the native app.
// Hotkeys and autostart are not transferred (they differ per system); the API key never travels with the settings.
import {validateDates} from './personal-dates.js';
import {validateNotes} from './sync-engine.js';

const fail=message=>{throw new Error(message);};
const plain=value=>value&&typeof value==='object'&&!Array.isArray(value);
export const KINDS=[['notes','Заметки'],['settings','Настройки'],['reminders','Напоминания'],['dates','Памятные даты']];
export const SETTINGS_KEYS=['active','disabledMotions','themed','appearanceMode','customTheme','font','petScale','sphereScale','sphereSpread','sphereOffset',
  'petSmoothing','petTopmost','windowGlass','windowTransparency','noteColorMode','animationSpeed'];
export const fileName=kind=>kind+'.sputnik-'+kind+'.json';
export const MAX_BYTES=8_000_000,MAX_NOTES_BYTES=64_000_000;

export const createPackage=(kind,data,now=new Date())=>({format:'sputnik.'+kind,version:1,exportedAt:now.toISOString(),data});

const number=(value,minimum,maximum,message)=>{if(typeof value!=='number'||!Number.isFinite(value)||value<minimum||value>maximum)fail(message);};
export function validate(kind,data,year=new Date().getFullYear()){
  if(kind==='notes'){if(!Array.isArray(data))fail('В файле может быть не более 1000 заметок.');if(new Set(data.map(note=>note?.Id)).size!==data.length)fail('В файле повторяются ID заметок.');validateNotes(data);return;}
  if(kind==='dates'){if(!Array.isArray(data))fail('Проверьте структуру памятных дат.');validateDates(data,year);return;}
  if(kind==='reminders'){
    if(!Array.isArray(data)||data.length>10000)fail('В файле может быть не более 10000 напоминаний.');
    const ids=new Set();
    for(const item of data){
      if(!plain(item)||typeof item.id!=='string'||typeof item.title!=='string')fail('Проверьте структуру напоминаний.');
      if(item.id.length<1||item.id.length>120||ids.has(item.id)||item.title.trim().length<1||item.title.trim().length>120)fail('Проверьте ID и название напоминания.');
      ids.add(item.id);
      if(!Number.isFinite(item.due))fail('Недопустимая дата напоминания.');
      const repeat=item.repeat??'none';
      if(!(['none','daily','weekly','custom'].includes(repeat)||/^[1-9]\d*$/.test(String(repeat))))fail('Недопустимый повтор.');
      if(repeat==='custom'&&!(Number.isInteger(item.repeatMinutes)&&item.repeatMinutes>0))fail('Интервал должен быть целым числом минут.');
      if(item.done!==undefined&&typeof item.done!=='boolean')fail('Проверьте структуру напоминаний.');
    }
    return;
  }
  if(kind==='settings'){
    if(!plain(data)||!plain(data.workspace))fail('В файле отсутствуют настройки.');
    const w=data.workspace;
    if(w.animationSpeed!==undefined)number(w.animationSpeed,0.25,2,'Скорость анимаций должна быть от 0,25× до 2×.');
    for(const key of ['themed','petSmoothing','petTopmost','windowGlass'])if(w[key]!==undefined&&typeof w[key]!=='boolean')fail('Недопустимая настройка: '+key+'.');
    for(const [key,low,high] of [['petScale',60,160],['sphereScale',60,160],['sphereSpread',0,100],['sphereOffset',-400,80],['windowTransparency',0,70]])
      if(w[key]!==undefined)number(w[key],low,high,'Недопустимое значение: '+key+'.');
    for(const key of ['active','font','appearanceMode','noteColorMode'])if(w[key]!==undefined&&(typeof w[key]!=='string'||w[key].length>180))fail('Недопустимая настройка: '+key+'.');
    if(w.customTheme!==undefined){
      if(!plain(w.customTheme))fail('Недопустимая тема.');
      for(const key of ['accent','surface','background'])if(!/^#[0-9A-Fa-f]{6}$/.test(String(w.customTheme[key]??'')))fail('Цвета темы — в формате #RRGGBB.');
    }
    if(w.disabledMotions!==undefined){
      if(!plain(w.disabledMotions))fail('Недопустимые движения.');
      for(const value of Object.values(w.disabledMotions))if(!Array.isArray(value)||value.some(name=>typeof name!=='string'||name.length>120))fail('Недопустимые движения.');
    }
    if(data.model!==undefined&&data.model!==null){
      if(!plain(data.model))fail('Недопустимые настройки модели.');
      if(data.model.url!==undefined&&data.model.url!==null){
        let url;try{url=new URL(String(data.model.url));}catch{fail('Адрес модели должен быть полным HTTP(S)-адресом без параметров.');}
        if(!['http:','https:'].includes(url.protocol)||url.search||url.hash||url.username||url.password)fail('Адрес модели должен быть полным HTTP(S)-адресом без параметров.');
      }
      if(data.model.model!==undefined&&data.model.model!==null&&(typeof data.model.model!=='string'||data.model.model.length>300))fail('Недопустимый ID модели.');
    }
    if(data.channels!==undefined&&data.channels!==null){
      if(!Array.isArray(data.channels)||data.channels.length>32)fail('Можно сохранить до 32 способов отправки.');
      for(const channel of data.channels)if(!plain(channel)||typeof(channel.Name??channel.name)!=='string'||typeof(channel.Template??channel.template)!=='string')fail('Недопустимый способ отправки.');
    }
    return;
  }
  fail('Неизвестный формат данных.');
}
export function readPackage(kind,text,year=new Date().getFullYear()){
  if(!KINDS.some(([key])=>key===kind)||typeof text!=='string'||text.length>(kind==='notes'?MAX_NOTES_BYTES:MAX_BYTES))fail('Файл слишком велик или имеет неподдерживаемый формат.');
  let value;
  try{value=JSON.parse(text);}catch{fail('Файл повреждён или содержит недопустимые данные.');}
  if(!plain(value)||value.format!=='sputnik.'+kind||value.version!==1||value.data===undefined||value.data===null)fail('Выберите файл нужного типа в формате Спутника, версии 1.');
  validate(kind,value.data,year);
  return value;
}
// Records with the same ID are replaced, new ones are added (what Import does in the Windows app).
export function mergeById(existing,incoming,key='id'){
  const items=existing.map(item=>({...item}));
  for(const item of incoming){
    const index=items.findIndex(prior=>prior[key]===item[key]);
    if(index<0)items.push(structuredClone(item));else items[index]=structuredClone(item);
  }
  return {items,count:incoming.length};
}
// Settings data for export: workspace keys, model address without the key, share channels in the Windows spelling.
export function settingsData(state,model,channels){
  const workspace={};
  for(const key of SETTINGS_KEYS)if(state[key]!==undefined)workspace[key]=structuredClone(state[key]);
  return {workspace,model:{url:model?.url||null,model:model?.model||null},channels:channels.map(({name,template})=>({Name:name,Template:template}))};
}
// What an imported settings file changes here. Unknown pets and fonts are skipped instead of failing the whole import.
export function settingsPlan(data,{petIds,fonts}){
  const patch={},skipped=[];
  for(const [key,value] of Object.entries(data.workspace)){
    if(!SETTINGS_KEYS.includes(key))continue;
    if(key==='active'&&!petIds.includes(value)){skipped.push('питомец «'+value+'» не установлен');continue;}
    if(key==='font'&&value&&!fonts.some(name=>name.toLowerCase()===String(value).toLowerCase())){skipped.push('шрифт «'+value+'» не установлен');continue;}
    patch[key]=structuredClone(value);
  }
  const model=data.model&&data.model.url?{url:String(data.model.url),model:data.model.model??''}:null;
  const channels=Array.isArray(data.channels)?data.channels.map(channel=>({name:channel.Name??channel.name,template:channel.Template??channel.template})):null;
  return {patch,model,channels,skipped};
}
