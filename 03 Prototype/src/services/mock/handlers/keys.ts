// Room keys — command handlers (spec HCC_KeyAgent_Spec_v1 §3-§6). Command types MUST start with 'KEY_'. Return value = audit text.
//   KEY_REQUEST {booking, event, reason?, validTo?, cards?, extraCard?}   issue / re-issue / extend / reactivate (reason required except for issued)
//   KEY_CANCEL {booking, roomNo?}   KEY_READ {}
//   KEY_MANUAL {booking, event, reason?, note?, extraCard?, cards?, roomNo?}   record of what was done by hand; event 'cancelled' = key returned / cancelled
//   KEY_ENCODER_REGISTER {encoderId, pcName, replace?}   Manager / Owner
//   KEY_LOCK_SAVE {room, hasLock, lockNo?, doorName?, note?}   Manager / Owner mapping   KEY_ENCODER {online}   KEY_SIM {...}   KEY_AGENT_STEP {stage?}
import type {Handler,Kit} from '../commands';
import {addDays,nights} from '../../../domain/money';
import {
  KEY_EVENTS,KEY_REASONS,KEY_ENCODER_ID,KEY_MAX_CARDS,keySlice,keyExtraBase,keyStrayRoom,keyLiveRooms,keyOtherGuestIn,KEY_MANUAL_NOTE_MAX,keyCanRead,keyCanIssue,keyCanCancel,keyCanConfigure,keyEnqueue,keyExpire,keyLockOf,keyAgentStep,keyCardExpiry,keyFolioCheckout,keyMismatchWarning,
} from '../../../domain/streams/keys';
import type {KEYEvent,KEYReason} from '../../../domain/streams/keys';

const txt=(v:unknown)=>typeof v==='string'?v.trim():'';
const own=(k:Kit)=>{const x=keySlice(k.s);k.s.keysX=x;return x;};
const forbid=(k:Kit,ok:boolean,what:string)=>{if(!ok)k.fail('FORBIDDEN',`Access denied: ${what}.`);};

function eventOf(k:Kit,allowed:KEYEvent[]):{event:KEYEvent;reason?:KEYReason}{
  const event=txt(k.cmd.event) as KEYEvent,reason=(txt(k.cmd.reason)||undefined) as KEYReason|undefined;
  k.assert(KEY_EVENTS.includes(event)&&allowed.includes(event),'Choose a key event.');
  k.assert(!reason||KEY_REASONS.includes(reason),'Reason must be extension, lost, damaged or other.');
  if(event!=='issued')k.assert(reason,'A reason is required: extension, lost, damaged or other.');
  return {event,reason};}

function inHouse(k:Kit){
  const b=k.s.bookings.find(b=>b.id===k.cmd.booking);k.assert(b,'Booking not found.','NOT_FOUND');
  k.assert(b!.status==='In house','A key can only be issued for an in-house stay.','INVALID_TRANSITION');return b!;}

/** "Key returned / cancelled by hand": closes this booking's cards (one room, or all). In-house and departed, encoder offline and rooms without a lock included. */
function returnedByHand(k:Kit){
  forbid(k,keyCanCancel(k.s,k.uid),'keys.cancel needs the check-out permission');
  k.assert(!txt(k.cmd.reason),'A returned key needs no reason.');
  const note=txt(k.cmd.note),roomNo=txt(k.cmd.roomNo);
  k.assert(note.length<=KEY_MANUAL_NOTE_MAX,'The note is at most 100 characters.');
  const b=k.s.bookings.find(b=>b.id===k.cmd.booking);k.assert(b,'Booking not found.','NOT_FOUND');
  k.assert(b!.status==='In house'||b!.status==='Departed','A key can only be cancelled for an in-house or departed stay.','INVALID_TRANSITION');
  const x=keyExpire(k.s);
  // One job per room, the present room's last so that it reads as the newest.
  const rooms=keyLiveRooms(k.s,b!.id).filter(r=>!roomNo||r===roomNo).sort((a,c)=>Number(a===b!.room)-Number(c===b!.room));
  k.assert(rooms.length,roomNo?`No key card of this booking is on record for room ${roomNo}.`:'No key card is on record for this booking.','INVALID_TRANSITION');
  let closed=0;const ids:string[]=[];
  for(const room of rooms){
    for(const c of x.cards)if(c.booking===b!.id&&c.room===room&&(c.status==='active'||c.status==='manual'||c.status==='failed')){c.status='checked_out';closed++;}
    const id='KEYJ-'+(++x.seq);ids.push(id);
    x.jobs.push({id,event:'cancelled',kind:'manual',booking:b!.id,room,state:'done',code:'Ok',message:'key returned / cancelled by hand',by:k.uid,at:k.s.clock,timeoutAt:k.s.clock,finishedAt:k.s.clock,note:note||undefined,written:0});}
  return `${ids.join(', ')} · cancelled by hand · room ${rooms.join(', ')} · ${closed} card${closed===1?'':'s'} closed · ${b!.id}`;}

export const handlers:Record<string,Handler>={
  KEY_REQUEST:k=>{
    forbid(k,keyCanIssue(k.s,k.uid),'keys.issue needs the check-in permission');
    const {event,reason}=eventOf(k,['issued','reissued','extended','reactivated']);
    const b=inHouse(k);const today=k.s.clock.slice(0,10);
    const cards=k.cmd.cards===undefined?1:Number(k.cmd.cards),extraCard=k.cmd.extraCard===true;
    k.assert(Number.isInteger(cards)&&cards>=1&&cards<=KEY_MAX_CARDS,'Cards must be 1 to 4.');
    let lastDay=txt(k.cmd.validTo)||b.departure;
    if(extraCard){
      k.assert(event==='issued'&&!reason,'An extra card is an issue without a reason.');
      const base=keyExtraBase(k.s,b.id);k.assert(base,`Extra card needs a valid card of this guest for room ${b.room}. Use Issue key.`,'INVALID_TRANSITION');
      const current=base!.to.slice(0,10);
      k.assert(!txt(k.cmd.validTo)||txt(k.cmd.validTo)===current,'An extra card keeps the valid-until of the current card.');
      lastDay=current;}
    k.assert(/^\d{4}-\d{2}-\d{2}$/.test(lastDay),'Valid-to must be a date yyyy-MM-dd.');
    k.assert(lastDay>today,'The key must be valid until a day after today.');
    k.assert(nights(today,lastDay)<=60,'A key can be valid for at most 60 days.');
    const j=keyEnqueue(k.s,k.uid,{event,reason,kind:event==='extended'?'extend':'issue_guest',booking:b.id,room:b.room,validTo:lastDay,cards,extraCard,warning:keyMismatchWarning(lastDay,keyFolioCheckout(k.s))});
    return `${j.id} · ${extraCard?'extra card x'+cards:event}${reason?' ('+reason+')':''} · room ${b.room} · ${b.id} · ${j.state}${j.code?' '+j.code:''}`;},

  KEY_CANCEL:k=>{
    forbid(k,keyCanCancel(k.s,k.uid),'keys.cancel needs the check-out permission');
    const b=k.s.bookings.find(b=>b.id===k.cmd.booking);k.assert(b,'Booking not found.','NOT_FOUND');
    const asked=txt(k.cmd.roomNo);
    k.assert(!asked||asked===b!.room||keyLiveRooms(k.s,b!.id).includes(asked),`No key card of this booking is on record for room ${asked}.`,'INVALID_TRANSITION');
    const room=asked||(keyStrayRoom(k.s,b!.id)??b!.room);
    k.assert((room===b!.room&&b!.status==='In house')||!keyOtherGuestIn(k.s,b!.id,room),`Room ${room} has another guest now: cancel the old card in BIS by hand, then record it here.`,'INVALID_TRANSITION');
    const j=keyEnqueue(k.s,k.uid,{event:'cancelled',kind:'cancel',booking:b!.id,room});
    return `${j.id} · cancelled · room ${room} · ${j.state}${j.code?' '+j.code:''}`;},

  KEY_READ:k=>{
    forbid(k,keyCanRead(k.s,k.uid),'keys.read needs the check-in or check-out permission');
    const j=keyEnqueue(k.s,k.uid,{event:'read',kind:'read'});return `${j.id} · read the card on the encoder · ${j.state}${j.code?' '+j.code:''}`;},

  KEY_MANUAL:k=>{
    if(txt(k.cmd.event)==='cancelled')return returnedByHand(k);
    forbid(k,keyCanIssue(k.s,k.uid),'keys.issue needs the check-in permission');
    const {event,reason}=eventOf(k,['issued','reissued','extended','reactivated']);
    const b=inHouse(k),x=keyExpire(k.s),asked=txt(k.cmd.roomNo);
    k.assert(!asked||asked===b.room,`A key is recorded for the present room, ${b.room}.`);
    const cards=k.cmd.cards===undefined?1:Number(k.cmd.cards),extraCard=k.cmd.extraCard===true;
    k.assert(Number.isInteger(cards)&&cards>=1&&cards<=KEY_MAX_CARDS,'Cards must be 1 to 4.');
    let to=keyCardExpiry(b.departure);
    if(extraCard){
      k.assert(event==='issued'&&!reason,'An extra card is an issue without a reason.');
      const base=keyExtraBase(k.s,b.id);k.assert(base,`Extra card needs a valid card of this guest for room ${b.room}. Record the key itself first.`,'INVALID_TRANSITION');
      to=base!.to;}
    const id='KEYJ-'+(++x.seq);
    x.jobs.push({id,event,reason,kind:'manual',booking:b.id,room:b.room,state:'done',code:'Ok',message:'key issued manually',by:k.uid,at:k.s.clock,timeoutAt:k.s.clock,finishedAt:k.s.clock,note:txt(k.cmd.note)||undefined,
      cards,written:cards,...(extraCard?{extraCard:true}:{})});
    if(!extraCard)for(const c of x.cards)if(c.room===b.room&&(c.status==='active'||c.status==='manual'))c.status=reason==='lost'?'lost':'superseded';
    for(let n=0;n<cards;n++)x.cards.push({id:'KEYC-'+(++x.seq),job:id,event,reason,booking:b.id,room:b.room,from:k.s.clock,to,by:k.uid,at:k.s.clock,status:'manual',...(extraCard?{extraCard:true}:{})});
    return `${id} · ${extraCard?'extra card x'+cards:event} manually${reason?' ('+reason+')':''} · room ${b.room} · ${b.id}`;},

  KEY_LOCK_SAVE:k=>{
    forbid(k,keyCanConfigure(k.s,k.uid),'keys.configure is for the Owner and Manager');
    const room=txt(k.cmd.room);k.assert(k.s.rooms.some(r=>r.id===room),'Room not found.','NOT_FOUND');
    const hasLock=!!k.cmd.hasLock,doorName=txt(k.cmd.doorName)||undefined;
    k.assert(!hasLock||doorName,'A room with a lock needs the BIS door name.');
    const lockNo=k.cmd.lockNo===undefined||k.cmd.lockNo===''||k.cmd.lockNo===null?undefined:Number(k.cmd.lockNo);
    k.assert(lockNo===undefined||(Number.isInteger(lockNo)&&lockNo>0&&lockNo<1000),'Lock number must be a whole number.');
    const x=own(k);x.locks={...x.locks,[room]:{hasLock,lockNo,doorName,note:txt(k.cmd.note)||undefined}};
    return `room ${room} · ${hasLock?'lock '+doorName:'no lock (manual key)'}`;},

  KEY_ENCODER:k=>{
    forbid(k,keyCanConfigure(k.s,k.uid),'keys.configure is for the Owner and Manager');
    const x=own(k),online=!!k.cmd.online;x.encoderOnline=online;if(online){x.encoderSeen=k.s.clock;x.encoderSeenK=x.kmin;}
    return `Demo · encoder agent ${online?'online (heartbeat)':'offline'}`;},

  // Register a new encoder, or (replace) give an existing one a new token. The token itself never enters the state or the audit text.
  KEY_ENCODER_REGISTER:k=>{
    forbid(k,keyCanConfigure(k.s,k.uid),'keys.configure is for the Owner and Manager');
    const id=txt(k.cmd.encoderId),pcName=txt(k.cmd.pcName).slice(0,80),replace=k.cmd.replace===true;
    k.assert(KEY_ENCODER_ID.test(id),'Encoder ID is 3-40 letters, digits or dashes (e.g. FRONTDESK-1).');
    k.assert(pcName,'Enter the PC name.');
    keyExpire(k.s);const x=own(k),list=x.encoders??[],old=list.find(e=>e.id.toLowerCase()===id.toLowerCase());
    k.assert(!replace||!x.jobs.some(j=>j.state==='picked'||j.state==='waiting_card'),'A key is being written on this encoder. Wait until it ends or times out, then replace the token.','INVALID_TRANSITION');
    if(replace)k.assert(old,'Encoder not found.','NOT_FOUND');else k.assert(!old,'This encoder ID is already registered.');
    x.encoders=replace?list.map(e=>e===old?{...e,pcName}:e):[...list,{id,pcName,demo:true}];
    if(replace){x.encoderOnline=false;}
    return replace?`encoder ${old!.id} token replaced, PC ${pcName}`:`encoder ${id} registered on ${pcName}`;},

  KEY_SIM:k=>{
    forbid(k,keyCanConfigure(k.s,k.uid),'keys.configure is for the Owner and Manager');
    const x=own(k);x.sim={...x.sim,...(k.cmd.cardPresent!==undefined?{cardPresent:!!k.cmd.cardPresent}:{}),...(k.cmd.failNext!==undefined?{failNext:!!k.cmd.failNext}:{}),...(k.cmd.occupiedNext!==undefined?{occupiedNext:!!k.cmd.occupiedNext}:{}),...(k.cmd.supportsExtend!==undefined?{supportsExtend:!!k.cmd.supportsExtend}:{})};
    return `Demo · encoder switches card ${x.sim.cardPresent?'present':'absent'}, fail next write ${x.sim.failNext?'on':'off'}, extend ${x.sim.supportsExtend?'mapped':'not mapped'}`;},

  KEY_AGENT_STEP:k=>{
    forbid(k,keyCanConfigure(k.s,k.uid),'keys.configure is for the Owner and Manager');
    const stage=(['pick','wait','finish'].includes(k.cmd.stage)?k.cmd.stage:'finish') as 'pick'|'wait'|'finish';
    return 'Demo · '+keyAgentStep(k.s,k.uid,stage);},

  KEY_CLOCK:k=>{   // demo: move the simulated clock to show the 2-minute expiry (managers only)
    forbid(k,keyCanConfigure(k.s,k.uid),'keys.configure is for the Owner and Manager');
    const m=Number(k.cmd.minutes);k.assert(Number.isInteger(m)&&m>=1&&m<=30,'Advance the demo clock by 1–30 minutes.');
    const t=Date.parse(k.s.clock+':00Z')+m*60000;k.s.clock=new Date(t).toISOString().slice(0,16);own(k).kmin+=m;keyExpire(k.s);
    return `Demo · simulated clock +${m} min → ${k.s.clock.slice(11)} (${addDays(k.s.date,0)})`;},
};
