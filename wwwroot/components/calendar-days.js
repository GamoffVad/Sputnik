import {inYear} from './personal-dates.js';
export const startOfDay=value=>new Date(value.getFullYear(),value.getMonth(),value.getDate());
// Days shown by the calendar: one day, the week (Monday first) or the month that contains `day`.
export function calendarRange(day,mode){
  const base=startOfDay(day);
  if(mode==='month'){
    const count=new Date(base.getFullYear(),base.getMonth()+1,0).getDate();
    return Array.from({length:count},(_,i)=>new Date(base.getFullYear(),base.getMonth(),i+1));
  }
  if(mode==='week'){
    const monday=new Date(base.getFullYear(),base.getMonth(),base.getDate()-(base.getDay()+6)%7);
    return Array.from({length:7},(_,i)=>new Date(monday.getFullYear(),monday.getMonth(),monday.getDate()+i));
  }
  return [base];
}
// Reminders that are not done and yearly dates falling on each day of the range.
export function calendarEntries(days,reminders,dates){
  return days.map(day=>({
    day,
    reminders:reminders.filter(r=>!r.done&&Number.isFinite(r.due)&&r.due>=0&&startOfDay(new Date(r.due)).getTime()===day.getTime()).sort((a,b)=>a.due-b.due),
    dates:dates.filter(item=>inYear(item,day.getFullYear()).getTime()===day.getTime()),
  }));
}
export function shiftDay(day,mode,direction){
  if(mode==='month')return new Date(day.getFullYear(),day.getMonth()+direction,1);
  return new Date(day.getFullYear(),day.getMonth(),day.getDate()+direction*(mode==='week'?7:1));
}
