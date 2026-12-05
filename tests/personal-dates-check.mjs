import assert from 'node:assert/strict';
import {parseDateList,inYear,nextOccurrence,addMany,makeDate,validateDates,ageIn} from '../wwwroot/components/personal-dates.js';

// Same sample as PersonalDateListTests.Parse_ReadsCommonBirthdayFormats in the Windows unit tests.
const {entries,problems}=parseDateList('Анна Петрова; 25.12.1990\nИван — 3 марта\r\nМама, 07.09\n2001-05-17 Олег\n\n# комментарий\nПетр 1 мая 1985 г.\nБез даты\nОшибка 31.02',2026);
assert.equal(entries.length,5);
const has=(name,day,month,year)=>entries.some(e=>e.name===name&&e.day===day&&e.month===month&&e.year===year);
assert.ok(has('Анна Петрова',25,12,1990));
assert.ok(has('Иван',3,3,null));
assert.ok(has('Мама',7,9,null));
assert.ok(has('Олег',17,5,2001));
assert.ok(has('Петр',1,5,1985));
assert.equal(problems.length,2);
assert.deepEqual(problems.map(p=>p.reason),['не найдена дата','несуществующая дата']);
assert.equal(problems[0].line,8);

// Extra cases: two-digit year pivot, future year, month names, dotted month, BOM, comment prefixes, digits glued to the date.
const extra=parseDateList('\uFEFFАня 01.02.05\nБоря 01.02.80\nВера 5 янв.\nГоша 5 Ноября 1999 года\nДима 01.01.2999\n// пропуск\nЛена 3112.05\n12.12\nЭля 29.02.2000',2026);
assert.deepEqual(extra.entries.map(e=>[e.name,e.day,e.month,e.year]),[['Аня',1,2,2005],['Боря',1,2,1980],['Вера',5,1,null],['Гоша',5,11,1999],['Эля',29,2,2000]]);
assert.deepEqual(extra.problems.map(p=>p.reason),['неверный год','не найдена дата','нет имени']);

// 29 February follows the leap rule; next occurrence rolls to the next year.
const leap={id:'a',name:'x',kind:'birthday',month:2,day:29,year:2000,minute:540,leadDays:[0],leapRule:'feb28'};
assert.equal(inYear(leap,2026).getDate(),28);
assert.equal(inYear({...leap,leapRule:'mar1'},2026).getMonth(),2);
assert.equal(inYear(leap,2028).getDate(),29);
const march={...leap,month:3,day:3};
assert.equal(nextOccurrence(march,new Date(2026,2,3,23,0)).getFullYear(),2026);
assert.equal(nextOccurrence(march,new Date(2026,2,4)).getFullYear(),2027);
assert.equal(ageIn(march,2026),26);

// Import skips people who are already in the list (same name ignoring case, day and month).
const made=entries.map(e=>makeDate(e,[0]));
const first=addMany([],[...made,makeDate({name:'анна петрова',month:12,day:25,year:null},[0])]);
assert.equal(first.added,5);
assert.equal(addMany(first.list,made).added,0);
validateDates(first.list,2026);
assert.throws(()=>validateDates([{...made[0],month:13}],2026));
assert.throws(()=>validateDates([{...made[0],leadDays:[]}],2026));
// Windows fields must be present exactly as the C# record serialises them.
assert.deepEqual(Object.keys(made[0]).sort(),['day','id','kind','leadDays','leapRule','minute','month','name','year']);
console.log('PASS birthdays: list parser matches the Windows unit-test sample; leap-day rules, import de-duplication and validation.');
