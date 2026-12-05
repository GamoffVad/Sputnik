// Reminder rules shared with the Windows app (Features/ReminderScheduler.cs, Desktop/NotificationSettings.cs).
// Reminders live in workspace.json: {id,title,due(ms),repeat,repeatMinutes?,scheduled?,done,noteId?}.
const MINUTE=60000;
export const SNOOZE_CHOICES=[['snooze:5','На 5 минут'],['snooze:10','На 10 минут'],['snooze:30','На 30 минут'],['snooze:60','На 1 час'],['snooze:1440','Завтра в это время']];

// "snooze" (old) = 10 minutes; "snooze:N" = N minutes (1..10080).
export function snoozeMinutes(command){
  const match=/^snooze:(\d+)$/.exec(String(command));
  const minutes=match?Number(match[1]):NaN;
  return minutes>=1&&minutes<=10080?minutes:10;
}
// Next due time (ms) for a repeating reminder after `now`, or null when it does not repeat.
export function nextOccurrence(reminder,now){
  const scheduled=reminder.scheduled??reminder.due;
  if(reminder.repeat==='daily'||reminder.repeat==='weekly'){
    const days=reminder.repeat==='daily'?1:7;
    const next=new Date(scheduled);
    const steps=Math.max(1,Math.floor((now-scheduled)/(86400000*days)));
    next.setDate(next.getDate()+steps*days);
    while(next.getTime()<=now)next.setDate(next.getDate()+days);
    return next.getTime();
  }
  const minutes=reminder.repeat==='custom'?reminder.repeatMinutes:Number(reminder.repeat);
  if(!Number.isSafeInteger(minutes)||minutes<1)return null;
  const interval=minutes*MINUTE;
  const next=scheduled+interval*Math.max(1,Math.floor((now-scheduled)/interval)+1);
  return Number.isFinite(new Date(next).getTime())?next:null;
}
// Applies "done" or "snooze:N" in place, like ReminderScheduler.Update. Returns false when a one-off reminder is finished.
export function applyAction(reminder,command,now){
  if(String(command).startsWith('snooze')){
    reminder.scheduled??=reminder.due;
    reminder.due=now+snoozeMinutes(command)*MINUTE;
    return true;
  }
  const next=nextOccurrence(reminder,now);
  if(next===null){reminder.done=true;return false;}
  delete reminder.scheduled;
  reminder.due=next;
  return true;
}
// The reminder to show now: the oldest due one that is not done or dismissed.
export function dueReminder(reminders,now,dismissed=new Set()){
  return reminders.filter(r=>!r.done&&Number.isFinite(r.due)&&r.due>=0&&r.due<=now&&!dismissed.has(r.id)).sort((a,b)=>a.due-b.due)[0]??null;
}
// notification-settings.json: {manual,until,sound,schedule,start,end,days}. Minutes are from midnight, days 0=Sunday.
export function isQuiet(prefs,now=new Date()){
  prefs=prefs&&typeof prefs==='object'&&!Array.isArray(prefs)?prefs:{};
  if(prefs.manual===true&&(prefs.until==null||prefs.until>now.getTime()))return true;
  if(prefs.schedule!==true)return false;
  const start=prefs.start??1320,end=prefs.end??540;
  if(!(start>=0&&start<=1439)||!(end>=0&&end<=1439))return false;
  const days=Array.isArray(prefs.days)?prefs.days:[0,1,2,3,4,5,6];
  const minute=now.getHours()*60+now.getMinutes();
  const today=now.getDay(),yesterday=(today+6)%7;
  if(start===end)return days.includes(today);
  return start<end?days.includes(today)&&minute>=start&&minute<end
    :(minute>=start&&days.includes(today))||(minute<end&&days.includes(yesterday));
}
export const soundOn=prefs=>!(prefs&&prefs.sound===false);
