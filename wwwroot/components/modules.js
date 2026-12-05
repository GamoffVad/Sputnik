// Modules: weather, upcoming events and tasks. Mirrors Features/WeatherModule.cs and Features/PersonalTasks.cs;
// modules.json ({weather, calendar, tasks, city:{name,latitude,longitude}}), weather-cache.json and tasks.json
// stay interchangeable with the Windows app. The network calls themselves are made by the native app.
const fail=message=>{throw new Error(message);};
const plain=value=>value&&typeof value==='object'&&!Array.isArray(value);

export function weatherDescription(code){
  if(code===0)return 'Ясно';
  if(code===1||code===2)return 'Переменная облачность';
  if(code===3)return 'Пасмурно';
  if(code===45||code===48)return 'Туман';
  if(code>=51&&code<=57)return 'Морось';
  if(code>=61&&code<=67)return 'Дождь';
  if(code>=71&&code<=77)return 'Снег';
  if(code>=80&&code<=82)return 'Ливень';
  if(code===85||code===86)return 'Снегопад';
  if(code>=95)return 'Гроза';
  return 'Погода';
}
export const validCity=city=>plain(city)&&typeof city.name==='string'&&city.name.length>0&&city.name.length<=400&&
  Number.isFinite(city.latitude)&&Number.isFinite(city.longitude)&&city.latitude>=-90&&city.latitude<=90&&city.longitude>=-180&&city.longitude<=180;
export const sameCity=(a,b)=>plain(a)&&plain(b)&&a.name===b.name&&a.latitude===b.latitude&&a.longitude===b.longitude;

// Geocoding answer -> up to five cities.
export function parseCities(json){
  const results=Array.isArray(json?.results)?json.results:[];
  return results.map(item=>({name:[item.name,item.country,item.admin1].filter(part=>part!==undefined&&part!==null&&part!=='').join(', '),
    latitude:item.latitude,longitude:item.longitude})).filter(validCity).slice(0,5);
}
// Forecast answer -> {temperature, wind, code}, refusing values the service should never return.
export function parseForecast(json){
  const current=json?.current??fail('Сервис не вернул текущую погоду.');
  const temperature=current.temperature_2m,wind=current.wind_speed_10m,code=current.weather_code;
  if(!Number.isFinite(temperature)||temperature<-100||temperature>70||!Number.isFinite(wind)||wind<0||wind>150||!Number.isInteger(code)||code<0||code>99)
    fail('Сервис вернул некорректную погоду.');
  return {temperature,wind,code};
}
export const cacheKey=city=>city.latitude+','+city.longitude;
export const formatTemperature=value=>(value>0?'+':'')+String(Math.round(value*10)/10)+' °C';

// settings = modules.json, cache = weather-cache.json, fetchForecast(city) -> raw answer. Returns {reading, cache} where cache is
// the new weather-cache.json content to store (null when unchanged). Cached data younger than 30 minutes is reused.
export async function readWeather({settings,cache,fetchForecast,now=Date.now(),force=false}){
  if(settings?.weather!==true||!plain(settings.city))return {reading:null,cache:null};
  const city=settings.city;
  if(!validCity(city))fail('Выберите город заново.');
  const key=cacheKey(city);
  const cached=status=>plain(cache)&&cache.key===key&&Number.isFinite(cache.updated)
    ?{temperature:cache.temperature,wind:cache.wind,code:cache.code,updated:cache.updated,cached:true,status}:null;
  const previous=cached('');
  if(!force&&previous&&now-previous.updated<30*60000)return {reading:previous,cache:null};
  try{
    const value=parseForecast(await fetchForecast(city));
    return {reading:{...value,updated:now,cached:false,status:''},cache:{key,updated:now,...value}};
  }catch{
    const old=cached('Нет связи. Показаны сохранённые данные.');
    if(old)return {reading:old,cache:null};
    return fail('Не удалось загрузить погоду. Проверьте подключение и попробуйте ещё раз.');
  }
}

export function validateTasks(items){
  if(!Array.isArray(items)||items.length>5000)fail(Array.isArray(items)?'Можно сохранить до 5000 задач.':'Повреждены данные задач.');
  const ids=new Set();
  for(const item of items)
    if(!plain(item)||typeof item.id!=='string'||item.id.length<1||item.id.length>120||ids.has(item.id)||typeof item.title!=='string'||
      item.title.trim().length<1||item.title.trim().length>200||typeof item.done!=='boolean')fail('Повреждены данные задач.');
    else ids.add(item.id);
}
export function addTask(items,title,id=crypto.randomUUID().replace(/-/g,'')){
  title=String(title).trim();
  if(title.length<1||title.length>200)fail('Задача — от 1 до 200 символов.');
  const next=[...items,{id,title,done:false}];
  validateTasks(next);
  return next;
}
export const toggleTask=(items,id)=>items.map(item=>item.id===id?{...item,done:!item.done}:item);
export const deleteTask=(items,id)=>items.filter(item=>item.id!==id);
