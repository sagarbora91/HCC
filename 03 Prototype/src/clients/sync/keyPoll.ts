// Room keys: background refresh while a key screen is open (production only). One poller for all open key screens: every couple of seconds while
// a job is queued / picked / waiting for a card, otherwise about every 25 s. It never overlaps itself, sleeps while the page is hidden, and stops
// after a few minutes without any touch or key press, so that a forgotten screen does not keep the session from timing out.
export const KEY_POLL_TICK_MS=2_500,KEY_POLL_IDLE_MS=25_000,KEY_POLL_UNATTENDED_MS=5*60_000;

export type KeyPollDeps={reload:()=>Promise<unknown>;jobOpen:()=>boolean;visible:()=>boolean;now:()=>number;
  setTimer:(f:()=>void,ms:number)=>unknown;clearTimer:(h:unknown)=>void};

export function createKeyPoller(d:KeyPollDeps){
  let watchers=0,timer:unknown,busy=false,last=-Infinity,input=0;
  const stop=()=>{if(timer!==undefined)d.clearTimer(timer);timer=undefined;};
  const schedule=()=>{stop();if(watchers>0)timer=d.setTimer(()=>{void tick();},KEY_POLL_TICK_MS);};
  async function tick():Promise<void>{
    if(busy||!watchers)return;
    stop();
    if(d.visible()&&d.now()-input<KEY_POLL_UNATTENDED_MS&&(d.jobOpen()||d.now()-last>=KEY_POLL_IDLE_MS||last===-Infinity)){
      busy=true;
      try{await d.reload();}catch{/* the next tick tries again */}
      finally{busy=false;last=d.now();}
    }
    schedule();
  }
  return {
    /** A key screen opened. Returns its "closed" function. */
    watch():()=>void{
      input=d.now();
      if(++watchers===1){last=-Infinity;void tick();}
      let done=false;
      return ()=>{if(done)return;done=true;if(--watchers===0)stop();};
    },
    /** A touch or key press by staff, or the page becoming visible again. */
    activity(){const slept=d.now()-input>=KEY_POLL_UNATTENDED_MS;input=d.now();if(slept){last=-Infinity;void tick();}},
    visibility(){if(d.visible()){last=-Infinity;void tick();}},
  };
}
export type KeyPoller=ReturnType<typeof createKeyPoller>;
