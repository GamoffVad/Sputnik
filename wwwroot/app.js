import {bindDatePicker,bindTimePicker,formatDate,formatTime,pickerField} from './components/date-time-pickers.js';
import {bindColorPicker} from './components/color-picker.js';
import {bindFontDropdown} from './components/font-dropdown.js';
import {openPicker} from './components/picker-popover.js';
import {addTask,deleteTask,formatTemperature,parseCities,readWeather,sameCity,toggleTask,validCity,weatherDescription} from './components/modules.js';
import {parseQuickCommand,previewText} from './components/quick-command.js';
import {KINDS as TRANSFER_KINDS,createPackage,fileName as transferFileName,mergeById,readPackage,settingsData,settingsPlan} from './components/data-files.js';
import {activeProfile,readConfig,readStatus,sameLocation,syncNow,writeConfig} from './components/sync-run.js';
import {validateConfig} from './components/sync-engine.js';
import {SNAPSHOT_FILES,createProfile,deleteProfile,loadProfiles,renameProfile,switchProfile} from './components/profiles.js';
import {SNOOZE_CHOICES,applyAction,dueReminder,isQuiet,nextOccurrence,soundOn} from './components/reminder-rules.js';
import {calendarEntries,calendarRange,shiftDay} from './components/calendar-days.js';
import {clockText,configureFocus,loadFocus,pauseFocus,phaseLabel,remaining,resetFocus,startFocus} from './components/focus-clock.js';
import {KINDS,KIND_LABELS,addMany,ageIn,makeDate,nextOccurrence as nextDateOccurrence,parseDateList,validateDates} from './components/personal-dates.js';

const $ = (selector, root = document) => root.querySelector(selector);
const main = $('#main');
const dialog = $('#dialog');
const handlers = new Map();
const macBridge = window.webkit?.messageHandlers?.sputnik;
const isMac = Boolean(macBridge);
const bridge = window.chrome?.webview ?? (isMac ? {
  postMessage: message => macBridge.postMessage(message),
  addEventListener(_event, callback) {
    window.__sputnikReceive = data => callback({data});
  }
} : null);
const iconURL = name => (isMac ? 'icons/' : 'https://icons.sputnik.local/') + name;
let serial = 0;
bridge?.addEventListener('message', ({data}) => {
  if (Array.isArray(data.history)) {
    state.messages=data.history;
    if (desktopSection==='chat') render();
    return;
  }
  if (Array.isArray(data.reminders)) {
    state.reminders=data.reminders;
    noticeId=null;
    if (!subpage) render();
    return;
  }
  if (typeof data.section === 'string') {
    openSection(data.section);
    return;
  }
  const request = handlers.get(data.id);
  if (!request) return;
  handlers.delete(data.id);
  data.ok ? request.resolve(data.value) : request.reject(new Error(data.error));
});
function call(action, payload = null) {
  if (!bridge) return Promise.reject(new Error('Откройте приложение «Спутник».'));
  return new Promise((resolve, reject) => {
    const id = String(++serial);
    handlers.set(id, {resolve, reject});
    bridge.postMessage({id, action, payload});
  });
}
const escape = (value = '') => String(value ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const id = () => crypto.randomUUID();
const date = value => new Intl.DateTimeFormat('ru-RU', {dateStyle:'medium',timeStyle:'short'}).format(value);
const defaultTheme = {name:'Графит',accent:'#a5e4f6',background:'#181c20',surface:'#23292f'};
let builtins = [];
const routes = [['home','Главная','house'],['pets','Питомцы','heart-pulse'],['notes','Заметки','notebook-pen'],['favorites','Избранное','bookmark'],['reminders','Напоминания','bell'],['dates','Даты','calendar-days'],['tools','Инструменты','wrench'],['guide','Инструкция','book-open'],['chat','Чат','message-circle'],['settings','Настройки','settings']];
let state = {active:'klyaksa',themed:true,notes:[],favorites:[],reminders:[],messages:[]};
let pets = builtins;
let groups = [];
let glyphs = new Map();
let route = 'home', tab = 'pets', currentNote, kind = 'site', motion = 0, paused = matchMedia('(prefers-reduced-motion: reduce)').matches;
let quick = false, menu = false, hidden = false, busy = false, chatError = '', noticeId = null, dismissed = new Set(), draft = '';
let model = {};
let desktopSection = null, desktopMotions = [], autoStart = false;
let desktopPlaybackState={paused:false,shuffle:true};
let shareChannels = [];
let appearanceFonts = [isMac?'Helvetica Neue':'Segoe UI'];
let hotkeys = {sections:[],bindings:{}};
let sectionRevision = 0;
let subpage = false;
let noteEditing = false;
const pageNumbers = new Map();
let saveTimer, feedbackTimer;
const activePet = () => pets.find(p => p.id === state.active) ?? builtins.find(p => p.id === 'klyaksa') ?? builtins[0];
const glyph = key => glyphs.get(key)?.svg ?? '';
function feedback(text) {
  $('#feedback').textContent = text;
  clearTimeout(feedbackTimer);
  feedbackTimer = setTimeout(() => { $('#feedback').textContent = ''; }, 4800);
}
function save() {
  call('save', structuredClone(state)).catch(error => feedback(error.message));
}
function go(page, settingsTab = tab) {
  route = page; tab = settingsTab; menu = false; quick = false;
  if(page==='tools')toolPage=null;
  if(page==='guide'&&!guide)loadGuide().then(()=>{if(route==='guide')render();}).catch(error=>feedback(error.message));
  if(page==='dates')loadDates().then(()=>{if(route==='dates')render();}).catch(error=>feedback(error.message));
  render(); main.focus({preventScroll:true});
}
const activeTheme = () => state.appearanceMode==='custom' && state.customTheme ? state.customTheme :
  state.themed ? activePet().theme : defaultTheme;
function theme(t = activeTheme(), font = state.font) {
  for (const key of ['accent','background','surface']) document.documentElement.style.setProperty('--'+key,t[key]);
  const ink = color => {
    const rgb = color.match(/[0-9a-f]{2}/gi).map(hex => parseInt(hex,16)/255)
      .map(channel => channel <= .04045 ? channel/12.92 : ((channel+.055)/1.055)**2.4);
    return rgb[0]*.2126+rgb[1]*.7152+rgb[2]*.0722 > .179 ? '#000' : '#fff';
  };
  document.body.classList.toggle('window-glass',isMac&&!!state.windowGlass);
  const style=document.documentElement.style;
  const surfaceInk=ink(t.surface), fieldInk=ink(t.background);
  style.setProperty('--accent-ink',ink(t.accent));
  style.setProperty('--ink',surfaceInk);
  style.setProperty('--field-ink',fieldInk);
  style.setProperty('--app-font',font?JSON.stringify(font):(isMac?'-apple-system':JSON.stringify('Segoe UI')));
  style.colorScheme=surfaceInk==='#000'?'light':'dark';
  // WebView2 109 on Windows 7 predates CSS color-mix().
  if (!CSS.supports('color','color-mix(in srgb, black, white)')) {
    const rgb = hex => (hex.length===4 ? hex.slice(1).replace(/./g, channel=>channel+channel) : hex.slice(1))
      .match(/../g).map(channel=>parseInt(channel,16));
    const accent=rgb(t.accent), surface=rgb(t.surface), background=rgb(t.background);
    const mixes = [
      ['text-soft',surface,rgb(surfaceInk),.74], ['border-line',surface,accent,.36],
      ['button-hover',surface,accent,.09], ['placeholder',background,rgb(fieldInk),.74],
      ['rail-background',background,[0,0,0],.10], ['stage-glow',surface,accent,.13],
      ['sphere-glow',accent,surface,.33], ['sphere-edge-light',accent,surface,.55],
      ['sphere-edge-dark',accent,surface,.90], ['active-surface',surface,accent,.10],
      ['send-hover',accent,[255,255,255],.25], ['selected-surface',surface,accent,.12],
      ['bubble-border',accent,surface,.72], ['chat-footer',background,surface,.64],
      ['slider-track',surface,accent,.14], ['picker-active',background,accent,.13]
    ];
    for (const [name, from, to, amount] of mixes) {
      const channels=from.map((channel,i)=>Math.round(channel+(to[i]-channel)*amount));
      style.setProperty('--'+name,'rgb('+channels.join(',')+')');
    }
  }
}
function button(title, attributes = '', icon = '') { return '<button '+attributes+'>'+glyph(icon)+'<span>'+escape(title)+'</span></button>'; }
function head(title, action = '') { return '<header class="page-head"><h1>'+escape(title)+'</h1>'+action+'</header>'; }
function empty(text) { return '<p>'+escape(text)+'</p>'; }
function pageOf(items, key, size, paintItem) {
  const count = Math.max(1, Math.ceil(items.length / size));
  const page = Math.min(pageNumbers.get(key) ?? (key==='chat'? count-1 : 0), count-1);
  const markup = items.slice(page*size, (page+1)*size).map(paintItem).join('');
  function step(target,label,direction) {
    const caption=key==='chat'||key==='motion'||key.startsWith('reminder')?'<svg viewBox="0 0 20 20" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="'+(direction<0?'m12 5-5 5 5 5':'m8 5 5 5-5 5')+'"/></svg>':label;
    return '<button type="button" aria-label="'+label+'" title="'+label+'" data-page-key="'+key+'" data-page="'+target+'"'+(target<0||target>=count?' disabled':'')+'>'+caption+'</button>';
  }
  const bar = count===1?'':'<nav class="pager" aria-label="'+(key==='chat'?'Страницы переписки':'Страницы')+'">'+step(page-1,'Назад',-1)+'<span>'+ (page+1)+' / '+count+'</span>'+step(page+1,'Далее',1)+'</nav>';
  return {markup,bar};
}
const shortPanel = () => innerHeight < 430;
const pageRows = (regular, compact) => innerHeight<315?2:shortPanel()?compact:regular;
function petList() {
  const pet=activePet();
  return '<div class="pet-controls"><div class="pet-dropdown field"><label for="pet-select">Активный питомец</label><button type="button" class="choice" id="pet-select" aria-controls="pet-options" aria-expanded="false"><span>'+escape(pet.name)+'</span></button><div class="pet-options" id="pet-options" role="group" aria-label="Питомцы" hidden></div></div>'+button('Добавить питомца','class="primary" id="import-pet"')+'</div>';
}
function bindPetList() {
  const control=$('#pet-select',main);
  if(!control)return;
  const options=$('#pet-options',main);
  function showPage() {
    const page=pageOf(pets,'pets',innerHeight<300?3:5,p=>'<button type="button" class="pet-option" data-pet="'+pets.indexOf(p)+'" aria-pressed="'+(p===activePet())+'"><span>'+escape(p.name)+'</span>'+(p===activePet()?'<span aria-hidden="true">✓</span>':'')+'</button>');
    options.innerHTML=page.markup+page.bar;
  }
  control.onclick=()=>{
    if(!options.hidden){closePetList();return;}
    const size=innerHeight<300?3:5;
    pageNumbers.set('pets',Math.floor(pets.indexOf(activePet())/size));
    showPage();
    options.hidden=false;
    control.setAttribute('aria-expanded','true');
    $('[aria-pressed="true"]',options)?.focus();
  };
  options.onclick=event=>{
    const pager=event.target.closest('[data-page]');
    if(!pager)return;
    event.stopPropagation();
    pageNumbers.set('pets',Number(pager.dataset.page));
    showPage();
    $('.pet-option',options).focus();
  };
  options.onkeydown=event=>{
    if(!['ArrowDown','ArrowUp','Home','End'].includes(event.key))return;
    const rows=[...options.querySelectorAll('.pet-option')];
    const index=rows.indexOf(document.activeElement);
    const next=event.key==='Home'?0:event.key==='End'?rows.length-1:Math.max(0,Math.min(rows.length-1,index+(event.key==='ArrowDown'?1:-1)));
    if(!rows.length)return;
    event.preventDefault();
    rows[next].focus();
  };
}
function closePetList(restoreFocus=false) {
  const options=$('#pet-options:not([hidden])',main);
  if(!options)return false;
  options.hidden=true;
  const control=$('#pet-select',main);
  control.setAttribute('aria-expanded','false');
  if(restoreFocus)control.focus();
  return true;
}
function home() {
  const p=activePet();
  const upcoming=state.reminders.filter(r=>!r.done).sort((a,b)=>a.due-b.due).slice(0,3);
  const pinned=state.notes.find(n=>n.pinned);
  return head(p.name,button(paused?'Продолжить':'Пауза','id="pause"','play'))+
    '<div class="home"><div class="stack"><section class="panel"><div class="between"><h2>Ближайшие</h2>'+button('Открыть','class="subtle" data-go="reminders"')+'</div>'+
    (upcoming.map(r=>'<div class="list-row">'+glyph('bell')+'<span>'+escape(r.title)+'<br><small class="muted">'+date(r.due)+'</small></span></div>').join('')||empty('Ближайших напоминаний нет.'))+'</section>'+
    '<section class="panel"><div class="between"><h2>Заметки</h2>'+button('Открыть','class="subtle" data-go="notes"')+'</div>'+(pinned?button(pinned.title,'class="list-row" data-note-open="'+pinned.id+'"','notebook-pen'):empty('Закрепите заметку, чтобы видеть её здесь.'))+'</section>'+
    '<section class="panel"><h2>Быстрый запуск</h2>'+(state.favorites.slice(0,4).map(item=>button(item.title,'class="list-row" data-open="'+item.id+'"',item.icon)).join('')||button('Добавить в избранное','class="list-row" data-go="favorites"','bookmark'))+'</section></div>'+
    '<section class="stage" aria-label="Питомец">'+button('Меню питомца','class="menu-trigger" id="pet-menu" aria-expanded="'+menu+'"','settings')+
    (hidden?button('Показать питомца','id="show-pet"'):'<canvas class="sprite'+(p.id==='hudi'?' hudi-idle':'')+'" id="active-sprite" data-paused="'+paused+'" aria-label="'+escape(p.name)+'" role="img"></canvas>')+
    '<div class="stage-shortcuts">'+[['notes','Заметки','notebook-pen'],['favorites','Избранное','globe'],['quick','Быстрый чат','message-circle']].map(([action,title,icon])=>'<button class="sphere" data-go="'+action+'" title="'+title+'" aria-label="'+title+'">'+glyph(icon)+'</button>').join('')+'</div>'+
    (menu?contextMenu():'')+'</section></div><div class="panel" style="margin-top:15px">'+composer()+'</div>'+(quick?'<section class="panel quick"><div class="between"><h2>Быстрый чат</h2>'+button('Закрыть','class="subtle" id="quick-close"')+'</div>'+chatFeed()+composer()+button('Открыть полный чат','class="subtle" data-go="chat"')+'</section>':'');
}
function contextMenu() {
  const rows=[['Быстрый чат','data-go="quick"','message-circle'],['Открыть чат','data-go="chat"','message-circle'],['Заметки','data-go="notes"','notebook-pen'],['Сайты и программы','data-go="favorites"','link'],['Напоминания','data-go="reminders"','bell'],['Движения','id="motion"','play'],['Питомцы','data-go="pets"','heart-pulse'],['Внешний вид','data-setting="theme"','palette'],['Модель и API','data-setting="model"','cpu'],['Управление','data-setting="pets"','settings'],['Закрыть питомца','id="hide-pet"','lock']];
  const hints={'Быстрый чат':'3 клика','Заметки':'Ctrl + 2 клика'};
  return '<div class="context" aria-label="Управление питомцем"><div class="context-title">'+escape(activePet().name)+'</div>'+rows.map(([title,attrs,icon],index)=>
    (index===5||index===10?'<hr>':'')+'<button '+attrs+'>'+glyph(icon)+'<span>'+escape(title)+'</span>'+(hints[title]?'<small>'+hints[title]+'</small>':'')+'</button>').join('')+'</div>';
}
function notesPage() {
  const q = window.noteQuery ?? '';
  const notes=state.notes.filter(n=>(n.title+' '+n.body).toLowerCase().includes(q.toLowerCase())).sort((a,b)=>Number(b.pinned)-Number(a.pinned));
  const note=state.notes.find(n=>n.id===currentNote);
  if (noteEditing && note) return head('Заметка',button('К списку','class="subtle" id="notes-back"'))+
    (note.created?'<p class="muted" id="note-created">Создана '+new Intl.DateTimeFormat('ru-RU',{day:'numeric',month:'long',year:'numeric',hour:'2-digit',minute:'2-digit'}).format(note.created)+'</p>':'')+'<div class="form"><label>Название<input id="note-title" maxlength="100" value="'+escape(note.title)+'"></label><label>Текст<textarea id="note-body" rows="7" maxlength="50000">'+escape(note.body)+'</textarea></label><div class="actions">'+button(note.pinned?'Открепить':'Закрепить','id="pin-note"','bookmark')+button('Удалить','id="remove-note"')+'</div></div>';
  const page=pageOf(notes,'notes',pageRows(7,4),n=>button(n.title||'Без названия','class="list-row truncate" data-note-open="'+n.id+'"',n.pinned?'bookmark':'file-text'));
  return head('Заметки',button('Новая заметка','class="primary" id="add-note"'))+'<div class="stack"><input id="note-search" type="search" aria-label="Поиск заметок" placeholder="Поиск заметок" value="'+escape(q)+'"><div class="list">'+(page.markup||empty('Заметки не найдены.'))+'</div>'+page.bar+'</div>';
}
function favoritesPage() {
  const items=state.favorites.filter(item=>item.kind===kind);
  const page=pageOf(items,kind,pageRows(4,3),item=>'<div class="list-row favorite-row"><span class="sphere" aria-hidden="true">'+favoriteGlyph(item.siteIcon,item.icon,item.monochrome)+'</span><span class="clip-text" title="'+escape(item.target)+'">'+escape(item.title)+'<small class="muted">'+escape(item.target)+'</small></span><div class="favorite-actions">'+iconAction(item.kind==='site'?'Открыть сайт':'Запустить программу','open','data-open="'+escape(item.id)+'"')+iconAction('Изменить ярлык','edit','data-edit-favorite="'+escape(item.id)+'"')+'</div></div>');
  return '<header class="page-head"><h1>Избранное</h1>'+iconAction('Добавить ярлык','add','id="add-favorite" class="primary"')+'</header><div class="tabs" role="tablist" aria-label="Тип избранного">'+button('Сайты','role="tab" aria-selected="'+(kind==='site')+'" data-kind="site"','globe')+button('Приложения','role="tab" aria-selected="'+(kind==='app')+'" data-kind="app"','cpu')+'</div><section class="panel list">'+(page.markup||empty(kind==='site'?'Сохраните сайт для быстрого доступа.':'Добавьте программу Windows для быстрого запуска.'))+'</section>'+page.bar;
}
const actionIcons={
  open:'M12 4h6v6M18 4l-9 9M10 5H5a1 1 0 0 0-1 1v9a1 1 0 0 0 1 1h9a1 1 0 0 0 1-1v-5',
  edit:'m12 5 3 3M4 16l4-.7L17 6a1 1 0 0 0 0-1.4L15.4 3a1 1 0 0 0-1.4 0L5 12z',
  add:'M10 4v12M4 10h12',save:'m4 10 4 4 8-8',cancel:'m5 5 10 10M15 5 5 15',
  remove:'M3 5h14M7 5V3h6v2M5 5l1 12h8l1-12M8 8v6m4-6v6',
  folder:'M3 6h5l2 2h7v8H3z',
  snooze:'M10 6v5h4 M18 10a8 8 0 1 1-16 0 8 8 0 0 1 16 0z',
  back:'M12 4l-6 6 6 6',
  reset:'M4 8a7 7 0 1 1 0 6 M4 3v5h5',
  shuffle:'M3 5h2c4 0 5 10 10 10h2 M14 12l3 3-3 3 M3 15h2c1 0 2-1 3-2 M11 7c1-1 2-2 4-2h2 M14 2l3 3-3 3',
  pause:'M7 4v12 M13 4v12',
  play:'M6 4l10 6-10 6z',
};
function iconAction(label, icon, attrs, type='button') {
  return '<span class="favorite-action"><button type="'+type+'" aria-label="'+escape(label)+'" '+attrs+'>'+
    (actionIcons[icon]?'<svg viewBox="0 0 20 20" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="'+actionIcons[icon]+'"/></svg>':glyph(icon))+
    '</button><span class="action-tip" aria-hidden="true">'+escape(label)+'</span></span>';
}
function favoriteGlyph(siteIcon,icon,monochrome=false) {
  if(!/^[a-f0-9]{64}\.png$/i.test(siteIcon??''))return glyph(icon);
  const source=iconURL(siteIcon);
  return monochrome?'<span class="site-icon site-icon-mask" aria-hidden="true" style="--icon-mask:url('+source.slice(0,-4)+'-mono.png)"></span>':'<img class="site-icon" src="'+source+'" alt="">';
}
const monoOption = '<label class="icon-mono-option"><input name="monochrome" type="checkbox">Монохромный</label>';
function siteIconStyle(input, paint, initial, useAutomatic, control, initialMonochrome) {
  let key=initial??'', revision=0;
  function render() {
    const attempt=++revision;
    const automatic=useAutomatic();
    control.disabled=!automatic;
    control.closest('label').hidden=!automatic;
    paint(key,false);
    if(!key||!automatic||!control.checked)return Promise.resolve(false);
    return call('siteIconMask',key).catch(()=>null).then(mask=>{
      const applied=typeof mask==='string'&&attempt===revision;
      if(applied)paint(key,true);
      return applied;
    });
  }
  if(control){
    control.checked=!!initialMonochrome;
    control.onchange=render;
  }
  const preview=siteIconPreview(input,value=>{key=value;if(control)render();else paint(key,false);},initial,useAutomatic);
  if(control)render();
  return {
    update:preview.update,
    async value() {
      const siteIcon=await preview.value();
      const monochrome=!!(control?.checked&&siteIcon&&useAutomatic()&&await render());
      return {siteIcon,monochrome};
    }
  };
}
function siteIconPreview(input, paint, initial, useAutomatic) {
  let key=initial??'', revision=0, timer;
  let pending=Promise.resolve(key);
  function update() {
    clearTimeout(timer);
    timer=null;
    const attempt=++revision;
    const url=input.value.trim();
    key='';paint(key);
    if(!useAutomatic()||!/^https?:\/\//i.test(url))return pending=Promise.resolve('');
    pending=call('siteIcon',url).catch(()=>null).then(result=>{
      if(attempt===revision&&useAutomatic()&&input.value.trim()===url){key=result??'';paint(key);}
      return key;
    });
    return pending;
  }
  input.addEventListener('input',()=>{
    clearTimeout(timer);revision++;key='';
    paint(key);
    if(useAutomatic())timer=setTimeout(update,250);
  });
  return {
    async value(){if(!useAutomatic())return '';if(timer){clearTimeout(timer);timer=null;return update();}return pending;},
    update,
  };
}
function editFavoriteRow(row,item) {
  if(!row||!item)return;
  if($('.favorite-inline',main)){
    render();
    row=$('[data-edit-favorite="'+CSS.escape(item.id)+'"]',main)?.closest('.favorite-row');
    if(!row)return;
  }
  const application=item.kind==='app';
  let icon=item.icon;
  row.innerHTML='<form class="favorite-inline"><div class="favorite-action favorite-icon-slot">'+iconAction('Выбрать значок',icon|| (application?'cpu':'globe'),'id="edit-favorite-icon" class="sphere"')+'</div><div class="favorite-inputs"><input name="title" aria-label="Название" maxlength="80" required value="'+escape(item.title)+'"><div class="favorite-address"><input name="target" aria-label="'+(application?'Файл приложения':'Адрес сайта')+'" '+(application?'readonly':'type="url" required')+' value="'+escape(item.target)+'">'+(application?iconAction('Выбрать приложение','folder','data-inline-app'):'')+'</div></div><div class="favorite-actions">'+iconAction('Сохранить','save','class="primary"','submit')+iconAction('Отменить','cancel','data-inline-cancel')+iconAction('Удалить ярлык','remove','data-inline-delete')+'</div></form>';
  const form=$('form',row);
  const iconButton=$('#edit-favorite-icon',form);
  let automatic=item.kind==='site'&&(item.iconSource==='site'||(!item.iconSource&&(!item.icon||item.icon==='globe')));
  if(!application)$('.favorite-inputs',form).insertAdjacentHTML('beforeend',monoOption);
  const preview=siteIconStyle(form.elements.target,(key,mono)=>iconButton.innerHTML=favoriteGlyph(key,icon||(application?'cpu':'globe'),mono),item.siteIcon,()=>automatic,form.elements.monochrome,item.monochrome);
  if(automatic&&!item.siteIcon)preview.update();
  function close(){render();$('[data-edit-favorite="'+CSS.escape(item.id)+'"]',main)?.focus();}
  $('[data-inline-cancel]',form).onclick=close;
  $('[data-inline-delete]',form).onclick=()=>{state.favorites=state.favorites.filter(f=>f!==item);save();close();};
  $('[data-inline-app]',form)?.addEventListener('click',async()=>{
    try {const path=await call('pickApp');if(path)form.elements.target.value=path;}
    catch(error){feedback(error.message);}
  });
  iconButton.onclick=()=>choicePage(iconButton,area=>{
    const page=$('.choice-page',main);
    $('h2',page).textContent='Значки';
    const back=()=>$('[data-choice-back]',page).click();
    fillIconPicker(area,automatic?'':icon,key=>{automatic=!key;icon=key||'globe';preview.update();back();},!application);
    $('#icon-search',area)?.focus();
  });
  form.onkeydown=event=>{if(event.key==='Escape'){event.stopPropagation();event.preventDefault();close();}};
  form.onsubmit=async event=>{
    event.preventDefault();
    const title=form.elements.title.value.trim(), target=form.elements.target.value.trim();
    if(!title||!target){feedback('Заполните название и адрес.');return;}
    if(!application&&!/^https?:\/\//i.test(target)){feedback('Введите адрес HTTP или HTTPS.');return;}
    const submit=$('button[type=submit]',form);
    submit.disabled=true;
    const iconStyle=await preview.value();
    if(!form.isConnected)return;
    submit.disabled=false;
    if(form.elements.target.value.trim()!==target||form.elements.title.value.trim()!==title)return;
    Object.assign(item,{title,target,icon,...iconStyle,iconSource:automatic?'site':'library'});save();close();
  };
  form.elements.title.focus();
}
let datesList=[];
const monthGenitive=['января','февраля','марта','апреля','мая','июня','июля','августа','сентября','октября','ноября','декабря'];
async function loadDates() {
  const list=await call('readData','dates.json');
  datesList=Array.isArray(list)?list:[];
}
async function storeDates(list) {
  validateDates(list);
  await call('writeData',{name:'dates.json',value:list});
  datesList=list;
}
function daysWord(count) {
  const last=count%10, tens=count%100;
  return last===1&&tens!==11?'день':last>=2&&last<=4&&(tens<12||tens>14)?'дня':'дней';
}
function datesPage() {
  const today=new Date();
  const start=new Date(today.getFullYear(),today.getMonth(),today.getDate());
  const sorted=[...datesList].sort((a,b)=>nextDateOccurrence(a,today)-nextDateOccurrence(b,today));
  const page=pageOf(sorted,'dates',pageRows(6,4),item=>{
    const next=nextDateOccurrence(item,today);
    const days=Math.round((next-start)/86400000);
    const age=ageIn(item,next.getFullYear());
    const when=days===0?'сегодня':days===1?'завтра':'через '+days+' '+daysWord(days);
    return '<div class="list-row">'+glyph('calendar-days')+'<span class="clip-text" title="'+escape(item.name)+'">'+escape(item.name)+'<small class="muted">'+next.getDate()+' '+monthGenitive[next.getMonth()]+' · '+when+(age!==null?' · '+age+' '+(age%10===1&&age%100!==11?'год':age%10>=2&&age%10<=4&&(age%100<12||age%100>14)?'года':'лет'):'')+'</small></span>'+iconAction('Изменить','edit','data-edit-date="'+escape(item.id)+'"')+'</div>';
  });
  return head('Даты',iconAction('Добавить дату','add','class="primary" id="add-date"')+button('Списком','id="import-dates"'))+
    '<section class="panel list">'+(page.markup||empty('Добавьте день рождения, годовщину или другую ежегодную дату. Год указывать необязательно.'))+'</section>'+page.bar;
}
function openDate(existing) {
  const now=new Date();
  const item=existing??{id:null,name:'',kind:'birthday',month:now.getMonth()+1,day:now.getDate(),year:null,minute:540,leadDays:[0],leapRule:'feb28'};
  const clock=String(Math.floor(item.minute/60)).padStart(2,'0')+':'+String(item.minute%60).padStart(2,'0');
  const leads=[[0,'В день события'],[1,'За день'],[7,'За неделю']];
  const view=openDialog(existing?'Изменить дату':'Новая дата','<form class="form" id="date-form"><label>Имя или название<input name="name" maxlength="120" required value="'+escape(item.name)+'"></label>'+
    '<label>Тип<select name="kind">'+KINDS.map(key=>'<option value="'+key+'"'+(key===item.kind?' selected':'')+'>'+KIND_LABELS[key]+'</option>').join('')+'</select></label>'+
    '<div class="date-fields"><label>День<input name="day" type="number" min="1" max="31" required value="'+item.day+'"></label><label>Месяц<input name="month" type="number" min="1" max="12" required value="'+item.month+'"></label><label>Год<input name="year" type="number" min="1800" max="'+now.getFullYear()+'" placeholder="не обязательно" value="'+(item.year??'')+'"></label></div>'+
    '<label>Время уведомления<input name="time" type="time" required value="'+clock+'"></label>'+
    '<section class="toggles">'+leads.map(([days,label])=>'<label><input type="checkbox" name="lead" value="'+days+'"'+(item.leadDays.includes(days)?' checked':'')+'>'+label+'</label>').join('')+'</section>'+
    '<label>29 февраля в обычном году<select name="leap"><option value="feb28"'+(item.leapRule!=='mar1'?' selected':'')+'>28 февраля</option><option value="mar1"'+(item.leapRule==='mar1'?' selected':'')+'>1 марта</option></select></label>'+
    '<div class="actions">'+button('Сохранить','class="primary" type="submit"')+(existing?button('Удалить','type="button" id="remove-date"'):'')+'</div></form>');
  const form=$('#date-form',view);
  form.onsubmit=async event=>{
    event.preventDefault();
    try {
      const [hours,minutes]=form.elements.time.value.split(':').map(Number);
      const yearText=form.elements.year.value.trim();
      const leadDays=[...form.querySelectorAll('[name="lead"]:checked')].map(box=>Number(box.value));
      if(!leadDays.length){feedback('Выберите, когда напоминать.');return;}
      const next={id:existing?.id??crypto.randomUUID().replace(/-/g,''),name:form.elements.name.value.trim(),kind:form.elements.kind.value,
        month:Number(form.elements.month.value),day:Number(form.elements.day.value),year:yearText?Number(yearText):null,
        minute:hours*60+minutes,leadDays,leapRule:form.elements.leap.value};
      await storeDates([...datesList.filter(x=>x.id!==next.id),next]);
      closeView();
    } catch(error){feedback(error.message);}
  };
  $('#remove-date',view)?.addEventListener('click',async()=>{
    try{await storeDates(datesList.filter(x=>x.id!==existing.id));closeView();}catch(error){feedback(error.message);}
  });
  form.elements.name.focus();
}
function openDateImport() {
  const view=openDialog('Загрузить списком','<form class="form" id="import-form"><p class="muted">По одному человеку в строке: имя и дата, например «Анна Петрова; 25.12.1990», «Иван — 3 марта», «Мама, 07.09».</p>'+
    '<textarea name="list" rows="7" maxlength="200000" aria-label="Список дней рождения"></textarea>'+
    '<label>Или файл со списком<input name="file" type="file" accept=".txt,.csv,text/plain,text/csv"></label>'+
    '<section class="toggles"><label><input type="checkbox" name="dayBefore">Напомнить также за день до</label></section>'+
    '<p id="import-summary" role="status" class="muted"></p><div class="actions">'+button('Добавить','class="primary" type="submit" disabled')+'</div></form>');
  const form=$('#import-form',view), summary=$('#import-summary',view), submit=$('[type="submit"]',form);
  let parsed=[];
  function preview() {
    const {entries,problems}=parseDateList(form.elements.list.value,new Date().getFullYear());
    parsed=entries;
    const head=entries.length===0&&problems.length===0?'':'Распознано: '+entries.length+(problems.length?', не распознано: '+problems.length:'');
    summary.textContent=[head,...problems.slice(0,5).map(p=>'Строка '+p.line+': '+p.reason+' — '+p.text),problems.length>5?'…':''].filter(Boolean).join('\n');
    summary.style.whiteSpace='pre-line';
    submit.disabled=entries.length===0;
  }
  form.elements.list.addEventListener('input',preview);
  form.elements.file.addEventListener('change',async()=>{
    const file=form.elements.file.files[0];
    if(!file)return;
    if(file.size>1000000){feedback('Файл слишком большой для списка дат.');return;}
    form.elements.list.value=await file.text();
    preview();
  });
  form.onsubmit=async event=>{
    event.preventDefault();
    try {
      const leads=form.elements.dayBefore.checked?[0,1]:[0];
      const {list,added}=addMany(datesList,parsed.map(entry=>makeDate(entry,leads)));
      if(added>0)await storeDates(list);
      closeView();
      feedback(added===0?'Все эти люди уже есть в списке.':added<parsed.length?'Добавлено: '+added+'. Остальные уже были в списке.':'Добавлено: '+added+'.');
    } catch(error){feedback(error.message);}
  };
  form.elements.list.focus();
}
let toolPage=null, calDay=new Date(), calMode='day', focusState=null, notifySettings={};
const toolTiles=[['notes','Все заметки','Поиск, открытие и удаление','notebook-pen'],['dates','Дни рождения и даты','Ежегодные события и предварительные уведомления','calendar-days'],['calendar','Календарь','Сегодня, неделя и месяц','calendar-days'],['dnd','Не беспокоить','Тихие часы и отложенные уведомления','bell'],['commands','Быстрые команды','Заметки, напоминания и таймер обычным текстом','message-circle'],['focus','Фокус','Рабочие интервалы и перерывы','timer'],['profiles','Профили','Отдельные заметки, избранное и сочетания клавиш','users'],['modules','Модули','Погода, ближайшие события и задачи','cloud-sun'],['sync','Синхронизация','Общая папка или GitHub','cloud']];
const weekdayNames=['Вс','Пн','Вт','Ср','Чт','Пт','Сб'];
const dayInput=value=>value.getFullYear()+'-'+String(value.getMonth()+1).padStart(2,'0')+'-'+String(value.getDate()).padStart(2,'0');
async function loadToolData() {
  const [list,prefs,focus]=await Promise.all([call('readData','dates.json'),call('readData','notification-settings.json'),call('readData','focus.json')]);
  datesList=Array.isArray(list)?list:[];
  notifySettings=prefs&&!Array.isArray(prefs)?prefs:{};
  try {focusState=loadFocus(focus);} catch(error){focusState=loadFocus({});feedback(error.message);}
}
async function openTool(name) {
  toolPage=name||null;
  if(toolPage==='notes'){toolPage=null;go('notes');return;}
  if(toolPage==='dates'){toolPage=null;go('dates');return;}
  try {await loadToolData();if(toolPage==='profiles')await loadProfileData();if(toolPage==='modules')await loadModulesData();if(toolPage==='sync')await loadSyncData();} catch(error){feedback(error.message);}
  render();
  main.scrollTop=0;
}
function toolsPage() {
  if(!toolPage)return head('Инструменты')+'<div class="list">'+toolTiles.map(([key,title,detail,icon])=>'<button class="list-row" data-tool="'+key+'">'+glyph(icon)+'<span>'+escape(title)+'<small class="muted">'+escape(detail)+'</small></span></button>').join('')+'</div>';
  const pages={calendar:calendarPage,dnd:dndPage,focus:focusPage,commands:commandsPage,profiles:profilesPage,modules:modulesPage,sync:syncPage};
  const titles=Object.fromEntries(toolTiles.map(([key,title])=>[key,title]));
  return head(titles[toolPage]??'Инструменты',iconAction('Назад','back','data-tool=""'))+(pages[toolPage]??(()=>''))();
}
function calendarPage() {
  const days=calendarRange(calDay,calMode);
  const entries=calendarEntries(days,state.reminders,datesList);
  const dayName=value=>new Intl.DateTimeFormat('ru-RU',{weekday:'long',day:'numeric',month:'long'}).format(value);
  const modes=[['day','День'],['week','Неделя'],['month','Месяц']];
  const shown=entries.filter(item=>days.length===1||item.reminders.length||item.dates.length);
  const body=shown.map(item=>'<section class="panel calendar-day"><h2>'+escape(dayName(item.day))+'</h2>'+
    item.reminders.map(r=>'<button class="list-row" data-edit-reminder="'+escape(r.id)+'">'+glyph('bell')+'<span>'+escape(r.title)+'<small class="muted">'+formatTime(new Date(r.due))+'</small></span></button>').join('')+
    item.dates.map(d=>'<button class="list-row" data-edit-date="'+escape(d.id)+'">'+glyph('calendar-days')+'<span>'+escape(d.name)+'<small class="muted">'+KIND_LABELS[d.kind]+'</small></span></button>').join('')+
    '</section>').join('');
  return '<div class="form"><div class="calendar-bar">'+iconAction('Назад по времени','back','data-cal-step="-1"')+'<input type="date" id="calendar-date" aria-label="Дата календаря" value="'+dayInput(calDay)+'">'+iconAction('Вперёд по времени','open','data-cal-step="1"')+'</div>'+
    '<div class="tabs" role="group" aria-label="Период">'+button('Сегодня','data-cal-today')+modes.map(([key,title])=>button(title,'role="tab" aria-selected="'+(calMode===key)+'" data-cal-mode="'+key+'"')).join('')+'</div></div>'+
    (body||empty('На выбранный период событий нет.'))+button('Добавить напоминание','class="primary" id="calendar-add-reminder"');
}
async function saveNotifySettings(value) {
  await call('writeData',{name:'notification-settings.json',value});
  notifySettings=value;prefsLoadedAt=0;
}
function dndPage() {
  const s=notifySettings;
  const manual=s.manual===true&&(s.until==null||s.until>Date.now());
  const clock=minutes=>String(Math.floor(minutes/60)).padStart(2,'0')+':'+String(minutes%60).padStart(2,'0');
  const days=Array.isArray(s.days)?s.days:[0,1,2,3,4,5,6];
  return '<p class="muted" role="status">'+(isQuiet(s)?'Уведомления отложены до окончания тихих часов.':'Уведомления включены.')+'</p>'+
    '<form class="form" id="dnd-form"><section class="toggles"><label><input type="checkbox" name="manual"'+(manual?' checked':'')+'>Не беспокоить сейчас</label>'+
    '<label>Продолжительность<select name="duration"><option value="0">До выключения вручную</option><option value="1">На 1 час</option><option value="2">На 2 часа</option></select></label>'+
    '<label><input type="checkbox" name="sound"'+(s.sound!==false?' checked':'')+'>Звук напоминаний</label>'+
    '<label><input type="checkbox" name="schedule"'+(s.schedule===true?' checked':'')+'>Тихие часы по расписанию</label></section>'+
    '<div class="date-fields"><label>С<input type="time" name="start" required value="'+clock(s.start??1320)+'"></label><label>До<input type="time" name="end" required value="'+clock(s.end??540)+'"></label></div>'+
    '<section class="toggles day-checks">'+[1,2,3,4,5,6,0].map(i=>'<label><input type="checkbox" name="day" value="'+i+'"'+(days.includes(i)?' checked':'')+'>'+weekdayNames[i]+'</label>').join('')+'</section>'+
    '<p class="muted">Для ночного интервала день относится ко времени его начала. Отложенные напоминания появятся после тихих часов.</p>'+
    '<div class="actions">'+button('Сохранить','class="primary" type="submit"')+'</div></form>';
}
function bindDnd() {
  const form=$('#dnd-form',main);
  if(!form)return;
  form.onsubmit=async event=>{
    event.preventDefault();
    try {
      const minutes=name=>{const [h,m]=form.elements[name].value.split(':').map(Number);return h*60+m;};
      const hours=Number(form.elements.duration.value);
      await saveNotifySettings({manual:form.elements.manual.checked,until:hours===0?null:Date.now()+hours*3600000,sound:form.elements.sound.checked,
        schedule:form.elements.schedule.checked,start:minutes('start'),end:minutes('end'),
        days:[...form.querySelectorAll('[name="day"]:checked')].map(box=>Number(box.value)).sort()});
      feedback('Настройки сохранены.');
      render();
    } catch(error){feedback(error.message);}
  };
}
function focusPage() {
  const f=focusState??loadFocus({});
  return '<section class="panel stack focus-clock"><div class="accent-text" id="focus-phase">'+phaseLabel(f.phase)+'</div><div class="focus-time" id="focus-time" role="timer">'+clockText(focusRemaining())+'</div>'+
    '<div class="actions">'+button(f.running?'Пауза':'Начать','class="primary" id="focus-toggle"')+button('Сбросить','id="focus-reset"')+'</div>'+
    '<p class="muted" id="focus-done">Завершено рабочих интервалов: '+f.completed+'</p></section>'+
    '<form class="form" id="focus-form"><div class="date-fields"><label>Работа, мин<input name="work" inputmode="numeric" required value="'+f.work+'"></label><label>Перерыв, мин<input name="rest" inputmode="numeric" required value="'+f.short+'"></label><label>Длинный, мин<input name="longer" inputmode="numeric" required value="'+f.long+'"></label></div>'+
    '<label>Длинный перерыв после интервалов<input name="every" inputmode="numeric" required value="'+f.every+'"></label>'+
    '<section class="toggles"><label><input type="checkbox" name="auto"'+(f.auto?' checked':'')+'>Начинать следующий этап автоматически</label></section>'+
    '<div class="actions">'+button('Сохранить настройки','type="submit"')+'</div></form>';
}
const focusRemaining=()=>remaining(focusState??loadFocus({}),Date.now());
async function storeFocus(next) {
  await call('writeData',{name:'focus.json',value:next});
  focusState=next;
}
function bindFocus() {
  const form=$('#focus-form',main);
  if(!form)return;
  form.onsubmit=async event=>{
    event.preventDefault();
    try {
      const n=name=>Number(form.elements[name].value);
      await storeFocus(configureFocus(focusState,{work:n('work'),rest:n('rest'),longer:n('longer'),every:n('every'),auto:form.elements.auto.checked}));
      feedback('Настройки сохранены.');render();
    } catch(error){feedback(error.message);}
  };
}
// The native app advances finished intervals; the page only re-reads the file once a second and repaints the clock.
async function refreshFocus() {
  if(!(route==='tools'&&toolPage==='focus')||!$('#focus-time',main))return;
  try {
    const raw=await call('readData','focus.json');
    const previous=focusState;
    focusState=loadFocus(raw);
    if(previous&&(previous.phase!==focusState.phase||previous.running!==focusState.running||previous.completed!==focusState.completed)&&!form_focused()){render();return;}
  } catch(error){return;}
  $('#focus-time',main).textContent=clockText(focusRemaining());
}
const form_focused=()=>Boolean(document.activeElement?.closest('#focus-form'));
let guide=null;
async function loadGuide() {
  if(guide)return;
  guide=(await fetch('assets/guide.json').then(res=>res.json())).chapters;
}
function guidePage() {
  if(!guide)return head('Инструкция')+empty('Загружаю…');
  const chapter=(item,index)=>{
    const rows=[];let bullets=[];
    const flush=()=>{if(bullets.length){rows.push('<ul>'+bullets.map(text=>'<li>'+escape(text)+'</li>').join('')+'</ul>');bullets=[];}};
    for(const paragraph of item.text){
      if(paragraph.startsWith('•'))bullets.push(paragraph.slice(1).trim());
      else{flush();rows.push('<p>'+escape(paragraph)+'</p>');}
    }
    flush();
    return '<section class="guide-chapter" id="guide-'+index+'"><h2>'+escape(item.title)+'</h2>'+rows.join('')+'</section>';
  };
  return head('Инструкция')+'<p class="muted">Подробное описание приложения. Прокручивайте вниз или выберите раздел.</p>'+
    '<nav class="guide-index" aria-label="Разделы инструкции">'+guide.map((item,index)=>'<button type="button" class="subtle" data-guide-chapter="'+index+'">'+escape(item.title)+'</button>').join('')+'</nav>'+
    guide.map(chapter).join('');
}
let profilesData=null, commandDraft=null, commandText='', profileConfirm=null;
const isPlain=value=>value&&typeof value==='object'&&!Array.isArray(value);
function commandsPage() {
  return '<form class="form" id="command-form"><label>Что сделать<textarea name="text" rows="3" maxlength="10000">'+escape(commandText)+'</textarea></label>'+
    '<p class="muted">заметка Купить молоко<br>напомни завтра в 10:00 позвонить<br>напомни через 20 минут проверить духовку<br>таймер на 25 минут</p>'+
    '<p id="command-preview" role="status" style="white-space:pre-line"></p>'+
    '<div class="actions">'+button('Предпросмотр','type="button" id="command-parse"')+button('Подтвердить','class="primary" type="submit" id="command-apply" disabled')+'</div></form>';
}
function bindCommands() {
  const form=$('#command-form',main);
  if(!form)return;
  const preview=$('#command-preview',form), apply=$('#command-apply',form);
  const reset=()=>{commandDraft=null;apply.disabled=true;preview.textContent='';};
  form.elements.text.addEventListener('input',()=>{commandText=form.elements.text.value;reset();});
  $('#command-parse',form).onclick=()=>{
    try {commandDraft=parseQuickCommand(form.elements.text.value);preview.textContent=previewText(commandDraft);apply.disabled=false;}
    catch(error){commandDraft=null;apply.disabled=true;preview.textContent=error.message;}
  };
  form.onsubmit=async event=>{
    event.preventDefault();
    const command=commandDraft;
    if(!command)return;
    try {
      if(command.kind==='reminder'&&command.due<=Date.now())throw new Error('Время из предпросмотра уже прошло. Обновите команду.');
      if(command.kind==='note')await call('createNote',command.text);
      else if(command.kind==='focus'){
        focusState=loadFocus(await call('readData','focus.json'));
        await storeFocus(startFocus(focusState,Date.now(),command.minutes));
      } else {
        state.reminders.push({id:id(),title:command.text,due:command.due,repeat:'none',done:false});
        await call('save',structuredClone(state));
      }
      commandDraft=null;commandText='';form.elements.text.value='';apply.disabled=true;preview.textContent='Готово.';
    } catch(error){preview.textContent=error.message;}
  };
}
async function captureProfileData() {
  const current={favorites:structuredClone(state.favorites),reminders:structuredClone(state.reminders)};
  for(const [key,file,empty] of SNAPSHOT_FILES){
    const value=await call('readData',file);
    current[key]=Array.isArray(empty)?(Array.isArray(value)?value:[]):(isPlain(value)?value:{});
  }
  return current;
}
async function loadProfileData() {
  await call('profileSync',{phase:'before'});
  profilesData=loadProfiles(await call('readData','profiles.json'),await captureProfileData());
}
const storeProfiles=value=>call('writeData',{name:'profiles.json',value});
function profilesPage() {
  if(!profilesData)return empty('Загружаю…');
  return '<p class="muted">Профиль хранит свои заметки, задачи, избранное, сочетания клавиш, даты, напоминания и тихие часы. Питомец, чат и API остаются общими.</p>'+
    profilesData.items.map(item=>{
      const active=item.id===profilesData.active;
      return '<section class="panel stack profile-card"><div>'+escape(item.name)+(active?' · активен':'')+'</div><input data-profile-name="'+escape(item.id)+'" aria-label="Название профиля" maxlength="60" value="'+escape(item.name)+'">'+
        '<div class="actions">'+button('Переименовать','data-profile-rename="'+escape(item.id)+'"')+button(active?'Активен':'Переключить','data-profile-switch="'+escape(item.id)+'"'+(active?' disabled':''))+button('Удалить…','data-profile-delete="'+escape(item.id)+'"')+'</div>'+
        (profileConfirm===item.id?'<div class="actions">'+button('Удалить профиль навсегда','class="primary" data-profile-delete-confirm="'+escape(item.id)+'"')+button('Отмена','data-profile-cancel')+'</div>':'')+'</section>';
    }).join('')+
    '<form class="form" id="profile-form"><label>Новый профиль<input name="name" maxlength="60" placeholder="Имя нового профиля"></label><section class="toggles"><label><input type="checkbox" name="copy">Скопировать текущие данные</label></section>'+button('Создать профиль','class="primary" type="submit"')+'</form>';
}
async function profileAction(d,b) {
  if(d.profileRename!==undefined){
    profilesData=renameProfile(profilesData,d.profileRename,$('[data-profile-name="'+CSS.escape(d.profileRename)+'"]',main).value);
    await storeProfiles(profilesData);
  } else if(d.profileSwitch!==undefined)await switchToProfile(d.profileSwitch);
  else if(d.profileDelete!==undefined){
    if(d.profileDelete===profilesData.active)throw new Error('Сначала переключитесь в другой профиль.');
    profileConfirm=d.profileDelete;
  } else if(d.profileDeleteConfirm!==undefined){
    profilesData=deleteProfile(profilesData,d.profileDeleteConfirm);
    await storeProfiles(profilesData);profileConfirm=null;
  } else if('profileCancel' in d)profileConfirm=null;
  render();
}
async function switchToProfile(target) {
  await call('profileSync',{phase:'before'});
  const result=switchProfile(profilesData,target,await captureProfileData());
  if(!result)return;
  // The previous profile's data is stored first (still active), so an interrupted switch never loses it.
  await storeProfiles({...result.value,active:profilesData.active});
  for(const [key,file,emptyValue] of SNAPSHOT_FILES)await call('writeData',{name:file,value:result.snapshot[key]??structuredClone(emptyValue)});
  state.favorites=result.snapshot.favorites;
  state.reminders=result.snapshot.reminders;
  await call('save',structuredClone(state));
  await storeProfiles(result.value);
  profilesData=result.value;
  dismissed.clear();noticeId=null;profileConfirm=null;
  await call('profileSync',{phase:'after'});
  await loadToolData();
  feedback('Профиль переключён.');
}
function bindProfiles() {
  const form=$('#profile-form',main);
  if(!form)return;
  form.onsubmit=async event=>{
    event.preventDefault();
    try {
      await call('profileSync',{phase:'before'});
      const made=createProfile(profilesData,form.elements.name.value,form.elements.copy.checked,await captureProfileData());
      profilesData=made.value;
      await storeProfiles(profilesData);
      render();
    } catch(error){feedback(error.message);}
  };
}
// ---- Synchronization (folder or GitHub), see components/sync-engine.js and sync-run.js
let syncData=null, syncDraft=null, syncBusy=false, syncProfile='default', syncLastAuto=0, syncNote='', syncProbe=null;
async function loadSyncData() {
  syncProfile=await activeProfile(call);
  const [config,status,token]=await Promise.all([readConfig(call,syncProfile),readStatus(call,syncProfile),call('syncToken',{op:'has'})]);
  const ssh=await call('sftpKey').catch(()=>({exists:false,publicKey:''}));
  syncData={config,status,token,ssh};
  syncDraft=null;
  syncProbe=null;
  syncNote='';
}
function syncPage() {
  if(!syncData)return empty('Загружаю…');
  const config=syncDraft??syncData.config, github=config.mode==='github', sftp=config.mode==='sftp';
  let html='<p class="muted">Заметки, даты, задачи, напоминания и избранное совпадают на всех компьютерах, где включена синхронизация: через общую папку (iCloud Drive, Dropbox, сетевой диск) , свой SSH-сервер или приватный репозиторий GitHub. Заметки тоже синхронизируются: таблицы, списки и картинки из заметок Windows на Mac сохраняются, но редактируются как обычный текст. Можно хранить данные и на своём сервере с SSH («Мой сервер»).</p>'+
    '<form class="form" id="sync-form"><section class="toggles"><label><input type="checkbox" name="enabled"'+(config.enabled===true?' checked':'')+'>Синхронизация включена</label></section>'+
    '<label>Способ<select name="mode"><option value="folder"'+(github?'':' selected')+'>Общая папка</option><option value="github"'+(github?' selected':'')+'>GitHub</option><option value="sftp"'+(sftp?' selected':'')+'>Мой сервер (SFTP)</option></select></label>';
  if(sftp){
    const trusted=config.fingerprint&&syncData.config.host===config.host&&syncData.config.port===config.port;
    html+='<label>Адрес сервера<input name="host" maxlength="253" placeholder="78.17.130.38" value="'+escape(config.host??'')+'"></label>'+
      '<label>Порт<input name="port" type="number" min="1" max="65535" value="'+escape(config.port??22)+'"></label>'+
      '<label>Логин<input name="user" maxlength="64" value="'+escape(config.user??'')+'"></label>'+
      '<label>Папка на сервере<input name="remote" maxlength="500" placeholder="/home/user/sputnik" value="'+escape(config.remote??'')+'"></label>'+
      '<p class="muted">'+(trusted?'Отпечаток ключа сервера подтверждён: '+escape(config.fingerprint):'Отпечаток ключа сервера ещё не подтверждён.')+'</p>'+
      (syncProbe?'<p class="muted" style="overflow-wrap:anywhere">Сервер показал отпечаток <b>'+escape(syncProbe.fingerprint)+'</b>. Сверьте его командой <code>ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub</code> на сервере.</p><div class="actions">'+button('Доверять этому серверу','type="button" class="primary" data-sync-action="trust"')+'</div>':'')+
      '<p class="muted">'+(syncData.ssh?.exists?'SSH-ключ создан на этом компьютере. Если сервер его ещё не знает, добавьте ключ кнопкой ниже.':'SSH-ключа ещё нет: он будет создан при добавлении на сервер.')+'</p>'+
      '<label>Пароль сервера (нужен один раз, не сохраняется)<input name="password" type="password" autocomplete="off" maxlength="500"></label>'+
      '<div class="actions">'+button('Проверить подключение','type="button" data-sync-action="test"')+button('Создать ключ и добавить на сервер','type="button" data-sync-action="install"')+'</div>';
  } else if(github){
    html+='<label>Репозиторий<input name="repo" maxlength="201" placeholder="владелец/название" value="'+escape(config.repo??'')+'"></label>'+
      '<label>Ветка (необязательно)<input name="branch" maxlength="100" placeholder="main" value="'+escape(config.branch??'')+'"></label>'+
      '<label>Папка в репозитории (необязательно)<input name="path" maxlength="200" value="'+escape(config.path??'')+'"></label>'+
      '<label>Токен доступа GitHub<input name="token" type="password" autocomplete="off" maxlength="400" placeholder="'+(syncData.token?'Токен сохранён в Связке ключей':'Токен с правом Contents: Read and write')+'"></label>'+
      '<div class="actions">'+button('Проверить подключение','type="button" data-sync-action="test"')+(syncData.token?button('Удалить токен','type="button" data-sync-action="forget"'):'')+'</div>';
  } else {
    html+='<label>Общая папка<input name="folder" maxlength="1000" placeholder="/Users/…/iCloud Drive/Спутник" value="'+escape(config.folder??'')+'"></label>'+
      '<div class="actions">'+button('Выбрать папку…','type="button" data-sync-action="pick"')+'</div>';
  }
  html+='<div class="actions">'+button('Сохранить','class="primary" type="submit"')+button('Синхронизировать сейчас','type="button" data-sync-action="now"')+'</div></form>'+
    '<p class="muted" id="sync-status" role="status" style="white-space:pre-line">'+escape(syncNote||syncData.status)+'</p>';
  return html;
}
function readSyncForm(form) {
  const field=name=>String(form.elements[name]?.value??'').trim();
  const enabled=form.elements.enabled.checked;
  if(field('mode')==='sftp'){
    const host=field('host'),port=Number(field('port')||22),saved=syncData.config;
    return {enabled,mode:'sftp',host,port,user:field('user'),remote:field('remote'),fingerprint:saved.mode==='sftp'&&saved.host===host&&saved.port===port?saved.fingerprint??'':'',pub:syncData.ssh?.publicKey??'',secret:'',keySecret:'',folder:''};
  }
  return field('mode')==='github'?{enabled,mode:'github',repo:field('repo'),branch:field('branch'),path:field('path'),folder:''}:{enabled,mode:'folder',folder:field('folder')};
}
async function saveSync(form) {
  const values=readSyncForm(form);
  if(values.enabled)validateConfig(values);
  const typed=String(form.elements.token?.value??'').trim();
  if(values.mode==='github'&&typed){syncData.token=await call('syncToken',{op:'set',token:typed});form.elements.token.value='';}
  if(values.enabled&&values.mode==='github'&&!syncData.token)throw new Error('Укажите токен доступа GitHub.');
  await writeConfig(call,syncProfile,values,!sameLocation(syncData.config,values));
  syncData.config=values;
  syncDraft=null;
  return values;
}
const setSyncNote=text=>{syncNote=text;const target=$('#sync-status',main);if(target)target.textContent=text;};
async function performSync() {
  if(syncBusy)return 'Синхронизация уже выполняется.';
  syncBusy=true;
  try {
    const message=await syncNow({call,workspace:()=>state,applyWorkspace:async next=>{
      state.favorites=next.favorites;
      state.reminders=next.reminders;
      await call('save',structuredClone(state));
    }});
    const [dates,tasks]=await Promise.all([call('readData','dates.json'),call('readData','tasks.json')]);
    datesList=Array.isArray(dates)?dates:datesList;
    tasksList=Array.isArray(tasks)?tasks:tasksList;
    return message;
  } finally {syncBusy=false;}
}
async function syncAction(kind,form) {
  try {
    if(kind==='pick'){
      const picked=await call('syncPickFolder');
      if(picked){syncDraft={...readSyncForm(form),folder:picked};render();}
      return;
    }
    if(kind==='forget'){syncData.token=await call('syncToken',{op:'clear'});syncDraft=readSyncForm(form);render();return;}
    if(kind==='trust'){
      const found=syncProbe;
      if(!found)return;
      await call('sftpTrust',{host:found.host,port:found.port,fingerprint:found.fingerprint});
      const values={...readSyncForm(form),fingerprint:found.fingerprint};
      await writeConfig(call,syncProfile,values,!sameLocation(syncData.config,values));
      syncData.config=values;syncDraft=null;syncProbe=null;syncNote='Сервер подтверждён.';render();return;
    }
    if(kind==='install'){
      const values=await saveSync(form);
      if(!values.fingerprint)throw new Error('Сначала подтвердите отпечаток ключа сервера: нажмите «Проверить подключение».');
      validateConfig({...values,enabled:false});
      setSyncNote('Добавляю ключ на сервер…');
      const added=await call('sftpInstallKey',{host:values.host,port:values.port,user:values.user,password:String(form.elements.password?.value??'')});
      syncData.ssh={exists:true,publicKey:added.publicKey};
      await writeConfig(call,syncProfile,{...values,pub:added.publicKey},false);
      syncData.config={...values,pub:added.publicKey};
      syncNote='Ключ добавлен на сервер. Теперь можно проверить подключение и включить синхронизацию.';
      render();return;
    }
    if(kind==='test'){
      const values=await saveSync(form);
      if(values.mode==='sftp'){
        validateConfig({...values,enabled:false});
        if(!values.fingerprint){
          setSyncNote('Запрашиваю отпечаток ключа сервера…');
          const probe=await call('sftpProbe',{host:values.host,port:values.port});
          syncProbe={host:values.host,port:values.port,fingerprint:probe.fingerprint};
          syncNote='Подтвердите сервер, если отпечаток совпадает.';
          render();return;
        }
        setSyncNote('Проверка подключения…');
        setSyncNote(await call('sftp',{op:'test',host:values.host,port:values.port,user:values.user,remote:values.remote}));
        return;
      }
      setSyncNote('Проверка подключения…');
      setSyncNote(await call('syncGitHub',{op:'test',repo:values.repo,branch:values.branch,path:values.path}));
      return;
    }
    const values=await saveSync(form);
    if(!values.enabled){setSyncNote('Синхронизация выключена. Включите её и сохраните настройки.');return;}
    setSyncNote('Синхронизация…');
    syncData.status=await performSync();
    setSyncNote(syncData.status);
  } catch(error){setSyncNote(error.message);feedback(error.message);}
}
function bindSync() {
  const form=$('#sync-form',main);
  if(!form)return;
  form.elements.mode.onchange=()=>{syncDraft=readSyncForm(form);render();};
  form.onsubmit=async event=>{
    event.preventDefault();
    try{await saveSync(form);setSyncNote('Настройки сохранены.');}catch(error){setSyncNote(error.message);feedback(error.message);}
  };
  form.querySelectorAll('[data-sync-action]').forEach(item=>{item.onclick=()=>syncAction(item.dataset.syncAction,form);});
}
// The native app calls this every minute while the Sputnik window is open; a pass runs at most every five minutes.
window.__sputnikSync=()=>{
  if(Date.now()-syncLastAuto<5*60000)return;
  syncLastAuto=Date.now();
  performSync().then(message=>{if(toolPage==='sync'&&syncData){syncData.status=message;setSyncNote(message);}}).catch(()=>{});
};
let modulesData={}, tasksList=[], weatherFound=[], weatherStatus='';
async function loadModulesData() {
  const [modules,tasks]=await Promise.all([call('readData','modules.json'),call('readData','tasks.json')]);
  modulesData=isPlain(modules)?modules:{};
  tasksList=Array.isArray(tasks)?tasks:[];
}
const storeModules=value=>call('writeData',{name:'modules.json',value}).then(()=>{modulesData=value;});
const storeTasks=value=>call('writeData',{name:'tasks.json',value}).then(()=>{tasksList=value;});
function modulesPage() {
  const toggle=(key,title)=>'<label class="module-toggle"><input type="checkbox" data-module="'+key+'"'+(modulesData[key]===true?' checked':'')+'>'+title+'</label>';
  let html='<p class="muted">Включите нужные модули. Погода обращается к Open-Meteo только после включения и выбора города.</p>'+toggle('weather','Погода');
  if(modulesData.weather===true){
    html+='<section class="panel stack"><form class="form" id="weather-form"><label>Поиск города<input name="city" maxlength="120" placeholder="Город для погоды"></label>'+button('Найти город','type="submit"')+'</form>'+
      '<p class="muted" id="weather-status" role="status">'+escape(weatherStatus)+'</p><div class="list">'+weatherFound.map((city,index)=>button(city.name,'class="list-row" data-weather-city="'+index+'"')).join('')+'</div>';
    if(validCity(modulesData.city))html+='<h2 class="accent-text">'+escape(modulesData.city.name)+'</h2><p id="weather-reading" style="white-space:pre-line">Загрузка погоды…</p><div class="actions">'+button('Обновить погоду','id="weather-refresh"')+button('Данные Open-Meteo','data-open-meteo')+'</div>';
    html+='</section>';
  }
  html+=toggle('calendar','Ближайшие события');
  if(modulesData.calendar===true){
    const start=new Date();
    const next=state.reminders.filter(r=>!r.done&&Number.isFinite(r.due)&&r.due>=0).sort((a,b)=>a.due-b.due).slice(0,5);
    const dates=[...datesList].sort((a,b)=>nextDateOccurrence(a,start)-nextDateOccurrence(b,start)).slice(0,3);
    html+='<section class="panel list">'+next.map(r=>'<button class="list-row" data-edit-reminder="'+escape(r.id)+'">'+glyph('bell')+'<span>'+escape(r.title)+'<small class="muted">'+date(r.due)+'</small></span></button>').join('')+
      dates.map(d=>{const when=nextDateOccurrence(d,start);return '<button class="list-row" data-edit-date="'+escape(d.id)+'">'+glyph('calendar-days')+'<span>'+escape(d.name)+'<small class="muted">'+String(when.getDate()).padStart(2,'0')+'.'+String(when.getMonth()+1).padStart(2,'0')+'</small></span></button>';}).join('')+
      (next.length+dates.length===0?empty('Ближайших событий нет.'):'')+'</section>'+button('Весь календарь','data-tool="calendar"');
  }
  html+=toggle('tasks','Задачи');
  if(modulesData.tasks===true){
    html+='<form class="form" id="task-form"><label>Новая задача<input name="title" maxlength="200" placeholder="Новая задача"></label>'+button('Добавить задачу','class="primary" type="submit"')+'</form><section class="panel list">'+
      [...tasksList].sort((a,b)=>Number(a.done)-Number(b.done)).map(task=>'<div class="list-row"><span class="clip-text">'+escape(task.title)+'<small class="muted">'+(task.done?'Выполнено':'В работе')+'</small></span>'+
        button(task.done?'Вернуть':'Готово','data-task-toggle="'+escape(task.id)+'"')+button('Удалить','data-task-delete="'+escape(task.id)+'"')+'</div>').join('')+(tasksList.length?'':empty('Задач пока нет.'))+'</section>';
  }
  return html;
}
async function updateWeather(force) {
  const target=$('#weather-reading',main);
  if(!target)return;
  try {
    const cache=await call('readData','weather-cache.json');
    const {reading,cache:fresh}=await readWeather({settings:modulesData,cache:isPlain(cache)?cache:{},force,
      fetchForecast:city=>call('weatherFetch',{kind:'forecast',latitude:city.latitude,longitude:city.longitude})});
    if(fresh&&sameCity(modulesData.city,(await call('readData','modules.json')).city))await call('writeData',{name:'weather-cache.json',value:fresh});
    const live=$('#weather-reading',main);
    if(!live)return;
    if(!reading){live.textContent='Выберите город.';return;}
    const when=new Date(reading.updated);
    live.textContent=formatTemperature(reading.temperature)+' · '+weatherDescription(reading.code)+'\nВетер '+Math.round(reading.wind*10)/10+' м/с\nОбновлено '+String(when.getDate()).padStart(2,'0')+'.'+String(when.getMonth()+1).padStart(2,'0')+' '+formatTime(when)+(reading.status?'\n'+reading.status:'');
  } catch(error){const live=$('#weather-reading',main);if(live)live.textContent=error.message;}
}
function bindModules() {
  const weather=$('#weather-form',main);
  if(weather)weather.onsubmit=async event=>{
    event.preventDefault();
    const status=$('#weather-status',main);
    status.textContent='Поиск…';
    try {
      weatherFound=parseCities(await call('weatherFetch',{kind:'search',name:weather.elements.city.value}));
      weatherStatus=weatherFound.length===0?'Город не найден. Уточните название.':'Выберите город:';
    } catch(error){weatherFound=[];weatherStatus=error.message;}
    render();
  };
  const tasks=$('#task-form',main);
  if(tasks)tasks.onsubmit=async event=>{
    event.preventDefault();
    try{await storeTasks(addTask(tasksList,tasks.elements.title.value));render();}catch(error){feedback(error.message);}
  };
  if($('#weather-reading',main))updateWeather(false);
}
const minute = 60000;
const repeatOptions = [
  ['none','Без повтора'], ['5','Каждые 5 минут'], ['10','Каждые 10 минут'],
  ['15','Каждые 15 минут'], ['20','Каждые 20 минут'], ['30','Каждые 30 минут'],
  ['60','Каждый час'], ['120','Каждые 2 часа'],
  ['180','Каждые 3 часа'], ['daily','Каждый день'], ['weekly','Каждую неделю'],
  ['custom','Свой интервал'],
];
function repeatLabel(reminder) {
  if(reminder.repeat==='custom')return 'Интервал: '+reminder.repeatMinutes+' мин';
  return repeatOptions.find(([key])=>key===reminder.repeat)?.[1]??'Без повтора';
}
function remindersPage() {
  const items=[...state.reminders].sort((a,b)=>Number(a.done)-Number(b.done)||a.due-b.due);
  const page=pageOf(items,'reminders',pageRows(6,4),r=>'<div class="list-row">'+glyph('bell')+'<span class="clip-text" title="'+escape(r.title)+'">'+escape(r.title)+'<small class="muted">'+date(r.due)+(r.done?' · Выполнено':r.repeat&&r.repeat!=='none'?' · '+escape(repeatLabel(r)):'')+'</small></span><div class="favorite-actions">'+iconAction('Изменить напоминание','edit','data-edit-reminder="'+escape(r.id)+'"')+(r.done?'':iconAction('Готово','save','data-done="'+escape(r.id)+'"'))+'</div></div>');
  return head('Напоминания',iconAction('Добавить напоминание','add','class="primary" id="add-reminder"'))+'<section class="panel list">'+(page.markup||empty('Добавьте напоминание, чтобы питомец показал его в нужное время.'))+'</section>'+page.bar;
}
function composer() {
  return '<form class="compose"><input aria-label="Сообщение модели" maxlength="10000" placeholder="Спросить '+escape(activePet().name)+'…" value="'+escape(draft)+'" required><button type="submit" class="primary compose-send" aria-label="Отправить" title="Отправить (Enter)"'+(busy?' disabled':'')+'><svg viewBox="0 0 18 16" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M2 8h13M9 2l6 6-6 6"/></svg></button></form>';
}
function chatStatus() {
  if(chatError)return '<p class="chat-status chat-error" role="alert">'+escape(chatError)+'</p>';
  return busy?'<p class="chat-status" role="status">Модель отвечает…</p>':'';
}
function chatFeed() {
  if (desktopSection) {
    const lineWidth=Math.max(20,Math.floor((innerWidth-88)/13));
    const linesPerPage=innerHeight<315?5:innerHeight<390?7:11;
    const chunks=state.messages.slice(-40).flatMap(m=>{
      const lines=m.content.split(/\r?\n/).flatMap(line=>{
        const units=Array.from(line);
        if(!units.length)return [''];
        const segments=[];
        for(let start=0;start<units.length;){
          const edge=Math.min(start+lineWidth,units.length);
          const space=edge<units.length?units.lastIndexOf(' ',edge):-1;
          const end=space>start+lineWidth/2?space+1:edge;
          segments.push(units.slice(start,end).join(''));
          start=end;
        }
        return segments;
      });
      const parts=[];
      for(let i=0;i<lines.length;i+=linesPerPage) parts.push({role:m.role,content:lines.slice(i,i+linesPerPage).join('\n')});
      return parts;
    });
    const page=pageOf(chunks,'chat',1,m=>'<div class="bubble '+(m.role==='user'?'user':'')+'">'+escape(m.content)+'</div>');
    return {...page,markup:'<div class="feed" aria-live="polite">'+(page.markup||'<p class="chat-empty">С чего начнём?</p>')+'</div>'};
  }
  const history=state.messages.slice(-40);
  return '<div class="feed" aria-live="polite">'+(history.map(m=>'<div class="bubble '+(m.role==='user'?'user':'')+'">'+escape(m.content)+'</div>').join('')||empty('С чего начнём?'))+(busy?empty('Модель отвечает…'):'')+(chatError?'<p role="alert">'+escape(chatError)+'</p>':'')+'</div>';
}
function desktopChat() {
  const history=chatFeed();
  return '<section class="chat-window"><header class="chat-header"><h1>'+escape('Чат с '+activePet().name)+'</h1>'+history.bar+'</header>'+history.markup+'<footer class="chat-footer">'+chatStatus()+composer()+'</footer></section>';
}
function desktopQuick() {
  const history=chatFeed();
  return head('Быстрый чат',button('Полный чат','class="subtle" data-section="chat"'))+history.markup+history.bar+chatStatus()+composer();
}
const modelProviders = [
  ['OpenAI', 'https://api.openai.com/v1'],
  ['Claude (Anthropic)', 'https://api.anthropic.com/v1'],
  ['Google Gemini', 'https://generativelanguage.googleapis.com/v1beta/openai'],
  ['DeepSeek', 'https://api.deepseek.com/v1'],
  ['OpenRouter', 'https://openrouter.ai/api/v1'],
  ['Grok (xAI)', 'https://api.x.ai/v1'],
  ['Mistral AI', 'https://api.mistral.ai/v1'],
  ['Groq', 'https://api.groq.com/openai/v1'],
  ['Kimi (Moonshot AI)', 'https://api.moonshot.ai/v1'],
  ['Together AI', 'https://api.together.ai/v1'],
  ['Cerebras', 'https://api.cerebras.ai/v1'],
  ['Ollama (локально)', 'http://localhost:11434/v1'],
  ['LM Studio (локально)', 'http://localhost:1234/v1'],
];
function modelProviderFor(url) {
  const address=url?.trim().replace(/\/+$/,'');
  return modelProviders.find(([,preset])=>preset===address)?.[1]??(address?'custom':'');
}
function modelSettings() {
  const provider=modelProviderFor(model.url);
  return `<section class="panel"><h2>Подключение LLM</h2><form id="model-form" class="form">
    <label>Провайдер<select name="provider">
      <option value="" disabled ${provider?'':'selected'}>Выберите провайдера</option>
      ${modelProviders.map(([name,url])=>`<option value="${url}" ${provider===url?'selected':''}>${name}</option>`).join('')}
      <option value="custom" ${provider==='custom'?'selected':''}>Другой провайдер</option>
    </select></label>
    <label>Базовый URL<input name="url" type="url" placeholder="http://localhost:11434/v1" value="${escape(model.url)}" required></label>
    <label>API-ключ<input name="key" type="password" autocomplete="off" placeholder="${model.hasKey?'Ключ сохранён'+(model.keyTail?' (••••'+escape(model.keyTail)+')':''):'Введите ключ, если нужен'}"></label>
    <div class="toggles"><label><input name="clearKey" type="checkbox">Удалить сохранённый ключ</label></div>
    <div class="field model-picker" data-picker-field>
      <span id="model-label">ID модели</span>
      <button class="model-trigger" type="button" id="model-picker" aria-labelledby="model-label model-choice" aria-expanded="false" aria-controls="model-options"><span id="model-choice">Выберите модель</span></button>
      <input type="hidden" name="model">
      <div class="picker-popover model-popover" id="model-options" hidden></div>
    </div>
    <label id="manual-model" hidden>ID модели вручную<input name="manualModel" disabled></label>
    <div class="actions model-actions"><button type="button" id="test-model">Проверить подключение</button><button class="primary">Сохранить</button></div>
    <p id="model-status" role="status"></p></form></section>`;
}
function settings(contentOnly = false) {
  const links=[['pets','Питомцы'],['theme','Оформление'],['model','Администрирование']];
  let content;
  if(tab==='theme') content=appearancePage();
  else if(tab==='model') content=modelSettings();
  else content=petList();
  return contentOnly?content:head('Настройки')+'<div class="tabs" role="tablist" aria-label="Настройки">'+links.map(([key,label])=>button(label,'role="tab" aria-selected="'+(tab===key)+'" data-setting="'+key+'"')).join('')+'</div>'+content;
}
const appearanceModes=[['pet','Палитра питомца'],['custom','Своя палитра'],['default','Графит']];
const colorFields=[['background','Фон'],['surface','Поверхности'],['accent','Акцент']];
const desktopSizes=[
  ['petScale','Размер питомца',60,160,100,'%'],
  ['sphereScale','Размер сфер',60,160,100,'%'],
  ['sphereSpread','Между сферами',0,100,100,'%'],
  ['sphereOffset','Отступ от питомца',0,80,10,' пкс']
];
function appearancePage() {
  const mode=state.appearanceMode==='custom'?'custom':state.themed?'pet':'default';
  const colors=state.customTheme??activeTheme();
  const font=state.font??appearanceFonts[0];
  return '<form class="form" id="appearance-form"><div class="field">Цветовая схема'+makeChoice('appearance-mode','Цветовая схема',appearanceModes,mode)+'</div>'+
    '<div class="appearance-colors"'+(mode!=='custom'?' hidden':'')+'>'+colorFields.map(([key,label])=>
      '<div class="field" data-picker-field><span>'+label+'</span><button type="button" class="color-trigger" id="appearance-'+key+'" aria-label="'+label+'" aria-expanded="false" aria-controls="appearance-'+key+'-popup"><i aria-hidden="true"></i><span>'+escape(colors[key])+'</span></button><div class="picker-popover appearance-popover color-popover" id="appearance-'+key+'-popup" hidden></div></div>').join('')+'</div>'+
    '<div class="field" data-picker-field><span>Шрифт</span><button type="button" class="choice" id="appearance-font" aria-label="Шрифт" aria-controls="appearance-font-popup" aria-expanded="false"><span>'+escape(font)+'</span></button><div class="picker-popover appearance-popover font-popover" id="appearance-font-popup" hidden></div></div>'+
    '<div class="field">Цвет новых заметок'+makeChoice('note-color-mode','Цвет новых заметок',[['theme','По теме питомца'],['auto','Автоцвет']],state.noteColorMode??'theme')+'</div>'+
    '<label class="glass-toggle"><input type="checkbox" id="window-glass"'+(state.windowGlass?' checked':'')+'>Матовое стекло</label><label class="desktop-scale"><span>Прозрачность окон</span><output>'+Number(state.windowTransparency??25)+'%</output><input type="range" id="window-transparency" min="0" max="70" value="'+Number(state.windowTransparency??25)+'" aria-label="Прозрачность окон"'+(!state.windowGlass?' disabled':'')+'></label>'+
    '<div class="desktop-scales">'+desktopSizes.map(([key,label,min,max,initial,unit])=>{
      const value=state[key]??initial;
      return '<label class="desktop-scale" for="'+key+'"><span>'+label+'</span><output for="'+key+'">'+value+unit+'</output><input type="range" id="'+key+'" min="'+min+'" max="'+max+'" step="5" value="'+value+'" aria-label="'+label+'" aria-valuetext="'+value+unit+'"></label>';
    }).join('')+'</div>'+
    '<div class="actions">'+iconAction('Сохранить','save','class="primary"','submit')+iconAction('Сбросить','reset','id="appearance-reset"')+'<p id="appearance-status" role="status"></p></div></form>';
}
function bindAppearance() {
  const form=$('#appearance-form',main);
  if(!form)return;
  let mode=state.appearanceMode==='custom'?'custom':state.themed?'pet':'default';
  let font=state.font??appearanceFonts[0];
  const colorBox=$('.appearance-colors',form);
  const colors={...(state.customTheme??activeTheme())};
  const status=$('#appearance-status',form);
  const commit=()=>{
    Object.assign(state,{appearanceMode:mode,themed:mode==='pet',font});
    if(mode==='custom')state.customTheme={...colors};
    theme();
    queueAppearanceSave(status);
  };
  bindChoice($('#appearance-mode',form),appearanceModes,mode,key=>{mode=key;colorBox.hidden=key!=='custom';commit();});
  for(const [key] of colorFields)
    bindColorPicker($('#appearance-'+key,form),colors[key],value=>{colors[key]=value;commit();});
  bindFontDropdown($('#appearance-font',form),appearanceFonts,font,value=>{font=value;commit();});
  for(const [key,,,,,unit] of desktopSizes) {
    const slider=$('#'+key,form);
    slider.addEventListener('input',()=>{
      state[key]=slider.valueAsNumber;
      slider.previousElementSibling.value=slider.value+unit;
      slider.setAttribute('aria-valuetext',slider.value+unit);
      queueAppearanceSave(status,key.startsWith('sphere'));
    });
  }
  bindChoice($('#note-color-mode',form),[['theme','По теме питомца'],['auto','Автоцвет']],state.noteColorMode??'theme',value=>{state.noteColorMode=value;queueAppearanceSave(status);});
  const glass=$('#window-glass',form), transparency=$('#window-transparency',form);
  glass.onchange=()=>{state.windowGlass=glass.checked;transparency.disabled=!glass.checked;theme();queueAppearanceSave(status);};
  transparency.oninput=()=>{state.windowTransparency=transparency.valueAsNumber;transparency.previousElementSibling.value=transparency.value+'%';queueAppearanceSave(status);};
  form.onsubmit=async event=>{event.preventDefault();clearTimeout(appearanceSaveTimer);appearanceSaveTimer=null;try{await call('save',structuredClone(state));await call('closePanel');}catch(error){status.textContent=error.message;}};
  $('#appearance-reset',form).onclick=()=>{
    Object.assign(state,{appearanceMode:'pet',themed:true,font:appearanceFonts[0],customTheme:null,noteColorMode:'theme',windowGlass:false,windowTransparency:25});
    for(const [key,,,,initial] of desktopSizes) state[key]=initial;
    render();
    queueAppearanceSave($('#appearance-status',main));
  };
}
let appearanceSaveTimer, appearanceRevision=0, appearanceStatus, previewFavoriteSpheres=false;
function queueAppearanceSave(status, preview=false) {
  ++appearanceRevision;
  appearanceStatus=status;
  previewFavoriteSpheres ||= preview;
  if(appearanceSaveTimer)return;
  appearanceSaveTimer=setTimeout(async ()=>{
    appearanceSaveTimer=null;
    const revision=appearanceRevision;
    const showSpheres=previewFavoriteSpheres;
    previewFavoriteSpheres=false;
    try {
      await call('save',structuredClone(state));
      if(showSpheres) await call('previewFavoriteSpheres');
      if(revision===appearanceRevision&&appearanceStatus?.isConnected)appearanceStatus.textContent='Оформление сохранено';
    } catch(error) {
      if(revision===appearanceRevision)feedback(error.message);
    }
  },120);
}
const imageCache = new Map();
function imageOf(url) {
  if (!imageCache.has(url)) {
    if(imageCache.size>=8) imageCache.delete(imageCache.keys().next().value);
    imageCache.set(url,new Promise((resolve,reject)=>{
      const image=new Image(); image.onload=()=>resolve(image); image.onerror=()=>reject(new Error('Не удалось прочитать кадры питомца.')); image.src=url;
    }).catch(error=>{imageCache.delete(url);throw error;}));
  }
  return imageCache.get(url);
}
function paint(canvas, image, clip, frame = 0) {
  const w=clip.frameWidth??image.width, h=clip.frameHeight??image.height, cols=clip.columns??1;
  const targetWidth=Math.max(1,Math.round(canvas.clientWidth*devicePixelRatio));
  const targetHeight=Math.max(1,Math.round(canvas.clientHeight*devicePixelRatio));
  if(canvas.width!==targetWidth) canvas.width=targetWidth;
  if(canvas.height!==targetHeight) canvas.height=targetHeight;
  const ctx=canvas.getContext('2d');
  ctx.imageSmoothingEnabled=false;
  const scale=Math.min(canvas.width/w,canvas.height/h);
  ctx.clearRect(0,0,canvas.width,canvas.height);
  ctx.drawImage(image,frame%cols*w,Math.floor(frame/cols)*h,w,h,(canvas.width-w*scale)/2,(canvas.height-h*scale)/2,w*scale,h*scale);
}
function paintClip(canvas, clip, sheets, images, frame) {
  for (let i=0;i<sheets.length;i++) {
    const count=sheets[i].frames??clip.frameCount;
    if(frame<count) {paint(canvas,images[i],clip,frame);return;}
    frame-=count;
  }
}
function draw(canvas, clip, animate = false, allowMotion = () => !paused) {
  if(!canvas || !clip) return;
  const sheets=clip.sheets??[clip];
  Promise.all((animate?sheets:sheets.slice(0,1)).map(part=>imageOf(part.file))).then(images=>{
    let lastTime, elapsed = 0, previous = -1;
    function frame(time) {
      if(!canvas.isConnected) return;
      if(animate && lastTime!==undefined && allowMotion()) elapsed+=Math.min(time-lastTime,150);
      lastTime=time;
      const index=Math.floor(elapsed*clip.fps/1000)%clip.frameCount;
      if(index!==previous || Math.round(canvas.clientWidth*devicePixelRatio)!==canvas.width || Math.round(canvas.clientHeight*devicePixelRatio)!==canvas.height) {
        paintClip(canvas,clip,sheets,images,index); previous=index;
      }
      requestAnimationFrame(frame);
    }
    requestAnimationFrame(frame);
  }).catch(error=>feedback(error.message));
}
function render() {
  theme();
  if (desktopSection) {
    if (!subpage) renderSection();
    return;
  }
  $('#nav').innerHTML=routes.slice(0,-1).map(([key,title,icon])=>button(title,'class="nav-button '+(route===key?'active':'')+'" data-go="'+key+'" aria-label="'+title+'"'+(route===key?' aria-current="page"':''),icon)).join('');
  const settingsLink=$('.settings-link');
  settingsLink.innerHTML=glyph('settings')+'<span>Настройки</span>';
  settingsLink.setAttribute('aria-label','Настройки');
  settingsLink.classList.toggle('active',route==='settings');
  const pages={home,pets:()=>head('Библиотека питомцев')+petList(),notes:notesPage,favorites:favoritesPage,reminders:remindersPage,dates:datesPage,tools:toolsPage,guide:guidePage,settings,chat:()=>head('Чат с '+activePet().name)+ '<section class="panel">'+chatFeed()+composer()+'</section>'};
  main.innerHTML=pages[route]();
  bindPetList();
  bindAppearance();
  bindModelSettings();
  bindDnd();
  bindFocus();
  bindCommands();
  bindProfiles();
  bindModules();
  bindSync();
  draw($('#active-sprite'),activePet().animations[motion],true);
  for(const feed of main.querySelectorAll('.feed')) feed.scrollTop=feed.scrollHeight;
  showNotice();
}

function renderSection() {
  const movements=desktopMotions.map((name,index)=>button(name,'class="list-row truncate" data-playback="clip" data-index="'+index+'"','play')).join('');
  const pages={
    notes:notesPage,favorites:favoritesPage,reminders:remindersPage,dates:datesPage,tools:toolsPage,guide:guidePage,
    pets:()=>head('Питомцы')+petList(),
    chat:desktopChat,
    quick:desktopQuick,
    motion:()=>head('Движения')+'<div class="motion-toolbar" role="group" aria-label="Управление воспроизведением">'+iconAction(desktopPlaybackState.paused?'Продолжить':'Пауза',desktopPlaybackState.paused?'play':'pause','class="primary" data-playback="toggle-pause"')+'<button type="button" class="motion-shuffle" role="switch" aria-checked="'+desktopPlaybackState.shuffle+'" data-playback="shuffle" title="Выключено — движения воспроизводятся по порядку"><span>Случайный порядок</span><span class="motion-switch" aria-hidden="true"></span></button></div><div class="list motion-list">'+movements+'</div>',
    manage:()=>head('Управление')+'<section class="panel toggles"><label><input type="checkbox" id="autostart" '+(autoStart?'checked':'')+'>Запускать питомца при входе в '+(isMac?'macOS':'Windows')+'</label></section>'+button('Горячие клавиши','id="manage-hotkeys"','settings')+dataFilesSection(),
    theme:()=>head('Внешний вид')+settings(true),
    model:()=>head('Модель и API')+settings(true),
    sharing:sharingPage,
  };
  main.innerHTML=settingsStrip(desktopSection)+(pages[desktopSection]??pages.quick)();
  bindPetList();
  bindAppearance();
  bindModelSettings();
  bindDnd();
  bindFocus();
  bindCommands();
  bindProfiles();
  bindModules();
  bindSync();
  showNotice();
}

async function openSection(section) {
  const revision=++sectionRevision;
  document.body.classList.add('compact');
  if(dialog.open) dialog.close();
  subpage=false;
  noteEditing=false;
  desktopSection=section;
  route=section;
  call('sectionShown',section).catch(()=>{});
  if(section==='model'||section==='theme') tab=section;
  try {
    if(section==='motion') {desktopMotions=await call('desktopMotions');desktopPlaybackState=(await call('desktopPlaybackState'))??desktopPlaybackState;}
    if(section==='dates') await loadDates();
    if(section==='guide') await loadGuide();
    toolPage=null;
    if(section==='manage') autoStart=await call('autoStart');
    if(section==='theme') appearanceFonts=(await call('appearanceFonts'))??appearanceFonts;
    if(section==='sharing') shareChannels=await call('shareChannels');
    if(revision!==sectionRevision) return;
    render();
    main.scrollTop=0;
    if(section==='quick') main.querySelector('.compose input')?.focus();
  } catch(error){feedback(error.message);}
}
// Tab strip of the "Настройки" window (macOS); on Windows the host draws it. Same order and icons as Workspace/WorkspaceSettingsTabs.cs.
const settingsTabs=[['theme','Вид','M5 18 L19 4 M11 4 H19 V12 M5 10 V18 H13'],['pets','Питомцы','M15.5 7 A3.5 3.5 0 1 1 8.5 7 A3.5 3.5 0 1 1 15.5 7 M5 16 Q5 14 7 14 H17 Q19 14 19 16 Q19 21 12 21 Q5 21 5 16 Z'],
  ['motion','Движения','M6 3 L20 12 6 21 Z'],['model','Модель','M5 5H19V19H5Z M9 9H15V15H9Z M9 2V5 M15 2V5 M9 19V22 M15 19V22 M2 9H5 M2 15H5 M19 9H22 M19 15H22'],
  ['sharing','Каналы','M10 7 H7 A5 5 0 0 0 7 17 H10 M14 7 H17 A5 5 0 0 1 17 17 H14 M8 12 H16'],['manage','Система','M4 6H20 M4 12H20 M4 18H20 M9 4V8 M15 10V14 M8 16V20'],
  ['guide','Справка','M4 5 Q4 3 6 3 H20 V18 H6 Q4 18 4 20 Q4 22 6 22 H20 M4 5 V20 M8 8 H16 M8 12 H14']];
function settingsStrip(section) {
  if(!isMac||!settingsTabs.some(([key])=>key===section))return '';
  return '<nav class="settings-tabs" aria-label="Настройки">'+settingsTabs.map(([key,title,path])=>{
    const selected=key===section;
    return '<button type="button" class="settings-tab" data-settings-tab="'+key+'" title="'+escape(title)+'" aria-label="'+escape(title)+'"'+(selected?' aria-current="page"':'')+'>'+
      '<svg viewBox="0 0 24 24" width="15" height="15" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="'+path+'"/></svg>'+(selected?'<span>'+escape(title)+'</span>':'')+'</button>';
  }).join('')+'</nav>';
}
// Import and export of settings, reminders and dates (portable files of the Windows app), see components/data-files.js.
let dataStatus='';
function dataFilesSection() {
  return '<section class="panel stack"><h2>Импорт и экспорт</h2><p class="muted">Файлы JSON того же формата, что в приложении для Windows. Импорт добавляет записи и обновляет совпадающие по ID, перед ним сохраняется резервная копия. Настройки переносятся без API-ключа, сочетания клавиш и автозапуск не переносятся. Таблицы, списки и картинки из заметок Windows на Mac сохраняются, но редактируются как обычный текст.</p>'+
    TRANSFER_KINDS.map(([kind,title])=>'<div class="between"><span>'+escape(title)+'</span><div class="actions">'+button('Экспорт','data-data-action="export" data-transfer-kind="'+kind+'" aria-label="Экспорт: '+escape(title)+'"')+
      button('Импорт','data-data-action="import" data-transfer-kind="'+kind+'" aria-label="Импорт: '+escape(title)+'"')+'</div></div>').join('')+
    '<p class="muted" id="data-status" role="status">'+escape(dataStatus)+'</p></section>';
}
async function exportData(kind) {
  let data;
  if(kind==='notes')data=await call('notesExport');
  else if(kind==='settings'){const [model,channels]=await Promise.all([call('getModel'),call('shareChannels')]);data=settingsData(state,model,channels);}
  else if(kind==='reminders')data=structuredClone(state.reminders);
  else {const list=await call('readData','dates.json');data=Array.isArray(list)?list:[];}
  const saved=await call('dataSave',{name:transferFileName(kind),text:JSON.stringify(createPackage(kind,data),null,2)});
  return saved?'Сохранено: '+saved:'';
}
async function importData(kind) {
  const text=await call('dataOpen');
  if(text===null||text===undefined)return '';
  const pack=readPackage(kind,text);
  if(kind==='notes'){
    await call('dataBackup',{value:{notes:await call('notesExport')}});
    await call('notesApply',{notes:pack.data,replace:false});
    return 'Импортировано записей: '+pack.data.length+'.';
  }
  if(kind==='reminders'){
    await call('dataBackup',{value:{reminders:state.reminders}});
    const merged=mergeById(state.reminders,pack.data),before=state.reminders;
    state.reminders=merged.items;
    try{await call('save',structuredClone(state));}catch(error){state.reminders=before;throw error;}
    return 'Импортировано записей: '+merged.count+'.';
  }
  if(kind==='dates'){
    const current=await call('readData','dates.json'),list=Array.isArray(current)?current:[];
    await call('dataBackup',{value:{dates:list}});
    const merged=mergeById(list,pack.data);
    validateDates(merged.items);
    await call('writeData',{name:'dates.json',value:merged.items});
    datesList=merged.items;
    return 'Импортировано записей: '+merged.count+'.';
  }
  const [model,channels,fonts]=await Promise.all([call('getModel'),call('shareChannels'),call('appearanceFonts')]);
  const plan=settingsPlan(pack.data,{petIds:pets.map(pet=>pet.id),fonts:Array.isArray(fonts)?fonts:[]});
  await call('dataBackup',{value:{settings:settingsData(state,model,channels)}});
  const before=state;
  state={...state,...plan.patch};
  try{await call('save',structuredClone(state));}catch(error){state=before;throw error;}
  if(plan.model)await call('importModel',plan.model);
  if(plan.channels)await call('saveShareChannels',plan.channels);
  return 'Настройки импортированы и применены.'+(plan.skipped.length?' Пропущено: '+plan.skipped.join(', ')+'.':'');
}
async function dataAction(action,kind) {
  const show=text=>{dataStatus=text;const target=$('#data-status',main);if(target)target.textContent=text;};
  try {
    show(action==='export'?await exportData(kind):await importData(kind));
    if(action==='import'&&kind==='settings')render();
  } catch(error){show(error.message);feedback(error.message);}
}
function sharingPage() {
  const page=pageOf(shareChannels,'sharing',pageRows(6,4),(channel,index)=>button(channel.name,
    'class="list-row truncate" data-share-index="'+shareChannels.indexOf(channel)+'"','link'));
  return head('Каналы отправки',button('Добавить','class="primary" id="add-share-channel"'))+
    '<div class="list">'+(page.markup||empty('Добавьте канал для отправки заметок.'))+'</div>'+page.bar;
}
function shortcutName(shortcut) {
  if(!shortcut?.key)return '';
  const labels=[[2,'Ctrl'],[1,isMac?'Option':'Alt'],[4,'Shift'],[8,isMac?'Command':'Win']];
  const key=shortcut.key>=112?'F'+(shortcut.key-111):String.fromCharCode(shortcut.key);
  return [...labels.filter(([flag])=>shortcut.modifiers&flag).map(([,label])=>label),key].join(' + ');
}
async function openHotkeys() {
  hotkeys=await call('hotkeys');
  const view=openDialog('Горячие клавиши','<div class="list" id="hotkey-list"></div><p id="hotkey-status" role="status"></p>');
  const list=$('#hotkey-list',view), status=$('#hotkey-status',view);
  pageNumbers.set('hotkeys',0);
  function drawHotkeys() {
    const page=pageOf(hotkeys.sections,'hotkeys',pageRows(7,5),item=>'<div class="hotkey-row between"><span>'+escape(item.title)+'</span>'+button(shortcutName(hotkeys.bindings[item.action])||'Назначить','type="button" data-bind-key="'+item.action+'"')+'</div>');
    list.innerHTML=page.markup+page.bar;
  }
  list.onclick=event=>{
    const pager=event.target.closest('[data-page-key]');
    if(pager){event.stopPropagation();pageNumbers.set('hotkeys',Number(pager.dataset.page));drawHotkeys();return;}
    const target=event.target.closest('[data-bind-key]');
    if(!target)return;
    if($('.hotkey-capture',list)){
      drawHotkeys();
      $('[data-bind-key="'+target.dataset.bindKey+'"]',list)?.click();
      return;
    }
    const section=target.dataset.bindKey;
    const row=target.parentElement;
    target.hidden=true;
    const capture=document.createElement('input');
    capture.className='hotkey-capture';capture.placeholder='Нажмите сочетание';
    capture.setAttribute('aria-label','Новое сочетание для '+row.firstElementChild.textContent);
    capture.readOnly=true;
    const clear=document.createElement('button');
    clear.type='button';clear.textContent='Снять';
    row.append(capture,clear);
    capture.focus();
    async function assign(modifiers,key) {
      clear.disabled=true;capture.disabled=true;
      try {
        await call('setHotkey',{section,modifiers,key});
        if(key)hotkeys.bindings[section]={modifiers,key};
        else delete hotkeys.bindings[section];
        status.textContent='Сочетание сохранено';
        drawHotkeys();
        $('[data-bind-key="'+section+'"]',list)?.focus();
      } catch(error){status.textContent=error.message;clear.disabled=false;capture.disabled=false;capture.focus();}
    }
    clear.onclick=()=>assign(0,0);
    capture.onkeydown=e=>{
      if(e.key==='Tab')return;
      e.preventDefault();
      e.stopPropagation();
      if(e.key==='Escape'){drawHotkeys();$('[data-bind-key="'+section+'"]',list)?.focus();return;}
      const code=e.code;
      const key=/^Key[A-Z]$/.test(code)?code.charCodeAt(3):/^Digit\d$/.test(code)?code.charCodeAt(5):/^F\d{1,2}$/.test(code)?111+Number(code.slice(1)):0;
      if(!key)return;
      const modifiers=(e.altKey?1:0)+(e.ctrlKey?2:0)+(e.shiftKey?4:0)+(e.metaKey?8:0);
      if(!modifiers){status.textContent=isMac?'Добавьте Ctrl, Option, Shift или Command.':'Добавьте Ctrl, Alt, Shift или Win.';return;}
      assign(modifiers,key);
    };
  };
  drawHotkeys();
}
function editShareChannel(index) {
  const existing=shareChannels[index];
  const view=openDialog(existing?'Изменить канал':'Добавить канал',
    '<form id="share-channel-form" class="form"><label>Название<input name="name" required maxlength="40" value="'+escape(existing?.name)+'"></label><label>Ссылка для отправки<input name="template" required maxlength="1800" value="'+escape(existing?.template)+'"></label><p>Укажите ссылку HTTPS или mailto с параметром <code>{text}</code>. Для темы письма используйте <code>{title}</code>.</p><p id="share-channel-error" role="alert"></p><div class="actions"><button class="primary">Сохранить</button>'+(existing?button('Удалить','type="button" id="remove-share-channel"'):'')+'</div></form>');
  const form=$('#share-channel-form',view);
  async function update(next) {
    const controls=[...form.querySelectorAll('button')];
    for(const control of controls)control.disabled=true;
    try {await call('saveShareChannels',next);shareChannels=next;closeView();}
    catch(error){$('#share-channel-error',form).textContent=error.message;for(const control of controls)control.disabled=false;}
  }
  form.onsubmit=event=>{
    event.preventDefault();
    const next=[...shareChannels];
    next[index]={name:form.elements.name.value.trim(),template:form.elements.template.value.trim()};
    update(next);
  };
  $('#remove-share-channel',form)?.addEventListener('click',()=>update(shareChannels.filter((_,i)=>i!==index)));
}
function openDialog(title, content, iconBack=false) {
  if (desktopSection) {
    subpage=true;
    main.innerHTML=head(title,iconAction('Назад','back','data-close'))+content;
    return main;
  }
  if(dialog.open) dialog.close();
  dialog.innerHTML='<div class="page-head"><h2 id="dialog-title">'+escape(title)+'</h2>'+(iconBack?iconAction('Закрыть','cancel','data-close'):button('Закрыть','class="subtle" data-close'))+'</div>'+content;
  dialog.showModal();
  return dialog;
}
function closeView() {
  if(dialog.open) dialog.close();
  subpage=false;
  render();
}
function makeChoice(id, label, options, value) {
  return '<button type="button" class="choice" id="'+id+'" aria-label="'+escape(label)+'" data-label="'+escape(label)+'" aria-expanded="false"><span>'+escape(options.find(([key])=>key===value)?.[1])+'</span></button>';
}
function bindChoice(control, options, initial, change) {
  let value=initial;
  control.onclick=()=>choicePage(control,area=>{
    const size=innerHeight<290?4:innerHeight<380?8:12;
    const pageKey=control.id+'-choices';
    pageNumbers.set(pageKey,Math.floor(Math.max(0,options.findIndex(([key])=>key===value))/size));
    function renderOptions(){
      const page=pageOf(options.map(([key,label],index)=>({key,label,index})),pageKey,size,({key,label,index})=>'<button type="button" data-option="'+index+'" aria-pressed="'+(key===value)+'"><span>'+escape(label)+'</span>'+(key===value?'<span aria-hidden="true">✓</span>':'')+'</button>');
      area.innerHTML='<div class="choices">'+page.markup+'</div>'+page.bar;
    }
    renderOptions();
    area.onclick=event=>{
      const pager=event.target.closest('[data-page]');
      if(pager){event.stopPropagation();pageNumbers.set(pageKey,Number(pager.dataset.page));renderOptions();area.querySelector('[data-option]')?.focus();return;}
      const choice=event.target.closest('[data-option]');
      if(!choice)return;
      const [key,label]=options[Number(choice.dataset.option)];
      value=key;
      control.firstElementChild.textContent=label;
      area.parentElement.querySelector('[data-choice-back]').click();
      change(key);
    };
  });
}
function choicePage(control, content) {
  const host=control.closest('main, dialog');
  const nodes=[...host.children].filter(element=>!element.hidden);
  for(const element of nodes)element.hidden=true;
  control.setAttribute('aria-expanded','true');
  const page=document.createElement('section');
  page.className='choice-page';
  page.innerHTML='<header class="page-head"><h2>'+escape(control.dataset.label)+'</h2>'+iconAction('Назад','back','data-choice-back')+'</header><div></div>';
  const area=page.lastElementChild;
  const back=$('[data-choice-back]',page);
  const close=()=>{page.remove();for(const element of nodes)element.hidden=false;control.setAttribute('aria-expanded','false');control.focus();};
  back.onclick=close;
  host.append(page);
  content(area,close);
  if(!area.contains(document.activeElement)) (area.querySelector('[aria-pressed="true"]')??back).focus();
  return page;
}
function selectPet(p, useTheme=true) {
  state.active=p.id;
  state.appearanceMode=useTheme?'pet':'default';state.themed=useTheme;
  motion=0;hidden=false;save();render();
}
async function importPet() {
  const p=await call('selectPet');
  if(!p) return;
  const motions=p.animations.map((clip,index)=>[index,clip.name]);
  const themes=[['pet',p.theme.name],['default','Графит']];
  const dialog=openDialog('Импорт питомца','<div class="split import-layout"><section class="panel import-preview"><canvas class="sprite" aria-label="'+escape(p.name)+'"></canvas></section><section class="stack"><h2 title="'+escape(p.description)+'">'+escape(p.name)+'</h2><div class="field">Анимация'+makeChoice('preview-motion','Анимация',motions,0)+'</div><div class="frames"></div><div class="field">Оформление'+makeChoice('preview-theme','Оформление',themes,'pet')+'</div><button class="primary" id="install">Загрузить</button></section></div>');
  const scene=$('.import-preview',dialog);
  const frames=$('.frames',dialog);
  let motionIndex=0, useTheme=true;
  let previewRevision=0;
  function preview() {
    const revision=++previewRevision;
    const clip=p.animations[motionIndex];
    const canvas=scene.querySelector('canvas').cloneNode();
    scene.replaceChildren(canvas); draw(canvas,clip,true);
    const samples=Math.min(clip.frameCount,4);
    frames.innerHTML='<canvas width="65" height="65" style="width:65px;height:65px"></canvas>'.repeat(samples);
    const sheets=clip.sheets??[clip];
    Promise.all(sheets.map(part=>imageOf(part.file))).then(images=>{
      if (revision!==previewRevision || !frames.isConnected) return;
      Array.from(frames.children).forEach((c,i)=>paintClip(c,clip,sheets,images,Math.floor(i*clip.frameCount/samples)));
    }).catch(error=>feedback(error.message));
  }
  bindChoice($('#preview-motion',dialog),motions,0,key=>{motionIndex=key;preview();});
  bindChoice($('#preview-theme',dialog),themes,'pet',key=>{useTheme=key==='pet';tint();});
  function tint() {const colors=useTheme?p.theme:defaultTheme;scene.style.background=colors.background;scene.style.borderColor=colors.accent;}
  tint(); preview();
  $('#install',dialog).onclick=async event=>{
    const control=event.currentTarget;control.disabled=true;
    try {const installed=await call('installPet',p.token);pets=[...pets,installed];closeView();selectPet(installed,useTheme);go('pets');}
    catch(error){feedback(error.message);control.disabled=false;}
  };
}
function fillIconPicker(picker, icon, select, allowAutomatic=false) {
  const categories=[['','Все категории'],...groups.map(g=>[g.name,g.name])];
  picker.innerHTML='<div class="stack"><div class="icon-filters"><input type="text" placeholder="Поиск значков" aria-label="Поиск значков" id="icon-search">'+makeChoice('icon-group','Категория',categories,'')+'</div><div class="between"><small class="muted" id="icon-count" aria-live="polite"></small>'+(allowAutomatic?button('Значок сайта','type="button" id="auto-icon"'+(!icon?' aria-pressed="true"':''),'globe'):'')+'</div><div class="chooser icon-library"></div></div>';
  const search=$('#icon-search',picker), grid=$('.chooser',picker);
  let category='';
  function update() {
    const query=search.value.trim().toLowerCase();
    const found=groups.filter(g=>!category||g.name===category).flatMap(g=>g.icons).filter(i=>(i.label+' '+i.id).toLowerCase().includes(query));
    $('#icon-count',picker).textContent=found.length+' из '+glyphs.size;
    grid.innerHTML=found.map(i=>'<button type="button" data-glyph="'+i.id+'" aria-pressed="'+(i.id===icon)+'" title="'+escape(i.label)+'"><span class="sphere" aria-hidden="true">'+i.svg+'</span><span>'+escape(i.label)+'</span></button>').join('');
    grid.scrollTop=0;
  }
  search.oninput=update;
  bindChoice($('#icon-group',picker),categories,'',key=>{category=key;update();});
  $('#auto-icon',picker)?.addEventListener('click',()=>select(''));
  grid.onclick=event=>{const item=event.target.closest('[data-glyph]');if(item)select(item.dataset.glyph);};
  update();
  search.focus();
}
function openFavorite(existing) {
  let icon=existing?.icon ?? (kind==='site'?'globe':'cpu');
  let automatic=kind==='site';
  const dialog=openDialog(existing?'Изменить избранное':'Добавить в избранное','<div id="favorite-fields"><form class="form" id="favorite-form"><label>Название<input name="title" required maxlength="80" value="'+escape(existing?.title)+'"></label><label>'+(kind==='site'?'Адрес сайта':'Файл приложения')+'<input name="target" '+(kind==='site'?'type="url"':'readonly')+' required value="'+escape(existing?.target)+'"></label>'+(kind==='app'?'<button type="button" id="choose-app">Выбрать приложение</button>':'')+'<div class="actions"><span class="sphere" id="chosen-icon">'+glyph(icon)+'</span><button type="button" id="choose-icon">Библиотека значков</button></div><div class="actions"><button class="primary">Сохранить</button>'+(existing?'<button type="button" id="remove-favorite">Удалить</button>':'')+'</div></form></div><div id="icon-picker" hidden></div>');
  const form=$('#favorite-form',dialog);
  const target=form.elements.target;
  if(kind==='site')$('#choose-icon',dialog).parentElement.insertAdjacentHTML('beforeend',monoOption);
  const preview=siteIconStyle(target,(key,mono)=>$('#chosen-icon',dialog).innerHTML=favoriteGlyph(key,icon,mono),'',()=>automatic,form.elements.monochrome,false);
  $('#choose-app',dialog)?.addEventListener('click',async()=>{
    try {const path=await call('pickApp'); if(path) target.value=path;}
    catch(error){feedback(error.message);}
  });
  $('#choose-icon',dialog).onclick=()=>{
    const picker=$('#icon-picker',dialog);
    const fields=$('#favorite-fields',dialog);
    fields.hidden=true;
    picker.hidden=false;
    const heading=$('.page-head h1, .page-head h2',dialog);
    const label=heading.textContent;
    heading.textContent='Значки';
    const backButton=$('[data-close]',dialog);
    const backLabel=backButton.textContent;
    backButton.innerHTML='<span>К форме</span>';
    function back(){heading.textContent=label;backButton.innerHTML='<span>'+escape(backLabel)+'</span>';backButton.onclick=null;picker.hidden=true;fields.hidden=false;$('#choose-icon',dialog).focus();}
    backButton.onclick=event=>{event.stopPropagation();back();};
    fillIconPicker(picker,automatic?'':icon,key=>{automatic=!key;icon=key||'globe';preview.update();back();},kind==='site');
  };
  form.onsubmit=async event=>{
    event.preventDefault();
    const title=form.elements.title.value.trim();
    const value=target.value.trim();
    if(!title||!value){feedback('Заполните название и адрес.');return;}
    if(kind==='site'&&!/^https?:\/\//i.test(value)){feedback('Введите адрес HTTP или HTTPS.');return;}
    const submit=$('button.primary',form);
    submit.disabled=true;
    const iconStyle=await preview.value();
    if(!form.isConnected)return;
    submit.disabled=false;
    if(target.value.trim()!==value||form.elements.title.value.trim()!==title)return;
    const item={id:existing?.id??id(),kind,title,target:value,icon,...iconStyle,iconSource:automatic?'site':'library'};
    if(existing) Object.assign(existing,item); else state.favorites.push(item);
    save();closeView();
  };
  $('#remove-favorite',dialog)?.addEventListener('click',()=>{state.favorites=state.favorites.filter(f=>f.id!==existing.id);save();closeView();});
}
function openReminder(existing) {
  const template=existing&&!existing.id?existing:null;
  if(template)existing=undefined;
  const initial=new Date(existing?.due??template?.due??Date.now()+600000);
  let repeat=existing?.repeat??'none';
  let day=initial;
  let hours=initial.getHours(), minutes=initial.getMinutes();
  const dialog=openDialog(existing?'Изменить напоминание':'Новое напоминание','<form class="form" id="reminder-form"><label>Название<input name="title" maxlength="120" required value="'+escape(existing?.title)+'"></label><div class="icon-filters">'+pickerField('reminder-day','Дата',formatDate(initial),'date')+pickerField('reminder-time','Время',formatTime(initial),'time')+'</div><div class="icon-filters"><div class="field">Частота повтора'+makeChoice('reminder-repeat','Частота повтора',repeatOptions,repeat)+'</div><label id="custom-repeat"'+(repeat==='custom'?'':' hidden')+'>Интервал в минутах<input name="repeatMinutes" inputmode="numeric" pattern="[0-9]+" value="'+escape(existing?.repeatMinutes??10)+'"></label></div><div class="actions">'+iconAction('Сохранить','save','class="primary"','submit')+(existing?iconAction('Удалить напоминание','remove','id="remove-reminder"'):'')+'</div></form>',true);
  const form=$('#reminder-form',dialog);
  const custom=$('#custom-repeat',form);
  const interval=form.elements.repeatMinutes;
  function syncRepeat() {
    custom.hidden=repeat!=='custom';
    interval.disabled=custom.hidden;
    interval.required=!custom.hidden;
  }
  bindChoice($('#reminder-repeat',form),repeatOptions,repeat,key=>{repeat=key;syncRepeat();if(key==='custom')interval.focus();});
  syncRepeat();
  bindDatePicker($('#reminder-day',form),initial,value=>{day=value;});
  bindTimePicker($('#reminder-time',form),initial,(h,m)=>{hours=h;minutes=m;});
  form.onsubmit=event=>{
    event.preventDefault();
    const title=form.elements.title.value.trim();
    if(!title){feedback('Укажите название напоминания.');return;}
    const scheduled=new Date(day.getFullYear(),day.getMonth(),day.getDate(),hours,minutes);
    if(scheduled.getHours()!==hours||scheduled.getMinutes()!==minutes){feedback('Это время недоступно в текущем часовом поясе.');return;}
    const due=scheduled.getTime();
    const repeatMinutes=Number(interval.value);
    if(repeat==='custom'&&(!Number.isSafeInteger(repeatMinutes)||repeatMinutes<1||!Number.isFinite(new Date(due+repeatMinutes*minute).getTime()))){
      feedback('Укажите допустимый интервал целым числом минут.');interval.focus();return;
    }
    const item={id:existing?.id??id(),title,due,repeat,done:false};
    if(repeat==='custom')item.repeatMinutes=repeatMinutes;
    if(existing) {
      Object.assign(existing,item);
      delete existing.scheduled;
      if(repeat!=='custom')delete existing.repeatMinutes;
    } else state.reminders.push(item);
    dismissed.delete(item.id);save();closeView();
  };
  $('#remove-reminder',dialog)?.addEventListener('click',()=>{state.reminders=state.reminders.filter(r=>r.id!==existing.id);save();closeView();});
}
function done(key, dismiss=false) {
  const reminder=state.reminders.find(r=>r.id===key);
  if(!reminder) return;
  const next=nextOccurrence(reminder,Date.now());
  if(next===null&&dismiss){dismissed.add(key);showNotice();return;}
  if(next===null)reminder.done=true;
  else {
    reminder.due=next;
    delete reminder.scheduled;
  }
  save();render();
}
let notifyPrefs={}, prefsLoadedAt=0, snoozeOpen=false, soundedFor=null;
function refreshNotifyPrefs() {
  if(Date.now()-prefsLoadedAt<10000)return;
  prefsLoadedAt=Date.now();
  call('readData','notification-settings.json').then(value=>{notifyPrefs=value&&!Array.isArray(value)?value:{};}).catch(()=>{});
}
function showNotice() {
  refreshNotifyPrefs();
  const r=isQuiet(notifyPrefs)?null:dueReminder(state.reminders,Date.now(),dismissed);
  if(!r)snoozeOpen=false;
  const key=r?r.id+(snoozeOpen?':menu':''):null;
  if(key===noticeId) return;
  const previous=noticeId?.split(':')[0]??null;
  noticeId=key;
  if(r&&previous!==r.id&&soundedFor!==r.id){
    soundedFor=r.id;
    if(soundOn(notifyPrefs))call('notifySound').catch(()=>{});
  }
  $('#notice').innerHTML=r?'<section class="panel stack"><div class="between"><span class="muted">Напоминание</span>'+iconAction('Закрыть','cancel','data-dismiss="'+escape(r.id)+'"')+'</div><h2>'+escape(r.title)+'</h2><p>'+date(r.due)+'</p><div class="actions">'+iconAction('Готово','save','class="primary" data-done="'+escape(r.id)+'"')+iconAction('Отложить','snooze','data-snooze-menu="'+escape(r.id)+'" aria-expanded="'+snoozeOpen+'"')+'</div>'+(snoozeOpen?'<div class="list snooze-list">'+SNOOZE_CHOICES.map(([command,label])=>button(label,'class="list-row" data-snooze="'+escape(r.id)+'" data-command="'+command+'"')).join('')+'</div>':'')+'</section>':'';
}
async function send(form) {
  if (busy) return;
  const value=form.querySelector('input').value.trim();
  if(!value) return;
  if(route==='home') quick=true;
  draft='';chatError='';busy=true;pageNumbers.delete('chat');render();
  try {await call('chat',value);}
  catch(error){chatError=error.message;}
  finally{busy=false;pageNumbers.delete('chat');render();}
}
function modelValues(form) {
  const {url,key,model,manualModel,clearKey}=Object.fromEntries(new FormData(form));
  return {url,key,model:manualModel?.trim()??model,clearKey:clearKey!==undefined};
}
function bindModelSettings() {
  const form=$('#model-form',main);
  if(!form)return;
  const {url,key,provider,clearKey,model:selection,manualModel}=form.elements;
  const manualLabel=$('#manual-model',form),control=$('#model-picker',form),choice=$('#model-choice',form);
  let address=url.value.trim();
  function choose(id='',manual=false) {
    selection.value=id;
    choice.textContent=manual?'Указать ID вручную':id||'Выберите модель';
    manualLabel.hidden=!manual;
    manualModel.disabled=!manual;
    manualModel.required=manual;
  }
  function changeAddress() {
    const next=url.value.trim();
    if(next===address)return;
    if(address)key.value='';
    address=next;
    clearKey.checked=false;
    key.placeholder=address===model.url&&model.hasKey?'Ключ сохранён'+(model.keyTail?' (••••'+model.keyTail+')':''):'Введите ключ, если нужен';
    manualModel.value='';
    choose();
    $('#model-status',form).textContent='';
  }
  provider.addEventListener('change',()=>{
    if(provider.value==='custom') {url.focus();return;}
    if(modelProviderFor(address)!==provider.value)url.value=provider.value;
    changeAddress();
  });
  url.addEventListener('input',()=>{changeAddress();provider.value=modelProviderFor(address);});
  choose(model.model);
  // Checking a new provider should not fail before its credentials are tested
  // merely because the model catalog has not been opened yet.
  form.ensureModel=async()=>{
    const credentials=modelValues(form);
    if(credentials.model)return;
    const result=await call('listModels',{url:credentials.url,key:credentials.key,clearKey:credentials.clearKey});
    const latest=modelValues(form);
    if(!form.isConnected||latest.url!==credentials.url||latest.key!==credentials.key||latest.clearKey!==credentials.clearKey)
      throw new Error('Параметры изменились. Нажмите «Проверить подключение» ещё раз.');
    const ids=(result.models??[]).filter(id=>typeof id==='string'&&id.trim());
    if(!ids.length){
      choose('',true);manualModel.focus();
      throw new Error('Сервер не вернул доступные модели. Укажите ID модели вручную.');
    }
    if(result.url){
      url.value=address=result.url;provider.value=modelProviderFor(address);
      if(!credentials.key&&credentials.url===model.url&&model.hasKey&&!credentials.clearKey)
        throw new Error('Уточнён адрес API. Введите ключ для этого URL перед проверкой.');
    }
    choose(ids.includes(model.model)?model.model:ids[0]);
  };
  control.onclick=()=>openPicker(control,async(panel,close)=>{
    panel.innerHTML='<input aria-label="Поиск модели" placeholder="Найти модель"><p role="status"></p><div class="model-options" role="group" aria-label="Доступные модели"></div><button type="button" class="model-option">Указать ID вручную</button>';
    const search=$('input',panel),status=$('[role="status"]',panel),list=$('.model-options',panel);
    const manual=panel.lastElementChild;
    let ids=[];
    function draw() {
      const query=search.value.trim().toLocaleLowerCase();
      const matches=ids.filter(id=>id.toLocaleLowerCase().includes(query));
      list.replaceChildren(...matches.map(id=>{
        const option=document.createElement('button');
        option.type='button';
        option.className='model-option';
        option.textContent=id;
        option.title=id;
        option.setAttribute('aria-pressed',String(selection.value===id&&manualModel.disabled));
        option.onclick=()=>{choose(id);close();};
        return option;
      }));
      if(ids.length) status.textContent=matches.length?'':'Модели не найдены.';
    }
    manual.onclick=()=>{choose('',true);close(false);manualModel.focus();};
    search.oninput=draw;
    panel.onkeydown=event=>{
      if(event.target===search&&event.key==='Enter')event.preventDefault();
      if(!['ArrowDown','ArrowUp'].includes(event.key))return;
      const buttons=Array.from(panel.querySelectorAll('button'));
      const index=buttons.indexOf(document.activeElement)+(event.key==='ArrowDown'?1:-1);
      event.preventDefault();
      (buttons[index]??search).focus();
    };
    search.focus({preventScroll:true});
    if(!address||!url.validity.valid||!/^https?:\/\//i.test(address)){
      status.textContent='Укажите базовый URL для загрузки моделей.';
      return;
    }
    status.textContent='Загрузка списка моделей…';
    const credentials=modelValues(form);
    try {
      const result=await call('listModels',{url:credentials.url,key:credentials.key,clearKey:credentials.clearKey});
      if(!status.isConnected||address!==credentials.url.trim())return;
      if(result.url) {
        url.value=address=result.url;
        provider.value=modelProviderFor(address);
        const needsKey=!key.value&&credentials.url===model.url&&model.hasKey&&!credentials.clearKey;
        if(needsKey) $('#model-status',form).textContent='Уточнён адрес API. Введите ключ для этого URL перед сохранением.';
        key.placeholder='Введите ключ, если нужен';
      }
      ids=result.models;
      status.textContent=ids.length?'':'Сервер не вернул модели.';
      draw();
    } catch(error) {
      if(status.isConnected)status.textContent=error.message;
    }
  },true);
}
document.addEventListener('submit',event=>{
  const form=event.target;
  if(form.matches('.compose')){event.preventDefault();send(form);}
  if(form.id==='model-form'){
    event.preventDefault();
    const status=$('#model-status',form);
    call('saveModel',modelValues(form)).then(()=>call('getModel')).then(value=>{model=value;form.elements.key.value='';form.elements.clearKey.checked=false;form.elements.key.placeholder=model.hasKey?'Ключ сохранён':'Введите ключ, если нужен';status.textContent='Настройки сохранены';return call('closePanel');}).catch(error=>{status.textContent=error.message;});
  }
});
document.addEventListener('input',event=>{
  const input=event.target;
  if(input.closest('.compose')) draft=input.value;
  if(input.id==='note-title'||input.id==='note-body'){
    const note=state.notes.find(n=>n.id===currentNote);
    note[input.id==='note-title'?'title':'body']=input.value;
    if(input.id==='note-title') {const label=$('[data-note-open="'+note.id+'"] span');if(label) label.textContent=input.value||'Без названия';}
    clearTimeout(saveTimer);saveTimer=setTimeout(save,230);
  }
  if(input.id==='note-search') {
    const caret=input.selectionStart;
    window.noteQuery=input.value;pageNumbers.delete('notes');render();
    const search=$('#note-search');search.focus();search.setSelectionRange(caret,caret);
  }
  if(input.id==='calendar-date'&&input.value){const [y,m,d]=input.value.split('-').map(Number);calDay=new Date(y,m-1,d);render();return;}
  if(input.dataset.module){storeModules({...modulesData,[input.dataset.module]:input.checked}).then(()=>{if(input.dataset.module==='weather')weatherFound=[];render();}).catch(error=>feedback(error.message));return;}
  if(input.id==='theme-toggle'){state.themed=input.checked;state.appearanceMode=input.checked?'pet':'default';save();render();}
  if(input.id==='autostart')call('setAutoStart',input.checked).then(()=>{autoStart=input.checked;}).catch(error=>{input.checked=autoStart;feedback(error.message);});
});
document.addEventListener('click',async event=>{
  const b=event.target.closest('button');
  if(!b) return;
  const d=b.dataset;
  try {
    if(d.playback){desktopPlaybackState=(await call('desktopPlayback',{command:d.playback,index:Number(d.index??0)}))??desktopPlaybackState;if(desktopSection==='motion'){const scroll=main.scrollTop;renderSection();main.scrollTop=scroll;main.querySelector('[data-playback="'+d.playback+'"]')?.focus();}return;}
    if(d.section){await call('openSection',d.section);return;}
    if(d.pageKey){
      pageNumbers.set(d.pageKey,Number(d.page));render();
      if(d.pageKey==='chat'){
        const direction=b.getAttribute('aria-label');
        const pager=$('.pager',main);
        (pager?.querySelector('button[aria-label="'+direction+'"]:enabled')??pager?.querySelector('button:enabled'))?.focus();
      }
      return;
    }
    if('close' in d){closeView();return;}
    if(d.go==='quick'){quick=true;menu=false;render();$('.quick input')?.focus();return;}
    if(d.go){go(d.go);return;}
    if(d.setting){go('settings',d.setting);return;}
    if(d.pet!==undefined){selectPet(pets[Number(d.pet)]);$('#pet-select',main)?.focus();return;}
    if(d.shareIndex!==undefined){editShareChannel(Number(d.shareIndex));return;}
    if(d.kind){kind=d.kind;render();return;}
    if(d.noteOpen){currentNote=d.noteOpen;noteEditing=true;go('notes');return;}
    if(d.open){const item=state.favorites.find(x=>x.id===d.open);await call('open',{kind:item.kind,target:item.target});return;}
    if(d.done){done(d.done);return;}
    if(d.dismiss){done(d.dismiss,true);return;}
    if(d.snoozeMenu){snoozeOpen=!snoozeOpen;showNotice();return;}
    if(d.snooze){const r=state.reminders.find(x=>x.id===d.snooze);if(r){applyAction(r,d.command??'snooze:10',Date.now());snoozeOpen=false;noticeId=null;dismissed.delete(r.id);save();render();}return;}
    if(d.editFavorite){editFavoriteRow(b.closest('.favorite-row'),state.favorites.find(x=>x.id===d.editFavorite));return;}
    if(d.guideChapter!==undefined){document.getElementById('guide-'+d.guideChapter)?.scrollIntoView({behavior:matchMedia('(prefers-reduced-motion: reduce)').matches?'auto':'smooth',block:'start'});return;}
    if(Object.keys(d).some(key=>key.startsWith('profile'))){await profileAction(d,b);return;}
    if(d.weatherCity!==undefined){const city=weatherFound[Number(d.weatherCity)];if(city){await storeModules({...modulesData,city});weatherFound=[];weatherStatus='';render();}return;}
    if(d.taskToggle!==undefined){await storeTasks(toggleTask(tasksList,d.taskToggle));render();return;}
    if(d.taskDelete!==undefined){await storeTasks(deleteTask(tasksList,d.taskDelete));render();return;}
    if('openMeteo' in d){await call('open',{kind:'site',target:'https://open-meteo.com/'});return;}
    if(d.weatherRefresh!==undefined||b.id==='weather-refresh'){await updateWeather(true);return;}
    if(d.settingsTab){call('settingsTab',d.settingsTab).catch(()=>{});await openSection(d.settingsTab);return;}
    if(d.dataAction){await dataAction(d.dataAction,d.transferKind);return;}
    if(d.tool!==undefined){await openTool(d.tool);return;}
    if(d.calMode){calMode=d.calMode;render();return;}
    if('calToday' in d){calDay=new Date();calMode='day';render();return;}
    if(d.calStep){calDay=shiftDay(calDay,calMode,Number(d.calStep));render();return;}
    if(d.editDate){openDate(datesList.find(x=>x.id===d.editDate));return;}
    if(d.editReminder){openReminder(state.reminders.find(x=>x.id===d.editReminder));return;}
    switch (b.id) {
      case 'import-pet': await importPet();break;
      case 'manage-hotkeys': await openHotkeys();break;
      case 'add-share-channel':editShareChannel(shareChannels.length);break;
      case 'add-favorite':openFavorite();break;
      case 'add-reminder':openReminder();break;
      case 'add-date':openDate();break;
      case 'calendar-add-reminder':openReminder({due:new Date(calDay.getFullYear(),calDay.getMonth(),calDay.getDate(),9).getTime()});break;
      case 'focus-toggle':await storeFocus(focusState.running?pauseFocus(focusState,Date.now()):startFocus(focusState,Date.now()));render();break;
      case 'focus-reset':await storeFocus(resetFocus(focusState));render();break;
      case 'import-dates':openDateImport();break;
      case 'add-note': {
        const note={id:id(),title:'',body:'',pinned:false,created:Date.now()};
        currentNote=note.id;noteEditing=true;window.noteQuery='';pageNumbers.delete('notes');state.notes.unshift(note);save();render();$('#note-title').focus();break;
      }
      case 'notes-back':noteEditing=false;render();break;
      case 'pin-note': {const n=state.notes.find(x=>x.id===currentNote);n.pinned=!n.pinned;save();render();break;}
      case 'remove-note':state.notes=state.notes.filter(x=>x.id!==currentNote);currentNote=null;noteEditing=false;save();render();break;
      case 'pet-menu':menu=!menu;render();break;
      case 'pause': {
        paused=!paused;
        b.querySelector('span').textContent=paused?'Продолжить':'Пауза';
        const sprite=$('#active-sprite');
        if(sprite)sprite.dataset.paused=String(paused);
        break;
      }
      case 'hide-pet':hidden=true;menu=false;render();break;
      case 'show-pet':hidden=false;render();break;
      case 'quick-close':quick=false;render();break;
      case 'motion': {
        openDialog('Движения',activePet().animations.map((c,i)=>button(c.name,'class="list-row" data-motion="'+i+'"','play')).join(''));
        for(const action of dialog.querySelectorAll('[data-motion]'))action.onclick=()=>{motion=Number(action.dataset.motion);dialog.close();menu=false;render();};
        break;
      }
      case 'test-model': {
        const f=b.form;if(!f.reportValidity())break;
        const status=$('#model-status',f);b.disabled=true;status.textContent='Проверяю…';
        try{await f.ensureModel();status.textContent=await call('testModel',modelValues(f));}
        catch(error){status.textContent=error.message;}
        finally{b.disabled=false;}break;
      }
    }
  } catch(error){feedback(error.message);}
});
document.addEventListener('contextmenu',event=>{if(event.target.id==='active-sprite'){event.preventDefault();menu=!menu;render();}});
document.addEventListener('click',event=>{if(event.target.id!=='active-sprite')return;if(event.ctrlKey&&event.detail===2)go('notes');else if(event.detail===3){quick=true;render();$('.quick input')?.focus();}});
document.addEventListener('keydown',event=>{
  if(event.key!=='Escape')return;
  if(closePetList(true)){event.preventDefault();return;}
  const choice=$('.choice-page [data-choice-back]');
  if(choice){event.preventDefault();choice.click();return;}
  if(dialog.open)return;
  if($('#icon-picker:not([hidden])',main))$('[data-close]',main).click();
  else if(subpage)closeView();
  else if(noteEditing){noteEditing=false;render();}
  else if(menu||quick){menu=false;quick=false;render();}
});
document.addEventListener('pointerdown',event=>{if(!event.target.closest('.pet-dropdown'))closePetList();});
window.addEventListener('pagehide',()=>{if(saveTimer)save();});
window.addEventListener('resize',()=>{
  if(!subpage&&!noteEditing&&['chat','quick','favorites','notes','reminders','dates','tools','guide','motion','pets'].includes(desktopSection))
    renderSection();
});
try {
  [groups,model,builtins] = await Promise.all([fetch('assets/icon-catalog.json').then(res=>res.json()),call('getModel'),fetch('assets/pets.json').then(res=>res.json())]);
  glyphs=new Map(groups.flatMap(group=>group.icons).map(icon=>[icon.id,icon]));
  const [saved,installed]=await Promise.all([call('load'),call('pets')]);
  if(saved)state={...state,...saved};
  pets=[...builtins,...installed];
  const first=await call('ready');
  if(first) await openSection(first); else render();
  setInterval(()=>{showNotice();refreshFocus();},1000);
  setTimeout(()=>window.__sputnikSync?.(),3000);
} catch(error){main.textContent=error.message;}
