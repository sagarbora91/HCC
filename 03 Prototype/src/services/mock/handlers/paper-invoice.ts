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
import {accLockOf} from '../../../domain/streams/accounting';
import {accMonthLocked} from '../../../domain/streams/accounting-gst';
import {accYearLockedOn} from '../../../domain/streams/accounting-year';
import {closingReopened} from '../../../domain/streams/closing';
import {sfIsSplit} from '../../../domain/streams/folio-split';
import {fdmFyCode,fdmAllocate} from '../../../domain/streams/frontdesk-master';
import {gstinProblem} from '../../../domain/gstin';
import {money} from '../../../domain/money';
import {PAPER_TEXT,PAPER_MAX_LINES,PAPER_NO_MAX,PAPER_MIN_REASON,PAPER_MAX_REASON,PAPER_BAND_PAISE,PAPER_DIGITS,ppSlice,ppPrefix,ppNorm,ppParse,ppFyLabelOfCode,ppHccFigures,ppPaperSlabs,ppVariance,ppOverBand,
  type PaperCode,type PaperInvoice,type PaperLine,type PaperRecipient} from '../../../domain/streams/paper-invoice';

export function ppFail(code:ErrorCode,reason:PaperCode,msg?:string,extra?:Record<string,unknown>):never{throw Object.assign(new HccError(code,msg??PAPER_TEXT[reason]),{details:{reason,...extra}});}
const txt=(v:unknown)=>String(v??'').trim();
const isInt=(n:unknown):n is number=>typeof n==='number'&&Number.isSafeInteger(n);
const isDate=(d:unknown):d is string=>typeof d==='string'&&/^\d{4}-\d{2}-\d{2}$/.test(d);
const isOwner=(s:State,uid:string)=>s.users.find(u=>u.id===uid)?.role==='Owner';
/** Manager or Owner: the PERM-APR-001 cell at amount 0 (server twin: PERM-INV-007 — Owner A, Manager A). */
export const ppConfirms=(s:State,uid:string)=>authorize(s,uid,'PERM-APR-001',{amount:0}).decision==='allow';
const reasonOf=(raw:unknown,code:PaperCode='PAPER_REASON')=>{const r=txt(raw);if(r.length<PAPER_MIN_REASON||r.length>PAPER_MAX_REASON)ppFail('VALIDATION',code);return r;};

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
  if(!p||no.length>PAPER_NO_MAX)ppFail('VALIDATION','PAPER_NO_FORMAT',`${PAPER_TEXT.PAPER_NO_FORMAT} The prefix is ${prefix}; the whole number is at most ${PAPER_NO_MAX} characters.`);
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
  return a.map(l=>{
    const o=(l??{}) as Record<string,unknown>,desc=txt(o.desc).slice(0,120),sac=txt(o.sac).slice(0,8);
    const qty=o.qty===undefined?1:o.qty,bps=o.bps;
    if(!desc||!isInt(qty)||qty<1||!isInt(bps)||bps<0||bps>2800)ppFail('VALIDATION','PAPER_LINES');
    for(const k of ['gross','taxable','cgst','sgst'])if(!isInt(o[k])||(o[k] as number)<0||(o[k] as number)>100000000)ppFail('VALIDATION','PAPER_LINES');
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
  // D4: a bill is issued at check-out: the paper date is the day the guest left (the business date at check-out; for a later entry the day recorded at check-out)
  if(mode==='checkout'?date!==s.date:date!==x.paperInvoiceNeeded)ppFail('VALIDATION','PAPER_DATE_STAY');
  const no=ppCheckNumber(s,o.no,date,x);
  const recipient=readRecipient(x,o.recipient),lines=readLines(o.lines);
  const roundOff=o.roundOff===undefined?0:o.roundOff,total=o.total;
  if(!isInt(roundOff)||!isInt(total)||total<0)ppFail('VALIDATION','PAPER_ARITH');
  const sum=(f:(l:PaperLine)=>number)=>lines.reduce((n,l)=>n+f(l),0);
  const gross=sum(l=>l.gross),taxable=sum(l=>l.taxable),cgst=sum(l=>l.cgst),sgst=sum(l=>l.sgst);
  if(gross!==total||taxable+cgst+sgst+roundOff!==total)ppFail('VALIDATION','PAPER_ARITH',`${PAPER_TEXT.PAPER_ARITH} Lines ${money(gross)}, parts ${money(taxable+cgst+sgst)} + round-off ${money(roundOff)}, written total ${money(total)}.`);
  const paperSlabs=ppPaperSlabs(lines);
  if(Math.abs(roundOff)>PAPER_BAND_PAISE*paperSlabs.length)ppFail('VALIDATION','PAPER_ROUNDOFF',`${PAPER_TEXT.PAPER_ROUNDOFF} At most ${PAPER_BAND_PAISE} paise per rate slab (${paperSlabs.length} slab${paperSlabs.length===1?'':'s'}).`);
  const hcc=ppHccFigures(x);
  if(hcc.total!==total)ppFail('VALIDATION','PAPER_TOTAL_MISMATCH',`${PAPER_TEXT.PAPER_TOTAL_MISMATCH} Paper ${money(total)}, folio ${money(hcc.total)}, difference ${money(total-hcc.total)}.`,{paper:total,folio:hcc.total});
  const variance=ppVariance(paperSlabs,hcc.slabs),overBand=ppOverBand(variance);
  let varianceReason:string|undefined;
  if(overBand){const r=txt(o.varianceReason);if(r.length<PAPER_MIN_REASON||r.length>PAPER_MAX_REASON)ppFail('VALIDATION','PAPER_SLAB_VARIANCE');varianceReason=r;}
  const copy=txt(o.copy).slice(0,20);
  void uid;
  return {no,date,time:/^\d{2}:\d{2}$/.test(txt(o.time))?txt(o.time):'',copy,recipient,lines,roundOff,total,status:'Pending',enteredBy:k.uid,enteredAt:s.clock,hcc,variance,overBand,...(varianceReason?{varianceReason}:{})};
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
  if(cmd.paper){const p=ppBuild(k,x,cmd.paper,'checkout');return ' · '+settle(k,x,p,true)+bandNote(p);}
  if(sfIsSplit(x))ppFail('INVALID_TRANSITION','PAPER_SPLIT_V1');
  x.paperInvoiceNeeded=s.date;
  return ' · checked out on paper: the paper invoice number is typed next (no system number is issued)';
}

const ENTER:Handler=k=>{
  const {cmd,req,b,open}=k;
  req('billing');const x=b();open();
  const p=ppBuild(k,x,cmd.paper??cmd,'standalone');
  const r=settle(k,x,p,true);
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
  if(ppHccFigures(x).total!==p.total)ppFail('VALIDATION','PAPER_TOTAL_MISMATCH');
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
export const handlers:Record<string,Handler>={PAPER_INVOICE_ENTER:ENTER,PAPER_INVOICE_CONFIRM:CONFIRM,PAPER_INVOICE_REJECT:REJECT,PAPER_BOOK_RECORD:BOOK,PAPER_NO_CANCEL:CANCEL,PAPER_NO_UNCANCEL:UNCANCEL,PAPER_STAY_RELEASE:RELEASE};
