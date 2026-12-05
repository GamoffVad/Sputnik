// Plain-text commands, mirrors Features/QuickCommand.cs: "заметка …", "напомни через 20 минут …", "напомни завтра в 10:00 …", "таймер на 25 минут".
const fail=message=>{throw new Error(message);};
const WORD='\\p{L}*';
const NOTE=/^заметка\s*:?\s+(.+)$/isu;
const TIMER=new RegExp('^(?:таймер|фокус)(?:\\s+на)?\\s+(\\d+)\\s+(минут'+WORD+'|час'+WORD+')$','iu');
const RELATIVE=new RegExp('^напомни(?:ть)?\\s+через\\s+(\\d+)\\s+(минут'+WORD+'|час'+WORD+')\\s+(.+)$','isu');
const DATED=/^напомни(?:ть)?\s+(сегодня|завтра|послезавтра|\d{1,2}\.\d{1,2}\.\d{4})\s+в\s+(\d{1,2})(?::(\d{2}))?\s+(.+)$/isu;

function duration(count,unit,maximum){
  const hours=unit.toLowerCase().startsWith('час');
  const value=Number(count);
  if(!Number.isInteger(value)||value<1||value>maximum||value*(hours?60:1)>maximum)fail('Продолжительность должна быть от 1 до '+maximum+' минут.');
  return value*(hours?60:1);
}
function reminder(title,due){
  title=title.trim();
  if(title.length<1||title.length>120)fail('Название напоминания должно содержать от 1 до 120 символов.');
  return {kind:'reminder',text:title,due,minutes:0};
}
export function parseQuickCommand(text,now=new Date()){
  text=String(text).trim();
  if(text.length<1||text.length>10000)fail('Введите команду длиной до 10 000 символов.');
  let found=NOTE.exec(text);
  if(found)return {kind:'note',text:found[1].trim(),due:0,minutes:0};
  if((found=TIMER.exec(text)))return {kind:'focus',text:'',due:0,minutes:duration(found[1],found[2],240)};
  if((found=RELATIVE.exec(text)))return reminder(found[3],now.getTime()+duration(found[1],found[2],525600)*60000);
  if((found=DATED.exec(text))){
    const word=found[1].toLowerCase();
    const today=new Date(now.getFullYear(),now.getMonth(),now.getDate());
    let day;
    if(word==='сегодня')day=today;
    else if(word==='завтра')day=new Date(today.getFullYear(),today.getMonth(),today.getDate()+1);
    else if(word==='послезавтра')day=new Date(today.getFullYear(),today.getMonth(),today.getDate()+2);
    else{
      const [d,m,y]=word.split('.').map(Number);
      day=new Date(y,m-1,d);
      if(day.getFullYear()!==y||day.getMonth()!==m-1||day.getDate()!==d)fail('Такой даты нет.');
    }
    const hour=Number(found[2]),minute=found[3]===undefined?0:Number(found[3]);
    if(hour>23||minute>59)fail('Укажите время от 00:00 до 23:59.');
    const local=new Date(day.getFullYear(),day.getMonth(),day.getDate(),hour,minute);
    if(local.getHours()!==hour||local.getMinutes()!==minute)fail('Это время неоднозначно в текущем часовом поясе. Выберите другое время.');
    if(local.getTime()<=now.getTime())fail('Это время уже прошло. Укажите будущую дату.');
    return reminder(found[4],local.getTime());
  }
  return fail('Не удалось однозначно понять команду. Укажите дату и время, например: «напомни завтра в 10:00 позвонить».');
}
export function previewText(command){
  if(command.kind==='note')return 'Создать заметку:\n'+command.text;
  if(command.kind==='reminder'){
    const d=new Date(command.due),pad=n=>String(n).padStart(2,'0');
    return 'Напомнить '+pad(d.getDate())+'.'+pad(d.getMonth()+1)+'.'+d.getFullYear()+' в '+pad(d.getHours())+':'+pad(d.getMinutes())+':\n'+command.text;
  }
  return 'Запустить фокус на '+command.minutes+' мин.';
}
