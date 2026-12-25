// Module 14 · Group & corporate — pure helpers, selectors and the state slice type. Exported names MUST start with 'grp' / 'GRP' (shared mock namespace).
// Company accounts (negotiated rate, credit limit), group blocks (allotment per room type, cut-off, auto-release),
// rooming-list pickup, pickup report and a read-only master folio. See 02 Planning/modules/HCC_Module_14_Group_Corporate_Spec.md.
import type {State,Booking} from '../types';
import {available,availableRaw,registerRoomHold,totals} from '../selectors';
import {gstForRoomNight,gstForFood,gstLineTax,gstSplit,gstStayTax} from '../gst';
import {addDays,nights,money} from '../money';
import {rmsOffline} from './roomoffline';
import {sfView,sfFolios,sfIsSplit,sfCompanyFolio,sfCompanyFolios,sfReceiptCompanyOf,sfRouteTarget,sfBlockCompanyOf,SF_PRIMARY} from './folio-split'; // SF2B-GRPSPLIT: sfReceiptCompanyOf, sfBlockCompanyOf, SF_PRIMARY // F8-SF-DOMAIN
import {catPlanNightLine} from './catalogue'; // SF2B-MEALS20
import {sfCapOn,sfCapShare} from './folio-cap'; // SF2B-CAP
import {csNightOn} from './comp-stay'; // D31-3: the same test the night posting uses (commands.ts addNight)

export type GRPCompany={id:string;name:string;
  /** GSTIN-format placeholder — always fictional in this prototype. */
  gstin:string;contact:string;phone:string;email:string;city:string;
  /** Negotiated nightly rate per room type (paise). Missing type = rack rate. */
  rates:Record<string,number>;
  /** Credit limit in paise. DEC-076: 0 = no credit (nothing may be billed to the account on credit); set by the Owner only. */
  creditLimit:number;
  /** Receivable carried in from before this demo (paise, simulated AR). */
  openingOutstanding:number;
  limitHistory?:{from:number;to:number;at:string;actor:string;reason:string;request?:string}[];
  /** Production only: the server's credit figures (GET /groups/companies); grpCredit() shows these instead of the local estimate. */
  credit?:GRPServerCredit;
  /** ACC-2 flows (contract §8, DEC-157): false = retired (hidden from pickers; no new booking, block or credit). Absent = active. Retiring
   *  refuses a non-zero 1110/<company> balance, open stays and open blocks (grpRetireBlocker + accPartyRetireBlocker). */
  active?:boolean;
};
/** The server's credit picture of a company (DEC-076; paise). Items: receivable | payment | stay | group with a booking / invoice / group reference. */
export type GRPServerCredit={exposure:number;receivable:number;openStays:number;groupMasters:number;remaining:number;items:{kind:string;id:string;reference:string;amount:number}[]};
/** Money received from a company against its company-credit receivable (DEC-076): non-cash, never more than it owes; frees credit. */
export type GRPCompanyPayment={id:string;company:string;amount:number;method:string;reference:string;invoice?:string;date:string;actor:string;at:string;
  /** ACC-2 (contract §4 A9): TDS the company deducted (paise; absent = none). It settles the receivable with `amount` (Dr 1360 TDS receivable). */ tds?:number};
export type GRPBlockStatus='Open'|'Released'|'Cancelled';
export type GRPBlock={id:string;name:string;
  /** Company account ID (optional — e.g. a wedding party has none). */
  company?:string;billTo:'company'|'guest';
  arrival:string;departure:string;
  /** Last business date on which rooms may be picked up. Unpicked rooms are released when the business date passes it. */
  cutoff:string;
  /** Rooms held per room type. */
  allot:Record<string,number>;
  /** Agreed block rate per room type (paise). */
  rates:Record<string,number>;
  /** Rooms released per room type (auto at cut-off or manual). */
  released:Record<string,number>;
  members:{booking:string;type:string}[];
  status:GRPBlockStatus;releasedBy?:string;releasedAt?:string;cancelReason?:string;
  contact?:string;notes?:string;createdBy:string;createdAt:string;
};
export type GRPLimitRequest={id:string;company:string;from:number;to:number;reason:string;actor:string;at:string;status:'Pending'|'Approved'|'Rejected';approver?:string;decidedAt?:string;note?:string};
export type GRPOverride={id:string;block:string;company:string;exposure:number;limit:number;reason:string;actor:string;at:string};
/** State slice for this module, stored at s.groupsX (optional; absent in old saves → treat as empty). `overrides` = credit-limit overrides
 *  recorded before DEC-076 (history only: a refusal can no longer be overridden). `payments` (DEC-076) is absent in old saves. */
export type GRPState={companies:GRPCompany[];blocks:GRPBlock[];requests:GRPLimitRequest[];overrides:GRPOverride[];payments?:GRPCompanyPayment[]};
export const grpEmpty=():GRPState=>({companies:[],blocks:[],requests:[],overrides:[],payments:[]});
export const grpSlice=(s:State):GRPState=>{const x=s.groupsX as Partial<GRPState>|undefined;
  return {companies:x?.companies??[],blocks:x?.blocks??[],requests:x?.requests??[],overrides:x?.overrides??[],payments:x?.payments??[]};};

// ── DEC-080 (audit A02b-04): no group blocks in production until pickup, release, cancel and re-allot exist ──
/** Shown by the production client (and by the server, GroupBlockOptions.RefusalMessage, option Hcc:GroupBlocks:Enabled, default off). The demo build is unchanged. */
export const GRP_BLOCKS_REFUSAL='Group blocks are not available yet: pickup and release are still being built. Book the rooms as separate reservations.';
let blocksOnServer=false;
/** Whether the production client sends GRP_BLOCK_CREATE. Follows the server option Hcc:GroupBlocks:Enabled (Wave D5): GET /configuration/values
 *  carries it as groupBlocksEnabled and the admin area's configX loader (sync/admin.ts loadConfig) calls grpSetBlocksOnServer with it, so the
 *  server switch alone turns group blocks on. Off until that read says otherwise (also with an older server that does not send it). */
export const grpBlocksOnServer=()=>blocksOnServer;
export function grpSetBlocksOnServer(on:boolean){blocksOnServer=on;}
/** Ensure the slice exists on a (cloned) state and return it for mutation. */
export function grpEnsure(s:State):GRPState{const x=grpSlice(s);s.groupsX=x;return x;}

/** Room types in display order (as they occur in the room list). */
export function grpRoomTypes(s:State):string[]{return [...new Set(s.rooms.map(r=>r.type))];}
export const GRP_ACTIVE:Booking['status'][]=['Held','Confirmed','In house','Departed'];
export const grpCompany=(s:State,id?:string)=>id?grpSlice(s).companies.find(c=>c.id===id):undefined;
export const grpBlock=(s:State,id?:string)=>id?grpSlice(s).blocks.find(b=>b.id===id):undefined;
/** Member bookings that still count as picked up (cancelled / no-show / expired members give the room back while the block is open). */
export function grpMembers(s:State,blk:GRPBlock){return blk.members.map(m=>({...m,b:s.bookings.find(b=>b.id===m.booking)})).filter((m):m is {booking:string;type:string;b:Booking}=>!!m.b);}
export function grpPicked(s:State,blk:GRPBlock,type?:string){return grpMembers(s,blk).filter(m=>(!type||m.type===type)&&GRP_ACTIVE.includes(m.b.status)&&!(m.b.status==='Held'&&m.b.holdUntil&&s.clock>=m.b.holdUntil)).length;}
/** Effective status: an Open block whose cut-off has passed is due for auto-release (shown as Released before the sweep persists it). */
export function grpStatus(s:State,blk:GRPBlock):GRPBlockStatus{return blk.status==='Open'&&s.date>blk.cutoff?'Released':blk.status;}
export const grpReleaseDue=(s:State,blk:GRPBlock)=>blk.status==='Open'&&s.date>blk.cutoff;
export function grpRemaining(s:State,blk:GRPBlock,type:string){return grpStatus(s,blk)==='Open'?Math.max(0,(blk.allot[type]||0)-grpPicked(s,blk,type)):0;}
/** Rooms of a type free for every night of [a, d) under the shared availability check. */
export function grpFreeRooms(s:State,type:string,a:string,d:string){return s.rooms.filter(r=>r.type===type&&!rmsOffline(r,a,d)&&availableRaw(s,r.id,a,d)).map(r=>r.id);}
/** Rooms free for a block's own pickup: not booked/blocked and not held by ANOTHER block (its own held rooms first). */
export function grpPickupRooms(s:State,blk:GRPBlock,type:string,a:string,d:string){
  const own=grpHolds(s).filter(h=>h.block===blk.id&&h.type===type).map(h=>h.room);
  const free=grpFreeRooms(s,type,a,d).filter(r=>!grpHolds(s).some(h=>h.room===r&&h.block!==blk.id&&a<h.d&&d>h.a));
  return [...own.filter(r=>free.includes(r)),...free.filter(r=>!own.includes(r))];
}
/** Specific rooms held for open blocks' unpicked allotment (deterministic: blocks by arrival; rooms in service only, original rooms
 *  before rooms added later (Room.addedOn), highest number first).
 *  These rooms show as Blocked on the room board/calendar and are not bookable except through the block's rooming list. */
export type GRPHold={room:string;block:string;type:string;a:string;d:string;label:string};
const grpHoldMemo=new WeakMap<State,{fp:string;holds:GRPHold[]}>();
export function grpHolds(s:State):GRPHold[]{
  const blocks=grpSlice(s).blocks;if(!blocks.length)return [];
  // Only bookings that can matter to a hold (live ones, and block members for pickup counts) enter the fingerprint — history stays (Departed, Cancelled) do not.
  const members=new Set(blocks.flatMap(b=>b.members.map(m=>m.booking)));
  const fp=s.date+'|'+s.clock+'|'+s.bookings.filter(b=>b.status==='Held'||b.status==='Confirmed'||b.status==='In house'||members.has(b.id)).map(b=>b.id+b.status+b.room+b.arrival+b.departure+(b.holdUntil||'')).join(',')+'|'+JSON.stringify(blocks)+'|'+s.rooms.map(r=>r.id+(r.blocked?1:0)+(r.blockFrom||'')+(r.blockTo||'')+(r.status||'')+(r.retiredOn||'')+(r.ooo?JSON.stringify(r.ooo):'')+(r.addedOn||'')).join(',');
  const m=grpHoldMemo.get(s);if(m&&m.fp===fp)return m.holds;
  const holds:GRPHold[]=[];
  const open=blocks.filter(b=>grpStatus(s,b)==='Open'&&b.departure>s.date).sort((x,y)=>x.arrival.localeCompare(y.arrival)||x.id.localeCompare(y.id));
  for(const blk of open){const a=blk.arrival<s.date?s.date:blk.arrival,d=blk.departure;
    for(const type of Object.keys(blk.allot)){let n=grpRemaining(s,blk,type);if(n<=0)continue;
      // V14-5: retired / out-of-order rooms cannot carry an allotment; rooms added through the rooms master (addedOn) come after the
      // rooms that were there before (oldest first), so a room added today stays bookable while older free rooms can hold the block.
      const cands=s.rooms.filter(r=>r.type===type&&!rmsOffline(r,a,d))
        .sort((x,y)=>(x.addedOn??'').localeCompare(y.addedOn??'')||y.id.localeCompare(x.id,undefined,{numeric:true})).map(r=>r.id)
        .filter(r=>availableRaw(s,r,a,d)&&!holds.some(h=>h.room===r&&a<h.d&&d>h.a));
      for(const room of cands){if(n--<=0)break;holds.push({room,block:blk.id,type,a,d,label:`Group hold · ${blk.id} ${blk.name}`});}
    }}
  grpHoldMemo.set(s,{fp,holds});return holds;
}
registerRoomHold((s,room,a,d,exempt)=>{const h=grpHolds(s).find(h=>h.room===room&&h.block!==exempt&&a<h.d&&d>h.a);return h?{id:h.block,label:h.label}:undefined;});
/** Unpicked rooms of a type held by OTHER open blocks whose stay overlaps [a, d) — the module's own soft hold. */
export function grpHeldElsewhere(s:State,type:string,a:string,d:string,except=''){return grpSlice(s).blocks.filter(b=>b.id!==except&&a<b.departure&&d>b.arrival).reduce((n,b)=>n+grpRemaining(s,b,type),0);}
export type GRPLine={type:string;allot:number;picked:number;released:number;remaining:number;rate:number;free:number;atRisk:boolean;pct:number};
/** Per-type allotment / pickup / release figures for one block. `atRisk` = shared availability shows fewer free rooms than the block still needs. */
export function grpLines(s:State,blk:GRPBlock):GRPLine[]{
  const st=grpStatus(s,blk);
  return Object.keys(blk.allot).filter(t=>blk.allot[t]>0||(blk.released[t]||0)>0).map(type=>{
    const allot=blk.allot[type]||0,picked=grpPicked(s,blk,type);
    const released=(blk.released[type]||0)+(grpReleaseDue(s,blk)?Math.max(0,allot-picked):0);
    const remaining=st==='Open'?Math.max(0,allot-picked):0;
    const free=st==='Open'&&blk.departure>s.date?grpFreeRooms(s,type,blk.arrival<s.date?s.date:blk.arrival,blk.departure).length:0;
    const base=allot+(blk.released[type]||0);
    return {type,allot:base,picked,released,remaining,rate:blk.rates[type]||0,free,atRisk:st==='Open'&&free<remaining,pct:base?Math.round(picked/base*100):0};
  });
}
export function grpBlockTotals(s:State,blk:GRPBlock){const l=grpLines(s,blk);const sum=(k:keyof GRPLine)=>l.reduce((a,x)=>a+(x[k] as number),0);
  const allot=sum('allot'),picked=sum('picked');return {allot,picked,released:sum('released'),remaining:sum('remaining'),pct:allot?Math.round(picked/allot*100):0,atRisk:l.some(x=>x.atRisk),nights:nights(blk.arrival,blk.departure)};}
/** Days from the business date to the cut-off (negative = passed). */
export function grpDaysToCutoff(s:State,blk:GRPBlock){return nights(s.date,blk.cutoff);}

/** Release every open block whose cut-off has passed (mutates s). Returns the released block IDs. Idempotent. */
export function grpSweep(s:State):string[]{
  const x=s.groupsX as GRPState|undefined;if(!x?.blocks)return [];
  const out:string[]=[];
  for(const blk of x.blocks)if(grpReleaseDue(s,blk)){
    for(const t of Object.keys(blk.allot)){const picked=grpPicked(s,blk,t),free=Math.max(0,blk.allot[t]-picked);blk.released[t]=(blk.released[t]||0)+free;blk.allot[t]=picked;}
    blk.status='Released';blk.releasedBy='auto';blk.releasedAt=s.clock;out.push(blk.id);
  }
  return out;
}

/** Estimated unpaid value of a stay: posted lines + unposted agreed nights, GST per night, less net payments. Company credit stays owed. */
export function grpBookingExposure(s:State,b:Booking,withPlan=true){
  if(!GRP_ACTIVE.includes(b.status))return 0;
  const t=totals(b);let net=t.net,tax=t.tax;
  if(b.status!=='Departed')for(let d=b.arrival;d<b.departure;d=addDays(d,1))if(!b.lines.some(l=>l.kind==='room'&&l.date===d)){
    // TN2 (inventory note 4): a single-folio stay counts the meal plan of every unposted night like a split company folio does (sfFolioExposure) and the server estimate does:
    // a separate plan = its own line at the food rate; a bundled plan rides with the night, both at the slab of (rate + add-on). `withPlan` false = the group ledger's member estimate, which never counted plans.
    const pl=withPlan?catPlanNightLine(s,b,d):undefined,bundled=!!pl?.planBundled;
    // D31-3 (fix round 9): a night that will post FREE (csNightOn: scope and start date included, as addNight decides) adds no room money; its meal plan is still charged exactly as csPlanNight posts it
    // (a bundled plan becomes its own food line at the restaurant slab, a separate plan is the line as it is)
    if(csNightOn(b,d)){if(pl){net+=pl.amount;tax+=gstLineTax(pl.amount,bundled?gstForFood(s,d).bps:pl.taxBps);}continue;}
    net+=b.rate;tax+=gstLineTax(b.rate,bundled?pl!.taxBps:gstForRoomNight(s,d,b.rate).bps);
    if(pl){net+=pl.amount;tax+=gstLineTax(pl.amount,pl.taxBps);}
  }
  return Math.max(0,net+tax-t.paid);
}
// F8-SF-DOMAIN · D7 per company folio (SF-CONTRACT §7.2)
/** Exposure of one folio of a split stay: that folio's posted lines + GST, plus the agreed room nights not yet posted when `room` is routed
 *  to it (GST per night), less what was paid on that folio; never below 0. The stay's other folios never count. */
export function sfFolioExposure(s:State,b:Booking,folio:string){
  if(!GRP_ACTIVE.includes(b.status))return 0;
  const v=sfView(b,folio),t=totals(v);let net=t.net,tax=t.tax;
  const f=sfFolios(b).find(x=>x.id===folio);
  if(b.status!=='Departed'&&f&&sfRouteTarget(b,'room')===folio)for(let d=b.arrival;d<b.departure;d=addDays(d,1))if(!b.lines.some(l=>l.kind==='room'&&l.date===d)&&!csNightOn(b,d)){ // D31-3: a night that will post free adds no room money to any folio (its plan is counted with the extras below)
    const pl=catPlanNightLine(s,b,d),bundled=!!pl?.planBundled; // SF2B-MEALS20 fix 1: a bundled plan's add-on rides with the night, both at the slab of (rate + add-on)
    // SF2B-CAP (owner 2 Dec 2026, SFQ-2): an unposted night puts min(rate, cap) on the capped company folio, GST at the slab of the FULL night; the guest's share is never company exposure
    const part=sfCapShare(sfCapOn(b,folio),b.rate);
    net+=part;tax+=gstLineTax(part,bundled?pl!.taxBps:gstForRoomNight(s,d,b.rate).bps);
    if(bundled){net+=pl!.amount;tax+=gstLineTax(pl!.amount,pl!.taxBps);}
  }
  // FIX10 point 12: folio A also takes the REST of an unposted night that a cap on another folio does not cover (sfNightLines posts it there). Only folio A's figure changes: it is read for
  // the block company of a split member (sfStayExposureFor); without this the block's company saw the rest only after the night had posted.
  const roomAt=sfRouteTarget(b,'room'),capElse=folio===SF_PRIMARY&&roomAt!==SF_PRIMARY?sfCapOn(b,roomAt):undefined;
  if(b.status!=='Departed'&&capElse!==undefined)for(let d=b.arrival;d<b.departure;d=addDays(d,1))if(!b.lines.some(l=>l.kind==='room'&&l.date===d)&&!csNightOn(b,d)){
    const rest=b.rate-sfCapShare(capElse,b.rate),pl=catPlanNightLine(s,b,d);
    if(rest>0){net+=rest;tax+=gstLineTax(rest,pl?.planBundled?pl.taxBps:gstForRoomNight(s,d,b.rate).bps);}
  }
  // SF2B-MEALS20 (owner 2 Dec 2026, SFQ-3): the agreed nights not yet posted bring their separately priced meal plan only to the folio `extras` is routed to (a plan is posted as its own line
  // and goes through the extras route); a folio that holds only `room` no longer counts it (it never counted add-ons of unposted nights before; the posted plan lines now sit on the extras folio)
  if(b.status!=='Departed'&&f&&sfRouteTarget(b,'extras')===folio)for(let d=b.arrival;d<b.departure;d=addDays(d,1))if(!b.lines.some(l=>l.kind==='room'&&l.date===d)){const pl=catPlanNightLine(s,b,d),free=csNightOn(b,d);
    // D31-3: on a free night even a bundled plan posts as its own food line (csPlanNight) at the restaurant slab, on the extras route
    if(pl&&(!pl.planBundled||free)){net+=pl.amount;tax+=gstLineTax(pl.amount,pl.planBundled?gstForFood(s,d).bps:pl.taxBps);}}
  // /SF2B-MEALS20
  return Math.max(0,net+tax-t.paid);
}
/** What a live stay adds to company `c`'s exposure: a split stay with a company folio counts only that folio (and nothing when the folio names
 *  another company); any other stay counts whole (grpBookingExposure), as before F8. */
export function sfStayExposureFor(s:State,b:Booking,companyId:string){
  // SF2B-TWOCO (owner 2 Dec 2026, SFQ-14): a stay may have one company folio per company; each company counts only its own folio of the stay
  const cfs=sfIsSplit(b)?sfCompanyFolios(b):[];
  // SF2B-GRPSPLIT (SFQ-10): on a split member of a bill-to-company block only the room on folio A reaches the block company (the group master pays it); each company folio belongs to its payer.
  // As on the server: with any company folio on the stay, nobody else is charged the rest (a block company that also holds a folio, not reachable from the screens, counts both: audit N1)
  if(cfs.length){
    const blockCo=sfBlockCompanyOf(s,b);
    return (blockCo===companyId?grpRoomShare(s,b):0)+cfs.filter(f=>f.payer.ref===companyId).reduce((a,f)=>a+sfFolioExposure(s,b,f.id),0);
  }
  // DEC-335 (audit F5) / DEC-336: a member of a bill-to-company block with no company folio is shared out as the server routes by default, split or not:
  // the room (lines, discounts, tax, agreed nights of folio A) to the block company's group master; the rest, less what the guest paid, to the member's own company (which may be the block company), if it has one
  const master=sfBlockCompanyOf(s,b);
  if(master){
    // N2: the rest is what the room does not take, by the room money as it is (a discount with no room on folio A makes it negative, as the server's master share is)
    const money=grpRoomMoney(s,b),rest=companyId===b.company?.account?Math.max(0,grpBookingExposure(s,{...b,receipts:[]})-money-totals(b).paid):0;
    return (companyId===master?Math.max(0,money):0)+rest;
  }
  return grpBookingExposure(s,b);
}
/** Room money of a live stay with GST: posted room and discount lines (and their reversals), plus the agreed room nights not yet posted.
 *  On a split stay only folio A reaches the group master: its own lines, and of an unposted night the part a cap on the room folio leaves to A. */
function grpRoomShare(s:State,b:Booking){return Math.max(0,grpRoomMoney(s,b));}
/** The same before the floor at 0 (negative when discounts outweigh the room). */
function grpRoomMoney(s:State,b:Booking){
  if(!GRP_ACTIVE.includes(b.status))return 0;
  const split=sfIsSplit(b),lines=split?sfView(b,SF_PRIMARY).lines:b.lines,roomAt=split?sfRouteTarget(b,'room'):SF_PRIMARY,cap=roomAt===SF_PRIMARY?undefined:sfCapOn(b,roomAt);
  const roomIds=new Set(lines.filter(l=>l.kind==='room'||l.kind==='discount').map(l=>l.id));
  const t=totals({...b,lines:lines.filter(l=>roomIds.has(l.id)||(l.reversalOf!==undefined&&roomIds.has(l.reversalOf)))});
  let money=t.net+t.tax;
  if(b.status!=='Departed')for(let d=b.arrival;d<b.departure;d=addDays(d,1))if(!b.lines.some(l=>l.kind==='room'&&l.date===d)&&!csNightOn(b,d)){
    const onA=roomAt===SF_PRIMARY?b.rate:cap===undefined?0:b.rate-sfCapShare(cap,b.rate);
    if(onA<=0)continue;
    const pl=catPlanNightLine(s,b,d);
    money+=onA+gstLineTax(onA,pl?.planBundled?pl.taxBps:gstForRoomNight(s,d,b.rate).bps);
  }
  return money;
}
// F8-SF-DOMAIN end
/** Bookings billed to a company account (DEC-076: an explicit link, as on the server): members of its bill-to-company blocks plus
 *  bookings whose company names the account (`company.account`). A company typed by name only is invoice details, not billed to it. */
export function grpCompanyBookings(s:State,c:GRPCompany):Booking[]{
  const ids=new Set<string>();
  for(const blk of grpSlice(s).blocks)if(blk.company===c.id&&blk.billTo==='company')blk.members.forEach(m=>ids.add(m.booking));
  for(const b of s.bookings)if(b.company?.account===c.id)ids.add(b.id);
  // F8-SF-DOMAIN: a split stay whose live company folio names the account (SF-CONTRACT §7.2)
  for(const b of s.bookings)if(b.folios&&sfCompanyFolio(b,c.id))ids.add(b.id);
  // F8-SF-DOMAIN end
  return s.bookings.filter(b=>ids.has(b.id));
}
/** The company account a booking is billed to (its own link, else its bill-to-company block), or undefined. */
export function grpAccountOf(s:State,b:Booking):GRPCompany|undefined{
  if(b.company?.account)return grpCompany(s,b.company.account);
  const blk=grpSlice(s).blocks.find(x=>x.billTo==='company'&&x.company&&x.members.some(m=>m.booking===b.id));
  return blk?grpCompany(s,blk.company):undefined;
}
/** Money received from the company (DEC-076). */
export const grpPaid=(s:State,c:GRPCompany)=>(grpSlice(s).payments??[]).filter(p=>p.company===c.id).reduce((a,p)=>a+p.amount+(p.tds??0),0); // ACC-2 tds: TDS deducted settles too (A9)
/** Whether a receipt of a booking billed to `c` is company credit `c` owes (receivable and statement alike): on a booking without folios the company it is billed to (DEC-335 F5);
 *  SF2B-TWOCO: on a split stay with company folios only the receipts of THIS company's folio. */
export function grpCreditOwedBy(s:State,c:GRPCompany,b:Booking,r:Booking['receipts'][number]){
  return r.kind==='company-credit'&&(!!b.folios?.length||(grpAccountOf(s,b)?.id??c.id)===c.id)&&(!sfIsSplit(b)||sfReceiptCompanyOf(s,b,r)===c.id||!sfCompanyFolios(b).length);
}
/** Company-credit receivable: opening outstanding + company credit given at checkout on its bookings − payments received (never below 0). */
export function grpReceivable(s:State,c:GRPCompany){
  const credit=grpCompanyBookings(s,c).reduce((a,b)=>a+b.receipts.filter(r=>grpCreditOwedBy(s,c,b,r)).reduce((x,r)=>x+r.amount,0),0);
  return Math.max(0,c.openingOutstanding+credit-grpPaid(s,c));
}
/**
 * DEC-076 exposure (paise), the prototype's figure: the receivable (opening outstanding + company credit − payments) plus every live
 * booking billed to the company (Held, Confirmed, In house: posted + agreed unposted nights + GST − what the guest paid; grpBookingExposure).
 * A departed stay counts only through the company credit it left.
 * The server counts the unposted nights of group members too (DEC-335), but only the share its charge routing sends to the group master. This model has no routing rules of its own, so it takes
 * the server's default ones (room to the master, extras to the guest, DEC-336) in sfStayExposureFor; a member billed to the block company itself counts the room plus the rest less what the guest paid.
 */
export function grpExposure(s:State,c:GRPCompany){
  return grpReceivable(s,c)+grpCompanyBookings(s,c).filter(b=>b.status!=='Departed').reduce((a,b)=>a+sfStayExposureFor(s,b,c.id),0); // F8-SF-DOMAIN: per company folio
}
/** FIX10 (in-house rate increase; server CompanyCreditCheck.WatchAsync): call BEFORE the change. The returned check, run after it, gives the refusal of the first company
 *  carrying the stay whose exposure the change raised beyond its limit (no override), else undefined. Each company is judged once. */
export function grpRiseWatch(s:State,x:Booking,judges:(companyId:string)=>boolean=()=>true):()=>string|undefined{
  const cos=grpSlice(s).companies.filter(c=>judges(c.id)&&grpCompanyBookings(s,c).some(y=>y.id===x.id)),before=new Map(cos.map(c=>[c.id,grpExposure(s,c)]));
  return()=>{
    for(const co of cos){
      const after=grpExposure(s,co);
      if(after<=before.get(co.id)!)continue;
      const subject=sfStayExposureFor(s,x,co.id),refusal=grpCreditRefusal(co,after-subject,subject,'booking');
      if(refusal)return refusal;
    }
    return undefined;
  };
}
export type GRPCreditLevel='ok'|'near'|'over'|'none';
export function grpCreditLevel(limit:number,exposure:number):GRPCreditLevel{if(limit<=0)return exposure>0?'over':'none';return exposure>limit?'over':exposure>=limit*0.8?'near':'ok';}
export const GRP_CREDIT_LABEL:Record<GRPCreditLevel,string>={ok:'Within limit',near:'Near limit (≥ 80%)',over:'Over limit',none:'No credit'};
/** Credit picture of a company: exposure (used), receivable, open stays, limit, % used, level and what remains. Production: the server's figures. */
export function grpCredit(s:State,c:GRPCompany){
  const exposure=c.credit?c.credit.exposure:grpExposure(s,c),receivable=c.credit?c.credit.receivable:grpReceivable(s,c);
  return {exposure,receivable,stays:exposure-receivable,limit:c.creditLimit,
    pct:c.creditLimit?Math.round(exposure/c.creditLimit*100):0,level:grpCreditLevel(c.creditLimit,exposure),available:Math.max(0,c.creditLimit-exposure)};
}
/**
 * DEC-076 refusal text (same wording and figures as the server's CompanyCreditRules): undefined when `used + needed` fits the limit.
 * `used` = everything else billed to the company; `needed` = what this booking / stay / list adds. No override: the Owner raises the limit.
 */
export function grpCreditRefusal(c:GRPCompany,used:number,needed:number,what:string):string|undefined{
  if(!(needed>0&&used+needed>c.creditLimit))return undefined;
  return `Credit limit exceeded for ${c.name}: limit ${money(c.creditLimit)}${c.creditLimit===0?' (no credit)':''}, already used by other business ${money(used)}, headroom ${money(Math.max(0,c.creditLimit-used))}; `
    +`this ${what} needs ${money(needed)}. Only the Owner can raise the limit (Groups & corporate › Companies › Credit limit).`;
}
/**
 * DEC-076 preview for a booking (the command decides): its company account, what the rest of the company's business uses (this stay
 * excluded) and the refusal `needed` would get. Production: the server's figures (the stay's own line from the server's breakdown).
 */
export function grpCreditPreview(s:State,b:Booking,needed:number,what='stay on company credit'):{c?:GRPCompany;used:number;refusal?:string}{
  const c=grpAccountOf(s,b);if(!c)return {used:0};
  const own=c.credit?(c.credit.items.find(i=>i.kind==='stay'&&i.id===b.id)?.amount??0):b.status!=='Departed'?sfStayExposureFor(s,b,c.id):0; // F8-SF-DOMAIN
  const used=Math.max(0,grpCredit(s,c).exposure-own);
  return {c,used,refusal:grpCreditRefusal(c,used,needed,what)};
}
/** Tenders a company may pay with (DEC-076: no cash on company credit; a cheque is recorded as a bank transfer). */
export const GRP_PAY_METHODS=['Bank transfer','UPI','Card'] as const;
/** Estimated value of new stays at a block rate: nights × rate + GST. */
export function grpStayValue(s:State,rate:number,a:string,d:string){let v=0;for(let x=a;x<d;x=addDays(x,1))v+=rate;return v+gstStayTax(s,rate,a,d);}

// ── Attrition (server rule GroupAttrition, DEC-074 / A03a-06) ──
// The prototype charges no attrition (it only releases unpicked rooms at the cut-off); the production server does. These pure helpers mirror
// the server rule so the GST basis of an attrition / retention charge has one definition on each side.
export type GRPAttritionLine={type:string;night:string;rooms:number;
  /** Retention price per room-night = block rate × attrition % (half away from zero). */ perRoomNight:number;amount:number;
  /** The contracted per-night block rate the line was taken from. */ blockRate:number};
/** Server GroupAttrition.Lines: per room type (ordinal order), unpicked rooms beyond ⌊contracted × allowance⌋ are charged every night of the block. */
export function grpAttritionLines(types:{type:string;contracted:number;picked:number;rate:number}[],arrival:string,departure:string,allowanceBps:number,rateBps:number):GRPAttritionLine[]{
  const out:GRPAttritionLine[]=[];
  for(const t of [...types].sort((a,b)=>a.type<b.type?-1:a.type>b.type?1:0)){
    const free=Math.floor(t.contracted*allowanceBps/10000),rooms=Math.max(0,Math.max(0,t.contracted-t.picked)-free);
    const per=gstLineTax(t.rate,rateBps); // rate × % with the same half-away-from-zero rounding as the server's MoneyMath.PercentOf
    if(!rooms||per<=0)continue;
    for(let n=arrival;n<departure;n=addDays(n,1))out.push({type:t.type,night:n,rooms,perRoomNight:per,amount:per*rooms,blockRate:t.rate});
  }
  return out;
}
/** DEC-074 / A03a-06: the room slab of an attrition / retention charge comes from the CONTRACTED per-night block rate — a ₹9,000 block at 50 %
 *  charges ₹4,500 but is taxed at the ₹9,000 night's 18 %, not 5 %. CA G7 to confirm: the one place to change the basis (server GroupAttrition.GstSlabBasis). */
export const grpAttritionSlabBasis=(l:GRPAttritionLine)=>l.blockRate;
/** GST of one attrition line: the GST master's room rate for the slab basis on that night; tax on the line, CGST + SGST split as every line. */
export function grpAttritionGst(s:State,l:GRPAttritionLine){const rate=gstForRoomNight(s,l.night,grpAttritionSlabBasis(l)),tax=gstLineTax(l.amount,rate.bps);return {...rate,tax,...gstSplit(tax)};}

/** Read-only master folio: each member stay with its folio totals, and the group sum. */
export function grpMasterFolio(s:State,blk:GRPBlock){
  const rows=grpMembers(s,blk).map(m=>{const t=totals(m.b);return {id:m.b.id,guest:m.b.guest,room:m.b.room,type:m.type,status:m.b.status,rate:m.b.rate,net:t.net,tax:t.tax,total:t.total,paid:t.paid,balance:t.balance,estimate:grpBookingExposure(s,m.b,false)};});
  const live=rows.filter(r=>GRP_ACTIVE.includes(r.status));
  const sum=(k:'net'|'tax'|'total'|'paid'|'balance'|'estimate')=>live.reduce((a,r)=>a+r[k],0);
  return {rows,totals:{net:sum('net'),tax:sum('tax'),total:sum('total'),paid:sum('paid'),balance:sum('balance'),estimate:sum('estimate')}};
}
/** Pickup report rows: every block × room type. */
export function grpPickupReport(s:State){return grpSlice(s).blocks.flatMap(blk=>grpLines(s,blk).map(l=>({block:blk,status:grpStatus(s,blk),...l})));}
export function grpKpis(s:State){
  const x=grpSlice(s),open=x.blocks.filter(b=>grpStatus(s,b)==='Open');
  const t=open.map(b=>grpBlockTotals(s,b));
  return {open:open.length,allot:t.reduce((a,b)=>a+b.allot,0),picked:t.reduce((a,b)=>a+b.picked,0),remaining:t.reduce((a,b)=>a+b.remaining,0),
    dueSoon:open.filter(b=>grpDaysToCutoff(s,b)<=2).length,atRisk:t.filter(b=>b.atRisk).length,
    creditAlerts:x.companies.filter(c=>grpCredit(s,c).level==='over'||grpCredit(s,c).level==='near').length,pendingLimits:x.requests.filter(r=>r.status==='Pending').length};
}
/** GSTIN placeholder shape (same as reservations' RES_GSTIN); fixture values use the fictional "ZZFIC" pattern. */
export const GRP_GSTIN=/^\d{2}[A-Z]{5}\d{4}[A-Z][A-Z\d]Z[A-Z\d]$/;
export const GRP_MAX_LIMIT=1000000000; // ₹1 crore in paise

// ── ACC-2 flows · company retire (contract §8, ACC1-DONE §6 / §7 item 10, DEC-157) ──
export const grpCompanyActive=(c:Pick<GRPCompany,'active'>)=>c.active!==false;
/** Companies offered in pickers: the active ones, plus `keep` (the value already chosen on a record, even when retired since). */
export const grpActiveCompanies=(s:State,keep?:string)=>grpSlice(s).companies.filter(c=>grpCompanyActive(c)||c.id===keep);
/** Why a company cannot be retired from the group / booking side ('' = it can): open stays billed to it, open group blocks, an open
 *  company-credit receivable. The 1110/<company> ledger balance is the accounting guard (accPartyRetireBlocker), checked by the command. */
export function grpRetireBlocker(s:State,c:GRPCompany):string{
  const stays=s.bookings.filter(b=>b.company?.account===c.id&&['Held','Confirmed','In house'].includes(b.status)&&!(b.status==='Held'&&b.holdUntil&&s.clock>=b.holdUntil));
  if(stays.length)return `${c.name} has ${stays.length} open stay${stays.length===1?'':'s'} billed to it (${stays.slice(0,3).map(b=>b.id).join(', ')}${stays.length>3?', …':''}) — move or settle them before retiring the account.`;
  const blocks=grpSlice(s).blocks.filter(b=>b.company===c.id&&grpStatus(s,b)==='Open');
  if(blocks.length)return `${c.name} has ${blocks.length} open group block${blocks.length===1?'':'s'} (${blocks.map(b=>b.name).join(', ')}) — release or cancel ${blocks.length===1?'it':'them'} first.`;
  const owed=grpReceivable(s,c);
  if(owed>0)return `${c.name} still owes ${money(owed)} on company credit — record the payment before retiring the account.`;
  return '';
}
