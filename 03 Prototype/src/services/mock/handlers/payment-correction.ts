// SF3-B1 · PAYMENT_TYPE_CORRECT {id, receiptId, method, reference?, reason} (owner 2 Dec 2026, RPQ-3; DEC-312…314 proposed).
// Request by anyone with the payments permission; a Manager or the Owner who requests approves in the same step (the approval record is written already
// Executed); anyone else files a 'payment-type' approval that only a Manager or the Owner decides (APPROVAL branch in folio.ts calls pcDecide).
// The receipt is never edited: pcApply appends one MethodChange record. Rules and words: domain/streams/payment-correction.ts (same on the server).
import {ppFail} from './paper-invoice'; // PAP FIX1
import type {Handler,Kit} from '../commands';
import {HccError,type ErrorCode} from '../../../domain/errors';
import type {Booking,Receipt,Approval,State} from '../../../domain/types';
import {money} from '../../../domain/money';
import {authorize} from '../../../domain/streams/admin';
import {mnyMethodFor,mnyIsDrawer} from '../../../domain/streams/money-master';
import {accLockOf} from '../../../domain/streams/accounting';
import {accMonthLocked} from '../../../domain/streams/accounting-gst';
import {accYearLockedOn,accFyOfDate} from '../../../domain/streams/accounting-year';
import {accCashEnforce} from '../../../domain/streams/accounting-guards';
import {sfIsSplit,sfFolio,sfReceiptFolio} from '../../../domain/streams/folio-split';
import {folioExpiresAt,folioApprovalExpired} from '../../../domain/streams/folio';
import {PC_KIND,PC_KINDS,PC_MIN_REASON,PC_MAX_REASON,PC_REASON_TEXT,PC_NOT_PAYMENT_TEXT,PC_HAS_REFUND_TEXT,PC_PENDING_TEXT,PC_METHOD_UNKNOWN_TEXT,PC_APPROVER_TEXT,PC_COMPANY_TEXT,
  pcSameText,pcLockedText,pcMethodOf,type PCReason} from '../../../domain/streams/payment-correction';

function pcFail(code:ErrorCode,reason:PCReason,msg:string):never{throw Object.assign(new HccError(code,msg),{details:{reason}});}
const txt=(v:unknown)=>String(v??'').trim();

/** Same rule as the server's ApprovesAsync: the approval-permission cell (PERM-APR-001, amount 0) must allow, so a role narrowed to Request or Deny does not approve. */
const pcApproves=(s:State,uid:string)=>authorize(s,uid,'PERM-APR-001',{amount:0}).decision==='allow';
type Plan={r:Receipt;from:string;to:string;reason:string;reference:string;folio?:string};
/** Every rule of a correction; runs at the request and again at the approval (the stay may have changed since). `request` adds the one-pending rule. */
function pcCheck(k:Kit,x:Booking,receiptId:unknown,methodRaw:unknown,reasonRaw:unknown,referenceRaw:unknown,request:boolean,exceptApproval=''):Plan{
  const {s}=k;
  const r=x.receipts.find(y=>y.id===receiptId);
  if(!r)throw new HccError('NOT_FOUND','Select the receipt whose payment type is wrong.');
  if(r.paperNo)ppFail('INVALID_TRANSITION','PAPER_RECEIPT_CORRECT'); // PAP FIX1 S2: a paper receipt keeps the type written on the paper
  if(!PC_KINDS.includes(r.kind))pcFail('INVALID_TRANSITION','PC_NOT_PAYMENT',PC_NOT_PAYMENT_TEXT);
  const reason=txt(reasonRaw);
  if(reason.length<PC_MIN_REASON||reason.length>PC_MAX_REASON)pcFail('VALIDATION','PC_REASON',PC_REASON_TEXT);
  const row=mnyMethodFor(s,methodRaw,'frontdesk');
  if(!row)pcFail('VALIDATION','PC_METHOD_UNKNOWN',PC_METHOD_UNKNOWN_TEXT);
  const to=row!.name,from=pcMethodOf(x,r);
  if(to===from)pcFail('VALIDATION','PC_SAME_METHOD',pcSameText(from));
  const reference=txt(referenceRaw);
  if(row!.needsReference&&!reference)throw new HccError('VALIDATION','Enter the transaction reference for a non-cash payment.');
  const refunded=x.receipts.some(y=>y.kind==='refund'&&y.refundOf===r.id)||s.approvals.some(a=>a.id!==exceptApproval&&a.kind==='refund'&&a.target===r.id&&(a.status==='Pending'||a.status==='Approved')&&!folioApprovalExpired(s,a));
  if(refunded)pcFail('INVALID_TRANSITION','PC_HAS_REFUND',PC_HAS_REFUND_TEXT);
  // the receipt's day and the approval day (the books date) must not be in a locked accounting day / GST month / financial year
  for(const d of new Set([r.date,s.date])){
    const what=(accLockOf(s,d)||accMonthLocked(s,d))?'accounting day or GST month':accYearLockedOn(s,d)?`financial year ${accFyOfDate(d)}`:'';
    if(what)pcFail('INVALID_TRANSITION','PC_LOCKED_PERIOD',pcLockedText(d,what,d!==r.date));
  }
  const folio=x.folios?.length?sfReceiptFolio(x,r):undefined;
  if(sfIsSplit(x)&&sfFolio(x,sfReceiptFolio(x,r))?.payer.kind==='company'&&mnyIsDrawer(s,to))pcFail('VALIDATION','SF_COMPANY_FOLIO',PC_COMPANY_TEXT);
  if(mnyIsDrawer(s,to)!==mnyIsDrawer(s,from)&&!s.shiftOpen)throw new HccError('INVALID_TRANSITION','The cash shift is closed. Open a cashier shift first.'); // a drawer leg is booked into the open shift (same words as the server)
  if(request&&s.approvals.some(a=>a.booking===x.id&&a.kind===PC_KIND&&a.target===r.id&&a.status==='Pending'&&!folioApprovalExpired(s,a)))pcFail('INVALID_TRANSITION','PC_PENDING',PC_PENDING_TEXT);
  return {r,from,to,reason,reference,...(folio?{folio}:{})};
}
/** Appends the record (the receipt row is untouched). The cash cap (ACC-2 B9) counts the amount again when the new method is drawer cash. */
function pcApply(k:Kit,x:Booking,p:Plan,approvalId:string,requestedBy:string,requestedAt:string,approvedBy:string):string{
  const {s,id}=k;
  if(mnyIsDrawer(s,p.to)&&!mnyIsDrawer(s,p.from))accCashEnforce(s,{kind:'receipt',party:'booking:'+x.id,scope:'booking:'+x.id,amount:p.r.amount});
  (x.methodChanges??=[]).push({id:id('PTC'),receiptId:p.r.id,from:p.from,to:p.to,amount:p.r.amount,kind:p.r.kind as 'payment'|'deposit',receiptDate:p.r.date,date:s.date,reason:p.reason,
    ...(p.reference?{reference:p.reference}:{}),...(p.folio?{folio:p.folio}:{}),requestedBy,approvedBy,requestedAt,approvedAt:s.clock,approvalId});
  return `${x.id} · receipt ${p.r.id} ${money(p.r.amount)} payment type ${p.from} → ${p.to} (approval ${approvalId})`;
}
/** APPROVAL branch (folio.ts): a Manager or the Owner decides; every rule is checked again. */
export function pcDecide(k:Kit,x:Booking,a:Approval):string{
  k.assert(pcApproves(k.s,k.uid),PC_APPROVER_TEXT,'FORBIDDEN'); // the PERM-APR-001 cell must be Allow (or Limit): a request-only or denied role does not decide
  const m=(a.meta??{}) as Record<string,unknown>;
  const p=pcCheck(k,x,a.target,m.method,a.reason,m.reference,false,a.id);
  const msg=pcApply(k,x,p,a.id,a.actor,String(m.requestedAt??a.decidedAt??k.s.clock),k.uid);
  a.status='Executed';
  return ' · '+msg;
}
const PAYMENT_TYPE_CORRECT:Handler=k=>{
  const {s,cmd,req,b,open,uid,id}=k;
  req('payments');const x=b();open();
  const p=pcCheck(k,x,cmd.receiptId,cmd.method,cmd.reason,cmd.reference,true);
  const aid=id('APR');
  const base={id:aid,booking:x.id,amount:p.r.amount,reason:p.reason,actor:uid,version:x.version,kind:PC_KIND,target:p.r.id,
    meta:{command:'APPROVAL',method:p.to,from:p.from,requestedAt:s.clock,...(p.reference?{reference:p.reference}:{}),...(p.folio?{folio:p.folio}:{})}} as Omit<Approval,'status'>;
  if(pcApproves(s,uid)){
    s.approvals.push({...base,status:'Executed',approver:uid,decidedAt:s.clock});
    return pcApply(k,x,p,aid,uid,s.clock,uid);
  }
  s.approvals.push({...base,status:'Pending',expiresAt:folioExpiresAt(s.clock)});
  return `${x.id} · correction of receipt ${p.r.id} ${money(p.r.amount)} from ${p.from} to ${p.to} requested · ${aid} · a Manager or the Owner approves it`;
};
export const handlers:Record<string,Handler>={PAYMENT_TYPE_CORRECT};
