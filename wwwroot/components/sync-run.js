// One synchronization pass: read the configuration of the active profile, fetch the other devices' snapshots, merge, store, publish.
// Mirrors App.SyncNow in the Windows app. `call` is the native bridge; the web page supplies the live workspace (favorites, reminders).
import {canonical,collect,merge,plan,validateConfig} from './sync-engine.js';

const plain=value=>value&&typeof value==='object'&&!Array.isArray(value);
const pad=n=>String(n).padStart(2,'0');
const stamp=date=>pad(date.getDate())+'.'+pad(date.getMonth()+1)+' '+pad(date.getHours())+':'+pad(date.getMinutes());

export async function activeProfile(call){
  const raw=await call('readData','profiles.json');
  const id=plain(raw)&&typeof raw.active==='string'?raw.active:'default';
  if(!/^[A-Za-z0-9_-]{1,64}$/.test(id))throw new Error('Повреждён список профилей.');
  return id;
}
export async function readConfig(call,profile){
  const all=await call('readData','sync-config.json');
  return plain(all)&&plain(all[profile])?all[profile]:{};
}
export async function writeConfig(call,profile,config,resetState){
  const all=await call('readData','sync-config.json');
  const next=plain(all)?{...all}:{};
  next[profile]=config;
  await call('writeData',{name:'sync-config.json',value:next});
  if(resetState)await call('writeData',{name:'sync-state-'+profile+'.json',value:{}});
}
const place=c=>({mode:c?.mode,folder:c?.folder,repo:c?.repo,branch:c?.branch,path:c?.path,host:c?.host,port:c?.port,user:c?.user,remote:c?.remote});
export const sameLocation=(a,b)=>canonical(place(a))===canonical(place(b));
export async function readStatus(call,profile){
  const all=await call('readData','sync-status.json');
  return plain(all)&&typeof all[profile]==='string'?all[profile]:'Синхронизация ещё не выполнялась.';
}
async function writeStatus(call,profile,message){
  const all=await call('readData','sync-status.json');
  await call('writeData',{name:'sync-status.json',value:{...(plain(all)?all:{}),[profile]:message}});
}
const location=config=>config.mode==='github'?{repo:config.repo,branch:config.branch??'',path:config.path??''}
  :config.mode==='sftp'?{host:config.host,port:config.port??22,user:config.user,remote:config.remote}:{folder:config.folder};
export const readPeers=(call,config)=>config.mode==='github'?call('syncGitHub',{op:'download',...location(config)})
  :config.mode==='sftp'?call('sftp',{op:'download',...location(config)}):call('syncFolderRead',location(config));
const publish=(call,config,state)=>config.mode==='github'
  ?call('syncGitHub',{op:'upload',...location(config),device:state.device,state})
  :config.mode==='sftp'?call('sftp',{op:'upload',...location(config),device:state.device,state})
  :call('syncFolderWrite',{...location(config),device:state.device,state});

// workspace() -> {favorites, reminders} (live); applyWorkspace({favorites, reminders}) stores them. Returns the message to show.
export async function syncNow({call,workspace,applyWorkspace,now=()=>new Date()}){
  const profile=await activeProfile(call);
  const config=await readConfig(call,profile);
  if(config.enabled!==true)return 'Синхронизация выключена.';
  try{
    validateConfig(config);
    const year=now().getFullYear();
    const peers=await readPeers(call,config);
    if((await activeProfile(call))!==profile||canonical(await readConfig(call,profile))!==canonical(config))return 'Настройки изменились. Повторите синхронизацию.';
    // The native app converts its sticky notes to the Windows format; without it (older app) notes are only carried through.
    let syncNotes=true;
    try{await call('notesExport');}catch{syncNotes=false;}
    const gather=async()=>{
      const [dates,tasks]=await Promise.all([call('readData','dates.json'),call('readData','tasks.json')]);
      const {favorites,reminders}=workspace();
      const notes=syncNotes?await call('notesExport'):[];
      return collect({favorites,reminders,dates:Array.isArray(dates)?dates:[],tasks:Array.isArray(tasks)?tasks:[],notes:Array.isArray(notes)?notes:[]},year);
    };
    const local=await gather();
    const stored=await call('readData','sync-state-'+profile+'.json');
    const merged=merge(plain(stored)&&Object.keys(stored).length?stored:null,local,peers,year,undefined,syncNotes);
    const result=plan(local,merged,syncNotes);
    if(result.changed){
      if(canonical(await gather())!==canonical(local))return 'Данные изменились во время синхронизации. Повторите синхронизацию.';
      await call('syncBackup',{value:result.backup});
      await call('writeData',{name:'dates.json',value:result.lists.dates});
      await call('writeData',{name:'tasks.json',value:result.lists.tasks});
      await applyWorkspace({favorites:result.lists.favorites,reminders:result.lists.reminders});
      if(syncNotes)await call('notesApply',{notes:result.lists.notes,replace:true});
      if(result.modifiedDates.length>0){
        const inbox=await call('readData','notifications.json');
        if(Array.isArray(inbox))await call('writeData',{name:'notifications.json',value:inbox.filter(item=>
          item?.done===true||!result.modifiedDates.some(id=>String(item?.id??'').startsWith('date:'+id+':')))});
      }
    }
    await call('writeData',{name:'sync-state-'+profile+'.json',value:merged});
    await publish(call,config,merged);
    const message='Синхронизировано: '+stamp(now());
    await writeStatus(call,profile,message);
    return message;
  }catch(error){
    await writeStatus(call,profile,'Ошибка: '+error.message).catch(()=>{});
    throw error;
  }
}
