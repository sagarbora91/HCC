// Money area (W4-3) — server DTOs (08 Production/src/Hcc.Contracts/{Billing,Invoices,Closing,Groups}) and the pure mappers to the
// prototype's state shapes. No I/O here (sync/money.ts does the reads and commands). Money stays integer paise; GST is NEVER recomputed:
// every line keeps the server's posted taxBps snapshot, and folioFromServer refuses a folio whose posted tax or totals the prototype's own
// selectors (lineTax / totals) would show differently.
import {PAPER_ROUNDOFF_LABEL} from '../../../domain/streams/paper-invoice'; // DEC-332
import type {Booking,Line,Receipt,Approval,CompRecord} from '../../../services/mock';
import {totals,lineTax} from '../../../services/mock';
import type {ShiftRecord} from '../../../domain/streams/closing';
import type {CBState,CBLogEntry} from '../../../domain/streams/cashbook';
import type {GRPBlock,GRPCompany,GRPLimitRequest,GRPCompanyPayment} from '../../../domain/streams/groups';
import {HccClientError} from '../../errors';
import {protoId,protoUserId,utcToClock,paise,isoDate} from '../map';

// ── Billing (Hcc.Contracts.Billing) ──
export type SrvFolioLine={chargeId:number;kind:string;serviceDate:string;label:string;amountPaise:number;taxBps:number;taxPaise:number;reversesChargeId:number|null;reversed:boolean;
  /** SF2B-MOVE (SFQ-5): bill.charge_move links of a moved charge (reversal → new line, new line → original) and the approver's user id. */ movedToChargeId?:number|null;movedFromChargeId?:number|null;moveNote?:string|null;moveApprovedBy?:number|null;
  /** SF2B-MEALS20 (SFQ-20): the charge this discount / credit line reduces (bill.charge.adjusts_charge_id). */ adjustsChargeId?:number|null;
  /** SF2B-CAP (SFQ-2): on the guest's REST line of a capped night, the charge id of the cap line (bill.charge.night_rest_of_charge_id). */ nightRestOfChargeId?:number|null;
  /** SF3-C1 (DEC-266): on the Rs 0 room line of a complimentary night, the agreed rate that was not charged (bill.charge_memo). */ memoPaise?:number|null};
export type SrvFolioReceipt={receiptId:number;kind:string;tender:string;amountPaise:number;businessDate:string;reference:string;refundOf:number|null;refundedPaise:number;refundablePaise:number;
  /** SF3-B1: the method the receipt was entered with when its payment type was corrected (then `tender` is the current method). */correctedFrom?:string|null};
export type SrvApproval={approvalId:number;action:string;targetKind:string;targetId:number;amountPaise:number;status:string;reason:string;requestedBy:number;
  decidedBy:number|null;expiresUtc:string;resultId:number|null;version:string;toFolioLetter?:string|null;compChoice?:string|null;alsoChargeIds?:number[]|null};
export type SrvFolioTotals={netPaise:number;taxPaise:number;totalPaise:number;paidPaise:number;depositPaise:number;companyCreditPaise:number;balancePaise:number};
export type SrvFolio={folioId:number;reservationId:number;reservationStatus:string;businessDate:string;version:string;lines:SrvFolioLine[];receipts:SrvFolioReceipt[];
  approvals:SrvApproval[];totals:SrvFolioTotals;
  /** SF3-C1: the stay's complimentary log (set / revoke, oldest first); null or absent for an ordinary stay. */ complimentary?:SrvStayComplimentary[]|null};
export type SrvStayComplimentary={kind:string;from:string;reason:string;requestedBy:number;approvedBy:number;approvedUtc:string;memoPaise:number|null};
/** GET /folios/by-reservation/{id} (W4-3). */
export type SrvReservationFolio={reservationId:number;stayId:number|null;stayVersion:string|null;folio:SrvFolio|null};
export type SrvShift={shiftId:number;tillId:number;businessDate:string;status:'Open'|'Submitted'|'Closed';openingFloatPaise:number;expectedPaise:number|null;
  countedPaise:number|null;approvalId:number|null;version:string};
export type SrvDeskShift={shift:SrvShift;submittedBy:number|null;differenceReason:string|null;closedBy:number|null;approval:SrvApproval|null;
  /** DEC-078 (Wave B1): the shift's owner and the opener's handover count (null / absent from older servers). */
  openedBy?:number|null;handoverCountPaise?:number|null;handoverDifferencePaise?:number|null;handoverReason?:string|null};
export type SrvDeskTill={till:{tillId:number;code:string;name:string;version:string};active:SrvDeskShift|null;expected:{expectedPaise:number}|null;lastClosed:SrvDeskShift|null};
/** GET /cashier/desk (W4-3). */
export type SrvCashDesk={businessDate:string;tills:SrvDeskTill[]};

// ── Invoices (Hcc.Contracts.Invoices) ──
export type SrvCreditNoteSummary={creditNoteId:number;creditNoteNo:string;noteDate:string;reason:string;taxablePaise:number;totalPaise:number};
export type SrvInvoice={invoiceId:number;invoiceNo:string;docType:string;invoiceDate:string;sourceKind:string;sourceId:number;totalPaise:number;creditNotes:SrvCreditNoteSummary[]};
export type SrvCreditNoteRequest={requestId:number;invoiceId:number;invoiceNo:string;mode:string;amountPaise:number|null;lines:{invoiceLineNo:number;taxablePaise:number}[];
  reason:string;status:string;direct:boolean;requestedBy:number;requestedUtc:string;expiresUtc:string;decidedBy:number|null;decisionReason:string|null;creditNoteId:number|null;version:string};

// ── Cash book (Hcc.Contracts.Closing) ──
export type SrvCashBookEvent={action:string;principalId:number;atUtc:string;reason:string|null};
export type SrvCashBookDay={businessDate:string;status:string;locked:boolean;lockedBy:number|null;lockedUtc:string|null;history:SrvCashBookEvent[]};
export type SrvCashBookRange={from:string;to:string;businessDate:string;days:SrvCashBookDay[]};

// ── Groups (Hcc.Contracts.Groups) ──
export type SrvGroupSummary={groupId:number;code:string;name:string;status:string;groupBlockId:number|null;blockCode:string|null;arrival:string|null;departure:string|null;members:number;version:string};
export type SrvGroupStatement={groupId:number;code:string;name:string;status:string;organiser:string;billingName:string;billingContact:string;gstin:string|null;
  groupBlockId:number|null;blockCode:string|null;blockStatus:string|null;cutoff:string|null;businessDate:string;
  rules:{reservationId:number|null;category:string;target:string}[];
  pickup:{roomType:string;allotted:number;picked:number;released:number;remaining:number;ratePaise:number;pickedPercent:number}[];
  members:{reservationId:number;publicNo:string;guest:string;room:string|null;status:string;arrival:string;departure:string;folioId:number|null}[];version:string};

const LINE_KIND:Record<string,Line['kind']>={room:'room',service:'service',food:'food',discount:'discount',correction:'adjustment'}; // ACC-2: food (F&B on a folio) once the server sends it
const RECEIPT_KIND=['payment','deposit','deposit-return','refund','company-credit','deposit-apply','ota-credit', // ACC-2 flows: deposit applied (A6a), folio to the OTA (A13)
  'guest-credit']; // F8C-SYNC: LF B2 guest credit executed at checkout (server ReceiptKind.GuestCredit; folio A or an Udhaar folio)
/** Server tender of a deposit applied out of the opening balance (Hcc.Domain.Money.FolioTotals.OpeningAdvanceTender). */
const OPENING_ADVANCE='Opening advance applied';

export function lineFromServer(l:SrvFolioLine):Line{
  const kind=LINE_KIND[l.kind];if(!kind)throw new HccClientError('PROTOCOL',`Unknown folio line kind ${l.kind}.`);
  const out:Line={id:protoId(l.chargeId),label:l.label,amount:paise(l.amountPaise,'amountPaise'),date:isoDate(l.serviceDate,'serviceDate'),kind,taxBps:l.taxBps};
  if(l.reversesChargeId!=null)out.reversalOf=protoId(l.reversesChargeId);
  if(kind==='adjustment'&&l.label.includes(PAPER_ROUNDOFF_LABEL))out.roundOff=true; // DEC-332: the paper round-off line (and its reversal) is no revenue and no part of HCC's paper figures
  if(l.movedToChargeId!=null)out.movedTo=protoId(l.movedToChargeId); // SF2B-MOVE
  if(l.movedFromChargeId!=null)out.movedFrom=protoId(l.movedFromChargeId);
  if(l.nightRestOfChargeId!=null)out.nightRestOf=protoId(l.nightRestOfChargeId); // SF2B-CAP: a rest line adds money, not a night
  if(l.memoPaise!=null)out.memo=paise(l.memoPaise,'memoPaise'); // SF3-C1: the value of a complimentary night (memo only)
  if(l.adjustsChargeId!=null)out.adjusts=protoId(l.adjustsChargeId); // SF2B-MEALS20 (SFQ-20): a line-by-line discount / credit names its charge
  if((l.movedToChargeId!=null||l.movedFromChargeId!=null)&&l.moveApprovedBy!=null)out.moveApprover=protoUserId(l.moveApprovedBy);
  // Never recompute GST: the screens derive a line's tax from (amount, taxBps); it must equal what the server posted.
  if(lineTax(out)!==l.taxPaise)throw new HccClientError('PROTOCOL',`Folio line ${l.chargeId}: posted GST ${l.taxPaise} paise differs from its rate snapshot.`);
  return out;
}
export function receiptFromServer(r:SrvFolioReceipt):Receipt{
  if(!RECEIPT_KIND.includes(r.kind))throw new HccClientError('PROTOCOL',`Unknown receipt kind ${r.kind}.`);
  const out:Receipt={id:protoId(r.receiptId),amount:paise(r.amountPaise,'amountPaise'),method:r.tender,date:isoDate(r.businessDate,'businessDate'),
    kind:r.kind as Receipt['kind'],reference:r.reference,actor:''};
  if(r.refundOf!=null)out.refundOf=protoId(r.refundOf);
  if(r.correctedFrom)out.correctedFrom=r.correctedFrom; // SF3-B1
  if(r.kind==='deposit-apply'&&r.tender===OPENING_ADVANCE)out.depositSource='opening'; // coordinator ruling 4
  return out;
}
const APPROVAL_STATUS=['Pending','Approved','Rejected','Expired','Invalidated','Executed'];
const status=(s:string):Approval['status']=>(APPROVAL_STATUS.includes(s)?s:s==='Issued'?'Executed':'Invalidated') as Approval['status'];

/** Billing approval (folio adjustment) → prototype Approval. Discounts keep `kind` undefined (prototype folioKind default). */
export function approvalFromServer(a:SrvApproval,bookingId:string):Approval{
  const out:Approval={id:protoId(a.approvalId),booking:bookingId,amount:paise(a.amountPaise,'amountPaise'),reason:a.reason,status:status(a.status),
    actor:protoUserId(a.requestedBy),version:1,expiresAt:utcToClock(a.expiresUtc)||undefined,meta:{command:'APPROVAL'}};
  if(a.action==='refund'){out.kind='refund';out.target=protoId(a.targetId);}
  else if(a.action==='credit')out.kind='company-credit';
  else if(a.action==='guest-credit')out.kind='guest-credit'; // F8C-SYNC: LF B2 guest credit (RequestGuestCredit), the split checkout names it per folio
  else if(a.action==='correction'){out.kind='correction';out.target=protoId(a.targetId);}
  else if(a.action==='line-move'){out.kind='line-move';out.target=protoId(a.targetId);if(a.toFolioLetter)out.meta={...out.meta,toFolio:a.toFolioLetter};if(a.compChoice)out.meta={...out.meta,compChoice:a.compChoice};if(a.alsoChargeIds?.length)out.meta={...out.meta,alsoMove:a.alsoChargeIds.map(protoId)};} // SF2B-MOVE (SFQ-5): a Manager / Owner decides it; never a discount
  else if(a.action==='payment-type'){out.kind='payment-type';out.target=protoId(a.targetId);} // SF3-B1: a Manager / Owner decides it through DecideApproval
  else if(a.action==='stay-complimentary')out.kind='stay-complimentary' as Approval['kind']; // SF3-C1: part 2 files these
  else if(a.action==='cash-difference')out.kind='cash-difference';
  if(a.action==='discount'&&a.targetKind==='charge')out.meta={...out.meta,lineId:protoId(a.targetId)}; // SF2B-MEALS20 (SFQ-20): a discount that names its charge carries it as the approval's target; the prototype keeps it in meta.lineId
  if(a.decidedBy!=null)out.approver=protoUserId(a.decidedBy);
  if(out.expiresAt===undefined)delete out.expiresAt;
  return out;
}
/** Credit-note requests use their own id space on the server: prototype id `cnr-<requestId>` (APPROVAL routes it to DecideCreditNote). */
export const CNR_PREFIX='cnr-';
export function creditNoteRequestFromServer(r:SrvCreditNoteRequest,bookingId:string):Approval{
  const amount=r.amountPaise??r.lines.reduce((a,l)=>a+l.taxablePaise,0);
  const out:Approval={id:CNR_PREFIX+r.requestId,booking:bookingId,amount:paise(amount,'amountPaise'),reason:r.reason,status:status(r.status),actor:protoUserId(r.requestedBy),
    version:1,kind:'credit-note',target:r.invoiceNo,meta:{command:'APPROVAL'}};
  const exp=utcToClock(r.expiresUtc);if(exp)out.expiresAt=exp;
  if(r.decidedBy!=null)out.approver=protoUserId(r.decidedBy);
  return out;
}

/** The booking with the server folio's lines and receipts (+ invoice number and credit notes when an invoice exists). Refuses a folio
 *  whose totals, as the prototype screens compute them from the mapped lines/receipts, would differ from the server's (paise-exact). */
export function folioIntoBooking(b:Booking,f:SrvFolio|null,inv:SrvInvoice|null):Booking{
  const next:Booking={...b,lines:f?f.lines.map(lineFromServer):[],receipts:f?f.receipts.map(receiptFromServer):[]};
  if(f){
    const t=totals(next),s=f.totals;
    if(t.net!==s.netPaise||t.tax!==s.taxPaise||t.total!==s.totalPaise||t.paid!==s.paidPaise||t.deposit!==s.depositPaise||t.balance!==s.balancePaise)
      throw new HccClientError('PROTOCOL',`Folio ${f.folioId}: totals do not reconcile with the posted lines and receipts.`);
  }
  delete next.complimentary;delete next.complimentaryLog;
  if(f?.complimentary&&f.complimentary.length){ // SF3-C1: the server's log, oldest first; `complimentary` = the last record when it is a set
    const log:CompRecord[]=f.complimentary.map((r,i)=>({id:'cs-'+(i+1),kind:r.kind==='revoke'?'revoke':'set',from:isoDate(r.from,'from'),reason:r.reason,requestedBy:protoUserId(r.requestedBy),
      approvedBy:protoUserId(r.approvedBy),requestedAt:utcToClock(r.approvedUtc),approvedAt:utcToClock(r.approvedUtc),approvalId:'',...(r.memoPaise!=null?{memoPaise:paise(r.memoPaise,'memoPaise')}:{})}));
    next.complimentaryLog=log;const last=log[log.length-1];if(last.kind==='set')next.complimentary=last;
  }
  if(inv){
    next.invoiceNo=inv.invoiceNo;
    next.creditNotes=inv.creditNotes.map(c=>({id:protoId(c.creditNoteId),no:c.creditNoteNo,amount:paise(c.taxablePaise,'taxablePaise'),reason:c.reason,
      date:isoDate(c.noteDate,'noteDate'),approvalId:'',lineId:''}));
  }else{delete next.invoiceNo;delete next.creditNotes;}
  return next;
}

/** Cash-desk till the cashier screens show (DEC-052 one shared till): DEC-078 the till whose active shift `userId` opened, else the till with an
 *  active shift, else the first till. */
export const deskTill=(d:SrvCashDesk,userId?:number):SrvDeskTill|undefined=>
  (userId!==undefined?d.tills.find(t=>t.active&&t.active.openedBy===userId):undefined)??d.tills.find(t=>t.active)??d.tills[0];
/** shiftOpen: an Open shift of the current business date on the desk till (a Submitted count pauses cash, as in the prototype). */
export function deskShiftOpen(d:SrvCashDesk,userId?:number){const a=deskTill(d,userId)?.active?.shift;return !!a&&a.status==='Open'&&a.businessDate===d.businessDate;}
/** openingCash: the active shift's float; after a close on this business date, that shift's float; otherwise the next float (last count). */
export function deskOpeningCash(d:SrvCashDesk,userId?:number){
  const t=deskTill(d,userId);if(!t)return 0;
  if(t.active)return paise(t.active.shift.openingFloatPaise,'openingFloatPaise');
  const c=t.lastClosed?.shift;if(!c)return 0;
  return c.businessDate===d.businessDate?paise(c.openingFloatPaise,'openingFloatPaise'):paise(c.countedPaise??0,'countedPaise');
}
/** shift: the submitted count awaiting a difference decision, or the count that closed today's shift; undefined while counting is open. */
export function deskShiftRecord(d:SrvCashDesk,userId?:number):ShiftRecord|undefined{
  const t=deskTill(d,userId);if(!t)return undefined;
  const a=t.active;
  if(a&&a.shift.status==='Submitted'){
    const r:ShiftRecord={date:a.shift.businessDate,status:'Submitted',expected:paise(a.shift.expectedPaise??0,'expectedPaise'),counted:paise(a.shift.countedPaise??0,'countedPaise'),
      submittedBy:a.submittedBy!=null?protoUserId(a.submittedBy):''};
    if(a.differenceReason)r.reason=a.differenceReason;
    if(a.shift.approvalId!=null)r.approval=protoId(a.shift.approvalId);
    return r;
  }
  const c=t.lastClosed;
  if(!a&&c&&c.shift.businessDate===d.businessDate){
    const r:ShiftRecord={date:c.shift.businessDate,status:'Closed',expected:paise(c.shift.expectedPaise??0,'expectedPaise'),counted:paise(c.shift.countedPaise??0,'countedPaise'),
      submittedBy:c.submittedBy!=null?protoUserId(c.submittedBy):''};
    if(c.differenceReason)r.reason=c.differenceReason;
    if(c.shift.approvalId!=null){r.approval=protoId(c.shift.approvalId);if(c.approval?.decidedBy!=null)r.decidedBy=protoUserId(c.approval.decidedBy);}
    return r;
  }
  return undefined;
}
/** shiftClose: the count that closed today's shift (next float = counted). */
export function deskShiftClose(d:SrvCashDesk,userId?:number){
  const t=deskTill(d,userId),c=t?.lastClosed;
  if(!t||t.active||!c||c.shift.businessDate!==d.businessDate)return undefined;
  return {expected:paise(c.shift.expectedPaise??0,'expectedPaise'),counted:paise(c.shift.countedPaise??0,'countedPaise'),countedBy:c.submittedBy!=null?protoUserId(c.submittedBy):undefined};
}
/** The cash-difference request of a submitted count as the prototype's approval (kind cash-difference, meta.command SHIFT_DIFFERENCE_DECIDE). */
export function cashDifferenceApproval(sh:ShiftRecord|undefined,approver?:string):Approval|undefined{
  if(!sh||sh.status!=='Submitted'||!sh.approval)return undefined;
  const a:Approval={id:sh.approval,booking:'',amount:Math.abs(sh.counted-sh.expected),reason:sh.reason??'',status:'Pending',actor:sh.submittedBy,version:1,
    kind:'cash-difference',target:sh.date,meta:{command:'SHIFT_DIFFERENCE_DECIDE',expected:sh.expected,counted:sh.counted}};
  if(approver)a.approver=approver;
  return a;
}

/** Cash-book locks and lock/reopen history (s.cashbookX) from the range view. Figures stay derived on the client (cbDay). */
export function cashbookFromServer(r:SrvCashBookRange):CBState{
  const locks:CBState['locks']={},history:CBState['history']={};
  for(const d of r.days){
    const log:CBLogEntry[]=d.history.map(e=>{const x:CBLogEntry={action:e.action==='reopen'?'reopen':'lock',by:protoUserId(e.principalId),at:utcToClock(e.atUtc)};
      if(e.reason)x.reason=e.reason;return x;});
    if(log.length)history[d.businessDate]=log;
    if(d.locked)locks[d.businessDate]={lockedBy:d.lockedBy!=null?protoUserId(d.lockedBy):'',lockedAt:utcToClock(d.lockedUtc),log};
  }
  return {locks,history};
}

/** A server group with a block → the prototype's block card (read-only figures; member room types come from the reservation reads). */
/** DEC-076 credit picture (PERM-GRP-004 holders only; null otherwise): exposure = receivable + open stays + group masters, remaining = limit − exposure. */
export type SrvCompanyCredit={companyId:number;creditLimitPaise:number;exposurePaise:number;receivablePaise:number;openStaysPaise:number;groupMastersPaise:number;
  remainingPaise:number;items:{kind:string;id:number;reference:string;amountPaise:number}[]};
export type SrvCompany={companyId:number;name:string;gstin:string|null;contact:string|null;phone:string|null;email:string|null;city:string|null;rates:Record<string,number>;creditLimitPaise:number;version:string;
  credit?:SrvCompanyCredit|null;active?:boolean}; // ACC-2 flows: false = retired (ruling 12)
export type SrvCompanyRequest={requestId:number;companyId:number;fromPaise:number;toPaise:number;reason:string;status:string;requestedBy:number;requestedUtc:string;decidedBy:number|null;note:string|null};
export type SrvCompanyPayment={paymentId:number;companyId:number;businessDate:string;tender:string;reference:string;invoiceNo:string|null;amountPaise:number;recordedBy:number;recordedUtc:string;
  tdsPaise?:number}; // ACC-2 tds: TDS the company deducted (Dr 1360)
export type SrvCompanyBook={companies:SrvCompany[];requests:SrvCompanyRequest[];payments?:SrvCompanyPayment[]|null};
export function companyFromServer(c:SrvCompany):GRPCompany{
  const rates:Record<string,number>={};for(const [t,v] of Object.entries(c.rates??{}))rates[t]=paise(v,'rate');
  const out:GRPCompany={id:protoId(c.companyId),name:c.name,gstin:c.gstin??'',contact:c.contact??'',phone:c.phone??'',email:c.email??'',city:c.city??'',rates,
    creditLimit:paise(c.creditLimitPaise,'creditLimitPaise'),openingOutstanding:0,limitHistory:[],...(c.active===false?{active:false}:{})};
  // The server's figures replace the local estimate (the client does not hold every folio, group master or payment the server counts).
  if(c.credit)out.credit={exposure:paise(c.credit.exposurePaise,'exposurePaise'),receivable:paise(c.credit.receivablePaise,'receivablePaise'),
    openStays:paise(c.credit.openStaysPaise,'openStaysPaise'),groupMasters:paise(c.credit.groupMastersPaise,'groupMastersPaise'),remaining:paise(c.credit.remainingPaise,'remainingPaise'),
    items:c.credit.items.map(i=>({kind:i.kind,id:protoId(i.id),reference:i.reference,amount:i.amountPaise}))};
  return out;
}
export function companyPaymentFromServer(p:SrvCompanyPayment):GRPCompanyPayment{
  return {id:protoId(p.paymentId),company:protoId(p.companyId),amount:paise(p.amountPaise,'amountPaise'),method:p.tender,reference:p.reference,...(p.invoiceNo?{invoice:p.invoiceNo}:{}),
    date:isoDate(p.businessDate,'businessDate'),actor:protoUserId(p.recordedBy),at:utcToClock(p.recordedUtc),...(p.tdsPaise?{tds:paise(p.tdsPaise,'tdsPaise')}:{})};
}
export function limitRequestFromServer(r:SrvCompanyRequest):GRPLimitRequest{
  const status=r.status==='Approved'||r.status==='Rejected'?r.status:'Pending';
  return {id:protoId(r.requestId),company:protoId(r.companyId),from:paise(r.fromPaise,'fromPaise'),to:paise(r.toPaise,'toPaise'),reason:r.reason,actor:protoUserId(r.requestedBy),
    at:utcToClock(r.requestedUtc),status,...(r.decidedBy!=null?{approver:protoUserId(r.decidedBy)}:{}),...(r.note?{note:r.note}:{})};
}

export function blockFromServer(g:SrvGroupStatement,arrival:string,departure:string,memberTypes:Record<string,string>):GRPBlock{
  const allot:Record<string,number>={},rates:Record<string,number>={},released:Record<string,number>={};
  for(const p of g.pickup){allot[p.roomType]=p.allotted;rates[p.roomType]=paise(p.ratePaise,'ratePaise');if(p.released)released[p.roomType]=p.released;}
  const room=g.rules.find(r=>r.reservationId==null&&r.category==='room');
  const st=g.blockStatus==='Released'||g.blockStatus==='Cancelled'?g.blockStatus:'Open';
  return {id:protoId(g.groupId),name:g.name,billTo:room?.target==='guest'?'guest':'company',arrival,departure,cutoff:g.cutoff??arrival,allot,rates,released,
    members:g.members.map(m=>({booking:protoId(m.reservationId),type:memberTypes[protoId(m.reservationId)]??''})),status:st,
    contact:g.billingContact,createdBy:'',createdAt:''};
}
