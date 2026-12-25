// AF-SYNC-OPS (OPS-01) · Room keys in the production sync layer.
//   server  POST /commands/RequestKey | CancelKey | ReadKey | RecordManualKey | SaveKeyLock | RegisterKeyEncoder
//   The encoder token is only passed back to the caller as the command result: it is never put in a slice or the read cache.
//           GET /keys/log · /keys/locks · /keys/encoder · /keys/cards   (Hcc.Api KeysEndpoints, contracts Hcc.Contracts/Keys)
// The prototype plays the front-desk encoder itself (KEY_AGENT_STEP, KEY_CLOCK, KEY_SIM, KEY_ENCODER): those stay unmapped, the real Key Agent
// runs beside the hotel PC and reports through the server. Events and reasons are the same words on both sides (KEY_EVENTS / KEY_REASONS =
// KeyEvents.All / KeyReasons.All), so they are sent as they are.
// Slice keysX is built from the server: jobs from the log (oldest first), locks by room number, encoder from /keys/encoder, and every card that is
// still to be closed (active, manual or wrongly written) from /keys/cards. Demo-only fields keep their defaults and are never shown.
import {HccClientError} from '../errors';
import {serverId,protoId,protoUserId,utcToClock} from './map';
import type {SyncArea,CommandCtx,LoaderCtx} from './types';
import type {KEYSlice,KEYJob,KEYCard,KEYLock,KEYEncoder,KEYEvent,KEYReason,KEYKind,KEYState} from '../../domain/streams/keys';

const text=(v:unknown)=>String(v??'').trim();
const KEY_PERM_READ='PERM-KEY-001',KEY_PERM_CONFIGURE='PERM-KEY-004';
const holds=(c:Pick<LoaderCtx,'me'>,perm:string)=>c.me.permIds.includes(perm);

export type SrvKeyLogRow={jobId:string;requestedUtc:string;event:string;reason:string|null;roomNo:string|null;bookingNo:string|null;reservationId:number|null;
  requestedBy:number;requestedByName:string;state:string;errorCode:string|null;cardNo:string|null;writtenLate?:boolean;extraCard?:boolean;cards?:number;message?:string|null;hint?:string|null;cardsWritten?:number;partWritten?:boolean;wrong?:boolean};
export type SrvKeyLog={rows:SrvKeyLogRow[];totals:unknown;total:number};
export type SrvKeyLock={roomId:number;roomNo:string;hasLock:boolean;lockNo:number|null;doorId:string|null;doorName:string|null;note:string|null;version:string};
export type SrvKeyEncoder={encoderId:string|null;pcName:string|null;online:boolean;adapter:string|null;detail:string|null;lastSeenUtc:string|null};
export type SrvKeyCard={cardId:number;reservationId:number;roomNo:string;cardNo:string|null;status:string;eventType:string;extraCard?:boolean;late?:boolean;partial?:boolean;wrong?:boolean;issuedUtc:string;endAt:string};

/** The prototype job kind of an event (KeyRules.KindFor). The log row does not carry the kind, so a manually recorded key reads as its event's kind. */
const kindOf=(ev:string):KEYKind=>ev==='extended'?'extend':ev==='cancelled'?'cancel':ev==='read'?'read':'issue_guest';
const DEMO_SIM={cardPresent:true,failNext:false,supportsExtend:false,serial:0};

export function keyJobsFromServer(rows:SrvKeyLogRow[]):KEYJob[]{
  // The server lists newest first; the prototype appends, so the list is oldest first.
  return rows.map(r=>({id:r.jobId,event:r.event as KEYEvent,...(r.reason?{reason:r.reason as KEYReason}:{}),kind:kindOf(r.event),
    ...(r.reservationId?{booking:protoId(r.reservationId)}:{}),...(r.roomNo?{room:r.roomNo}:{}),state:r.state as KEYState,...(r.errorCode?{code:r.errorCode}:{}),
    ...(r.cardNo?{cardNo:r.cardNo.split(', ')[0],cardNos:r.cardNo.split(', ')}:{}),...(r.writtenLate?{writtenLate:true}:{}),...(r.partWritten?{partWritten:true}:{}),...(r.wrong?{wrong:true}:{}),
    ...(r.extraCard?{extraCard:true}:{}),...(r.cards?{cards:r.cards}:{}),...(r.cardsWritten!==undefined?{written:r.cardsWritten}:{}),...(r.message?{message:r.message}:{}),...(r.hint?{hint:r.hint}:{}),by:protoUserId(r.requestedBy),at:utcToClock(r.requestedUtc),timeoutAt:''})).reverse();
}
export function keyCardsFromServer(items:SrvKeyCard[]):KEYCard[]{
  // Oldest first, as the prototype appends them. The list carries no start time, user or reason; nothing on screen needs them.
  return [...items].sort((a,b)=>a.cardId-b.cardId).map(k=>({id:protoId(k.cardId),job:'',event:k.eventType as KEYEvent,...(k.cardNo?{cardNo:k.cardNo}:{}),
    booking:protoId(k.reservationId),room:k.roomNo,from:'',to:k.endAt,by:'',at:utcToClock(k.issuedUtc),status:(k.wrong?'failed':k.status) as KEYCard['status'],
    ...(k.late?{writtenLate:true}:{}),...(k.partial?{partWritten:true}:{}),...(k.extraCard?{extraCard:true}:{})}));
}
export function keyLocksFromServer(rows:SrvKeyLock[]):Record<string,KEYLock>{
  return Object.fromEntries(rows.map(l=>[l.roomNo,{hasLock:l.hasLock,...(l.lockNo?{lockNo:l.lockNo}:{}),...(l.doorName?{doorName:l.doorName}:{}),...(l.note?{note:l.note}:{})}]));
}

export function keyEncoderFromServer(e:SrvKeyEncoder):KEYEncoder{
  return {id:String(e.encoderId),pcName:e.pcName??'',online:!!e.online,...(e.lastSeenUtc?{lastSeen:utcToClock(e.lastSeenUtc)}:{}),
    ...(e.adapter?{adapter:e.adapter}:{}),...(e.detail?{detail:e.detail}:{})};
}

async function loadKeys(c:LoaderCtx):Promise<KEYSlice>{
  const prev=c.current('keysX') as Partial<KEYSlice>|undefined;
  const out:KEYSlice={locks:{},encoderOnline:false,kmin:0,jobs:[],cards:[],sim:{...DEMO_SIM},seq:0};
  if(holds(c,KEY_PERM_READ)){
    const log=await c.api.get<SrvKeyLog>('/keys/log');
    out.jobs=keyJobsFromServer(log.rows??[]);
    const enc=await c.api.get<SrvKeyEncoder>('/keys/encoder');
    out.encoderOnline=!!enc.online;
    if(enc.lastSeenUtc)out.encoderSeen=utcToClock(enc.lastSeenUtc);
    if(enc.online)out.encoderSeenK=0; // kmin stays 0 in production: the server's heartbeat age decides `online`
    if(enc.encoderId)out.encoders=[keyEncoderFromServer(enc)];
    out.cards=keyCardsFromServer((await c.api.get<{items?:SrvKeyCard[]}>('/keys/cards')).items??[]);
  }else if(prev)Object.assign(out,{jobs:[],cards:[]});
  if(holds(c,KEY_PERM_CONFIGURE)){
    const res=await c.api.get<{locks:SrvKeyLock[];encoders?:SrvKeyEncoder[]}>('/keys/locks');
    if(res.encoders)out.encoders=res.encoders.map(keyEncoderFromServer); // every encoder, for the registration screen
    out.locks=keyLocksFromServer(res.locks??[]);
    for(const l of res.locks??[]){c.ids.learn('room',l.roomNo,l.roomId);c.ids.setVersion('keyLock',l.roomNo,l.version);}
  }
  return out;
}

const roomIdOf=(c:CommandCtx,room:string):number=>{
  const id=c.ids.server('room',room);
  if(id===undefined)throw new HccClientError('VALIDATION',`Room ${room} is not known to the server. Refresh and try again.`);
  return id;
};
const optInt=(v:unknown)=>{const n=Number(text(v));return text(v)&&Number.isSafeInteger(n)&&n>0?n:undefined;};

/** What the encoder dialog does with the answer to KEY_ENCODER_REGISTER. `lostBefore` = an earlier try got no answer: the server may have saved the
 *  encoder then, so "already registered" leads to a new token (replace mode) instead of a dead end. */
export type KEYRegisterNext={token:string}|{error:string;/** switch the dialog to replace mode */replace:boolean;/** the server may have saved it */lost:boolean;/** next try is a new request */fresh:boolean};
export function keyRegisterNext(r:{ok:boolean;text?:string;result?:unknown;error?:unknown},lostBefore:boolean):KEYRegisterNext{
  if(r.ok){const token=(r.result as {token?:string|null}|undefined)?.token;
    return token?{token}:{error:'The encoder was saved, but the token could not be shown. Press Replace token to make a new one.',replace:true,lost:false,fresh:true};}
  const code=(r.error as {wireCode?:string;code?:string}|undefined);
  const noAnswer=code?.wireCode==='UNAVAILABLE'||code?.code==='RESULT_UNKNOWN';
  if(lostBefore&&/already registered/i.test(r.text??''))return {error:'The encoder was saved on the first try, but its token was never shown. Press Replace token to make a new one.',replace:true,lost:false,fresh:true};
  return {error:r.text??'Not saved.',replace:false,lost:lostBefore||noAnswer,fresh:!noAnswer};
}

export const keys:SyncArea={
  id:'keys',
  loaders:[{slice:'keysX',async load(c){return loadKeys(c);}}],
  commands:[
    {type:'KEY_REQUEST',reload:['keysX'],async send(c){const k=c.cmd;
      await c.api.command('RequestKey',{reservationId:serverId(k.booking,'Booking'),event:text(k.event),reason:text(k.reason)||undefined,validTo:text(k.validTo)||undefined,cards:Number(k.cards??1),
        ...(k.extraCard===true?{extraCard:true}:{})});}},
    {type:'KEY_MANUAL',reload:['keysX'],async send(c){const k=c.cmd;
      await c.api.command('RecordManualKey',{reservationId:serverId(k.booking,'Booking'),event:text(k.event),reason:text(k.reason)||undefined,note:text(k.note)||undefined,
        ...(k.extraCard===true?{extraCard:true,cards:Number(k.cards??1)}:{}),roomNo:text(k.roomNo)||undefined});}},
    {type:'KEY_CANCEL',reload:['keysX'],async send(c){await c.api.command('CancelKey',{reservationId:serverId(c.cmd.booking,'Booking'),roomNo:text(c.cmd.roomNo)||undefined});}},
    {type:'KEY_READ',reload:['keysX'],async send(c){await c.api.command('ReadKey',{note:text(c.cmd.note)||undefined});}},
    {type:'KEY_ENCODER_REGISTER',reload:['keysX'],async send(c){const k=c.cmd;
      const r=await c.api.command<{encoderId:string;token?:string|null}>('RegisterKeyEncoder',{encoderId:text(k.encoderId),pcName:text(k.pcName),replace:k.replace===true});
      return {result:{encoderId:r.encoderId,token:r.token??null}};}},
    {type:'KEY_LOCK_SAVE',reload:['keysX'],async send(c){const k=c.cmd,room=text(k.room);
      const version=c.ids.version('keyLock',room);
      if(!version)throw new HccClientError('VALIDATION',`The lock mapping of room ${room} has not been loaded. Refresh and try again.`);
      await c.api.command('SaveKeyLock',{roomId:roomIdOf(c,room),hasLock:k.hasLock===true,lockNo:optInt(k.lockNo),doorName:text(k.doorName)||undefined,note:text(k.note)||undefined},
        {expectedVersion:version});}},
  ],
  unmapped:{
    KEY_AGENT_STEP:'Demo encoder: the real Key Agent runs beside the hotel PC and reports through the server.',
    KEY_CLOCK:'Demo clock for the simulated encoder; not on the server.',
    KEY_SIM:'Demo encoder settings; not on the server.',
    KEY_ENCODER:'Demo encoder switch; the real agent reports its own heartbeat.',
  },
};
