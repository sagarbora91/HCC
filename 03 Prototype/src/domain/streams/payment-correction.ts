// SF3-B1 · Correct payment type (owner 2 Dec 2026, F8 answer RPQ-3; SF3-CONTRACT §7 B1; DEC-312…314 proposed).
// A cashier entered a receipt under the wrong payment method (Cash instead of UPI). A billing user asks, a Manager or the Owner approves, with a written
// reason. The receipt row is NEVER edited: the change is one append-only record in `Booking.methodChanges` (old method -> new method, reason, who asked,
// who approved, both times). Amount, folio and the stay's totals do not change. The books follow on the business date of the APPROVAL (the original day's
// closing record is never edited): every reader of "receipts by method" sees the receipt at its ORIGINAL method on its own day, plus one pair of
// signed rows on the approval day (minus the amount on the old method, plus it on the new one). pcReceiptsOf() is that one view, used by the readers.
import type {Booking,Receipt,MethodChange,State} from '../types';

export const PC_KIND='payment-type';            // the approval kind (server action 'payment-type')
export const PC_MIN_REASON=10,PC_MAX_REASON=200;
export const PC_KINDS=['payment','deposit'];     // receipt kinds that carry a payment type (a refund, deposit return and any credit receipt do not)
/** Reason codes (the same on the server: BillingRules / PaymentTypeCorrectionRules). Pinned word for word in tests/stream-sf3-paycorrect.mjs and PaymentCorrectionSqlTests. */
export const PC_REASON_CODES=['PC_REASON','PC_SAME_METHOD','PC_METHOD_UNKNOWN','PC_NOT_PAYMENT','PC_HAS_REFUND','PC_LOCKED_PERIOD','PC_PENDING','SF_COMPANY_FOLIO'] as const;
export type PCReason=typeof PC_REASON_CODES[number];
export const PC_REASON_TEXT=`Give the reason for correcting the payment type (${PC_MIN_REASON} to ${PC_MAX_REASON} characters).`;
export const PC_NOT_PAYMENT_TEXT='Only a payment or an advance receipt has a payment type that can be corrected. A refund, a deposit return and a credit receipt are not payment types.';
export const PC_HAS_REFUND_TEXT='A refund has been paid or requested against this receipt, so its payment type is fixed.';
export const PC_PENDING_TEXT='A correction of this receipt’s payment type is already waiting for approval.';
export const PC_METHOD_UNKNOWN_TEXT='Choose an active payment type from the payment-method master.';
export const PC_APPROVER_TEXT='A correction of a payment type is approved by a Manager or the Owner.';
export const PC_COMPANY_TEXT='A company folio is not paid in cash (DEC-076): use bank transfer, UPI or card.';
export const pcSameText=(method:string)=>`The receipt is already recorded as ${method}. Choose a different payment type.`;
/** `approvalDay`: the locked day is the day the correction would be booked on, not the receipt's own (same words on the server). */
export const pcLockedText=(date:string,what:string,approvalDay=false)=>approvalDay
  ?`The correction would be booked on ${date}, which is in a locked ${what}. Unlock it first (Owner), then correct the payment type.`
  :`The receipt dated ${date} is in a locked ${what}. Unlock it first (Owner), then correct the payment type.`;

export const pcChangesOf=(b:Booking,receiptId?:string):MethodChange[]=>(b.methodChanges??[]).filter(c=>!receiptId||c.receiptId===receiptId);
/** The method a receipt reads as NOW (its original method, or the `to` of its latest correction). */
export const pcMethodOf=(b:Booking,r:Receipt):string=>{const c=pcChangesOf(b,r.id);return c.length?c[c.length-1].to:r.method;};
/** The method the receipt was ENTERED with when its current method differs (prototype records or the server's CorrectedFrom), else undefined. */
export const pcCorrectedFrom=(b:Booking,r:Receipt):string|undefined=>pcMethodOf(b,r)!==r.method?r.method:r.correctedFrom;
/** The method the receipt was first entered with (never changes). */
export const pcEnteredAs=(r:Receipt):string=>r.method;

/** The booking's receipts plus, for every correction, a pair of signed rows dated the approval day (−amount on the old method, +amount on the new).
 *  Every reader that groups receipts by method and date (closing summary, drawer cash, cash book, the books) reads this, never `b.receipts` alone. */
export function pcReceiptsOf(b:Booking):Receipt[]{
  const ch=b.methodChanges;if(!ch?.length)return b.receipts;
  const out:Receipt[]=[...b.receipts];
  for(const c of ch){
    const base=b.receipts.find(r=>r.id===c.receiptId);if(!base)continue;
    const {refundOf:_a,tenderGroup:_g,...rest}=base as Receipt&{refundOf?:string;tenderGroup?:string};void _a;void _g;
    const ref='Payment type corrected: '+c.from+' to '+c.to+' · '+c.reason;
    out.push({...rest,id:c.id+'-out',amount:-c.amount,method:c.from,date:c.date,kind:c.kind,reference:ref,actor:c.approvedBy,methodChangeOf:c.id} as Receipt);
    out.push({...rest,id:c.id+'-in',amount:c.amount,method:c.to,date:c.date,kind:c.kind,reference:ref,actor:c.approvedBy,methodChangeOf:c.id} as Receipt);
  }
  return out;
}
/** True for a derived correction row (never a real receipt). */
export const pcIsDerived=(r:Receipt)=>!!r.methodChangeOf;
/** All corrections of the state, newest approval first, with their stay. */
export function pcAll(s:State):{b:Booking;c:MethodChange}[]{
  return s.bookings.flatMap(b=>(b.methodChanges??[]).map(c=>({b,c}))).sort((x,y)=>x.c.approvedAt<y.c.approvedAt?1:x.c.approvedAt>y.c.approvedAt?-1:x.c.id<y.c.id?1:-1);
}
