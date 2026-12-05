// Focus timer state in focus.json, same fields and rules as Features/FocusClock.cs (all durations in minutes, times in ms).
const bad=()=>new Error('Неверная настройка таймера фокуса.');
export function loadFocus(raw){
  const value={...(raw&&typeof raw==='object'&&!Array.isArray(raw)?raw:{})};
  value.phase??='work';value.work??=25;value.short??=5;value.long??=15;value.every??=4;value.completed??=0;value.running??=false;
  value.remaining??=value.work*60000;
  for(const key of ['work','short','long','every'])if(!Number.isInteger(value[key])||value[key]<1||value[key]>240)throw bad();
  if(!['work','short','long'].includes(value.phase))throw new Error('Неверный этап таймера.');
  return value;
}
export const remaining=(value,now)=>Math.max(0,value.running?value.due-now:value.remaining);
export function startFocus(value,now,minutes=0){
  const next={...value};
  if(minutes!==0){
    if(!Number.isInteger(minutes)||minutes<1||minutes>240)throw new Error('Фокус — от 1 до 240 минут.');
    next.phase='work';next.remaining=minutes*60000;
  }else if(next.running)return next;
  next.due=now+Math.max(1000,next.remaining);
  next.cycle=crypto.randomUUID().replace(/-/g,'');
  next.running=true;
  return next;
}
export function pauseFocus(value,now){
  if(!value.running)return value;
  return {...value,remaining:Math.max(0,value.due-now),running:false};
}
export function resetFocus(value){
  const next={...value,phase:'work',running:false,completed:0,remaining:value.work*60000};
  delete next.due;
  return next;
}
export function configureFocus(value,{work,rest,longer,every,auto}){
  if([work,rest,longer,every].some(n=>!Number.isInteger(n)||n<1||n>240))throw new Error('Укажите целые значения от 1 до 240.');
  if(value.running)throw new Error('Приостановите таймер перед изменением настроек.');
  const next={...value,work,short:rest,long:longer,every,auto:Boolean(auto)};
  next.remaining=next[next.phase]*60000;
  return next;
}
// Moves to the next phase when the running interval is over. `finished` carries the text of the notification to show.
export function tickFocus(value,now){
  if(!value.running||value.due>now)return {state:value,finished:null};
  const phase=value.phase;
  const finished={id:'focus:'+value.cycle,title:'Фокус',due:value.due,
    message:phase==='work'?'Рабочий интервал завершён. Время отдохнуть.':'Перерыв завершён. Можно возвращаться к работе.'};
  const next={...value};
  if(phase==='work')next.completed=value.completed+1;
  next.phase=phase==='work'?(next.completed%next.every===0?'long':'short'):'work';
  next.remaining=next[next.phase]*60000;
  next.running=next.auto===true;
  if(next.running){next.due=now+next.remaining;next.cycle=crypto.randomUUID().replace(/-/g,'');}
  return {state:next,finished};
}
export const phaseLabel=phase=>phase==='work'?'Работа':phase==='long'?'Длинный перерыв':'Перерыв';
export function clockText(ms){
  const total=Math.floor(ms/1000);
  return String(Math.floor(total/60)).padStart(2,'0')+':'+String(total%60).padStart(2,'0');
}
