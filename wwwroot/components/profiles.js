// Profiles in profiles.json, same layout as Features/PersonalProfiles.cs:
// {active, items:[{id, name, snapshot:{notes, hotkeys, notifications, dates, inbox, tasks, favorites, reminders}}]}.
// macOS keeps its own sticky notes and hotkeys under extra keys (stickyNotes, macHotkeys) and leaves the Windows ones
// (notes, hotkeys) untouched, so the file can travel between the two apps without damaging either side.
import {validateDates} from './personal-dates.js';

const fail=message=>{throw new Error(message);};
// [snapshot key, file in the data folder, empty value]
export const SNAPSHOT_FILES=[['stickyNotes','sticky-notes.json',[]],['macHotkeys','hotkeys.json',{}],['notifications','notification-settings.json',{}],
  ['dates','dates.json',[]],['inbox','notifications.json',[]],['tasks','tasks.json',[]]];
export const emptySnapshot=()=>({notes:[],hotkeys:{},notifications:{},dates:[],inbox:[],tasks:[],favorites:[],reminders:[],stickyNotes:[],macHotkeys:{}});
const plain=value=>value&&typeof value==='object'&&!Array.isArray(value);

export function validateSnapshot(snapshot,currentYear){
  const broken=()=>fail('Повреждены данные профиля.');
  if(!plain(snapshot)||!Array.isArray(snapshot.reminders)||!Array.isArray(snapshot.dates)||!Array.isArray(snapshot.tasks)||
    !plain(snapshot.notifications)||!Array.isArray(snapshot.inbox)||!Array.isArray(snapshot.favorites)||snapshot.favorites.length>500)broken();
  if(snapshot.stickyNotes!==undefined&&!Array.isArray(snapshot.stickyNotes))broken();
  if(snapshot.macHotkeys!==undefined&&!plain(snapshot.macHotkeys))broken();
  validateDates(snapshot.dates,currentYear);
  for(const item of snapshot.favorites)
    if(!plain(item)||typeof item.target!=='string'||item.target.length<1||item.target.length>8000||!['site','app'].includes(item.kind))fail('Повреждено избранное профиля.');
}
export function loadProfiles(raw,current){
  const value=plain(raw)?structuredClone(raw):{};
  if(!value.items){value.active='default';value.items=[{id:'default',name:'Основной',snapshot:{...emptySnapshot(),...current}}];}
  if(!Array.isArray(value.items)||value.items.length<1||value.items.length>30||!value.items.some(item=>item?.id===value.active))fail('Повреждён список профилей.');
  for(const item of value.items)if(plain(item.snapshot))item.snapshot.tasks??=[];
  return value;
}
const checkName=name=>{name=String(name).trim();if(name.length<1||name.length>60)fail('Название профиля — от 1 до 60 символов.');return name;};
export function createProfile(value,name,copy,current){
  name=checkName(name);
  if(value.items.length>=30)fail('Можно создать до 30 профилей.');
  const id=crypto.randomUUID().replace(/-/g,'');
  const next=structuredClone(value);
  next.items.push({id,name,snapshot:copy?{...emptySnapshot(),...structuredClone(current)}:emptySnapshot()});
  return {value:next,id};
}
export function renameProfile(value,id,name){
  name=checkName(name);
  const next=structuredClone(value);
  const item=next.items.find(entry=>entry.id===id)??fail('Профиль не найден.');
  item.name=name;
  return next;
}
export function deleteProfile(value,id){
  if(id===value.active)fail('Сначала переключитесь в другой профиль.');
  const next=structuredClone(value);
  next.items=next.items.filter(entry=>entry.id!==id);
  return next;
}
// Stores `current` into the active profile and activates `id`. Returns the new list and the snapshot to apply, or null when already active.
export function switchProfile(value,id,current,currentYear=new Date().getFullYear()){
  if(id===value.active)return null;
  const next=structuredClone(value);
  const target=next.items.find(entry=>entry.id===id)??fail('Профиль не найден.');
  const previous=next.items.find(entry=>entry.id===value.active);
  validateSnapshot({...emptySnapshot(),...target.snapshot},currentYear);
  previous.snapshot={...previous.snapshot,...structuredClone(current)};
  next.active=id;
  return {value:next,snapshot:{...emptySnapshot(),...target.snapshot}};
}
