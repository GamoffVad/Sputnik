import assert from 'node:assert/strict';
import {SNOOZE_CHOICES,applyAction,dueReminder,isQuiet,nextOccurrence,snoozeMinutes,soundOn} from '../wwwroot/components/reminder-rules.js';

const M=60000;
// Snooze menu matches the Windows notification: 5, 10, 30 minutes, 1 hour, tomorrow.
assert.deepEqual(SNOOZE_CHOICES.map(([c])=>snoozeMinutes(c)),[5,10,30,60,1440]);
assert.equal(snoozeMinutes('snooze'),10);
assert.equal(snoozeMinutes('snooze:0'),10);
assert.equal(snoozeMinutes('snooze:99999'),10);
assert.equal(snoozeMinutes('snooze:10080'),10080);

// Snoozing remembers the original time once, repeats from it afterwards (ReminderScheduler.Update).
const t0=Date.UTC(2026,10,30,12,0);
const r={id:'a',title:'x',due:t0,repeat:'30',done:false};
applyAction(r,'snooze:5',t0+1000);
assert.equal(r.scheduled,t0);
assert.equal(r.due,t0+1000+5*M);
applyAction(r,'snooze:10',t0+2000);
assert.equal(r.scheduled,t0);
applyAction(r,'done',t0+31*M);
assert.equal(r.due,t0+60*M);
assert.equal('scheduled' in r,false);
assert.equal(r.done,false);

// One-off reminder is finished by "done"; custom interval needs a valid number.
const once={id:'b',due:t0,repeat:'none',done:false};
assert.equal(applyAction(once,'done',t0+M),false);
assert.equal(once.done,true);
assert.equal(nextOccurrence({due:t0,repeat:'custom',repeatMinutes:0},t0+M),null);
assert.equal(nextOccurrence({due:t0,repeat:'custom',repeatMinutes:7},t0+M),t0+7*M);

// Daily / weekly keep the clock time.
const daily=nextOccurrence({due:new Date(2026,10,1,9,30).getTime(),repeat:'daily'},new Date(2026,10,3,10,0).getTime());
assert.equal(new Date(daily).getDate(),4);assert.equal(new Date(daily).getHours(),9);
const weekly=nextOccurrence({due:new Date(2026,10,1,9,30).getTime(),repeat:'weekly'},new Date(2026,10,3,10,0).getTime());
assert.equal(new Date(weekly).getDate(),8);

// Which reminder is shown: oldest due, skipping done, future and dismissed ones.
const list=[{id:'1',due:t0+M,done:false},{id:'2',due:t0,done:false},{id:'3',due:t0-M,done:true},{id:'4',due:t0+99*M,done:false}];
assert.equal(dueReminder(list,t0+5*M).id,'2');
assert.equal(dueReminder(list,t0+5*M,new Set(['2'])).id,'1');
assert.equal(dueReminder(list,t0-10*M),null);

// Quiet hours, same cases as NotificationSettings_EvaluatesManualAndOvernightQuietHours plus the weekday rule for overnight spans.
const evening=new Date(2026,10,30,23,30);
assert.equal(isQuiet({manual:true},evening),true);
assert.equal(isQuiet({manual:true,until:evening.getTime()-1},evening),false);
const overnight={schedule:true,start:22*60,end:7*60,days:[0,1,2,3,4,5,6]};
assert.equal(isQuiet(overnight,evening),true);
assert.equal(isQuiet(overnight,new Date(2026,10,30,13,30)),false);
const mondayNight={...overnight,days:[1]};            // 2026-11-30 is a Monday
assert.equal(isQuiet(mondayNight,evening),true);
assert.equal(isQuiet(mondayNight,new Date(2026,11,1,3,0)),true);   // still Monday's night
assert.equal(isQuiet(mondayNight,new Date(2026,11,1,23,30)),false);
assert.equal(isQuiet({},evening),false);
assert.equal(isQuiet([],evening),false);
assert.equal(soundOn({}),true);assert.equal(soundOn({sound:false}),false);
console.log('PASS reminders: snooze menu, repeat rules, due selection and quiet hours match the Windows scheduler.');
