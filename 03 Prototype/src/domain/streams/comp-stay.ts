// SF3-C1 · The complimentary stay (DEC-266; owner 19 Dec 2026: the design defaults of D-3 and the five open questions).
// A stay is complimentary when it carries an approved, append-only record (who asked, who approved, why, from which night). While a `set` record
// covers a night, that night posts as ONE Rs 0.00 room line with taxBps 0, no tax, no voucher, and a memo = the agreed rate that was not charged.
// The agreed rate is never changed. Only the ROOM is free (meal plan and extras are charged); the nights always go to folio A (the guest).
// Reasons and words below are the SAME as the server's StayComplimentaryRules (tests pin them word for word on both sides).
// Design note: 05 Delivery Evidence/SF3/sf3-compstay-DESIGN.md.
import type {Booking,CompRecord,Line,RoomChange,State} from '../types';
import {addDays,money} from '../money';
import {staySegments} from './guests';
import {SF_PRIMARY} from './folio-split';
import {gstForFood} from '../gst';
import {catPlan,catPlanNightLine} from './catalogue';

export const CS_KIND='stay-complimentary';                 // the approval kind (server action 'stay-complimentary')
export const CS_MIN_REASON=10,CS_MAX_REASON=200;
/** Reason codes (details.reason); the same on the server (StayComplimentaryRules). */
export const CS_REASON_CODES=['COMP_REASON','COMP_STATUS','COMP_ALREADY','COMP_NOT_MARKED','COMP_PENDING','COMP_APPROVER','COMP_INVOICED','COMP_NO_NIGHTS','COMP_USE_COMPLIMENTARY','COMP_BILL_CORRECTION','COMP_LOCKED_PERIOD'] as const;
export type CSReason=typeof CS_REASON_CODES[number];
export const CS_TEXT:Record<Exclude<CSReason,'COMP_LOCKED_PERIOD'>,string>={
  COMP_REASON:`Give the reason for the complimentary stay (${CS_MIN_REASON} to ${CS_MAX_REASON} characters).`,
  COMP_STATUS:'Only a confirmed or in-house stay can be made complimentary. For a stay that has left, raise a credit note.',
  COMP_ALREADY:'This stay is already complimentary.',
  COMP_NOT_MARKED:'This stay is not complimentary.',
  COMP_PENDING:'A complimentary request for this stay is already waiting for approval.',
  COMP_APPROVER:'A complimentary stay is approved by a Manager or the Owner.',
  COMP_INVOICED:'A tax invoice has already been issued for this stay. Raise a credit note instead.',
  COMP_NO_NIGHTS:'There is no open night left to change. The nights already on a closed day keep what was charged.',
  COMP_USE_COMPLIMENTARY:'A free stay is not a rate of ₹0. Use “Make complimentary” (reason and approval).',
  COMP_BILL_CORRECTION:'This night was complimentary. Its approval is the record: revoke the complimentary stay first, or raise a credit note for any extra charge.',
};
export const csLockedText=(date:string,what:string)=>`The change is booked on ${date}, which is in a locked ${what}. Unlock it first (Owner), then try again.`;
/** Label suffix of a complimentary night (the visible marker on the line and the invoice). */
export const CS_NIGHT_SUFFIX=' · Complimentary';
export const csNightLabel=(date:string)=>`Room night · ${date}${CS_NIGHT_SUFFIX}`;

/** The first night of `log` that a record applies to is `from`; the LAST record with from <= date decides (a later request wins on the same date). */
export function csNightOn(b:Pick<Booking,'complimentaryLog'>,date:string):boolean{
  const log=b.complimentaryLog;if(!log?.length)return false;
  let kind:CompRecord['kind']|undefined;
  for(const r of log)if(r.from<=date)kind=r.kind;
  return kind==='set';
}
/** True when any night of the stay between `from` and `to` (both inclusive) is covered by a `set` record (readers that list a stay by its dates). */
export function csCoversAny(b:Booking,from:string,to:string):boolean{
  if(!b.complimentaryLog?.length)return false;
  for(let d=b.arrival>from?b.arrival:from;d<b.departure&&d<=to;d=addDays(d,1))if(csNightOn(b,d))return true;
  return false;
}
/** The record that set the stay free for `date` (for the approver / reason columns), or undefined. */
export function csRecordOn(b:Pick<Booking,'complimentaryLog'>,date:string):CompRecord|undefined{
  let hit:CompRecord|undefined;
  for(const r of b.complimentaryLog??[])if(r.from<=date)hit=r;
  return hit&&hit.kind==='set'?hit:undefined;
}
/** A complimentary night = a live room line (not a reversal, not reversed, not a rest line) with amount 0 AND a memo. A Rs 0 night without a memo
 *  (a legacy zero-rate edit) is NOT a complimentary night. */
export const isCompNight=(b:Pick<Booking,'lines'>,l:Pick<Line,'id'|'kind'|'amount'|'memo'|'reversalOf'|'nightRestOf'>):boolean=>
  l.kind==='room'&&l.amount===0&&l.memo!==undefined&&!l.reversalOf&&!l.nightRestOf&&!b.lines.some(x=>x.reversalOf===l.id);
/** The memo value of the stay's live complimentary nights on `date` (0 when none). */
export const csMemoOn=(b:Booking,date:string):number=>b.lines.reduce((a,l)=>a+(l.date===date&&isCompNight(b,l)?l.memo!:0),0);
/** The memo value of the whole stay: every night a `set` record covers, at the Rs 0 line's memo when it is posted, else at the agreed rate. */
export function csMemoOfStay(b:Booking):number{
  let memo=0;
  for(let d=b.arrival;d<b.departure;d=addDays(d,1)){
    if(!csNightOn(b,d))continue;
    const l=b.lines.find(x=>x.date===d&&isCompNight(b,x));
    memo+=l?l.memo!:b.rate;
  }
  return memo;
}
/** Live complimentary nights of a stay and their memo total. */
export function csNightsOf(b:Booking):{nights:number;memo:number}{
  let nights=0,memo=0;for(const l of b.lines)if(isCompNight(b,l)){nights++;memo+=l.memo!;}
  return {nights,memo};
}

/** The nights the record in force covers on screen: the posted free nights, or (before the night audit has posted any) every night of the stay the record covers, valued at the agreed rate.
 *  The note and the stop dialog use this so a fresh approval does not read "0 nights · Rs 0" (screens pass F1). */
export function csCoveredNights(b:Booking):{nights:number;memo:number;posted:boolean}{
  // D32-1 (fix round 9): ONE meaning: every night the record covers that is not charged: a posted free night at its memo, a night not posted yet at the agreed rate. (Before, the count switched to "posted free nights only" as soon as
  // one night was posted, so a stay with 2 free nights said 2, then 1 after the first night audit, then 2 again.) D31-2: a night with a live CHARGED room line (a free night charged to the company, DEC-328) is not covered.
  let nights=0,memo=0,unposted=0;
  for(let d=b.arrival;d<b.departure;d=addDays(d,1)){
    const live=b.lines.filter(l=>l.kind==='room'&&l.date===d&&!l.reversalOf&&!l.nightRestOf&&!b.lines.some(r=>r.reversalOf===l.id));
    const free=live.find(l=>isCompNight(b,l));
    if(free){nights++;memo+=free.memo!;continue;}
    if(live.some(l=>l.amount>0))continue;
    if(csNightOn(b,d)){nights++;memo+=b.rate;unposted++;}
  }
  return {nights,memo,posted:unposted===0};
}

/** The one Rs 0 room line of a complimentary night: taxBps 0, memo = the agreed rate, on folio A whatever the room route says. */
export const csNightLine=(b:Booking,date:string):Line=>({id:`night:${b.id}:${date}`,label:csNightLabel(date),amount:0,date,kind:'room',taxBps:0,memo:b.rate,folio:SF_PRIMARY});
/** The meal-plan line of a complimentary night: charged normally; a BUNDLED plan has no priced room to be the principal supply, so it posts as a stand-alone
 *  food line at the restaurant slab (a CA point). Mirrors catPlanNight otherwise (one plan line per night, id plan:<booking>:<date>). */
export function csPlanNight(s:State,b:Booking,date:string):void{
  if(!b.plan)return;
  const p=catPlan(s,b.plan);if(!p)return;
  const line=catPlanNightLine(s,b,date);
  if(!line||b.lines.some(l=>l.id===line.id))return;
  if(p.gst==='bundled'){const {planBundled:_pb,...rest}=line;void _pb;b.lines.push({...rest,taxBps:gstForFood(s,date).bps});return;}
  b.lines.push(line);
}

/** The room changes of a stay, oldest first: from the segments (where and when), enriched with who and why from `roomChanges` when recorded. */
export function stayRoomChanges(b:Booking):RoomChange[]{
  const segs=staySegments(b),out:RoomChange[]=[];
  for(let i=1;i<segs.length;i++){
    if(segs[i].room===segs[i-1].room)continue;
    const rec=(b.roomChanges??[]).find(c=>c.date===segs[i].from&&c.to===segs[i].room&&c.from===segs[i-1].room);
    out.push({date:segs[i].from,from:segs[i-1].room,to:segs[i].room,by:rec?.by??'',reason:rec?.reason??''});
  }
  return out;
}
/** "Room 201 → 205 on 2 Dec" for the stay card. */
export function roomChangeLabel(c:RoomChange):string{
  const [,m,d]=c.date.split('-');const mon=['Jan','Feb','Mar','Apr','May','Jun','Jul','Aug','Sep','Oct','Nov','Dec'][Number(m)-1];
  return `Room ${c.from} → ${c.to} on ${Number(d)} ${mon}`+(c.reason?` · ${c.reason}`:'');
}
/** The room a night belongs to: the segment that contains the date (a night belongs to the stay, never to a room's "free night"). */
export function roomOnNight(b:Booking,date:string):string{
  const segs=staySegments(b);let room=b.room;
  for(const g of segs)if(g.from<=date&&(!g.to||date<g.to))room=g.room;
  return room;
}
export const csMemoText=(nights:number,memo:number)=>`Nights covered: ${nights} · value not charged: ${money(memo)}`;

/** Part 2: the pending-approval decision (APPROVAL kind 'stay-complimentary') lives in handlers/folio.ts (csDecide). */
/** D28-T6: the toast after the Make / Stop complimentary dialog. A Manager or the Owner approves in the same step; anyone else only files a request that waits for one of them. */
export const csToastText=(approves:boolean,revoke:boolean):string=>approves?(revoke?'Complimentary stay stopped':'Complimentary stay approved'):(revoke?'Stopping the complimentary stay was requested - it waits for a Manager or the Owner':'Complimentary stay requested - it waits for a Manager or the Owner to approve it');
export const CS_PENDING_WIRED=true; // part 2: a non-approver files a pending approval; handlers/folio.ts decides it (csDecide)
