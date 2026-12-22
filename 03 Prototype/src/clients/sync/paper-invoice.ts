// PAP lanes 1-2 · paper bills re-entry in the production sync layer (design note 02 Planning/HCC_Paper_Bills_Reentry_Design_v1.md; DEC-326 / 327).
//   PAPER_INVOICE_ENTER   → server EnterPaperInvoice   {folioId, no, date, time, copy, recipient, lines[], roundOffPaise, totalPaise, varianceReason}
//   PAPER_INVOICE_CONFIRM → server ConfirmPaperInvoice {folioId}
//   PAPER_INVOICE_REJECT  → server RejectPaperInvoice  {folioId, reason}
//   PAPER_BOOK_RECORD     → server RecordPaperBook     {from, to, issuedTo, date}
//   PAPER_NO_CANCEL       → server CancelPaperNumber   {no, reason, date}
// CHECKOUT {paper} / {paperNeeded} is mapped in frontdesk.ts (it never calls IssueInvoice). The server read side (Pending / Confirmed state on the stay) comes with the screens lane.
import {HccClientError} from '../errors';
import type {SyncArea,CommandCtx} from './types';
import {PAPER_TEXT,PAPER_MAX_LINES,PAPER_MIN_REASON,PAPER_MAX_REASON,PAPER_RECEIPT_RE,ppNormReceipt,ppSplitServerBlockers,type PaperState,type PaperOutage,type PaperStayState} from '../../domain/streams/paper-invoice';

const text=(v:unknown)=>String(v??'').trim();
const folioOf=(c:CommandCtx)=>{const id=String(c.cmd.id??'');const f=c.ids.server('folio',id);if(f===undefined)throw new HccClientError('VALIDATION','This stay has no folio on the server yet. Refresh and try again.');return f;};
/** The wire body of a paper entry (paise as integers, as typed). */
export function paperBody(folioId:unknown,p:Record<string,unknown>){
  const r=(p.recipient??{}) as Record<string,unknown>;
  return {folioId,no:text(p.no),date:text(p.date),time:text(p.time),copy:text(p.copy),
    recipient:{type:text(r.type)||(text(r.gstin)?'B2B':'B2C'),name:text(r.name),gstin:text(r.gstin)||null,address:text(r.address)||null},
    lines:(Array.isArray(p.lines)?p.lines:[]).map((l:Record<string,unknown>)=>({desc:text(l.desc),sac:text(l.sac),qty:l.qty??1,bps:l.bps,grossPaise:l.gross,taxablePaise:l.taxable,cgstPaise:l.cgst,sgstPaise:l.sgst})),
    roundOffPaise:p.roundOff??0,totalPaise:p.total,varianceReason:text(p.varianceReason)||null};
}
const enterPrecheck=(cmd:Record<string,unknown>)=>{
  const p=(cmd.paper??cmd) as Record<string,unknown>;
  if(!text(p.no))return PAPER_TEXT.PAPER_NO_FORMAT;
  const n=Array.isArray(p.lines)?p.lines.length:0;
  return n<1||n>PAPER_MAX_LINES?PAPER_TEXT.PAPER_LINES:undefined;
};
const reasonPrecheck=(cmd:Record<string,unknown>)=>{const r=text(cmd.reason);return r.length<PAPER_MIN_REASON||r.length>PAPER_MAX_REASON?PAPER_TEXT.PAPER_REASON:undefined;};
/** Server rows of GET /invoices/paper and GET /invoices/paper/outages (PAP lanes 3-4). */
export type SrvPaperStay={reservationId:number;folioId:number;status:'Needed'|'Pending'|'Confirmed';invoiceNo:string|null;paperDate:string|null;totalPaise:number|null;overBand:boolean};
export type SrvPaperOutage={outageId:number;serial:number;startDate:string;startTime:string;cause:string;firstInvoiceNo:string|null;firstReceiptNo:string|null;firstGrcNo:string|null;declaredBy:number;status:'Open'|'Restored'|'Closed';
  restoredDate:string|null;restoredTime:string|null;restoreNote:string|null;closeReason:string|null;closedBy:number|null;countersignedBy:number|null;days:{date:string;invoiceCount:number;invoiceTotalPaise:number;collectionsPaise:number}[];gaps:string[];blockers:string[];totals?:string[]};
/** The paper slice the production screens read: per stay (so "Issue invoice" is hidden, credit notes refused) and the outages with their gaps and blockers. */
export function paperFromServer(stays:SrvPaperStay[],outages:SrvPaperOutage[]):PaperState{
  const by:Record<string,PaperStayState>={};
  for(const r of stays)by[String(r.reservationId)]={status:r.status,...(r.invoiceNo?{no:r.invoiceNo}:{}),...(r.paperDate?{date:r.paperDate}:{}),...(r.totalPaise!==null?{total:r.totalPaise}:{}),overBand:r.overBand};
  const outs:PaperOutage[]=outages.map(o=>({id:String(o.outageId),serial:o.serial,startDate:o.startDate,startTime:o.startTime,cause:o.cause,...(o.firstInvoiceNo?{firstInvoiceNo:o.firstInvoiceNo}:{}),...(o.firstReceiptNo?{firstReceiptNo:o.firstReceiptNo}:{}),
    ...(o.firstGrcNo?{firstGrcNo:o.firstGrcNo}:{}),declaredBy:String(o.declaredBy),declaredAt:'',status:o.status,...(o.restoredDate?{restoredDate:o.restoredDate}:{}),...(o.restoredTime?{restoredTime:o.restoredTime}:{}),
    days:o.days.map(d=>({date:d.date,invoiceCount:d.invoiceCount,invoiceTotal:d.invoiceTotalPaise,collections:d.collectionsPaise})),
    serverGaps:o.gaps??[],serverBlockers:o.totals?{hard:(o.blockers??[]).filter(x=>!o.totals!.includes(x)),totals:[...o.totals]}:ppSplitServerBlockers(o.blockers??[]), // N2; F6-8: the server sends the day-total differences apart (the words are only the fallback for an older server)
    ...(o.closeReason?{closeReason:o.closeReason}:{}),...(o.closedBy!==null?{closedBy:String(o.closedBy)}:{}),...(o.countersignedBy!==null?{countersignedBy:String(o.countersignedBy)}:{})}));
  return {books:[],cancelled:[],log:[],outages:outs,shifts:[],stays:by};
}
const outageOf=(c:CommandCtx)=>{const id=text(c.cmd.id);if(!id)throw new HccClientError('VALIDATION','Choose the outage.');return Number(id);};
export const paperInvoice:SyncArea={
  id:'paper-invoice',
  loaders:[{slice:'paperX',reads:['GET /invoices/paper','GET /invoices/paper/outages'],async load(c){
    const [stays,outages]=await Promise.all([c.api.get<SrvPaperStay[]>('/invoices/paper'),c.api.get<SrvPaperOutage[]>('/invoices/paper/outages')]);
    return paperFromServer(stays,outages);}}],
  commands:[
    {type:'PAPER_INVOICE_ENTER',reload:['bookings'],precheck:enterPrecheck,async send(c){await c.api.command('EnterPaperInvoice',paperBody(folioOf(c),(c.cmd.paper??c.cmd) as Record<string,unknown>));}},
    {type:'PAPER_INVOICE_CONFIRM',reload:['bookings'],async send(c){await c.api.command('ConfirmPaperInvoice',{folioId:folioOf(c)});}},
    {type:'PAPER_INVOICE_REJECT',reload:['bookings'],precheck:reasonPrecheck,async send(c){await c.api.command('RejectPaperInvoice',{folioId:folioOf(c),reason:text(c.cmd.reason)});}},
    {type:'PAPER_BOOK_RECORD',reload:[],async send(c){await c.api.command('RecordPaperBook',{from:c.cmd.from,to:c.cmd.to,issuedTo:text(c.cmd.issuedTo),date:text(c.cmd.date)||null});}},
    {type:'PAPER_OUTAGE_OPEN',reload:['paperX'],async send(c){const k=c.cmd;await c.api.command('OpenPaperOutage',{startDate:text(k.startDate)||null,startTime:text(k.startTime)||null,cause:text(k.cause),firstInvoiceNo:text(k.firstInvoiceNo)||null,firstReceiptNo:text(k.firstReceiptNo)||null,firstGrcNo:text(k.firstGrcNo)||null});}},
    {type:'PAPER_OUTAGE_RESTORE',reload:['paperX'],async send(c){const k=c.cmd;await c.api.command('RestorePaperOutage',{outageId:outageOf(c),restoredDate:text(k.restoredDate)||null,restoredTime:text(k.restoredTime)||null,note:text(k.note)||null});}},
    {type:'PAPER_OUTAGE_DAY',reload:['paperX'],async send(c){const k=c.cmd;await c.api.command('RecordPaperOutageDay',{outageId:outageOf(c),date:text(k.date),invoiceCount:k.invoiceCount,invoiceTotalPaise:k.invoiceTotal,collectionsPaise:k.collections});}},
    {type:'PAPER_OUTAGE_CLOSE',reload:['paperX'],async send(c){await c.api.command('ClosePaperOutage',{outageId:outageOf(c),reason:text(c.cmd.reason)||null});}},
    {type:'PAPER_OUTAGE_COUNTERSIGN',reload:['paperX'],async send(c){await c.api.command('CountersignPaperOutage',{outageId:outageOf(c)});}},
    {type:'PAPER_RECEIPT_ENTER',reload:['bookings','paperX'],
      precheck:cmd=>PAPER_RECEIPT_RE.test(ppNormReceipt(cmd.no))?undefined:PAPER_TEXT.PAPER_RECEIPT_NO,
      async send(c){const k=c.cmd;await c.api.command('RecordPaperReceipt',{folioId:folioOf(c),no:ppNormReceipt(k.no),date:text(k.date),amountPaise:k.amount,tender:text(k.method),reference:text(k.reference)||null,kind:text(k.kind)||'payment'});}},
    {type:'PAPER_SHIFT_ENTER',reload:['paperX'],async send(c){const k=c.cmd;
      await c.api.command('EnterPaperShift',{date:text(k.date),shift:text(k.shift),from:text(k.from)||null,to:text(k.to)||null,cashier:text(k.cashier)||null,openingPaise:k.opening,handoverPaise:k.handover,countedPaise:k.counted,
        receiptNos:(Array.isArray(k.receiptNos)?k.receiptNos:[]).map(ppNormReceipt),paidOuts:(Array.isArray(k.paidOuts)?k.paidOuts:[]).map((p:Record<string,unknown>)=>({no:text(p.no),purpose:text(p.purpose),amountPaise:p.amount})),differenceReason:text(k.differenceReason)||null});}},
    {type:'PAPER_NO_UNCANCEL',reload:[],precheck:reasonPrecheck,async send(c){await c.api.command('UncancelPaperNumber',{no:text(c.cmd.no),reason:text(c.cmd.reason)});}},
    {type:'PAPER_STAY_RELEASE',reload:['bookings'],precheck:reasonPrecheck,async send(c){await c.api.command('ReleasePaperStay',{folioId:folioOf(c),reason:text(c.cmd.reason)});}},
    {type:'PAPER_NO_CANCEL',reload:[],precheck:reasonPrecheck,async send(c){await c.api.command('CancelPaperNumber',{no:text(c.cmd.no),reason:text(c.cmd.reason),date:text(c.cmd.date)||null});}},
  ],
};
