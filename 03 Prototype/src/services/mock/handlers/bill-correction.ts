// LF lane lf-money-bill · contract §4 (A2) BILL_CORRECTION_REQUEST; the `bill-correction` approval branch (Owner only, RBAC_OWNER_DECIDES)
// lives in the LF-BILL block of handlers/folio.ts and calls `blcExecute`: (a) a credit note for the whole current invoice (CRN), (b) the
// folio changes, (c) a new tax invoice (INV, next number, revision + 1), (d) the correction record — one command, atomic.
import {ppFail} from './paper-invoice'; // PAP FIX1
import type {Handler,Kit} from '../commands';
import type {Approval,BLCCorrection,Booking} from '../../../domain/types';
import {money} from '../../../domain/money';
import {totals} from '../../../domain/selectors';
import {rbacCanRequestCorrection} from '../../../domain/streams/rbac';
import {folioExpiresAt} from '../../../domain/streams/folio';
import {fdmAllocate} from '../../../domain/streams/frontdesk-master';
import {sfIsSplit,sfView,sfFolio,sfCmdFolio,sfStayInvoiceNo,sfFolioLetter,SF_PRIMARY} from '../../../domain/streams/folio-split'; // F8-SF-DOMAIN; SF2B-INV
import {sfFail} from './folio-split'; // F8-SF-DOMAIN
import {sfPairPartner,SF_CAP_BILL_CORRECTION_TEXT} from '../../../domain/streams/folio-cap'; // SF2B-CAP
import {csFail} from './comp-stay';
import {isCompNight,CS_TEXT} from '../../../domain/streams/comp-stay'; // SF3-C1
import {blcNightOf,blcPreview,blcRefusal,blcLive,blcInvoiceDate,blcState} from '../../../domain/streams/bill-correction';

/** SF2B-INV: the folio a bill correction names (cmd.folio letter or cmd.folioSeq 1..4, default A); undefined on a single-folio stay (today's path). */
function blcCmdFolio(x:Booking,cmd:Record<string,unknown>):string|undefined{
  if(!sfIsSplit(x))return undefined;
  const raw=cmd.folio??cmd.folioSeq;
  const f=sfCmdFolio(x,sfFolioLetter(cmd.folio,cmd.folioSeq));
  if(f===false)sfFail('VALIDATION','SF_FOLIO_UNKNOWN',`This stay has no open folio ${String(raw)}.`);
  return f||SF_PRIMARY;
}
/** SF2B-CAP (owner 2 Dec 2026, SFQ-2): a room-rate change on a night whose line is half of a capped pair is refused (credit note instead); other kinds are unchanged. */
function capGuard(x:Booking,xv:Booking,changes:unknown):void{
  if(!Array.isArray(changes))return;
  for(const c of changes as {kind?:string;night?:string}[])if(c?.kind==='room-rate'&&blcLive(xv).some(l=>{if(l.kind!=='room'||blcNightOf(l)!==c.night)return false;const q=sfPairPartner(x,l);return !!q&&blcLive(x).some(m=>m.id===q.id);}))sfFail('INVALID_TRANSITION','SF_CAP_BILL_CORRECTION',SF_CAP_BILL_CORRECTION_TEXT);
}
const BILL_CORRECTION_REQUEST:Handler=k=>{
  // PERM-FOL-010 folio.billCorrection.request (PERM-FOL-005 holders); approve = Owner.
  const {s,cmd,open,assert,fail,uid}=k;
  if(!rbacCanRequestCorrection(s,uid))fail('FORBIDDEN','Access denied: billing permission or the Accountant role is required.');
  open();
  const x=s.bookings.find(b=>b.id===cmd.booking||b.id===cmd.id);assert(x,'Booking not found.','NOT_FOUND');
  if(x!.paperInvoice||x!.paperInvoiceNeeded)ppFail('INVALID_TRANSITION','PAPER_CN_V1'); // PAP FIX1 7: a correction of a paper bill waits for lane papcn
  // SF2B-INV · a split stay is corrected folio by folio: the command names the folio (folio / folioSeq, default A), only that folio's invoice is cancelled and re-issued (owner 2 Dec 2026, SFQ-11)
  const fol=blcCmdFolio(x!,cmd);
  const xv=fol?sfView(x!,fol):x!;
  if(fol&&!xv.invoiceNo)sfFail('INVALID_TRANSITION','SF_FOLIO_NO_INVOICE',`Folio ${fol} has no tax invoice yet: nothing to correct.`);
  // /SF2B-INV
  // SF2B-INV audit 1 (orchestrator ruling): a Rs 0 invoice has nothing to credit; refused at the request on both sides (server BillCorrectionService), single-folio and split stays alike
  if(xv.invoiceNo&&xv.status==='Departed'&&blcLive(xv).reduce((t,l)=>t+l.amount,0)===0)sfFail('INVALID_TRANSITION','SF_NIL_INVOICE_CORRECTION','This bill is for Rs 0, so there is nothing to credit. Raise a new charge or ask the Owner.');
  const refusal=blcRefusal(s,xv,fol);if(refusal)fail(/s\.34/.test(refusal)?'DAY_CLOSED':'INVALID_TRANSITION',refusal);
  const reason=String(cmd.reason??'').trim();assert(reason,'A reason is required.');
  capGuard(x!,xv,cmd.changes); // SF2B-CAP
  // SF3-C1 fix S3 (DEC-266): a room rate cannot be corrected on a night that was complimentary; same code and words as the server (BillCorrectionService)
  for(const ch of Array.isArray(cmd.changes)?cmd.changes:[])if(ch?.kind==='room-rate'&&xv.lines.some(l=>isCompNight(xv,l)&&blcNightOf(l)===ch.night))csFail('INVALID_TRANSITION','COMP_BILL_CORRECTION',CS_TEXT.COMP_BILL_CORRECTION);
  const p=blcPreview(s,xv,cmd.changes);if('error' in p)fail('VALIDATION',p.error);
  const pv=p as Exclude<typeof p,{error:string}>;
  const a:Approval={id:k.id('APR'),booking:x!.id,actor:uid,version:x!.version,status:'Pending',expiresAt:folioExpiresAt(s.clock),amount:Math.abs(pv.delta),
    reason:reason.slice(0,200),kind:'bill-correction',target:xv.invoiceNo,meta:{command:'APPROVAL',oldTotal:pv.oldTotal,newTotal:pv.newTotal,delta:pv.delta,...(fol?{folio:fol}:{})}};
  s.approvals.push(a);
  const c:BLCCorrection={id:k.id('BLC'),booking:x!.id,...(fol?{folio:fol}:{}),oldInvoiceNo:xv.invoiceNo!,changes:pv.changes,reason:a.reason,requestedBy:uid,at:s.clock,approvalId:a.id,
    status:'Pending',oldTotal:pv.oldTotal,newTotal:pv.newTotal,delta:pv.delta};
  (s.billCorrectionX??(s.billCorrectionX={corrections:[]})).corrections.push(c);
  a.meta={...a.meta,correction:c.id};
  return `${x!.id} · correction of ${xv.invoiceNo}${fol?` (folio ${fol})`:''} requested · ${money(pv.oldTotal)} → ${money(pv.newTotal)} (${pv.delta>=0?'+':''}${money(pv.delta)}) · ${a.id}`;
};

/** Execute an approved correction (called from the APPROVAL handler, Owner only). Returns the detail suffix. */
export function blcExecute(k:Kit,x:Booking,a:Approval):string{
  const {s,assert,fail,uid}=k;
  const c=blcState(s).corrections.find(c=>c.approvalId===a.id);assert(c,'The correction record no longer exists.','NOT_FOUND');
  const fol=c!.folio&&sfIsSplit(x)?c!.folio:undefined,stampF=fol?{folio:fol}:{}; // SF2B-INV: the folio whose invoice is re-issued (split stay)
  const xv=fol?sfView(x,fol):x;
  const refusal=blcRefusal(s,{...xv,id:'\u0000'} as Booking,fol);if(refusal&&/s\.34/.test(refusal))fail('DAY_CLOSED',refusal); // window re-checked at approval
  assert(x.status==='Departed'&&xv.invoiceNo===c!.oldInvoiceNo,'The invoice changed after this request. Reject it and request again.','STALE_VERSION');
  const p=blcPreview(s,xv,c!.changes);if('error' in p)fail('INVALID_TRANSITION',p.error);
  const pv=p as Exclude<typeof p,{error:string}>;
  const live=blcLive(xv),oldNo=xv.invoiceNo!,oldDate=blcInvoiceDate(s,xv,fol);
  // (a) credit note for the whole current invoice: a reversal of every live line, at its own GST rate (exact tax), on the business date.
  const crn=fdmAllocate(s,'CRN');
  live.forEach((l,i)=>x.lines.push({id:`${c!.id}/cn${i+1}`,label:`Credit note ${crn} · ${l.label}`,amount:-l.amount,date:s.date,kind:'adjustment',taxBps:l.taxBps,reversalOf:l.id,approvalId:a.id,...stampF}));
  const net=live.reduce((t,l)=>t+l.amount,0);
  (x.creditNotes??=[]).push({id:k.id('CN'),no:crn,amount:net,reason:`Bill correction ${c!.id} · ${a.reason}`,date:s.date,approvalId:a.id,lineId:`${c!.id}/cn1`,...stampF});
  // (b) the corrected folio as new lines (ids `<correction>/n<i>` tie them to the new invoice for GSTR-1).
  pv.lines.forEach((l,i)=>x.lines.push({...l,id:`${c!.id}/n${i+1}`,...stampF}));
  // (c) the new tax invoice, revision + 1.
  const inv=fdmAllocate(s,'INV');
  if(fol){ // SF2B-INV: the folio keeps the revision list and the new number; the stay's back-compat number follows (folio A's, else the first in order)
    const f=sfFolio(x,fol)!;const prev=f.invoiceRevisions?.at(-1)?.no;
    (f.invoiceRevisions??=[]).push({no:oldNo,date:oldDate,supersedes:prev&&prev!==oldNo?prev:''});
    f.invoiceNo=inv;x.version++;x.invoiceNo=sfStayInvoiceNo(x.folios!)??x.invoiceNo;
  }else{
  const prev=x.invoiceRevisions?.at(-1)?.no;
  (x.invoiceRevisions??=[]).push({no:oldNo,date:oldDate,supersedes:prev&&prev!==oldNo?prev:''});
  x.invoiceNo=inv;x.version++;
  }
  // (d) the record.
  const delta=totals(fol?sfView(x,fol):x).balance;
  Object.assign(c!,{creditNoteNo:crn,newInvoiceNo:inv,approvedBy:uid,decidedAt:s.clock,status:'Issued',oldTotal:pv.oldTotal,newTotal:pv.newTotal,delta:pv.delta,
    settlement:delta<0?'refund-due':delta>0?'balance-due':'none'} satisfies Partial<BLCCorrection>);
  a.status='Executed';a.meta={...a.meta,creditNote:crn,invoice:inv};
  return ` · ${crn} credits ${oldNo}; new invoice ${inv}`+(delta>0?` · balance due ${money(delta)}`:delta<0?` · refund due ${money(-delta)}`:'');
}

export const handlers:Record<string,Handler>={BILL_CORRECTION_REQUEST};
