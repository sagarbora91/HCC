// Room keys (HCC_KeyAgent_Spec_v1) — pure helpers, selectors and the state slice type. Exported names MUST start with 'key' / 'KEY' (shared mock namespace).
// The prototype plays both sides: staff commands write jobs, a simulated front-desk agent (KEY_AGENT_STEP, the keyagent MockEncoder) works them.
import type {State} from '../types';
import {can} from '../selectors';
import {addMinutes} from '../money';

export type KEYEvent='issued'|'reissued'|'extended'|'reactivated'|'cancelled'|'read';
export type KEYReason='extension'|'lost'|'damaged'|'other';
export type KEYKind='issue_guest'|'extend'|'cancel'|'read'|'manual';
export type KEYState='queued'|'picked'|'waiting_card'|'done'|'failed'|'expired';
export const KEY_EVENTS:KEYEvent[]=['issued','reissued','extended','reactivated','cancelled','read'];
export const KEY_REASONS:KEYReason[]=['extension','lost','damaged','other'];
export const KEY_EVENT_LABEL:Record<KEYEvent,string>={issued:'Issued',reissued:'Re-issued',extended:'Extended',reactivated:'Reactivated',cancelled:'Cancelled',read:'Read'};
export const KEY_REASON_LABEL:Record<KEYReason,string>={extension:'Stay extension',lost:'Lost card',damaged:'Damaged card',other:'Other'};
export const KEY_STATE_LABEL:Record<KEYState,string>={queued:'Waiting for the encoder',picked:'Encoder picked it up',waiting_card:'Place the card on the encoder',done:'Done',failed:'Failed',expired:'Expired (not picked up in 2 minutes)'};
/** Queue time before a job expires (spec §6.2) and the heartbeat age after which the encoder counts as offline (§6.1). */
export const KEY_QUEUE_MINUTES=2,KEY_HEARTBEAT_SECONDS=30;
/** BIS Speed Check-in fixes departure at 12:00 (days only). */
export const KEY_CARD_TIME='12:00';
export const KEY_RESULT_HINT:Record<string,string>={
  NoLockRoom:'This room has no electronic lock: issue the manual key.',
  EncoderOffline:'Key service offline - use BIS Hotel manually, then record "key issued manually".',
  LoginRequired:'Key service offline - use BIS Hotel manually, then record "key issued manually".',
  NotSupported:'This encoder cannot do that yet: re-issue a card instead.',
  NoCard:'Place a card on the encoder, then retry.',
  Expired:'No encoder took the job. Check the encoder status, then retry or record the key manually.',
};

/** A cancel that the encoder cannot do (or cannot reach) is finished by hand; issue and re-issue advice would be wrong for it. */
export const KEY_CANCEL_BY_HAND_HINT='Cancel the card in BIS by hand, then use Key returned / cancelled by hand here.';
export const KEY_CANCEL_NO_LOCK_HINT='This room has no electronic lock: collect the key, then use Key returned / cancelled by hand here.';
const CANCEL_BY_HAND_CODES=['NotSupported','EncoderOffline','LoginRequired'];
/** Server twin: KeyRules.Hint(kind, code). */
export const keyCodeHint=(kind:KEYKind,code:string)=>kind!=='cancel'?KEY_RESULT_HINT[code]??'':code==='NoLockRoom'?KEY_CANCEL_NO_LOCK_HINT:CANCEL_BY_HAND_CODES.includes(code)?KEY_CANCEL_BY_HAND_HINT:KEY_RESULT_HINT[code]??'';
export const KEY_MANUAL_NOTE_MAX=100;

export type KEYLock={hasLock:boolean;lockNo?:number;doorName?:string;note?:string};
export type KEYJob={id:string;event:KEYEvent;reason?:KEYReason;kind:KEYKind;booking?:string;room?:string;state:KEYState;code?:string;message?:string;/** server only: what staff should do */hint?:string;cardNo?:string;
  by:string;at:string;timeoutAt:string;/** key-minute (KEYSlice.kmin) after which a queued job expires */timeoutK?:number;finishedAt?:string;validTo?:string;warning?:string;note?:string;/** server only: the card was reported written after the job had failed */writtenLate?:boolean;
  extraCard?:boolean;/** cards asked for */cards?:number;/** every card number written by this job */cardNos?:string[];/** cards written (may differ from asked) */written?:number;/** server only: the job failed after these cards were written */partWritten?:boolean;/** server only: written with a wrong room or date */wrong?:boolean};
export type KEYCard={id:string;job:string;event:KEYEvent;reason?:KEYReason;cardNo?:string;booking?:string;room:string;from:string;to:string;by:string;at:string;status:'active'|'superseded'|'checked_out'|'lost'|'manual'|'failed';writtenLate?:boolean;extraCard?:boolean;partWritten?:boolean};
export const KEY_WRITTEN_LATE='Written late, check the card';
export const KEY_PART_WRITTEN='Part written, check the cards';
export const KEY_WRONG_CARD='Wrong dates or room: cancel this card';
export const KEY_LOST_NOTE='Lost card: tell the Manager and follow the lost-card procedure.';
export const KEY_OCCUPIED_HINT='Same guest: use Extra card. New guest: check the previous guest out in BIS first.';
export const KEY_OCCUPIED_NO_CARD_HINT='Same guest: first record the card they already have with Key issued manually, then use Extra card. New guest: check the previous guest out in BIS first.';
export const KEY_MAX_CARDS=4;
/** The hint under the agent's message. Only for a new issue: a replacement in an occupied room is made by hand (the agent says so). */
export const keyOccupiedHint=(j:Pick<KEYJob,'event'|'message'>)=>j.event==='issued'&&/occupied/i.test(j.message??'')?KEY_OCCUPIED_HINT:undefined;
export const keyEventText=(j:KEYJob)=>(j.extraCard?'Extra card':KEY_EVENT_LABEL[j.event])+(j.kind==='manual'?' (manual)':'');
export const keyCardsText=(j:KEYJob)=>{const nos=j.cardNos?.join(', ')||j.cardNo||'—';return j.written&&j.cards&&j.written!==j.cards?`${nos} (${j.written} of ${j.cards} cards)`:nos;};
/** A registered front-desk encoder. No token is ever part of the state. `demo` = the prototype's simulated agent supplies status and last contact. */
export type KEYEncoder={id:string;pcName:string;online?:boolean;lastSeen?:string;adapter?:string;detail?:string;demo?:boolean};
export type KEYSim={occupiedNext?:boolean;cardPresent:boolean;failNext:boolean;supportsExtend:boolean;serial:number};
/** kmin = key minutes: advanced only by KEY_CLOCK (the demo clock), because the simulated business clock ticks one minute per command. Job expiry and the heartbeat age are measured in kmin. */
export type KEYSlice={locks:Record<string,KEYLock>;encoderOnline:boolean;encoderSeen?:string;encoderSeenK?:number;kmin:number;jobs:KEYJob[];cards:KEYCard[];sim:KEYSim;seq:number;encoders?:KEYEncoder[]};
export const keyEmpty=():KEYSlice=>({locks:{},encoderOnline:false,kmin:0,jobs:[],cards:[],sim:{cardPresent:true,failNext:false,supportsExtend:false,serial:846716912},seq:0});
export const keySlice=(s:State):KEYSlice=>{const x=s.keysX as Partial<KEYSlice>|undefined;const e=keyEmpty();return {locks:x?.locks??e.locks,encoderOnline:x?.encoderOnline??false,encoderSeen:x?.encoderSeen,encoderSeenK:x?.encoderSeenK,kmin:x?.kmin??0,jobs:x?.jobs??e.jobs,cards:x?.cards??e.cards,sim:{...e.sim,...(x?.sim??{})},seq:x?.seq??0,encoders:x?.encoders??[]};};

// ── Access (server: PERM-KEY-001…004; Manager and Owner hold all four, no separate key login) ──
export const keyCanRead=(s:State,uid:string)=>can(s,uid,['checkin','checkout']);
export const keyCanIssue=(s:State,uid:string)=>can(s,uid,'checkin');
export const keyCanCancel=(s:State,uid:string)=>can(s,uid,'checkout');
export const keyCanConfigure=(s:State,uid:string)=>can(s,uid,'approve');

// ── Lock mapping (BIS doors 101-107, 201-214, 301-314; room 106 is the manual-key room; unknown rooms have no lock until the Manager maps them) ──
const BIS=new Set([...Array.from({length:7},(_,i)=>String(101+i)),...Array.from({length:14},(_,i)=>String(201+i)),...Array.from({length:14},(_,i)=>String(301+i))]);
export const keyBisDoor=(room:string)=>BIS.has(room);
export const keyDefaultHasLock=(room:string)=>BIS.has(room)&&room!=='106';
export function keyLockOf(s:State,room:string):KEYLock{
  const o=keySlice(s).locks[room];if(o)return o;
  const has=keyDefaultHasLock(room);
  return {hasLock:has,doorName:BIS.has(room)?room:undefined,note:room==='106'?'Owner ruling: no working lock, manual key':!BIS.has(room)?'No BIS door known; the Manager can map it':undefined};}

// ── Clock-derived state ──
export const keyEncoderOnline=(s:State)=>{const x=keySlice(s);return x.encoderOnline&&x.encoderSeenK!==undefined&&x.kmin-x.encoderSeenK<1;};
/** A queued job past its time-out reads as expired even before a command records it. */
export const keyJobState=(s:State,j:KEYJob):KEYState=>j.state==='queued'&&j.timeoutK!==undefined&&keySlice(s).kmin>=j.timeoutK?'expired':j.state;

/** Encoder rows for the status list; the demo agent's heartbeat fills the simulated ones. */
export const keyEncoders=(s:State):KEYEncoder[]=>{const x=keySlice(s);return (x.encoders??[]).map(e=>e.demo?{...e,online:keyEncoderOnline(s),lastSeen:x.encoderSeen,adapter:'mock',detail:'Simulated encoder'}:e);};
/** The server's rule for an encoder ID. */
export const KEY_ENCODER_ID=/^[A-Za-z0-9-]{3,40}$/;

// ── Validity and the visible warning ──
/** Card expiry: the last day at 12:00. */
export const keyCardExpiry=(lastDay:string)=>lastDay+'T'+KEY_CARD_TIME;
export const keyFolioCheckout=(s:State):string=>{const v=(s.settings as unknown as {checkout?:string}|undefined)?.checkout;return typeof v==='string'&&/^\d\d:\d\d$/.test(v)?v:'11:00';};
export function keyMismatchWarning(departure:string,checkout:string):string|undefined{
  if(checkout===KEY_CARD_TIME)return undefined;
  return `Card expires ${departure} ${KEY_CARD_TIME} but the folio check-out is ${checkout}: the card will work ${checkout<KEY_CARD_TIME?'past':'only until'} the folio check-out.`;}

// ── Counts (derived from the append-only job log: successful events, plus jobs that failed or answered late but did write cards) ──
/** The event counts count jobs (extra card jobs are apart); extraCards and cards count cards; late = jobs staff must check. */
export type KEYCounts={issued:number;reissued:number;extended:number;reactivated:number;cancelled:number;read:number;extraCards:number;cards:number;late:number;/** extended + reactivated, the panel's "Reactivated" */reactivatedTotal:number};
const tally=(jobs:KEYJob[]):KEYCounts=>{
  const c={issued:0,reissued:0,extended:0,reactivated:0,cancelled:0,read:0,extraCards:0,cards:0,late:0,reactivatedTotal:0};
  for(const j of jobs){const check=!!(j.writtenLate||j.partWritten||j.wrong);if(j.state!=='done'&&!check)continue;
    const n=j.event==='cancelled'?0:j.written??j.cardNos?.length??(j.cardNo||j.kind==='manual'?1:0);c.cards+=n;
    if(j.wrong){c.late++;continue;} // cards on record, but not a key of the stay
    if(j.extraCard)c.extraCards+=n;else c[j.event]++;
    if(check)c.late++;}
  c.reactivatedTotal=c.extended+c.reactivated;return c;};
export function keyCounts(s:State,by:{booking?:string;room?:string}):KEYCounts{
  return tally(keySlice(s).jobs.filter(j=>(!by.booking||j.booking===by.booking)&&(!by.room||j.room===by.room)));}
export const keyCountLine=(c:KEYCounts)=>`Issued ${c.issued}, Re-issued ${c.reissued}, Extended ${c.extended}, Reactivated ${c.reactivated}`;
/** Extra cards, cards written and jobs to check, shown after the count line. */
export const keyCountMore=(c:KEYCounts)=>[c.extraCards?`Extra cards ${c.extraCards}`:'',c.cards?`Cards written ${c.cards}`:'',c.late?`${c.late} to check`:''].filter(Boolean).map(t=>' · '+t).join('');
export const keyActiveCards=(s:State,booking:string)=>keySlice(s).cards.filter(c=>c.booking===booking&&(c.status==='active'||c.status==='manual'));
/** The card an extra card copies: a live card of this booking for its present room, with no card for another room given after it. */
export function keyExtraBase(s:State,booking:string):KEYCard|undefined{
  const b=s.bookings.find(b=>b.id===booking);if(!b||b.status!=='In house')return undefined;
  const all=keySlice(s).cards.filter(c=>c.booking===booking);
  const i=all.map(c=>c.room===b.room&&(c.status==='active'||c.status==='manual')&&c.to>s.clock).lastIndexOf(true);
  return i<0||all.slice(i+1).some(c=>c.room!==b.room)?undefined:all[i];}
/** Cards written with a wrong room or date and not yet cancelled: shown so that staff cancel them, never a key of the stay. */
export const keyWrongCards=(s:State,booking:string)=>keySlice(s).cards.filter(c=>c.booking===booking&&c.status==='failed');
const liveCard=(c:KEYCard)=>c.status==='active'||c.status==='manual'||c.status==='failed';
/** Every room in which this booking still has a card to close (active, made by hand, or wrongly written). */
export const keyLiveRooms=(s:State,booking:string):string[]=>[...new Set(keySlice(s).cards.filter(c=>c.booking===booking&&liveCard(c)).map(c=>c.room))];
/** While the stay is in house, a card left in another room (room change): a cancel with no room named takes that one first. */
export function keyStrayRoom(s:State,booking:string):string|undefined{
  const b=s.bookings.find(b=>b.id===booking);
  return b?.status==='In house'?keyLiveRooms(s,booking).filter(r=>r!==b.room).at(-1):undefined;}
export const keyOtherGuestIn=(s:State,booking:string,room:string)=>s.bookings.some(o=>o.id!==booking&&o.status==='In house'&&o.room===room);
export const keyJobsOf=(s:State,booking:string)=>[...keySlice(s).jobs].filter(j=>j.booking===booking).reverse();

export const keyJobOpen=(s:State,j:KEYJob)=>{const st=keyJobState(s,j);return st==='queued'||st==='picked'||st==='waiting_card';};
const agentText=(j:KEYJob,hint?:string)=>j.message&&j.message!=='ok'&&j.message!==hint?j.message:undefined;
/** The message shown on a row of the key log. A card reported after the time-out keeps the time-out text on its job: not shown. */
export function keyRowNote(s:State,j:KEYJob):string{
  if(keyJobOpen(s,j)||(j.writtenLate&&!j.partWritten&&!j.wrong))return '';
  if(keyJobState(s,j)==='done'&&!/warning/i.test(j.message??''))return '';
  return agentText(j)??'';}
/** What the key panel says about the NEWEST job of the booking: what staff should do, then the agent's own words. An older failure is history. */
export function keyPanelNotice(s:State,booking:string):{hint?:string;detail?:string}|undefined{
  const j=keyJobsOf(s,booking)[0];
  if(!j||keyJobOpen(s,j)||(j.writtenLate&&!j.partWritten&&!j.wrong))return undefined;
  if(j.wrong||j.partWritten){const hint=j.wrong?KEY_WRONG_CARD:KEY_PART_WRITTEN;return {hint,detail:agentText(j,hint)};}
  if(keyJobState(s,j)==='done')return /warning/i.test(j.message??'')?{detail:j.message}:undefined;
  const code=j.code??(keyJobState(s,j)==='expired'?'Expired':'');
  const hint=keyOccupiedHint(j)?(keyExtraBase(s,booking)?KEY_OCCUPIED_HINT:KEY_OCCUPIED_NO_CARD_HINT)
    :(j.hint??keyCodeHint(j.kind,code))||undefined;
  return {hint,detail:agentText(j,hint)};}

// ── Key log report ──
export type KEYLogFilter={from?:string;to?:string;room?:string;booking?:string;user?:string;event?:string};
export function keyLog(s:State,f:KEYLogFilter={}){
  const rows=[...keySlice(s).jobs].reverse().filter(j=>(!f.from||j.at.slice(0,10)>=f.from)&&(!f.to||j.at.slice(0,10)<=f.to)&&(!f.room||j.room===f.room)&&(!f.booking||j.booking===f.booking)&&(!f.user||j.by===f.user)&&(!f.event||j.event===f.event));
  const totals=tally(rows);
  return {rows,totals,total:rows.length};}

// ── Mutations on a command draft (used by handlers/keys.ts and the check-out hook in commands.ts) ──
const own=(s:State):KEYSlice=>{const x=keySlice(s);s.keysX=x;return x;};
export function keyExpire(s:State){
  const x=own(s);
  for(const j of x.jobs){
    if(j.timeoutK===undefined||x.kmin<j.timeoutK)continue;
    if(j.state==='queued'){j.state='expired';j.code='Expired';j.message=KEY_RESULT_HINT.Expired;j.finishedAt=s.clock;}
    else if(j.state==='picked'||j.state==='waiting_card'){j.state='failed';j.code='UiTimeout';j.message='The agent did not report a result. A card may or may not have been written: read it.';j.finishedAt=s.clock;}}
  return x;}
export type KEYEnqueue={extraCard?:boolean;cards?:number;event:KEYEvent;kind:KEYKind;reason?:KEYReason;booking?:string;room?:string;validTo?:string;warning?:string;note?:string;idem?:string};
/** Writes a job: failed at once for a room without a lock or an offline encoder (log row + manual-key hint), otherwise queued for the agent for two minutes. */
export function keyEnqueue(s:State,uid:string,a:KEYEnqueue):KEYJob{
  const x=keyExpire(s);
  if(a.idem){const dup=x.jobs.find(j=>j.note===a.idem);if(dup)return dup;}
  let code:string|undefined;
  if(a.room&&a.kind!=='read'&&!keyLockOf(s,a.room).hasLock)code='NoLockRoom';
  else if(!keyEncoderOnline(s))code='EncoderOffline';
  const j:KEYJob={id:'KEYJ-'+(++x.seq),event:a.event,kind:a.kind,reason:a.reason,booking:a.booking,room:a.room,state:code?'failed':'queued',code,message:code?keyCodeHint(a.kind,code):undefined,
    by:uid,at:s.clock,...(a.extraCard?{extraCard:true}:{}),...(a.cards?{cards:a.cards}:{}),timeoutAt:addMinutes(s.clock,KEY_QUEUE_MINUTES),timeoutK:x.kmin+KEY_QUEUE_MINUTES,finishedAt:code?s.clock:undefined,validTo:a.validTo,warning:a.warning,note:a.idem};
  x.jobs.push(j);return j;}
/** Check-out hook: one software cancel for each room in which this booking has a card, unless another guest is in that room now or all its
 *  cards of a room without a lock were recorded by hand.
 *  Returns what to add to the audit line. Never throws into check-out (the caller wraps it too). */
export function keyAfterCheckout(s:State,uid:string,booking:string):string{
  if(!s.bookings.some(b=>b.id===booking))return '';
  own(s);let note='';
  for(const room of keyLiveRooms(s,booking)){
    if(!keyLockOf(s,room).hasLock&&keySlice(s).cards.filter(c=>c.booking===booking&&c.room===room&&liveCard(c)).every(c=>c.status==='manual'))continue;
    if(keyOtherGuestIn(s,booking,room)){note+=` · key: room ${room} has another guest, no cancel sent`;continue;}
    keyEnqueue(s,uid,{event:'cancelled',kind:'cancel',booking,room,idem:'checkout:'+booking+':'+room});}
  return note;}
/** The server's limit for a picked job (20 s + 60 s per further card + 60 s), in whole demo minutes. */
const pickedMinutes=(cards:number)=>Math.ceil((80+60*(cards-1))/60);
/** One step of the simulated front-desk agent (the keyagent MockEncoder semantics): pick, wait for a card, or finish the oldest queued job. */
export function keyAgentStep(s:State,uid:string,stage:'pick'|'wait'|'finish'):string{
  const x=keyExpire(s);x.encoderOnline=true;x.encoderSeen=s.clock;x.encoderSeenK=x.kmin;
  let j=x.jobs.find(j=>j.state==='picked'||j.state==='waiting_card')??x.jobs.find(j=>j.state==='queued');
  if(!j)return 'Encoder idle: no job waiting';
  if(j.state==='queued'){j.state='picked';j.timeoutK=x.kmin+pickedMinutes(j.cards??1);}
  if(stage==='pick')return `${j.id} picked up`;
  if(j.state==='picked')j.state='waiting_card';
  if(stage==='wait')return `${j.id} waiting for a card`;
  const sim=x.sim;let code='Ok',cardNo:string|undefined;
  if(j.kind==='issue_guest'||j.kind==='extend'){
    if(j.kind==='extend'&&!sim.supportsExtend)code='NotSupported';
    else if(j.room&&!keyDefaultHasLock(j.room)&&!keyLockOf(s,j.room).hasLock)code='NoLockRoom';
    else if(!sim.cardPresent)code='NoCard';
    else if(sim.occupiedNext&&!j.extraCard){sim.occupiedNext=false;code='UiTimeout';}
    else if(sim.failNext){sim.failNext=false;code='WriteFailed';}
    else{j.cardNos=Array.from({length:j.cards??1},()=>String(++sim.serial));j.written=j.cardNos.length;cardNo=j.cardNos[0];}
  }else if(j.kind==='cancel'){if(!x.cards.some(c=>c.room===j!.room&&liveCard(c)))code='NotFound';}
  else if(j.kind==='read'&&!sim.cardPresent)code='NoCard';
  j.finishedAt=s.clock;j.code=code;j.cardNo=cardNo;
  j.message=code==='Ok'?'ok':code==='UiTimeout'?`Room "${j.room}" has occupied`:keyCodeHint(j.kind,code)||code;
  if(code!=='Ok'){j.state='failed';return `${j.id} failed: ${code}`;}
  j.state='done';
  if((j.kind==='issue_guest'||j.kind==='extend')&&j.room&&j.booking){
    const b=s.bookings.find(b=>b.id===j!.booking);
    const lastDay=j.validTo??b?.departure??s.date;
    if(!j.extraCard)for(const c of x.cards)if(c.room===j.room&&(c.status==='active'||c.status==='manual'))c.status=j.reason==='lost'?'lost':'superseded';
    for(const no of j.cardNos??[])x.cards.push({id:'KEYC-'+(++x.seq),job:j.id,event:j.event,reason:j.reason,cardNo:no,booking:j.booking,room:j.room,from:s.clock,to:keyCardExpiry(lastDay),by:j.by,at:s.clock,status:'active',...(j.extraCard?{extraCard:true}:{})});
    // Written after the stay left the room: cancel it again, unless another guest is there now.
    if((b?.status!=='In house'||b.room!==j.room)&&keyLockOf(s,j.room).hasLock&&!keyOtherGuestIn(s,j.booking,j.room))
      keyEnqueue(s,uid,{event:'cancelled',kind:'cancel',booking:j.booking,room:j.room,idem:'late:'+j.id});
  }else if(j.kind==='cancel')for(const c of x.cards)if(c.room===j.room&&liveCard(c))c.status='checked_out';
  return `${j.id} done`;}
