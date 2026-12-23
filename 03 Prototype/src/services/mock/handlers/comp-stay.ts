// SF3-C1 · STAY_COMPLIMENTARY {id, reason, scope?} and STAY_COMPLIMENTARY_REVOKE {id, reason, scope?} (DEC-266; owner 19 Dec 2026, D-3 defaults).
// The complimentary stay is an approved, append-only record on the stay (Booking.complimentaryLog); the ROOM nights from the scope date post as one Rs 0.00 line
// each (taxBps 0, memo = the agreed rate), the agreed rate is never changed, meal plan and extras are charged normally, and the nights go to folio A.
// A Manager or the Owner (the PERM-APR-001 cell, as lane B1) who requests approves in the same step. Rules, codes and words: domain/streams/comp-stay.ts (same on the server).
// Anyone else with the billing permission files a 'stay-complimentary' approval (24 simulated hours) that only a Manager or the Owner decides: the APPROVAL branch in handlers/folio.ts calls csDecide.
import type {Handler,Kit} from '../commands';
import {HccError,type ErrorCode} from '../../../domain/errors';
import type {Approval,Booking,Line,State} from '../../../domain/types';
import {addDays} from '../../../domain/money';
import {authorize} from '../../../domain/streams/admin';
import {accLockOf} from '../../../domain/streams/accounting';
import {accMonthLocked} from '../../../domain/streams/accounting-gst';
import {accYearLockedOn,accFyOfDate} from '../../../domain/streams/accounting-year';
import {folioApprovalExpired,folioExpiresAt} from '../../../domain/streams/folio';
import {sfNightCapFolio,sfNightLines} from '../../../domain/streams/folio-cap';
import {strEffectiveFrom,strNightClosed,STR_SCOPES,type STRScope} from '../../../domain/streams/stay-rate';
import {gstForRoomNight} from '../../../domain/gst';
import {csWindow} from '../../../domain/streams/comp-window'; // D32-1
import {grpSlice,grpCompanyBookings,grpExposure,sfStayExposureFor,grpCreditRefusal} from '../../../domain/streams/groups'; // fix round 9: the company-credit check of a revoke
import {sfCompanyFolio,sfIsSplit,sfNewLineFolio} from '../../../domain/streams/folio-split';
import {CS_KIND,CS_MIN_REASON,CS_MAX_REASON,CS_TEXT,csLockedText,csMemoText,isCompNight,type CSReason} from '../../../domain/streams/comp-stay';

export function csFail(code:ErrorCode,reason:CSReason,msg:string):never{throw Object.assign(new HccError(code,msg),{details:{reason}});}
const txt=(v:unknown)=>String(v??'').trim();
/** Same rule as the server's ApprovesAsync: the approval-permission cell (PERM-APR-001, amount 0) must allow. */
export const csApproves=(s:State,uid:string)=>authorize(s,uid,'PERM-APR-001',{amount:0}).decision==='allow';

type Plan={dir:'set'|'revoke';reason:string;scope:STRScope;from:string;nights:string[];memo:number};
/** Every rule of a request; runs again at an approval. */
function csCheck(k:Kit,x:Booking,dir:'set'|'revoke',reasonRaw:unknown,scopeRaw:unknown,exceptApproval=''):Plan{
  const {s}=k;
  const reason=txt(reasonRaw);
  if(reason.length<CS_MIN_REASON||reason.length>CS_MAX_REASON)csFail('VALIDATION','COMP_REASON',CS_TEXT.COMP_REASON);
  if(x.status!=='In house'&&x.status!=='Confirmed')csFail('INVALID_TRANSITION','COMP_STATUS',CS_TEXT.COMP_STATUS);
  if(dir==='set'&&x.complimentary)csFail('INVALID_TRANSITION','COMP_ALREADY',CS_TEXT.COMP_ALREADY);
  if(dir==='revoke'&&!x.complimentary)csFail('INVALID_TRANSITION','COMP_NOT_MARKED',CS_TEXT.COMP_NOT_MARKED);
  if(x.invoiceNo||(x.folios??[]).some(f=>f.invoiceNo))csFail('INVALID_TRANSITION','COMP_INVOICED',CS_TEXT.COMP_INVOICED);
  if(s.approvals.some(a=>a.booking===x.id&&a.kind===CS_KIND&&a.id!==exceptApproval&&a.status==='Pending'&&!folioApprovalExpired(s,a)))csFail('INVALID_TRANSITION','COMP_PENDING',CS_TEXT.COMP_PENDING);
  const scope=(scopeRaw===undefined||scopeRaw===null||scopeRaw===''?'today-next':String(scopeRaw)) as STRScope;
  if(!STR_SCOPES.includes(scope))throw new HccError('VALIDATION','Choose when the change applies: next day, tonight and later, or every open night.');
  // the change is booked on the business date: not in a locked accounting day, GST month or financial year
  const what=(accLockOf(s,s.date)||accMonthLocked(s,s.date))?'accounting day or GST month':accYearLockedOn(s,s.date)?`financial year ${accFyOfDate(s.date)}`:'';
  if(what)csFail('INVALID_TRANSITION','COMP_LOCKED_PERIOD',csLockedText(s.date,what));
  const inHouse=x.status==='In house';
  const {from,nights}=csWindow(s,x,scope); // D32-1: the one calculation the dialog's note uses too
  if(inHouse&&!nights.length)csFail('INVALID_TRANSITION','COMP_NO_NIGHTS',CS_TEXT.COMP_NO_NIGHTS);
  return {dir,reason,scope,from,nights,memo:x.rate*nights.length};
}
const liveRoom=(x:Booking,l:Line)=>l.kind==='room'&&!l.reversalOf&&!l.nightRestOf&&!x.lines.some(r=>r.reversalOf===l.id);
/** Reverses `l` (and the rest line of a capped pair) on the business date, as the rate re-post does. Returns the total amount of the night. */
function csReverse(k:Kit,x:Booking,l:Line,why:string,approvalId:string):number{
  const {s,id}=k;let total=l.amount;
  x.lines.push({id:id('reversal'),label:`Reversal · ${l.label} · ${why}`,amount:-l.amount,date:s.date,kind:'adjustment',taxBps:l.taxBps,reversalOf:l.id,approvalId});
  const rest=x.lines.find(r=>r.nightRestOf===l.id&&!r.reversalOf&&!x.lines.some(v=>v.reversalOf===r.id));
  if(rest){total+=rest.amount;x.lines.push({id:id('reversal'),label:`Reversal · ${rest.label} · ${why}`,amount:-rest.amount,date:s.date,kind:'adjustment',taxBps:rest.taxBps,reversalOf:rest.id,approvalId});}
  return total;
}
function csApply(k:Kit,x:Booking,p:Plan,approvalId:string,requestedBy:string,approvedBy:string,requestedAt:string):string{
  const {s,id}=k;
  // D31-3 follow-up (fix round 9): stopping a free stay raises the exposure of the company a booking is billed to; checked like any change to a company booking (reservations.ts creditCheck), with the
  // 'before' taken ahead of the record. A stay with a company FOLIO is checked by sfAfterCommand instead (never twice).
  // D32-10: the companies are found the way grpExposure counts the stay (grpCompanyBookings: the booking's own account AND a bill-to-company block it belongs to), so the check and the figure can never use different
  // companies. A company that has its own company FOLIO on this stay is left to sfAfterCommand (each company checked once); folio A of a split block member reaches the block's company and is checked here.
  const cos=p.dir==='revoke'?grpSlice(s).companies.filter(c=>grpCompanyBookings(s,c).some(y=>y.id===x.id)&&!sfCompanyFolio(x,c.id)):[],beforeCo=new Map(cos.map(c=>[c.id,grpExposure(s,c)]));
  // `next`: tonight keeps what it is — post tonight's night now (at the rate in force) before the record changes, as the stay-rate feature does.
  if(p.scope==='next'&&x.status==='In house'&&x.arrival<=s.date&&s.date<x.departure&&!strNightClosed(s,s.date))k.addNight(x,s.date);
  const rec={id:id('CMP'),kind:p.dir,from:p.from,reason:p.reason,requestedBy,approvedBy,requestedAt,approvedAt:s.clock,approvalId,memoPaise:p.memo};
  (x.complimentaryLog??=[]).push(rec);
  let done=0;
  if(p.dir==='set'){
    x.complimentary=rec;
    // the nights already posted (not on a closed day, from the scope date) are reversed and re-posted at Rs 0 with their value as memo
    for(const l of x.lines.filter(l=>liveRoom(x,l)&&l.amount>0&&l.date>=p.from&&l.date<x.departure&&!strNightClosed(s,l.date))){
      const was=csReverse(k,x,l,'complimentary stay',approvalId);
      x.lines.push({id:id('line'),label:`Room night · ${l.date} · Complimentary`,amount:0,date:l.date,kind:'room',taxBps:0,memo:was,folio:'A'});
      done++;
    }
  }else{
    delete x.complimentary;
    // the Rs 0 nights from the scope date are reversed and re-posted at the agreed rate with the dated slab, cut by the cap now in force
    for(const l of x.lines.filter(l=>isCompNight(x,l)&&l.date>=p.from&&l.date<x.departure&&!strNightClosed(s,l.date))){
      csReverse(k,x,l,'complimentary stay revoked',approvalId);
      const cf=sfNightCapFolio(x);
      const ls=sfNightLines(s,{capId:id('line'),restId:id('line'),label:`Room night · ${l.date}`,date:l.date,rate:x.rate,bps:gstForRoomNight(s,l.date,x.rate).bps,folio:cf?.folio,cap:cf?.cap});
      for(const n of ls)x.lines.push(n);
      done++;
    }
  }
  x.version++;
  // D32-10 follow-up: the re-posted nights have no folio yet (sfAfterCommand stamps it later); stamp it now with the same function so a night routed to company folio B is not counted on folio A for the block's company
  if(cos.length&&sfIsSplit(x))for(const l of x.lines)if(!l.folio)l.folio=sfNewLineFolio(x,l);
  for(const co of cos){const after=grpExposure(s,co);if(after>(beforeCo.get(co.id)??0)){const subject=sfStayExposureFor(s,x,co.id),refusal=grpCreditRefusal(co,after-subject,subject,'booking');if(refusal)k.fail('INVALID_TRANSITION',refusal);}}
  return `${x.id} · ${p.dir==='set'?'complimentary stay':'complimentary stay revoked'} from ${p.from} · ${csMemoText(p.nights.length,p.memo)} · ${done} posted night(s) re-posted · ${p.reason} (approval ${approvalId})`;
}
/** APPROVAL branch (folio.ts): a Manager or the Owner decides; every rule is checked again against the stay as it stands now. */
export function csDecide(k:Kit,x:Booking,a:Approval):string{
  k.assert(csApproves(k.s,k.uid),CS_TEXT.COMP_APPROVER,'FORBIDDEN');
  const m=(a.meta??{}) as Record<string,unknown>;
  const p=csCheck(k,x,m.direction==='revoke'?'revoke':'set',a.reason,m.scope,a.id);
  const msg=csApply(k,x,p,a.id,a.actor,k.uid,String(m.requestedAt??k.s.clock));
  a.status='Executed';
  return ' · '+msg;
}
function run(dir:'set'|'revoke'):Handler{
  return k=>{
    const {s,cmd,req,b,open,uid,id}=k;
    req('billing');
    const x=b();open();
    const p=csCheck(k,x,dir,cmd.reason,cmd.scope);
    const aid=id('APR');
    const base={id:aid,booking:x.id,amount:p.memo,reason:p.reason,actor:uid,version:x.version,kind:CS_KIND,target:x.id,
      meta:{command:'APPROVAL',direction:dir,from:p.from,scope:p.scope,requestedAt:s.clock}};
    if(csApproves(s,uid)){
      s.approvals.push({...base,status:'Executed',approver:uid,decidedAt:s.clock});
      return csApply(k,x,p,aid,uid,uid,s.clock);
    }
    s.approvals.push({...base,status:'Pending',expiresAt:folioExpiresAt(s.clock)});
    return `${x.id} · ${dir==='set'?'complimentary stay':'stopping the complimentary stay'} requested · ${csMemoText(p.nights.length,p.memo)} · ${aid} · a Manager or the Owner approves it`;
  };
}
export const handlers:Record<string,Handler>={STAY_COMPLIMENTARY:run('set'),STAY_COMPLIMENTARY_REVOKE:run('revoke')};
