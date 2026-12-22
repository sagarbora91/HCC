// PAP lanes 1-2 · paper bills re-entry: the manual bill-book invoice (HPE/2627/M####) typed from the paper copy (design note 02 Planning/HCC_Paper_Bills_Reentry_Design_v1.md; DEC-326 / 327).
// Commands: PAPER_BOOK_RECORD (CC-02 book range), PAPER_NO_CANCEL (a cancelled / spoilt number), PAPER_INVOICE_ENTER (a checked-out stay that still needs its invoice), PAPER_INVOICE_CONFIRM, PAPER_INVOICE_REJECT;
// and CHECKOUT {paper:{…}} / {paperNeeded:true} (handlers/folio.ts calls ppEnterInCheckout instead of numbering a system invoice).
// What Pending means (review point 1): the stay has checked out, the folio and the books proceed as for any check-out; only the invoice document waits (invoiceNo stays empty until the confirmation, so no register or
// GSTR-1 row yet). DAY_CLOSE refuses while a paper invoice dated on or before the business date is Pending or a paper stay has no invoice yet (preflight 'paper'). A rejected entry frees the number and puts the stay
// back to "needs a paper invoice"; it never gets a system number. Without `paper` in the CHECKOUT command nothing here runs and the system INV number is allocated exactly as before.
import type {Handler,Kit} from '../commands';
import {HccError,type ErrorCode} from '../../../domain/errors';
import type {Booking,State} from '../../../domain/types';
import {authorize} from '../../../domain/streams/admin';
import {can} from '../../../domain/selectors';
import {accLockOf} from '../../../domain/streams/accounting';
import {accMonthLocked} from '../../../domain/streams/accounting-gst';
import {accYearLockedOn} from '../../../domain/streams/accounting-year';
import {closingReopened} from '../../../domain/streams/closing';
import {sfIsSplit,SF_PRIMARY} from '../../../domain/streams/folio-split';
import {totals} from '../../../domain/selectors';
import {fdmFyCode,fdmAllocate} from '../../../domain/streams/frontdesk-master';
import {gstinProblem} from '../../../domain/gstin';
import {money} from '../../../domain/money';
import {mnyMethodFor,mnyIsDrawer} from '../../../domain/streams/money-master';
import {accCashGuard} from '../../../domain/streams/accounting-guards';
import {SHIFT_MANAGER_DIFF_LIMIT} from '../../../domain/streams/closing';
import {PAPER_TEXT,PAPER_RECEIPT_RE,ppNormReceipt,ppClockDate,ppOpenOutage,ppInOutage,ppOutageBlockers,ppReceipts,type PaperOutage,type PaperShift,PAPER_MAX_LINES,PAPER_GST_BPS,PAPER_ROUND_MAX,ppTotalAgrees,PAPER_NO_MAX,PAPER_MIN_REASON,PAPER_MAX_REASON,PAPER_DIGITS,ppSlice,ppPrefix,ppNorm,ppParse,ppFyLabelOfCode,ppHccFigures,PAPER_ROUNDOFF_LABEL,ppPaperSlabs,ppVariance,ppOverBand,
  type PaperCode,type PaperInvoice,type PaperLine,type PaperRecipient} from '../../../domain/streams/paper-invoice';

export function ppFail(code:ErrorCode,reason:PaperCode,msg?:string,extra?:Record<string,unknown>):never{throw Object.assign(new HccError(code,msg??PAPER_TEXT[reason]),{details:{reason,...extra}});}
const txt=(v:unknown)=>String(v??'').trim();
const isInt=(n:unknown):n is number=>typeof n==='number'&&Number.isSafeInteger(n);
const isDate=(d:unknown):d is string=>typeof d==='string'&&/^\d{4}-\d{2}-\d{2}$/.test(d);
const isOwner=(s:State,uid:string)=>s.users.find(u=>u.id===uid)?.role==='Owner';
/** Manager or Owner: the PERM-APR-001 cell at amount 0 (server twin: PERM-INV-007 — Owner A, Manager A). */
export const ppConfirms=(s:State,uid:string)=>authorize(s,uid,'PERM-APR-001',{amount:0}).decision==='allow';
const reasonOf=(raw:unknown,code:PaperCode='PAPER_REASON')=>{const r=txt(raw);if(r.length<PAPER_MIN_REASON||r.length>PAPER_MAX_REASON)ppFail('VALIDATION',code);return r;};

/** Lane 4 (design 4.2 PAPER_NOT_OUTAGE): once the property has recorded any outage (CC-01), a paper document needs an outage that is not closed and covers its date. With no outage on record nothing changes (so the lanes 1-2 behaviour stands). */
export function needOutage(s:State,date:string):void{
  if(!(s.paperX?.outages?.length))return;
  const o=ppOpenOutage(s);
  if(!o||date<o.startDate||date>(o.restoredDate??s.date))ppFail('INVALID_TRANSITION','PAPER_NOT_OUTAGE');
}
/** Every number of the property that a paper number may not equal (any series, any stay or folio). */
function numberInUse(s:State,no:string,except?:Booking):boolean{
  for(const b of s.bookings){
    if(b===except)continue;
    if(b.paperInvoice?.no===no||b.invoiceNo===no||(b.folios??[]).some(f=>f.invoiceNo===no)||(b.creditNotes??[]).some(c=>c.no===no)||(b.invoiceRevisions??[]).some(r=>r.no===no))return true;
  }
  return false;
}
/** The typed number, checked against the pattern of the manual series, the financial year of the date, the books and the cancelled numbers. Returns the normalised number. */
export function ppCheckNumber(s:State,raw:unknown,date:string,except?:Booking):string{
  const no=ppNorm(raw),prefix=ppPrefix(s,date),p=ppParse(prefix,no);
  if(!p||no.length>PAPER_NO_MAX)ppFail('VALIDATION','PAPER_NO_FORMAT',`${PAPER_TEXT.PAPER_NO_FORMAT} The prefix is ${prefix}; the whole number is at most ${PAPER_NO_MAX} characters. Add a manual-series row with a shorter prefix (Master configuration › Numbering series), or shorten the tax-invoice prefix.`);
  if(p.fy!==fdmFyCode(date))ppFail('VALIDATION','PAPER_NO_FY');
  if(p.seq<1)ppFail('VALIDATION','PAPER_NO_FORMAT');
  if(numberInUse(s,no,except))ppFail('INVALID_TRANSITION','PAPER_NO_DUPLICATE',`${PAPER_TEXT.PAPER_NO_DUPLICATE} ${no} is held by ${[...s.bookings].find(b=>b!==except&&(b.paperInvoice?.no===no||b.invoiceNo===no))?.id??'another document'}.`);
  const ps=ppSlice(s);
  if(ps.cancelled.some(c=>c.no===no))ppFail('INVALID_TRANSITION','PAPER_NO_CANCELLED');
  const books=ps.books.filter(x=>x.fy===ppFyLabelOfCode(p.fy));
  if(books.length&&!books.some(x=>p.seq>=x.from&&p.seq<=x.to))ppFail('INVALID_TRANSITION','PAPER_NO_RANGE');
  return no;
}
/** The invoice date against the business date, the reopened day and the locks. */
function checkDate(s:State,raw:unknown,reopenedOk:boolean):string{
  if(!isDate(raw))ppFail('VALIDATION','PAPER_DATE_STAY','Type the invoice date written on the paper bill (YYYY-MM-DD).');
  const d=raw;
  if(d>s.date)ppFail('INVALID_TRANSITION','PAPER_DATE_AHEAD');
  if(d<s.date&&!(reopenedOk&&closingReopened(s)?.date===d))ppFail('DAY_CLOSED','PAPER_DATE_STAY',`The day ${d} is closed. Only the Owner's reopened day takes an earlier paper bill (Day closing › Reopen); then enter it.`);
  if(d===s.date&&s.closedDates.includes(d))ppFail('DAY_CLOSED','PAPER_DATE_STAY','This business day is closed. Open the next business day first.');
  if(accLockOf(s,d)||accMonthLocked(s,d)||accYearLockedOn(s,d))ppFail('INVALID_TRANSITION','PAPER_MONTH_LOCKED');
  return d;
}
function readLines(raw:unknown):PaperLine[]{
  const a=Array.isArray(raw)?raw:[];
  if(a.length<1||a.length>PAPER_MAX_LINES)ppFail('VALIDATION','PAPER_LINES');
  // D29-2: every refusal names the line and the field the desk typed it in (the labels of the form)
  const bad=(i:number,field:string,why:string):never=>ppFail('VALIDATION','PAPER_LINES',`Line ${i+1}, ${field}: ${why}`);
  return a.map((l,i)=>{
    const o=(l??{}) as Record<string,unknown>,desc=txt(o.desc).slice(0,120),sac=txt(o.sac).slice(0,8);
    const qty=o.qty===undefined?1:o.qty,bps=o.bps;
    if(!desc)bad(i,'Description','type what the line is for.');
    if(!isInt(qty)||qty<1)bad(i,'Qty','type a whole number, 1 or more.');
    if(!isInt(bps)||!(PAPER_GST_BPS as readonly number[]).includes(bps))bad(i,'GST %','type one of the GST rates: 0, 5, 12, 18 or 28 (for example 5).'); // F4-4: blank or any other rate is refused
    const FIELD:Record<string,string>={gross:'Amount incl. GST',taxable:'Taxable',cgst:'CGST',sgst:'SGST'};
    for(const k of ['gross','taxable','cgst','sgst'])if(!isInt(o[k])||(o[k] as number)<0||(o[k] as number)>100000000)bad(i,FIELD[k]!,'type an amount in rupees, 0 or more, up to 10,00,000.');
    return {desc,sac,qty:qty as number,bps:bps as number,gross:o.gross as number,taxable:o.taxable as number,cgst:o.cgst as number,sgst:o.sgst as number};
  });
}
function readRecipient(x:Booking,raw:unknown):PaperRecipient{
  const o=(raw??{}) as Record<string,unknown>,gstin=txt(o.gstin).toUpperCase(),name=txt(o.name)||x.company?.name||x.guest;
  const type=o.type==='B2B'||(o.type===undefined&&gstin)?'B2B':'B2C';
  if(type==='B2B'){const p=gstinProblem(gstin,'company');if(p)ppFail('VALIDATION','PAPER_GSTIN',p);}
  else if(gstin)ppFail('VALIDATION','PAPER_GSTIN','A bill to a person (B2C) carries no GSTIN. Choose B2B for a company bill.');
  return {type,name:name.slice(0,120),...(type==='B2B'?{gstin}:{}),...(txt(o.address)?{address:txt(o.address).slice(0,200)}:{})};
}

/** Every rule of a paper entry (number, date, split, recipient, lines, arithmetic, round-off, folio total, slab variance). The folio is never changed. */
export function ppBuild(k:Kit,x:Booking,raw:unknown,mode:'checkout'|'standalone'):PaperInvoice{
  const {s,uid}=k,o=(raw??{}) as Record<string,unknown>;
  if(sfIsSplit(x))ppFail('INVALID_TRANSITION','PAPER_SPLIT_V1');
  if(x.paperInvoice)ppFail('INVALID_TRANSITION',x.paperInvoice.status==='Pending'?'PAPER_PENDING':'PAPER_STATUS');
  if(mode==='standalone'&&!(x.status==='Departed'&&!x.invoiceNo&&x.paperInvoiceNeeded))ppFail('INVALID_TRANSITION','PAPER_STATUS');
  const date=checkDate(s,o.date,mode==='standalone');
  if(mode==='checkout')needOutage(s,date); // audit S1: a Needed row already marked inside an outage takes its number without the guard
  // D4: a bill is issued at check-out: the paper date is the day the guest left (the business date at check-out; for a later entry the day recorded at check-out)
  if(mode==='checkout'?date!==s.date:date!==x.paperInvoiceNeeded)ppFail('VALIDATION','PAPER_DATE_STAY');
  const no=ppCheckNumber(s,o.no,date,x);
  const recipient=readRecipient(x,o.recipient),lines=readLines(o.lines);
  const roundOff=o.roundOff===undefined?0:o.roundOff,total=o.total;
  if(!isInt(roundOff))ppFail('VALIDATION','PAPER_ARITH','Round-off on the paper: type it in rupees (a minus sign for a round-down), for example 0.40.');
  if(!isInt(total)||total<0)ppFail('VALIDATION','PAPER_ARITH','Total on the paper: type the total of the bill in rupees.');
  // DEC-330 (owner 22 Dec 2026): the total is a whole rupee amount; the round-off line is the total minus the lines and is at most 0.50 either way (exactly 0.50 may round up or down)
  if(total%100!==0)ppFail('VALIDATION','PAPER_ROUNDOFF',`Total on the paper: type a whole number of rupees, rounded to the nearest rupee (for example ${money(Math.round(total/100)*100)}, not ${money(total)}).`);
  const sum=(f:(l:PaperLine)=>number)=>lines.reduce((n,l)=>n+f(l),0);
  const gross=sum(l=>l.gross),taxable=sum(l=>l.taxable),cgst=sum(l=>l.cgst),sgst=sum(l=>l.sgst),parts=taxable+cgst+sgst;
  if(Math.abs(total-gross)>PAPER_ROUND_MAX)ppFail('VALIDATION','PAPER_ROUNDOFF',`Total on the paper: it must be the lines rounded to the nearest whole rupee. Lines ${money(gross)}, total ${money(total)}: the round-off would be ${money(total-gross)}, at most 0.50 either way.`);
  // the round-off line as printed on the invoice (taxable + CGST + SGST + round-off = total) is typed; it must say what the figures say, and it is bounded the same way
  if(roundOff!==total-parts)ppFail('VALIDATION','PAPER_ARITH',`${PAPER_TEXT.PAPER_ARITH} Lines ${money(gross)}, parts ${money(parts)} + round-off ${money(roundOff)}, written total ${money(total)}.`);
  if(Math.abs(roundOff)>PAPER_ROUND_MAX)ppFail('VALIDATION','PAPER_ROUNDOFF',`Round-off on the paper: ${money(roundOff)} is more than 0.50 either way. The total is the lines rounded to the nearest whole rupee.`);
  const paperSlabs=ppPaperSlabs(lines);
  const hcc=ppHccFigures(x);
  if(!ppTotalAgrees(hcc.total,total))ppFail('VALIDATION','PAPER_TOTAL_MISMATCH',`${PAPER_TEXT.PAPER_TOTAL_MISMATCH} Paper ${money(total)}, folio ${money(hcc.total)}, difference ${money(total-hcc.total)}.`,{paper:total,folio:hcc.total});
  const variance=ppVariance(paperSlabs,hcc.slabs),overBand=ppOverBand(variance);
  let varianceReason:string|undefined;
  if(overBand){const r=txt(o.varianceReason);if(r.length<PAPER_MIN_REASON||r.length>PAPER_MAX_REASON)ppFail('VALIDATION','PAPER_SLAB_VARIANCE');varianceReason=r;}
  const copy=txt(o.copy).slice(0,20);
  void uid;
  return {no,date,time:/^\d{2}:\d{2}$/.test(txt(o.time))?txt(o.time):'',copy,recipient,lines,roundOff,total,status:'Pending',enteredBy:k.uid,enteredAt:s.clock,hcc,variance,overBand,...(varianceReason?{varianceReason}:{})};
}
/** DEC-332 (owner 22 Dec 2026): the round-off (paper total minus HCC's exact figure, at most 0.50 either way) is posted as a folio line of its own (kind adjustment, no GST, flagged roundOff) so the folio equals the paper total.
 *  Only when the money received fits: the folio balance before the line is exactly -(round-off) (the guest paid the paper total: the line brings it to zero). A folio already settled at HCC's exact figure
 *  (balance 0) gets no line (the cash was HCC's figure; the paper carries the rounding alone). Any other balance is refused: the payment does not fit the paper bill. Returns the words for the result line. */
export function ppPostRoundOff(k:Kit,x:Booking,p:PaperInvoice):string{
  const r=p.total-p.hcc.total;
  const bal=totals(x).balance;
  if(r===0){if(bal!==0)ppFail('VALIDATION','PAPER_ROUND_SETTLE',`${PAPER_TEXT.PAPER_ROUND_SETTLE} Paper ${money(p.total)}, folio ${money(p.hcc.total)}, received ${money(p.hcc.total-bal)}.`);return '';} // DEC-334: the paper total equals HCC's figure: nothing to round, so nothing may be open
  if(bal===0)return ` · the folio was settled at HCC's figure ${money(p.hcc.total)}: no round-off line (the paper total ${money(p.total)} differs by ${money(r)})`;
  if(bal!==-r)ppFail('VALIDATION','PAPER_ROUND_SETTLE',`${PAPER_TEXT.PAPER_ROUND_SETTLE} Paper ${money(p.total)}, folio ${money(p.hcc.total)}, received ${money(p.hcc.total-bal)}.`);
  x.lines.push({id:k.id('line'),label:`${PAPER_ROUNDOFF_LABEL} ${p.no}`,amount:r,date:k.s.date,kind:'adjustment',taxBps:0,roundOff:true,...(x.folios?.length?{folio:SF_PRIMARY}:{})});
  return ` · round-off ${money(r)} posted on the folio (no GST)`;
}
/** DEC-332, CHECKOUT {paper}: before the folio is judged settled, a guest who paid the paper total (not HCC's exact figure) leaves the balance at -(round-off); the line brings it to zero. Anything else is left to the check-out's own settlement rules. */
export function ppRoundOffAtCheckout(k:Kit,x:Booking):void{
  if(!k.cmd.paper||sfIsSplit(x))return;
  const p=ppBuild(k,x,k.cmd.paper,'checkout'),r=p.total-p.hcc.total;
  if(r!==0&&totals(x).balance===-r)ppPostRoundOff(k,x,p);
}
/** DEC-332: a rejected entry withdraws its round-off line (a reversal of the same words), so the stay's money is as before the entry. */
function ppReverseRoundOff(k:Kit,x:Booking,no:string):void{
  for(const l of x.lines.filter(y=>y.roundOff&&!y.reversalOf&&y.label===`${PAPER_ROUNDOFF_LABEL} ${no}`&&!x.lines.some(r=>r.reversalOf===y.id)))
    x.lines.push({id:k.id('reversal'),label:`Reversal · ${l.label}`,amount:-l.amount,date:k.s.date,kind:'adjustment',taxBps:0,roundOff:true,reversalOf:l.id,...(x.folios?.length?{folio:SF_PRIMARY}:{})});
}
/** The role that may confirm this entry now (null = fine): Manager or Owner, not the person who entered it; a slab variance beyond the band only the Owner. */
function confirmRefusal(s:State,uid:string,p:PaperInvoice,sameStep:boolean):PaperCode|null{
  if(!ppConfirms(s,uid))return 'PAPER_APPROVER';
  if(!sameStep&&p.enteredBy===uid)return 'PAPER_APPROVER';
  if(p.overBand&&!isOwner(s,uid))return 'PAPER_APPROVER';
  return null;
}
function settle(k:Kit,x:Booking,p:PaperInvoice,sameStep:boolean):string{
  const {s,uid}=k;
  x.paperInvoice=p;delete x.paperInvoiceNeeded;
  ppSlice(s).log.push({no:p.no,action:'entered',by:uid,at:s.clock});
  if(!confirmRefusal(s,uid,p,sameStep)){
    p.status='Confirmed';p.confirmedBy=uid;p.confirmedAt=s.clock;x.invoiceNo=p.no;
    ppSlice(s).log.push({no:p.no,action:'confirmed',by:uid,at:s.clock});
    return `paper invoice ${p.no} dated ${p.date} confirmed (${money(p.total)})${p.overBand?' · slab variance accepted by the Owner':''}`;
  }
  return `paper invoice ${p.no} dated ${p.date} entered (${money(p.total)}) · waiting for a Manager or the Owner to confirm it${p.overBand?' (the Owner: slab variance)':''}`;
}
const bandNote=(p:PaperInvoice)=>{const v=p.variance.filter(x=>x.taxable||x.cgst||x.sgst).map(x=>`${x.bps/100} %: taxable ${money(x.taxable)}, CGST ${money(x.cgst)}, SGST ${money(x.sgst)}`);return v.length?` · paper minus folio ${v.join('; ')}${p.roundOff?`; round-off ${money(p.roundOff)}`:''}`:'';};

/** CHECKOUT {paper:{…}}: enters the paper invoice instead of numbering a system one. CHECKOUT {paperNeeded:true}: the stay checks out and waits for its paper invoice. The caller has settled the folio and set the status. */
export function ppEnterInCheckout(k:Kit,x:Booking):string{
  const {s,cmd}=k;
  if(cmd.paper){const p=ppBuild(k,x,cmd.paper,'checkout');return ' · '+settle(k,x,p,true)+bandNote(p)+(x.lines.some(l=>l.roundOff&&!l.reversalOf&&l.label===`${PAPER_ROUNDOFF_LABEL} ${p.no}`)?` · round-off ${money(p.total-p.hcc.total)} posted on the folio (no GST)`:'');}
  if(sfIsSplit(x))ppFail('INVALID_TRANSITION','PAPER_SPLIT_V1');
  needOutage(s,s.date); // audit S1: marking a stay "checked out on paper" needs an open outage once one is on record
  x.paperInvoiceNeeded=s.date;
  return ' · checked out on paper: the paper invoice number is typed next (no system number is issued)';
}

const ENTER:Handler=k=>{
  const {cmd,req,b,open}=k;
  req('billing');const x=b();open();
  const p=ppBuild(k,x,cmd.paper??cmd,'standalone');
  const note=ppPostRoundOff(k,x,p); // DEC-332
  const r=settle(k,x,p,true)+note;
  x.version++;
  return `${x.id} · ${r}${bandNote(p)}`;
};
const CONFIRM:Handler=k=>{
  const {s,uid,b,open}=k;
  if(!ppConfirms(s,uid))ppFail('FORBIDDEN','PAPER_APPROVER'); // the role first: a denied role learns nothing about the stay
  const x=b();open();
  const p=x.paperInvoice;
  if(!p||p.status!=='Pending')ppFail('INVALID_TRANSITION','PAPER_NOT_FOUND');
  const refuse=confirmRefusal(s,uid,p,false);if(refuse)ppFail('FORBIDDEN',refuse,refuse==='PAPER_APPROVER'&&p.overBand&&!isOwner(s,uid)?'A slab variance beyond the rounding band is confirmed by the Owner only.':undefined);
  // every rule again against the stay as it stands now (the number, the locks, the folio total)
  ppCheckNumber(s,p.no,p.date,x);
  if(accLockOf(s,p.date)||accMonthLocked(s,p.date)||accYearLockedOn(s,p.date))ppFail('INVALID_TRANSITION','PAPER_MONTH_LOCKED');
  if(!ppTotalAgrees(ppHccFigures(x).total,p.total))ppFail('VALIDATION','PAPER_TOTAL_MISMATCH');
  p.status='Confirmed';p.confirmedBy=uid;p.confirmedAt=s.clock;x.invoiceNo=p.no;x.version++;
  ppSlice(s).log.push({no:p.no,action:'confirmed',by:uid,at:s.clock});
  return `${x.id} · paper invoice ${p.no} confirmed (${money(p.total)}) · entered by ${p.enteredBy}`;
};
const REJECT:Handler=k=>{
  const {s,uid,cmd,b,open}=k;
  if(!ppConfirms(s,uid))ppFail('FORBIDDEN','PAPER_APPROVER');
  const x=b();open();
  const p=x.paperInvoice;
  if(!p||p.status!=='Pending')ppFail('INVALID_TRANSITION','PAPER_NOT_FOUND');
  const reason=reasonOf(cmd.reason);
  ppReverseRoundOff(k,x,p.no); // DEC-332
  delete x.paperInvoice;x.paperInvoiceNeeded=p.date;x.version++; // the number is free again; the stay needs a (corrected) paper invoice, never a system number
  ppSlice(s).log.push({no:p.no,action:'rejected',by:uid,at:s.clock,reason});
  return `${x.id} · paper invoice ${p.no} rejected (${reason}) · the number is free again; the stay still needs its invoice`;
};
const BOOK:Handler=k=>{
  const {s,uid,cmd}=k;
  if(!ppConfirms(s,uid))ppFail('FORBIDDEN','PAPER_APPROVER','A Manager or the Owner records the bill books.');
  const from=cmd.from,to=cmd.to;
  if(!isInt(from)||!isInt(to)||from<1||to>10**PAPER_DIGITS-1||from>to)ppFail('VALIDATION','PAPER_BOOK');
  const fy=ppFyLabelOfCode(fdmFyCode(isDate(cmd.date)?cmd.date:s.date)),ps=ppSlice(s);
  if(ps.books.some(x=>x.fy===fy&&from<=x.to&&to>=x.from))ppFail('INVALID_TRANSITION','PAPER_BOOK','This range overlaps a bill book already recorded for the financial year.');
  const id=k.id('PBK');
  ps.books.push({id,fy,from,to,issuedTo:txt(cmd.issuedTo).slice(0,60),issuedOn:isDate(cmd.date)?cmd.date:s.date,by:uid});
  return `${id} · bill book ${from}-${to} recorded for FY ${fy}`;
};
const CANCEL:Handler=k=>{
  const {s,uid,cmd}=k;
  if(!ppConfirms(s,uid))ppFail('FORBIDDEN','PAPER_APPROVER','A Manager or the Owner marks a paper number cancelled.');
  const reason=reasonOf(cmd.reason),date=isDate(cmd.date)?cmd.date:s.date;
  const no=ppNorm(cmd.no),p=ppParse(ppPrefix(s,date),no);
  if(!p)ppFail('VALIDATION','PAPER_NO_FORMAT');
  if(numberInUse(s,no))ppFail('INVALID_TRANSITION','PAPER_NO_DUPLICATE');
  const ps=ppSlice(s);
  // PAP lane 5 (N4 of audit 2 of lanes 1-2; default until the CA answers C5): marking a number cancelled changes the cancelled count of the month's GSTR-1 table 13, so a locked month refuses it until the Owner unlocks it
  for(const d of new Set([date,s.clock.slice(0,10)]))if(accLockOf(s,d)||accMonthLocked(s,d)||accYearLockedOn(s,d))ppFail('INVALID_TRANSITION','PAPER_MONTH_LOCKED');
  if(ps.cancelled.some(c=>c.no===no))ppFail('INVALID_TRANSITION','PAPER_NO_CANCELLED','This number is already marked cancelled.');
  ps.cancelled.push({no,reason,by:uid,at:s.clock});ps.log.push({no,action:'cancelled-number',by:uid,at:s.clock,reason});
  return `paper number ${no} marked cancelled (${reason})`;
};
/** A mistake that would otherwise hold the day close for good (audit FIX1 4a): a paper number cancelled by mistake is un-cancelled by a Manager / the Owner, with a reason (audit-logged). */
const UNCANCEL:Handler=k=>{
  const {s,uid,cmd}=k;
  if(!ppConfirms(s,uid))ppFail('FORBIDDEN','PAPER_APPROVER','A Manager or the Owner takes a cancelled paper number back.');
  const reason=reasonOf(cmd.reason),no=ppNorm(cmd.no),ps=ppSlice(s);
  if(!ps.cancelled.some(c=>c.no===no))ppFail('INVALID_TRANSITION','PAPER_NO_NOT_CANCELLED');
  const was=ps.cancelled.find(c=>c.no===no)!,wasOn=String(was.at??'').slice(0,10);
  if(wasOn&&(accLockOf(s,wasOn)||accMonthLocked(s,wasOn)||accYearLockedOn(s,wasOn)))ppFail('INVALID_TRANSITION','PAPER_MONTH_LOCKED'); // N4: the month it was cancelled in is locked
  ps.cancelled=ps.cancelled.filter(c=>c.no!==no);ps.log.push({no,action:'number-restored',by:uid,at:s.clock,reason});
  return `paper number ${no} is no longer cancelled (${reason})`;
};
/** Audit FIX1 4b: a stay marked "checked out on paper" by mistake goes back to an ordinary system invoice (Manager / Owner, reason, audit-logged): the system INV number is allocated now, on the business date. */
const RELEASE:Handler=k=>{
  const {s,uid,cmd,b,open}=k;
  if(!ppConfirms(s,uid))ppFail('FORBIDDEN','PAPER_APPROVER','A Manager or the Owner takes a stay back from "checked out on paper".');
  const x=b();open();const reason=reasonOf(cmd.reason);
  if(!x.paperInvoiceNeeded||x.paperInvoice)ppFail('INVALID_TRANSITION','PAPER_NOT_FOUND','Only a stay that waits for its paper invoice number can go back to a system invoice (reject a pending paper invoice first).');
  delete x.paperInvoiceNeeded;x.invoiceNo=fdmAllocate(s,'INV');x.version++;
  ppSlice(s).log.push({no:x.invoiceNo,action:'released',by:uid,at:s.clock,reason});
  return `${x.id} · not a paper bill: system tax invoice ${x.invoiceNo} issued (${reason})`;
};

// ───────────────── lane 4: the outage (CC-01) and its re-entry log (CC-03) ─────────────────
const outageOf=(k:Kit):PaperOutage=>{const o=(k.s.paperX?.outages??[]).find(x=>x.id===k.cmd.id);if(!o)ppFail('NOT_FOUND','PAPER_OUTAGE_STATUS','Outage not found.');return o!;};
const OUT_OPEN:Handler=k=>{
  const {s,uid,cmd,id}=k;
  if(!ppConfirms(s,uid))ppFail('FORBIDDEN','PAPER_APPROVER','A Manager or the Owner declares manual mode.');
  if(ppOpenOutage(s))ppFail('INVALID_TRANSITION','PAPER_OUTAGE_STATUS','An outage is already open: restore and close it first.');
  const startDate=txt(cmd.startDate)||s.date;if(!isDate(startDate)||startDate>s.date)ppFail('VALIDATION','PAPER_OUTAGE_STATUS','The outage starts on a date up to today (YYYY-MM-DD).');
  const cause=txt(cmd.cause);if(cause.length<3||cause.length>200)ppFail('VALIDATION','PAPER_REASON','Write what failed (3 to 200 characters).');
  const prefix=ppPrefix(s,startDate);let firstInvoiceNo:string|undefined;
  if(txt(cmd.firstInvoiceNo)){firstInvoiceNo=ppNorm(cmd.firstInvoiceNo);if(!ppParse(prefix,firstInvoiceNo)||firstInvoiceNo.length>PAPER_NO_MAX)ppFail('VALIDATION','PAPER_NO_FORMAT');}
  let firstReceiptNo:string|undefined;if(txt(cmd.firstReceiptNo)){firstReceiptNo=ppNormReceipt(cmd.firstReceiptNo);if(!PAPER_RECEIPT_RE.test(firstReceiptNo))ppFail('VALIDATION','PAPER_RECEIPT_NO');}
  const lastRestored=(s.paperX?.outages??[]).filter(o=>o.restoredDate).sort((a,b)=>a.restoredDate!<b.restoredDate!?1:-1)[0];
  // audit R1 (default until owner question O7): the restoration day may host the next outage when it starts at or after the restored time
  const startTime=/^\d{2}:\d{2}$/.test(txt(cmd.startTime))?txt(cmd.startTime):'';
  if(lastRestored&&(startDate<lastRestored.restoredDate!||(startDate===lastRestored.restoredDate&&(!startTime||!lastRestored.restoredTime||startTime<lastRestored.restoredTime))))
    ppFail('VALIDATION','PAPER_OUTAGE_START',PAPER_TEXT.PAPER_OUTAGE_START.replace('{n}',String(lastRestored.serial)).replace('{date}',lastRestored.restoredDate!+(lastRestored.restoredTime?' '+lastRestored.restoredTime:'')));
  const ps=ppSlice(s),list=(ps.outages??=[]),serial=Number.isInteger(cmd.serial)&&cmd.serial>0?cmd.serial:(list.reduce((n,o)=>Math.max(n,o.serial),0)+1);
  const o:PaperOutage={id:id('OUT'),serial,startDate,startTime:/^\d{2}:\d{2}$/.test(txt(cmd.startTime))?txt(cmd.startTime):'',cause,...(firstInvoiceNo?{firstInvoiceNo}:{}),...(firstReceiptNo?{firstReceiptNo}:{}),...(txt(cmd.firstGrcNo)?{firstGrcNo:txt(cmd.firstGrcNo).slice(0,20)}:{}),
    declaredBy:uid,declaredAt:s.clock,status:'Open',days:[]};
  list.push(o);ps.log.push({no:'CC-01 Sr.'+serial,action:'outage',by:uid,at:s.clock,reason:'declared'});
  return `${o.id} · manual mode declared (CC-01 Sr. ${serial}) from ${startDate}`;
};
const OUT_RESTORE:Handler=k=>{
  const {s,uid,cmd}=k;
  if(!ppConfirms(s,uid))ppFail('FORBIDDEN','PAPER_APPROVER','A Manager or the Owner records the restoration.');
  const o=outageOf(k);if(o.status!=='Open')ppFail('INVALID_TRANSITION','PAPER_OUTAGE_STATUS');
  const d=txt(cmd.restoredDate)||ppClockDate(s);if(!isDate(d)||d<o.startDate||d>ppClockDate(s))ppFail('VALIDATION','PAPER_OUTAGE_STATUS','HCC was restored on a date from the outage start up to today (YYYY-MM-DD). The business date may still be on the first outage day: the restoration date is bounded by the calendar day, not by it.');
  o.status='Restored';o.restoredDate=d;o.restoredTime=/^\d{2}:\d{2}$/.test(txt(cmd.restoredTime))?txt(cmd.restoredTime):'';o.restoreNote=txt(cmd.note).slice(0,200);o.restoredBy=uid;
  ppSlice(s).log.push({no:'CC-01 Sr.'+o.serial,action:'outage',by:uid,at:s.clock,reason:'restored'});
  return `${o.id} · restored ${d}${o.restoredTime?' '+o.restoredTime:''}; re-entry within 24 hours`;
};
const OUT_DAY:Handler=k=>{
  const {s,uid,cmd}=k;
  if(!ppConfirms(s,uid)&&!can(s,uid,'billing'))ppFail('FORBIDDEN','PAPER_APPROVER');
  const o=outageOf(k);if(o.status==='Closed')ppFail('INVALID_TRANSITION','PAPER_OUTAGE_STATUS');
  const date=txt(cmd.date);if(!isDate(date)||date<o.startDate||date>(o.restoredDate??s.date))ppFail('VALIDATION','PAPER_OUTAGE_STATUS','The day is inside the outage.');
  for(const f of ['invoiceCount','invoiceTotal','collections'])if(!isInt(cmd[f])||(cmd[f] as number)<0||(cmd[f] as number)>1_000_000_000)ppFail('VALIDATION','PAPER_OUTAGE_STATUS','Type the FO-23 figures of the day as whole numbers (paise for money).');
  const day={date,invoiceCount:cmd.invoiceCount as number,invoiceTotal:cmd.invoiceTotal as number,collections:cmd.collections as number};
  o.days=[...o.days.filter(x=>x.date!==date),day].sort((a,b)=>a.date<b.date?-1:1);
  return `${o.id} · FO-23 of ${date}: ${day.invoiceCount} invoices, ${money(day.invoiceTotal)}, collections ${money(day.collections)}`;
};
const OUT_CLOSE:Handler=k=>{
  const {s,uid,cmd}=k;
  if(!ppConfirms(s,uid))ppFail('FORBIDDEN','PAPER_APPROVER','A Manager or the Owner closes the outage.');
  const o=outageOf(k);if(o.status!=='Restored')ppFail('INVALID_TRANSITION','PAPER_OUTAGE_STATUS','Record the restoration before closing the outage.');
  const b=ppOutageBlockers(s,o);
  if(b.hard.length)ppFail('INVALID_TRANSITION','PAPER_OUTAGE_OPEN_ITEMS',`The outage cannot be closed yet: ${b.hard.slice(0,5).join('; ')}${b.hard.length>5?` … (${b.hard.length} items)`:''}.`,{items:b.hard});
  let reason:string|undefined;
  if(b.totals.length){
    if(!isOwner(s,uid))ppFail('FORBIDDEN','PAPER_OUTAGE_OPEN_ITEMS',`The day totals differ from the paper: ${b.totals.join('; ')}. Only the Owner can close with the difference explained.`,{items:b.totals});
    reason=reasonOf(cmd.reason);
  }
  o.status='Closed';o.closedBy=uid;o.closedAt=s.clock;if(reason)o.closeReason=reason;
  if(isOwner(s,uid)){o.countersignedBy=uid;o.countersignedAt=s.clock;}
  ppSlice(s).log.push({no:'CC-01 Sr.'+o.serial,action:'outage',by:uid,at:s.clock,reason:reason??'closed'});
  return `${o.id} · outage closed${reason?` with the difference explained (${reason})`:''}${o.countersignedBy?' and countersigned':'; the Owner countersigns'}`;
};
const OUT_COUNTERSIGN:Handler=k=>{
  const {s,uid}=k;
  if(!isOwner(s,uid))ppFail('FORBIDDEN','PAPER_APPROVER','Only the Owner countersigns the closed outage.');
  const o=outageOf(k);if(o.status!=='Closed'||o.countersignedBy)ppFail('INVALID_TRANSITION','PAPER_OUTAGE_STATUS');
  o.countersignedBy=uid;o.countersignedAt=s.clock;return `${o.id} · countersigned`;
};

// ───────────────── lane 3: paper receipts (FO-09) and paper shifts (FO-10) ─────────────────
const RECEIPT:Handler=k=>{
  const {s,uid,cmd,req,b,open,positive,id}=k;
  req('payments');const x=b();open();positive(cmd.amount);
  if(x.status!=='In house'&&x.status!=='Confirmed')ppFail('INVALID_TRANSITION','PAPER_RECEIPT_STAY');
  const date=checkDate(s,cmd.date,true);needOutage(s,date);
  const no=ppNormReceipt(cmd.no);if(!PAPER_RECEIPT_RE.test(no))ppFail('VALIDATION','PAPER_RECEIPT_NO');
  if(ppReceipts(s).some(({r})=>r.paperNo===no))ppFail('INVALID_TRANSITION','PAPER_RECEIPT_DUP',`${PAPER_TEXT.PAPER_RECEIPT_DUP} ${no} is on another receipt.`);
  const kind=cmd.kind==='deposit'?'deposit':'payment';
  const row=mnyMethodFor(s,cmd.method,'frontdesk');if(!row)k.fail('VALIDATION','Select a payment method.');
  if(row!.needsReference&&!txt(cmd.reference))k.fail('VALIDATION','Enter the transaction reference or UTR written on the receipt.');
  // audit S4 (default until the owner / CA answer O4 / C6): paper cash counts in the Rs 2,00,000 day total; crossing the limit is WARNED and RECORDED, never refused (the cash is already taken)
  let warn='';
  if(mnyIsDrawer(s,row!.name)){const g=accCashGuard(s,{kind:'receipt',party:'booking:'+x.id,scope:'booking:'+x.id,amount:cmd.amount,date});if(g.refused||g.warning)warn=` · WARNING: ${g.message||g.warning}`;}
  x.receipts.push({id:id('RCPT'),amount:cmd.amount,method:row!.name,date,kind,reference:txt(cmd.reference)||no,actor:uid,paperNo:no,paperDate:date,paperAt:s.clock});
  ppSlice(s).log.push({no,action:'receipt',by:uid,at:s.clock,...(warn?{reason:'cash limit crossed'}:{})});x.version++;
  return `${x.id} · paper receipt ${no} · ${money(cmd.amount)} · ${row!.name} · dated ${date}${warn}`;
};
const SHIFT:Handler=k=>{
  const {s,uid,cmd,req,open,id}=k;
  req('payments');open();
  const date=checkDate(s,cmd.date,true);needOutage(s,date);
  const name=cmd.shift as PaperShift['shift'];if(!['Morning','Evening','Night'].includes(name))ppFail('VALIDATION','PAPER_SHIFT');
  const ps=ppSlice(s),list=(ps.shifts??=[]);
  if(list.some(x=>x.date===date&&x.shift===name))ppFail('INVALID_TRANSITION','PAPER_SHIFT','This paper shift is already entered.');
  const ints=['opening','handover','counted'].every(f=>isInt(cmd[f])&&(cmd[f] as number)>=0&&(cmd[f] as number)<=1_000_000_000);
  if(!ints)ppFail('VALIDATION','PAPER_SHIFT');
  const nos=(Array.isArray(cmd.receiptNos)?cmd.receiptNos:[]).map(ppNormReceipt),onShift=new Set(list.flatMap(x=>x.receiptNos));
  if(new Set(nos).size!==nos.length)ppFail('VALIDATION','PAPER_SHIFT');
  let cash=0;
  for(const no of nos){
    const f=ppReceipts(s).find(({r})=>r.paperNo===no);
    if(!f||!mnyIsDrawer(s,f.r.method)||(f.r.paperDate??f.r.date)!==date||onShift.has(no))ppFail('VALIDATION','PAPER_SHIFT',`${PAPER_TEXT.PAPER_SHIFT} ${no} is not a cash paper receipt of ${date} still on no shift.`);
    cash+=f!.r.kind==='refund'||f!.r.kind==='deposit-return'?-f!.r.amount:f!.r.amount;
  }
  const outs=(Array.isArray(cmd.paidOuts)?cmd.paidOuts:[]).map((p:Record<string,unknown>)=>({no:txt(p?.no).slice(0,20),purpose:txt(p?.purpose).slice(0,80),amount:p?.amount as number}));
  if(outs.some(p=>!isInt(p.amount)||p.amount<0))ppFail('VALIDATION','PAPER_SHIFT');
  const expected=(cmd.opening as number)+cash-outs.reduce((n,p)=>n+p.amount,0)-(cmd.handover as number),difference=(cmd.counted as number)-expected;
  let differenceReason:string|undefined;
  if(difference!==0){
    differenceReason=txt(cmd.differenceReason);
    if(differenceReason.length<PAPER_MIN_REASON||differenceReason.length>PAPER_MAX_REASON)ppFail('VALIDATION','PAPER_SHIFT_DIFF',`${PAPER_TEXT.PAPER_SHIFT_DIFF} Book ${money(expected)}, counted ${money(cmd.counted as number)}.`);
    if(Math.abs(difference)>SHIFT_MANAGER_DIFF_LIMIT&&!isOwner(s,uid))ppFail('FORBIDDEN','PAPER_SHIFT_DIFF');
  }
  const sh:PaperShift={id:id('PSH'),date,shift:name,from:txt(cmd.from).slice(0,5),to:txt(cmd.to).slice(0,5),cashier:txt(cmd.cashier).slice(0,60)||uid,opening:cmd.opening,receiptNos:nos,paidOuts:outs,handover:cmd.handover,counted:cmd.counted,expected,difference,...(differenceReason?{differenceReason}:{}),enteredBy:uid,enteredAt:s.clock};
  list.push(sh);ps.log.push({no:sh.id,action:'shift',by:uid,at:s.clock});
  return `${sh.id} · paper shift ${name} ${date}: book ${money(expected)}, counted ${money(sh.counted)}${difference?` · difference ${money(difference)}`:''}`;
};
void ppInOutage;
export const handlers:Record<string,Handler>={PAPER_INVOICE_ENTER:ENTER,PAPER_INVOICE_CONFIRM:CONFIRM,PAPER_INVOICE_REJECT:REJECT,PAPER_BOOK_RECORD:BOOK,PAPER_NO_CANCEL:CANCEL,PAPER_NO_UNCANCEL:UNCANCEL,PAPER_STAY_RELEASE:RELEASE,PAPER_OUTAGE_OPEN:OUT_OPEN,PAPER_OUTAGE_RESTORE:OUT_RESTORE,PAPER_OUTAGE_DAY:OUT_DAY,PAPER_OUTAGE_CLOSE:OUT_CLOSE,PAPER_OUTAGE_COUNTERSIGN:OUT_COUNTERSIGN,PAPER_RECEIPT_ENTER:RECEIPT,PAPER_SHIFT_ENTER:SHIFT};
