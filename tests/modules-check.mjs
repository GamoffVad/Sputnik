import assert from 'node:assert/strict';
import {weatherDescription,validCity,parseCities,parseForecast,readWeather,formatTemperature,validateTasks,addTask,toggleTask,deleteTask,cacheKey} from '../wwwroot/components/modules.js';

assert.deepEqual([0,2,3,45,53,63,73,81,85,96,10].map(weatherDescription),['Ясно','Переменная облачность','Пасмурно','Туман','Морось','Дождь','Снег','Ливень','Снегопад','Гроза','Погода']);
assert.equal(validCity({name:'Москва',latitude:55.75,longitude:37.62}),true);
assert.equal(validCity({name:'',latitude:0,longitude:0}),false);
assert.equal(validCity({name:'x',latitude:91,longitude:0}),false);
const cities=parseCities({results:[{name:'Москва',country:'Россия',admin1:'Москва',latitude:55.75,longitude:37.62},{name:'Плохой',country:'X',latitude:200,longitude:0},{name:'Пенза',country:'Россия',latitude:53.2,longitude:45}]});
assert.deepEqual(cities.map(c=>c.name),['Москва, Россия, Москва','Пенза, Россия']);
assert.deepEqual(parseCities({}),[]);
assert.throws(()=>parseForecast({}),/текущую/);
assert.throws(()=>parseForecast({current:{temperature_2m:99,wind_speed_10m:1,weather_code:0}}),/некорректную/);
assert.deepEqual(parseForecast({current:{temperature_2m:-3.5,wind_speed_10m:4,weather_code:71}}),{temperature:-3.5,wind:4,code:71});
assert.equal(formatTemperature(-3.54),'-3.5 °C');assert.equal(formatTemperature(12),'+12 °C');assert.equal(formatTemperature(0),'0 °C');

// Cache rules of WeatherModule.Read: fresh cache reused, forced refresh, offline fallback, no data at all.
const city={name:'Москва',latitude:55.75,longitude:37.62};
const settings={weather:true,city};
const now=Date.UTC(2026,11,5,12);
let calls=0;
const online=async()=>{calls++;return {current:{temperature_2m:5,wind_speed_10m:3,weather_code:3}};};
const offline=async()=>{throw new Error('network');};
assert.deepEqual(await readWeather({settings:{weather:false,city},cache:{},fetchForecast:online,now}),{reading:null,cache:null});
assert.deepEqual(await readWeather({settings:{weather:true},cache:{},fetchForecast:online,now}),{reading:null,cache:null});
let r=await readWeather({settings,cache:{},fetchForecast:online,now});
assert.equal(r.reading.temperature,5);assert.equal(r.reading.cached,false);assert.equal(r.cache.key,cacheKey(city));assert.equal(calls,1);
const fresh=r.cache;
r=await readWeather({settings,cache:fresh,fetchForecast:online,now:now+10*60000});
assert.equal(calls,1);assert.equal(r.reading.cached,true);assert.equal(r.cache,null);
r=await readWeather({settings,cache:fresh,fetchForecast:online,now:now+10*60000,force:true});assert.equal(calls,2);
r=await readWeather({settings,cache:fresh,fetchForecast:online,now:now+31*60000});assert.equal(calls,3);
r=await readWeather({settings,cache:fresh,fetchForecast:offline,now:now+40*60000});
assert.equal(r.reading.cached,true);assert.match(r.reading.status,/Нет связи/);
await assert.rejects(readWeather({settings,cache:{key:'other,1',updated:now},fetchForecast:offline,now:now+40*60000}),/Не удалось загрузить погоду/);
await assert.rejects(readWeather({settings:{weather:true,city:{name:'x',latitude:500,longitude:0}},cache:{},fetchForecast:online,now}),/заново/);

// Tasks: same flow as PersonalTasks_SupportsCrudAndValidation.
let tasks=addTask([],'Проверить сборку','a');
assert.deepEqual(tasks,[{id:'a',title:'Проверить сборку',done:false}]);
tasks=toggleTask(tasks,'a');assert.equal(tasks[0].done,true);
tasks=deleteTask(tasks,'a');assert.equal(tasks.length,0);
assert.throws(()=>addTask([],'   '));
assert.throws(()=>addTask([],'я'.repeat(201)));
assert.throws(()=>validateTasks([{id:'1',title:'x',done:false},{id:'1',title:'y',done:false}]));
assert.throws(()=>validateTasks([{id:'1',title:'x'}]));
console.log('PASS modules: weather parsing and 30-minute cache/offline rules, tasks CRUD and validation.');
