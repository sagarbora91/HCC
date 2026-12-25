// Room keys: keeps the key slice fresh while a key screen is open. The prototype plays the server itself, so only the production app polls.
import {useEffect} from 'react';
import {getSyncRuntime} from '../../clients/sync/instance';
import {createKeyPoller,type KeyPoller} from '../../clients/sync/keyPoll';
import {keySlice,keyJobOpen} from '../../services/mock';

let poller:KeyPoller|undefined;
function shared():KeyPoller{
  if(poller)return poller;
  const rt=getSyncRuntime();
  const p=createKeyPoller({reload:()=>rt.poll(['keysX']),jobOpen:()=>{const s=rt.get().state;return keySlice(s).jobs.some(j=>keyJobOpen(s,j));},
    visible:()=>document.visibilityState!=='hidden',now:()=>Date.now(),setTimer:(f,ms)=>window.setTimeout(f,ms),clearTimer:h=>window.clearTimeout(h as number)});
  for(const ev of ['pointerdown','keydown'])window.addEventListener(ev,()=>p.activity(),true);
  document.addEventListener('visibilitychange',()=>p.visibility());
  return poller=p;
}
export function useKeyRefresh(on:boolean){
  useEffect(()=>{
    if(process.env.HCC_BUILD==='production'&&on)return shared().watch(); // positive check: keeps the sync layer out of the prototype bundle
  },[on]);
}
