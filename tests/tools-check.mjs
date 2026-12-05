import assert from 'node:assert/strict';
import {loadFocus,startFocus,pauseFocus,resetFocus,configureFocus,tickFocus,remaining,clockText} from '../wwwroot/components/focus-clock.js';
import {calendarRange,calendarEntries,shiftDay} from '../wwwroot/components/calendar-days.js';

// Focus timer: same flow as FocusClock_TransitionsFromWorkToShortBreakAndEnqueuesNotification.
const t0=Date.UTC(2026,10,30,12,0);
let focus=loadFocus({});
assert.deepEqual([focus.phase,focus.work,focus.short,focus.long,focus.every,focus.remaining],['work',25,5,15,4,25*60000]);
focus=startFocus(focus,t0,1);
assert.equal(focus.running,true);
assert.ok(remaining(focus,t0+30000)>0);
assert.equal(tickFocus(focus,t0+30000).finished,null);
let result=tickFocus(focus,t0+2*60000);
assert.equal(result.state.phase,'short');
assert.equal(result.state.completed,1);
assert.equal(result.state.running,false);
assert.equal(result.state.remaining,5*60000);
assert.match(result.finished.message,/Рабочий интервал завершён/);
assert.equal(result.finished.id,'focus:'+focus.cycle);

// Every 4th work interval ends with a long break; auto-start continues by itself.
let cycle={...loadFocus({}),completed:3,auto:true};
cycle=startFocus(cycle,t0);
result=tickFocus(cycle,cycle.due+1);
assert.equal(result.state.phase,'long');
assert.equal(result.state.running,true);
assert.notEqual(result.state.cycle,cycle.cycle);
// Pause keeps the remaining time, reset returns to work, configure refuses while running.
const paused=pauseFocus(startFocus(loadFocus({}),t0),t0+60000);
assert.equal(paused.running,false);assert.equal(paused.remaining,24*60000);
assert.equal(resetFocus(paused).completed,0);
assert.throws(()=>configureFocus(startFocus(loadFocus({}),t0),{work:1,rest:1,longer:1,every:1}));
assert.throws(()=>configureFocus(loadFocus({}),{work:0,rest:5,longer:15,every:4}));
assert.equal(configureFocus(loadFocus({}),{work:30,rest:5,longer:15,every:4,auto:true}).remaining,30*60000);
assert.throws(()=>loadFocus({work:500}));
assert.throws(()=>startFocus(loadFocus({}),t0,241));
assert.equal(clockText(25*60000),'25:00');assert.equal(clockText(61000),'01:01');

// Calendar: Monday-first week, whole month, reminders and yearly dates per day.
const wed=new Date(2026,10,25,15,0);   // 25 Nov 2026 is a Wednesday
assert.equal(calendarRange(wed,'day').length,1);
const week=calendarRange(wed,'week');
assert.deepEqual([week[0].getDate(),week[6].getDate()],[23,29]);
assert.equal(calendarRange(wed,'month').length,30);
const reminders=[{id:'a',title:'x',due:new Date(2026,10,25,9,0).getTime(),done:false},{id:'b',due:new Date(2026,10,25,8,0).getTime(),done:false},{id:'c',due:new Date(2026,10,25,8,0).getTime(),done:true}];
const dates=[{id:'d',name:'Анна',kind:'birthday',month:11,day:26,year:1990,minute:540,leadDays:[0],leapRule:'feb28'}];
const entries=calendarEntries(week,reminders,dates);
assert.deepEqual(entries[2].reminders.map(r=>r.id),['b','a']);
assert.equal(entries[3].dates.length,1);
assert.equal(entries[0].reminders.length+entries[0].dates.length,0);
assert.equal(shiftDay(wed,'week',1).getDate(),2);
assert.equal(shiftDay(wed,'month',-1).getMonth(),9);
console.log('PASS tools: focus timer transitions and calendar day/week/month listing.');
