// F8 SF · split folio commands (02 Planning/agents/SF-CONTRACT.md §2.2, §3, §4, §7; DEC-152). Lane sf-domain.
// SF_FOLIO_OPEN {id, payer:{kind,ref?,name?,gstin?}, routes, reason?} · SF_ROUTE_SET {id, folio, routes, reason} · SF_FOLIO_REMOVE {id, folio}.
// These commands write no money rows (R7): they configure the stay (who pays which folio, where later postings land) and are audited.
// sfAfterCommand is the routing hook called by services/mock/commands.ts (F8-SF-DOMAIN block) after every handler, before the result is committed.
import type {Handler,Kit} from '../commands';
import {HccError,type ErrorCode} from '../../../domain/errors';
import type {Booking,State,Command,Line} from '../../../domain/types';
import {totals} from '../../../domain/selectors'; // F8D-LOW (L9)
import {sfView,sfLineFolio,sfMoveRefusal,sfFolioEmpty,sfMoveLeavesDiscount,sfMoveDiscountExceeds} from '../../../domain/streams/folio-split'; // F8D-LOW (L9); SF2B-MOVE
import {money} from '../../../domain/money'; // SF2B-MOVE
import {isCompNight,CS_NIGHT_SUFFIX} from '../../../domain/streams/comp-stay'; // DEC-328
import {gstForRoomNight,lineTax} from '../../../domain/gst'; // DEC-328
import {sfNightLines,sfCapOn,sfCapAmountOk,SF_CAP_NEEDS_ROOM_TEXT,SF_CAP_AMOUNT_TEXT,SF_MOVE_CAP_PAIR_TEXT,sfIsPairLine} from '../../../domain/streams/folio-cap'; // SF2B-CAP
import {accLockOf} from '../../../domain/streams/accounting'; // SF2B-MOVE
import {accMonthLocked} from '../../../domain/streams/accounting-gst'; // SF2B-MOVE
import {accYearLockedOn,accFyOfDate} from '../../../domain/streams/accounting-year'; // SF2B-MOVE
import {folioExpiresAt,folioApprovalExpired} from '../../../domain/streams/folio'; // SF2B-MOVE
import {grpCompany,grpSlice,grpExposure,grpCreditRefusal,sfFolioExposure} from '../../../domain/streams/groups';
import {SF_MOVE_COMP_CHOICE_TEXT,SF_MOVE_COMP_CHOICE_ONLY_COMPANY_TEXT,type SFCompChoice,SF_FOLIO_IDS,SF_PRIMARY,SF_ROUTE_CATEGORIES,SF_NIGHT_COMMANDS,sfFolios,sfIsSplit,sfCompanyFolio,sfCompanyFolios,sfCompanyTwiceMsg,sfBlockCompanyOf,sfGroupSameCompanyMsg,sfNewLineFolio,sfNewReceiptFolio,
  type SFFolio,type SFFolioId,type SFPayer,type SFReason,type SFRouteCategory} from '../../../domain/streams/folio-split';

/** Refusal with `details.reason` (prototype pattern of FOLIO_DUP_REASON). */
export function sfFail(code:ErrorCode,reason:SFReason,msg:string):never{
  throw Object.assign(new HccError(code,msg),{details:{reason}});
}
const txt=(v:unknown)=>String(v??'').trim();
const GSTIN=/^[0-9]{2}[A-Z0-9]{13}$/;

function parseRoutes(k:Kit,raw:unknown):SFRouteCategory[]{
  const list=raw===undefined||raw===null?[]:raw;
  k.assert(Array.isArray(list),'Routes must be a list of categories (room, extras).');
  const out:SFRouteCategory[]=[];
  for(const r of list as unknown[]){
    k.assert(SF_ROUTE_CATEGORIES.includes(r as SFRouteCategory),'Route a category: room or extras.');
    if(!out.includes(r as SFRouteCategory))out.push(r as SFRouteCategory);
  }
  return out;
}
/** Folio A takes every category no other live folio holds. */
function syncPrimary(x:Booking){
  const fs=x.folios!;const a=fs.find(f=>f.id===SF_PRIMARY)!;
  const held=new Set(fs.filter(f=>f.id!==SF_PRIMARY&&!f.removedAt).flatMap(f=>f.routes));
  a.routes=SF_ROUTE_CATEGORIES.filter(c=>!held.has(c));
}
function ensureRoutesFree(x:Booking,routes:SFRouteCategory[],self?:string){
  for(const c of routes){
    const h=(x.folios??[]).find(f=>f.id!==SF_PRIMARY&&f.id!==self&&!f.removedAt&&f.routes.includes(c));
    if(h)sfFail('VALIDATION','SF_ROUTE_TAKEN',`${c==='room'?'Room':'Extras'} is already routed to folio ${h.id} (${h.payer.name}). Change that folio's routing first.`);
  }
}
const isGroupMember=(s:State,x:Booking)=>grpSlice(s).blocks.some(blk=>blk.members.some(m=>m.booking===x.id)); // SF2B-GRPSPLIT (SFQ-10): a member may be split; only the block company's own folio is refused (SF_GROUP_SAME_COMPANY)
// SF2B-CAP (owner 2 Dec 2026, SFQ-2): the per-night cap of a company folio. undefined = the command does not mention it; null = clear; number = whole rupees in paise.
function parseCap(cmd:Command):number|null|undefined{
  if(!Object.prototype.hasOwnProperty.call(cmd,'capPerNight')||cmd.capPerNight===undefined)return undefined;
  if(cmd.capPerNight===null)return null;
  if(!sfCapAmountOk(cmd.capPerNight))sfFail('VALIDATION','SF_CAP_AMOUNT',SF_CAP_AMOUNT_TEXT);
  return cmd.capPerNight as number;
}
function auditCap(k:Kit,x:Booking,f:SFFolio,oldCap:number|undefined,reason:string){
  const {s,user,id}=k;
  s.audit.unshift({id:id('audit'),at:s.clock,actor:user.name,action:'NIGHT CAP',detail:`${x.id} · folio ${f.id} (${f.payer.name}) · per-night cap ${oldCap===undefined?'none':money(oldCap)} → ${f.capPerNight===undefined?'none':money(f.capPerNight)} (later nights only)${reason?' · '+reason:''}`});
}
// /SF2B-CAP

const SF_FOLIO_OPEN:Handler=k=>{
  // PERM-FOL-002 (billing; SFQ-4 default: no new permission)
  const {s,cmd,req,open,b,assert,uid}=k;
  req('billing');open();const x=b();
  assert(x.status==='Confirmed'||x.status==='In house','A folio can be opened only on a confirmed or in-house stay.','INVALID_TRANSITION');
  const p=(cmd.payer??{}) as Partial<SFPayer>;
  const kind=p.kind;
  if(kind!=='guest'&&kind!=='company'&&kind!=='udhaar')sfFail('VALIDATION','SF_PAYER_KIND','A split folio is paid by a guest, a company account or an Udhaar credit guest.');
  const used=(x.folios??[]).map(f=>f.id);
  const live=sfFolios(x);
  const next=SF_FOLIO_IDS.find(l=>l!==SF_PRIMARY&&!used.includes(l));
  if(live.length>=SF_FOLIO_IDS.length||!next)sfFail('INVALID_TRANSITION','SF_FOLIO_LIMIT',`A stay has at most ${SF_FOLIO_IDS.length} folios (A–D); a removed folio's letter is not reused.`);
  const routes=parseRoutes(k,cmd.routes);
  const reason=txt(cmd.reason);assert(reason.length<=200,'Keep the reason to 200 characters.');
  let payer:SFPayer;
  if(kind==='company'){
    const c=grpCompany(s,txt(p.ref));
    assert(c,'Choose the company account that pays this folio.','NOT_FOUND');
    // SF2B-TWOCO (owner 2 Dec 2026, SFQ-14): two different companies may each pay a part of one stay, so the old "at most one company folio" and the
    // "must name the booking's company" refusals are gone; what stays refused is the SAME company holding two live folios of one stay.
    const twice=sfCompanyFolio(x,c!.id);
    if(twice)sfFail('INVALID_TRANSITION','SF_COMPANY_TWICE',sfCompanyTwiceMsg(c!.name,twice.id));
    if(isGroupMember(s,x)&&sfBlockCompanyOf(s,x)===c!.id)sfFail('INVALID_TRANSITION','SF_GROUP_SAME_COMPANY',sfGroupSameCompanyMsg(c!.name)); // SF2B-GRPSPLIT (SFQ-10): the block's own company reaches folio A through the group
    if(c!.active===false)sfFail('INVALID_TRANSITION','SF_COMPANY_INACTIVE',`${c!.name} is retired: choose an active company account.`); // SF2B-TWOCO: typed (the other company refusal that stays; the server checks the same order)
    payer={kind:'company',name:c!.name,ref:c!.id,...(c!.gstin?{gstin:c!.gstin}:{})};
  }else if(kind==='udhaar'){
    const ref=txt(p.ref);
    const g=(s.guests??[]).find(g=>g.creditAccount&&(g.id===ref||g.creditAccount.customerKey===ref));
    assert(g,'Choose a guest with a credit account (Customers › Credit account) to pay this folio on Udhaar.','NOT_FOUND');
    assert(g!.creditAccount!.active,`${g!.name}'s credit account is inactive.`,'INVALID_TRANSITION');
    payer={kind:'udhaar',name:g!.name,ref:g!.id};
  }else{
    const name=txt(p.name);assert(name.length>=2&&name.length<=120,'Enter the name of the person who pays this folio.');
    const gstin=txt(p.gstin).toUpperCase();assert(!gstin||GSTIN.test(gstin),'Enter a 15-character GSTIN or leave it blank.');
    payer={kind:'guest',name,...(gstin?{gstin}:{})};
  }
  const cap=parseCap(cmd); // SF2B-CAP: the amount is checked before any routing refusal (server twin: SplitFolioService)
  ensureRoutesFree(x,routes);
  if(typeof cap==='number'&&(kind!=='company'||!routes.includes('room')))sfFail('VALIDATION','SF_CAP_NEEDS_ROOM',SF_CAP_NEEDS_ROOM_TEXT);
  if(!x.folios?.length){
    // First split: folio A (the guest) is written and every existing line and receipt is stamped 'A' (amount, tax and date never change).
    const a:SFFolio={id:SF_PRIMARY,payer:{kind:'guest',name:x.guest},routes:[...SF_ROUTE_CATEGORIES],openedAt:s.clock,openedBy:uid};
    x.folios=[a];
    for(const l of x.lines)if(!l.folio)l.folio=SF_PRIMARY;
    for(const r of x.receipts)if(!r.folio)r.folio=SF_PRIMARY;
  }
  const f:SFFolio={id:next!,payer,routes,openedAt:s.clock,openedBy:uid};
  if(typeof cap==='number')f.capPerNight=cap; // SF2B-CAP
  x.folios!.push(f);syncPrimary(x);x.version++;
  if(typeof cap==='number')auditCap(k,x,f,undefined,reason); // SF2B-CAP
  return `${x.id} · folio ${f.id} opened for ${payer.name} (${payer.kind})`+(routes.length?` · routes ${routes.join(' + ')}`:'')+(reason?` · ${reason}`:'');
};

const SF_ROUTE_SET:Handler=k=>{
  const {cmd,req,open,b,assert,mutable}=k;
  req('billing');open();const x=b();mutable(x);
  const id=txt(cmd.folio);
  const f=(x.folios??[]).find(f=>f.id===id&&!f.removedAt);
  if(!f||!sfIsSplit(x))sfFail('NOT_FOUND','SF_FOLIO_UNKNOWN',`This stay has no open folio ${id||'(none chosen)'}.`);
  const routes=parseRoutes(k,cmd.routes);
  const reason=txt(cmd.reason);assert(reason.length>=3&&reason.length<=200,'Give the reason for changing the routing (3–200 characters).');
  const cap=parseCap(cmd),oldCap=f!.capPerNight; // SF2B-CAP
  if(typeof cap==='number'&&(f!.id===SF_PRIMARY||f!.payer.kind!=='company'))sfFail('VALIDATION','SF_CAP_NEEDS_ROOM',SF_CAP_NEEDS_ROOM_TEXT);
  if(f!.id===SF_PRIMARY){
    // Routing a category back to the guest's folio A: the folio that held it gives it up.
    for(const o of x.folios!)if(o.id!==SF_PRIMARY&&!o.removedAt&&o.capPerNight&&routes.includes('room')&&o.routes.includes('room'))sfFail('VALIDATION','SF_CAP_NEEDS_ROOM',SF_CAP_NEEDS_ROOM_TEXT); // SF2B-CAP: clear the cap first
    for(const o of x.folios!)if(o.id!==SF_PRIMARY)o.routes=o.routes.filter(c=>!routes.includes(c));
  }else{
    ensureRoutesFree(x,routes,f!.id);
    const holdsRoom=routes.includes('room');
    if(typeof cap==='number'&&!holdsRoom)sfFail('VALIDATION','SF_CAP_NEEDS_ROOM',SF_CAP_NEEDS_ROOM_TEXT); // SF2B-CAP
    if(!holdsRoom&&f!.capPerNight&&cap!==null)sfFail('VALIDATION','SF_CAP_NEEDS_ROOM',SF_CAP_NEEDS_ROOM_TEXT); // SF2B-CAP: taking `room` away needs the cap cleared first (in the same command is fine)
    f!.routes=routes;
  }
  if(typeof cap==='number')f!.capPerNight=cap;else if(cap===null)delete f!.capPerNight; // SF2B-CAP
  if(cap!==undefined&&f!.capPerNight!==oldCap)auditCap(k,x,f!,oldCap,reason); // SF2B-CAP
  syncPrimary(x);x.version++;
  return `${x.id} · folio ${f!.id} routes ${f!.routes.length?f!.routes.join(' + '):'none'} (later postings only) · ${reason}`;
};

const SF_FOLIO_REMOVE:Handler=k=>{
  const {cmd,req,open,b,mutable,s}=k;
  req('billing');open();const x=b();mutable(x);
  const id=txt(cmd.folio);
  if(id===SF_PRIMARY)sfFail('INVALID_TRANSITION','SF_FOLIO_NOT_EMPTY','Folio A (the guest\'s) cannot be removed.');
  const f=(x.folios??[]).find(f=>f.id===id&&!f.removedAt);
  if(!f)sfFail('NOT_FOUND','SF_FOLIO_UNKNOWN',`This stay has no open folio ${id||'(none chosen)'}.`);
  if(f!.invoiceNo)sfFail('INVALID_TRANSITION','SF_FOLIO_INVOICED',`Folio ${f!.id} is invoiced (${f!.invoiceNo}).`);
  if(!sfFolioEmpty(x,id))sfFail('INVALID_TRANSITION','SF_FOLIO_NOT_EMPTY',`Folio ${id} has lines or receipts: only an empty folio is removed (a charge moved away to another folio counts as nothing posted).`); // SF2B-MOVE (SFQ-17 with SFQ-5)
  f!.removedAt=s.clock;syncPrimary(x);x.version++;
  return `${x.id} · folio ${id} (${f!.payer.name}) removed`;
};

// SF2B-MOVE · SF_LINE_MOVE {id, lineId, toFolio, reason, alsoMove?} (owner 2 Dec 2026, SFQ-5; SF-CONTRACT deviation 6 rewritten, §4).
// A posted line never changes its folio (I6): a move is a REVERSAL on the source folio plus an IDENTICAL new line on the target folio, linked
// (`movedTo` on the reversal, `movedFrom` on the new line), in one atomic command. Both new rows keep the original's kind, label, date of supply,
// net amount, taxBps snapshot and so tax to the paisa (the reversal is the exact negative), so stay totals, revenue by kind and date, GST and the
// accounting vouchers do not change; only the folio split does. Requested by anyone with billing; a Manager or the Owner who requests it approves
// in the same step, anyone else files a 'line-move' approval that only a Manager or the Owner can decide (Reception alone cannot complete it).
// A discount line that reduces the moved line is named in `alsoMove` and moves with it. The pair is not a correction or a void in any report.
export const SF_MOVE_MIN_REASON=10;
/** Everything SF_LINE_MOVE (and the approval that executes it) checks; returns the lines to move, in order (the named line first). */
function sfMoveCheck(k:Kit,x:Booking,lineIds:string[],toRaw:unknown,reasonRaw:unknown,choiceRaw?:unknown):{lines:Line[];from:string;to:string;reason:string;choice?:SFCompChoice}{
  const {assert}=k;
  const reason=txt(reasonRaw);
  if(x.status==='Departed'||(x.folios??[]).some(f=>f.invoiceNo)||x.invoiceNo)sfFail('INVALID_TRANSITION','SF_MOVE_INVOICED','A charge is moved before check-out only: this stay is departed or already has a tax invoice (use a credit note).');
  assert(x.status==='In house','A charge is moved while the guest is in house.','INVALID_TRANSITION');
  if(reason.length<SF_MOVE_MIN_REASON)sfFail('VALIDATION','SF_MOVE_REASON',`Give the reason for moving the charge (at least ${SF_MOVE_MIN_REASON} characters).`);
  assert(reason.length<=200,'Keep the reason to 200 characters.');
  const to=txt(toRaw);
  if(!sfIsSplit(x)||!sfFolios(x).some(f=>f.id===to))sfFail('NOT_FOUND','SF_FOLIO_UNKNOWN',`This stay has no open folio ${to||'(none chosen)'}. Open the folio first (Split bill).`);
  const lines:Line[]=[];
  let from='';
  lineIds.forEach((id,i)=>{
    const l=x.lines.find(y=>y.id===id);
    if(!l)sfFail('NOT_FOUND','SF_MOVE_LINE','The posted line to move was not found.');
    if(sfIsPairLine(x,l!))sfFail('INVALID_TRANSITION','SF_MOVE_CAP_PAIR',SF_MOVE_CAP_PAIR_TEXT); // SF2B-CAP: both at request and at approval (sfMoveCheck runs at both)
    const bad=sfMoveRefusal(x,l!,i>0);
    if(bad)sfFail('INVALID_TRANSITION','SF_MOVE_LINE',bad);
    if(i>0&&l!.kind!=='discount')sfFail('INVALID_TRANSITION','SF_MOVE_LINE','Only a discount line moves with the charge it reduces.');
    if(i>0&&l!.adjusts&&l!.adjusts!==lines[0].id)sfFail('INVALID_TRANSITION','SF_MOVE_LINE','That discount reduces another line: it moves only with the charge it names.'); // SF2B-MEALS20 (SFQ-20): the discount's own link
    if(i>0&&l!.taxBps!==lines[0].taxBps)sfFail('INVALID_TRANSITION','SF_MOVE_DISCOUNT_RATE','A discount moves with a charge only at the same GST rate as the charge (a discount at another rate would leave a mixed-rate discount on a folio).');
    const f=sfLineFolio(x,l!);
    if(i===0)from=f;else if(f!==from)sfFail('INVALID_TRANSITION','SF_MOVE_LINE','A discount moves with its charge only when both are on the same folio.');
    if(lines.some(y=>y.id===l!.id))sfFail('VALIDATION','SF_MOVE_LINE','A line is named twice.');
    lines.push(l!);
  });
  if(from===to)sfFail('VALIDATION','SF_MOVE_SAME_FOLIO',`The charge is already on folio ${to}.`);
  // DEC-328: a complimentary night moved to a COMPANY folio carries the choice of the person asking (free or charge); to a guest or Udhaar folio it stays free, with no choice.
  const choiceTxt=txt(choiceRaw),toCompany=sfFolios(x).find(f=>f.id===to)?.payer.kind==='company',hasComp=lines.some(l=>isCompNight(x,l));
  let choice:SFCompChoice|undefined;
  if(hasComp&&toCompany){if(choiceTxt!=='free'&&choiceTxt!=='charge')sfFail('VALIDATION','SF_MOVE_COMP_CHOICE',SF_MOVE_COMP_CHOICE_TEXT);choice=choiceTxt as SFCompChoice;}
  else if(choiceTxt==='charge')sfFail('VALIDATION','SF_MOVE_COMP_CHOICE',SF_MOVE_COMP_CHOICE_ONLY_COMPANY_TEXT);
  // The pair keeps the date of supply: a line dated in a locked accounting day, a locked GST month or a locked financial year is refused (a closed but not locked day is allowed:
  // the pair nets to zero there). One typed reason; unlock first.
  for(const d of new Set(lines.map(l=>l.date))){
    const what=(accLockOf(k.s,d)||accMonthLocked(k.s,d))?'accounting day or GST month':accYearLockedOn(k.s,d)?`financial year ${accFyOfDate(d)}`:''; // the server's words (SplitFolioService.PlanAsync)
    if(what)sfFail('INVALID_TRANSITION','SF_MOVE_LOCKED_PERIOD',`A charge dated ${d} cannot be moved: that day is in a locked ${what}. Unlock it first (Owner), then move the charge.`);
  }
  const stranded=sfMoveLeavesDiscount(x,from,lines);
  if(stranded)sfFail('INVALID_TRANSITION','SF_MOVE_LEAVES_DISCOUNT',stranded);
  const exceeds=sfMoveDiscountExceeds(lines); // stage-2 fix 1: the target folio must not end below zero
  if(exceeds)sfFail('INVALID_TRANSITION','SF_MOVE_DISCOUNT_EXCEEDS',exceeds);
  return {lines,from,to,reason,...(choice?{choice}:{})};
}
/** Posts the reversal + the new line of each line in `ids` (validated again: an approval may be decided later) and bumps the stay's version once. */
export function sfMoveRun(k:Kit,x:Booking,ids:string[],to:string,reason:string,approvalId:string,choiceRaw?:unknown):string{
  const {id,s}=k;
  const plan=sfMoveCheck(k,x,ids,to,reason,choiceRaw);
  const done:string[]=[];
  const newId=new Map<string,string>(); // SF2B-MEALS20: old line id → its new line, so a moved discount keeps naming the charge it reduces
  for(const l of plan.lines){
    const wasFree=isCompNight(x,l); // before the reversal is pushed (a reversed line is no longer a live night)
    const rid=id('move'),nid=id('line');newId.set(l.id,nid);
    const {id:_i,reversalOf:_r,folio:_f,movedFrom:_mf,movedTo:_mt,approvalId:origApproval,adjusts:origAdjusts,...rest}=l;void _i;void _r;void _f;void _mf;void _mt;
    x.lines.push({...rest,id:rid,label:`Moved to folio ${plan.to} · ${l.label}`,amount:l.amount?-l.amount:0,reversalOf:l.id,movedTo:nid,approvalId,folio:plan.from}); // a reversal never carries `adjusts`
    if(plan.choice==='charge'&&wasFree){
      // DEC-328 "Charge the company": the free line is reversed (above) and the night is posted on the company folio at the memo value (the agreed rate) with GST at the room slab OF THAT NIGHT, no memo on the new line:
      // from now on the night is a normal sold night for every report (revenue, GST, MEAS, digest), exactly once.
      const rate=l.memo!,bps=gstForRoomNight(s,l.date,rate).bps,{memo:_memo,...paid}=rest;void _memo;
      // DEC-333 (owner 22 Dec 2026): on a company folio with a per-night cap the night follows the cap like any other night: the company is charged up to the cap, the rest goes to folio A, both at the full night's slab (SF2B-CAP, DEC-303).
      const label=l.label.split(CS_NIGHT_SUFFIX).join(''),cap=sfCapOn(x,plan.to),restId=id('line');
      const night=sfNightLines(s,{capId:nid,restId,label,date:l.date,rate,bps,folio:plan.to,cap});
      night.forEach((n,i)=>x.lines.push({...paid,...n,companyCharged:true,...(i===0?{movedFrom:l.id}:{}),...(origApproval?{approvalId:origApproval}:{}),folio:n.folio??plan.to}));
      const split=night.length>1?` (the company ${money(night[0].amount)}, the guest ${money(night[1].amount)} on folio ${SF_PRIMARY})`:'';
      done.push(`${l.label} charged to the company at ${money(rate)} + GST ${money(lineTax({amount:rate,taxBps:bps}))}${split} (was free, memo ${money(rate)})`);
      continue;
    }
    x.lines.push({...rest,id:nid,movedFrom:l.id,...(origApproval?{approvalId:origApproval}:{}),...(origAdjusts?{adjusts:newId.get(origAdjusts)??origAdjusts}:{}),folio:plan.to}); // the new line keeps its own approval (a discount's approver stays the discount's); the move's approver is on the reversal
    done.push(wasFree?`${l.label} kept free${plan.choice==='free'?' for the company':''} (memo ${money(l.memo!)})`:`${l.label} ${money(l.amount)}`);
  }
  x.version++;
  return `${x.id} · ${done.join(' + ')} moved from folio ${plan.from} to folio ${plan.to} (reversal + identical line, approval ${approvalId})`;
}
const SF_LINE_MOVE:Handler=k=>{
  const {s,cmd,req,b,open,assert,uid,user,id}=k;
  req('billing');const x=b();open(); // the stay's status is checked by sfMoveCheck (typed reasons)
  const also=Array.isArray(cmd.alsoMove)?(cmd.alsoMove as unknown[]).map(v=>String(v)):[];
  const ids=[String(cmd.lineId??''),...also];
  const plan=sfMoveCheck(k,x,ids,cmd.toFolio,cmd.reason,cmd.compChoice);
  const first=plan.lines[0];
  const amount=Math.abs(plan.lines.reduce((a,l)=>a+l.amount+(isCompNight(x,l)?l.memo!:0),0)); // FIX10: NET (a discount that moves with its charge reduces it); DEC-328 / F6-5: a free night's approval carries its memo value (the server's srv1 rule), a charged night the amount charged (= the memo). No cap or role check reads it: a move is decided by a Manager or the Owner whatever it is.
  const pendingTwin=s.approvals.some(a=>a.booking===x.id&&a.kind==='line-move'&&a.status==='Pending'&&!folioApprovalExpired(s,a)&&(a.target===first.id||((a.meta as Record<string,unknown>|undefined)?.alsoMove as string[]|undefined)?.includes(first.id)));
  assert(!pendingTwin,'A move of this charge is already waiting for approval.','INVALID_TRANSITION');
  const aid=id('APR');
  const base={id:aid,booking:x.id,amount,reason:plan.reason,actor:uid,version:x.version,kind:'line-move',target:first.id,
    meta:{command:'APPROVAL',folio:plan.from,toFolio:plan.to,...(also.length?{alsoMove:also}:{}),...(plan.choice?{compChoice:plan.choice}:{})}};
  if(user.role==='Owner'||user.role==='Manager'){
    // A Manager / Owner who requests the move approves it in the same step: the approval record is written already Executed.
    s.approvals.push({...base,status:'Executed',approver:uid,decidedAt:s.clock});
    return sfMoveRun(k,x,ids,plan.to,plan.reason,aid,plan.choice);
  }
  s.approvals.push({...base,status:'Pending',expiresAt:folioExpiresAt(s.clock)});
  return `${x.id} · move of ${first.label} ${money(first.amount)} from folio ${plan.from} to folio ${plan.to} requested${plan.choice?(plan.choice==='charge'?` (the company is charged ${money(amount)} + GST)`:' (the night stays free)'):''} · ${aid} · a Manager or the Owner approves it`;
};
// /SF2B-MOVE

export const handlers:Record<string,Handler>={SF_FOLIO_OPEN,SF_ROUTE_SET,SF_FOLIO_REMOVE,SF_LINE_MOVE}; // SF2B-MOVE: SF_LINE_MOVE

/**
 * Routing hook (SF-CONTRACT §3 "Prototype mechanism"): runs inside execute() after the handler, on the draft. Only when the command touched
 * the bookings slice (copy-on-write: an untouched slice is still a lazy getter) and only for stays with `folios`:
 *  - every new line without `folio` gets its folio (sfNewLineFolio: reversal → original's, plan line → its night's, else the route);
 *  - every new receipt without `folio` gets 'A' (a refund: the refunded receipt's folio);
 *  - D7 (§7.3): a command other than a night posting that adds a line to a company folio, or opens / re-routes one, is refused when the
 *    company's exposure (that folio counted, the stay's other folios never) goes over the limit. Night postings are never refused.
 * A refusal throws, so execute() returns nothing and the input state stays untouched.
 */
export function sfAfterCommand(input:State,s:State,cmd:Command):void{
  const d=Object.getOwnPropertyDescriptor(s,'bookings');
  if(!d||d.get)return;
  const night=SF_NIGHT_COMMANDS.includes(cmd.type);
  for(const b of s.bookings){
    if(!b.folios?.length)continue;
    const prev=input.bookings.find(x=>x.id===b.id);
    const known=new Set(prev?.lines.map(l=>l.id)??[]);
    for(const l of b.lines)if(!l.folio)l.folio=sfNewLineFolio(b,l);
    // D7 (fix round 9, audit A): a complimentary REVOKE (direct or through its approval) turns free nights into charged ones: the exposure of the company folio rises with no line on it yet (the nights are unposted), so it is checked too
    const revoked=b.complimentaryLog?.at(-1)?.kind==='revoke'&&(b.complimentaryLog?.length??0)>(prev?.complimentaryLog?.length??0);
    // fix round 10, audit F6: a rate change can raise a company folio with no new line on it (its nights are unposted); grpRiseWatch leaves those companies to this check
    const rated=(cmd.type==='STAY_RATE_CHANGE'||cmd.type==='APPROVAL')&&(s.stayRateX?.changes.some(c=>c.booking===b.id&&!input.stayRateX?.changes.some(p=>p.id===c.id))??false);
    for(const r of b.receipts)if(!r.folio)r.folio=sfNewReceiptFolio(b,r);
    if(night)continue;
    // SF2B-TWOCO (SFQ-14): every company folio of the stay is guarded by its own company's limit (one company may be refused while the other passes)
    for(const cf of sfCompanyFolios(b)){
      if(!cf.payer.ref)continue;
      const reconfig=cmd.type==='SF_FOLIO_OPEN'||cmd.type==='SF_ROUTE_SET';
      // F8-INT (review M6): the late check-out half day posted inside CHECKOUT is never refused here (like a night): settlement decides (company credit refused → pay)
      if(!reconfig&&!revoked&&!rated&&!b.lines.some(l=>l.folio===cf.id&&!known.has(l.id)&&!(cmd.type==='CHECKOUT'&&l.id===`late-half:${b.id}`)&&!(l.planCode&&!l.reversalOf&&!l.movedFrom)))continue; // SF2B-MEALS20 (SFQ-3): the plan line of a night is posted like the night itself (stage-2 fix 2: a plan line MOVED here (movedFrom) is a posting like any other and is guarded), never stopped by the limit (SF-CONTRACT §7.3); shown red, credit refused at check-out
      // audit N1: the block company with its own folio is already judged by the rise watch of the change itself (whole figure); not a second time on another figure
      if(rated&&!reconfig&&!revoked&&sfBlockCompanyOf(s,b)===cf.payer.ref&&!b.lines.some(l=>l.folio===cf.id&&!known.has(l.id)))continue;
      const after=sfFolioExposure(s,b,cf.id);
      const before=prev&&sfCompanyFolio(prev,cf.payer.ref)?.id===cf.id?sfFolioExposure(input,prev,cf.id):0;
      if(after<=before)continue;
      const c=grpCompany(s,cf.payer.ref);if(!c)continue;
      // F8D-LOW (money review L9): `used` = the company's exposure without this folio. grpExposure counts a stay only while it is not Departed;
      // after check-out the folio's settled part is already in the company's receivable (company-credit receipt) and the folio itself is not in
      // grpExposure, so nothing is subtracted (subtracting `after` made `used` too small: too lenient) and the folio adds only what is still open
      // on it (its balance; sfFolioExposure would count the receivable part a second time).
      const departed=b.status==='Departed';
      const used=departed?grpExposure(s,c):Math.max(0,grpExposure(s,c)-after),needed=departed?Math.max(0,totals(sfView(b,cf.id)).balance):after;
      const refusal=grpCreditRefusal(c,used,needed,'split folio');
      if(refusal)throw new HccError('INVALID_TRANSITION',refusal);
    }
  }
}
export type {SFFolioId};
