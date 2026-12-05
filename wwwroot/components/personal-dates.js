// Birthdays and yearly dates. Mirrors Features/PersonalDateList.cs and Features/PersonalDates.cs so dates.json stays
// interchangeable with the Windows app (camelCase fields: id, name, kind, month, day, year, minute, leadDays, leapRule).
const NUMERIC=/(\d{1,2})[./\-](\d{1,2})(?:[./\-](\d{4}|\d{2}))?(?!\d)/g;
const ISO=/(\d{4})[./\-](\d{1,2})[./\-](\d{1,2})(?!\d)/g;
const WORDED=/(\d{1,2})\s+([А-Яа-яЁё]{3,10})\.?(?:\s+(\d{4})(?:\s*г(?:ода|\.)?)?)?/gi;
const PREFIXES=['янв','фев','мар','апр','мая','май','июн','июл','авг','сен','окт','ноя','дек'];
const PREFIX_MONTHS=[1,2,3,4,5,5,6,7,8,9,10,11,12];
const DAYS_IN_MONTH=[31,29,31,30,31,30,31,31,30,31,30,31];
export const KINDS=['birthday','anniversary','date'];
export const KIND_LABELS={birthday:'День рождения',anniversary:'Годовщина',date:'Памятная дата'};

// Safari before 16.4 has no look-behind, so "not preceded by a digit" is checked by hand.
function firstMatch(pattern,line){
  pattern.lastIndex=0;
  for(let found=pattern.exec(line);found;found=pattern.exec(line)){
    if(found.index===0||!/\d/.test(line[found.index-1]))return found;
    pattern.lastIndex=found.index+1;
  }
  return null;
}
function monthByName(word){
  const w=word.toLowerCase().replace(/ё/g,'е');
  const index=PREFIXES.findIndex(prefix=>w.startsWith(prefix));
  return index<0?null:PREFIX_MONTHS[index];
}
const int=text=>parseInt(text,10);
function parseLine(line,currentYear){
  let day,month,year=null,found;
  if((found=firstMatch(ISO,line))){
    year=int(found[1]);month=int(found[2]);day=int(found[3]);
  }else if((found=firstMatch(NUMERIC,line))){
    day=int(found[1]);month=int(found[2]);
    if(found[3]!==undefined){
      const value=int(found[3]);
      year=found[3].length===2?(value<=currentYear%100?2000+value:1900+value):value;
    }
  }else if((found=firstMatch(WORDED,line))&&monthByName(found[2])!==null){
    day=int(found[1]);month=monthByName(found[2]);
    if(found[3]!==undefined)year=int(found[3]);
  }else return {reason:'не найдена дата'};
  if(month<1||month>12||day<1||day>DAYS_IN_MONTH[month-1])return {reason:'несуществующая дата'};
  if(year!==null&&(year<1800||year>currentYear))return {reason:'неверный год'};
  const rest=line.slice(0,found.index)+line.slice(found.index+found[0].length);
  let name=rest.replace(/^[ \t;,\-–—:|"()]+|[ \t;,\-–—:|"()]+$/g,'').replace(/\s{2,}/g,' ');
  if(!name)return {reason:'нет имени'};
  if(name.length>120)return {reason:'слишком длинное имя'};
  return {entry:{name,month,day,year}};
}
// One person per line, e.g. "Анна; 25.12.1990" or "Иван 3 марта". Blank lines and lines starting with # or // are skipped.
export function parseDateList(text,currentYear){
  const entries=[],problems=[];
  const lines=String(text).replace(/\r\n/g,'\n').replace(/\r/g,'\n').split('\n');
  lines.forEach((raw,index)=>{
    const line=raw.trim().replace(/^﻿/,'');
    if(!line||line.startsWith('#')||line.startsWith('//'))return;
    const result=parseLine(line,currentYear);
    if(result.entry)entries.push(result.entry);else problems.push({line:index+1,text:line,reason:result.reason});
  });
  return {entries,problems};
}

const isLeap=year=>year%4===0&&(year%100!==0||year%400===0);
// The occurrence of a yearly date in the given year as a local Date at midnight (29 February follows leapRule).
export function inYear(item,year){
  if(item.month===2&&item.day===29&&!isLeap(year))return item.leapRule==='mar1'?new Date(year,2,1):new Date(year,1,28);
  return new Date(year,item.month-1,item.day);
}
const midnight=value=>new Date(value.getFullYear(),value.getMonth(),value.getDate());
export function nextOccurrence(item,from=new Date()){
  const next=inYear(item,from.getFullYear());
  return next<midnight(from)?inYear(item,from.getFullYear()+1):next;
}
export const ageIn=(item,year)=>item.year!==null&&item.year!==undefined?year-item.year:null;
export const dateKey=item=>String(item.name).trim().toLowerCase()+'|'+item.month+'|'+item.day;

// Same checks as PersonalDates.Validate; throws an Error with a Russian message.
export function validateDates(list,currentYear=new Date().getFullYear()){
  if(list.length>2000)throw new Error('Можно сохранить до 2000 памятных дат.');
  const ids=new Set();
  for(const item of list){
    const bad=!item||typeof item.id!=='string'||!item.id.trim()||item.id.length>80||ids.has(item.id)||
      typeof item.name!=='string'||!item.name.trim()||item.name.length>120||!KINDS.includes(item.kind)||
      !Number.isInteger(item.month)||item.month<1||item.month>12||!Number.isInteger(item.day)||item.day<1||item.day>DAYS_IN_MONTH[item.month-1]||
      (item.year!==null&&item.year!==undefined&&(!Number.isInteger(item.year)||item.year<1800||item.year>currentYear))||
      !Number.isInteger(item.minute)||item.minute<0||item.minute>1439||
      !Array.isArray(item.leadDays)||item.leadDays.length<1||item.leadDays.length>8||
      item.leadDays.some(day=>!Number.isInteger(day)||day<0||day>366)||!['feb28','mar1'].includes(item.leapRule??'feb28');
    if(bad)throw new Error('Проверьте название, дату, год и время уведомления.');
    ids.add(item.id);
  }
}
// Adds many dates at once; people already present (same name, day and month) are skipped. Returns the new list and the count added.
export function addMany(existing,values){
  const known=new Set(existing.map(dateKey));
  const added=values.filter(value=>{const key=dateKey(value);if(known.has(key))return false;known.add(key);return true;});
  return {list:[...existing,...added],added:added.length};
}
export function makeDate(entry,leadDays,minute=540,id=crypto.randomUUID().replace(/-/g,'')){
  return {id,name:entry.name,kind:'birthday',month:entry.month,day:entry.day,year:entry.year??null,minute,leadDays,leapRule:'feb28'};
}
