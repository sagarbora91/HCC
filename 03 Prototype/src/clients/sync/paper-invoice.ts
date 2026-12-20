// PAP lanes 1-2 · paper bills re-entry in the production sync layer (design note 02 Planning/HCC_Paper_Bills_Reentry_Design_v1.md; DEC-326 / 327).
//   PAPER_INVOICE_ENTER   → server EnterPaperInvoice   {folioId, no, date, time, copy, recipient, lines[], roundOffPaise, totalPaise, varianceReason}
//   PAPER_INVOICE_CONFIRM → server ConfirmPaperInvoice {folioId}
//   PAPER_INVOICE_REJECT  → server RejectPaperInvoice  {folioId, reason}
//   PAPER_BOOK_RECORD     → server RecordPaperBook     {from, to, issuedTo, date}
//   PAPER_NO_CANCEL       → server CancelPaperNumber   {no, reason, date}
// CHECKOUT {paper} / {paperNeeded} is mapped in frontdesk.ts (it never calls IssueInvoice). The server read side (Pending / Confirmed state on the stay) comes with the screens lane.
import {HccClientError} from '../errors';
import type {SyncArea,CommandCtx} from './types';
import {PAPER_TEXT,PAPER_MAX_LINES,PAPER_MIN_REASON,PAPER_MAX_REASON} from '../../domain/streams/paper-invoice';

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
export const paperInvoice:SyncArea={
  id:'paper-invoice',
  loaders:[],
  commands:[
    {type:'PAPER_INVOICE_ENTER',reload:['bookings'],precheck:enterPrecheck,async send(c){await c.api.command('EnterPaperInvoice',paperBody(folioOf(c),(c.cmd.paper??c.cmd) as Record<string,unknown>));}},
    {type:'PAPER_INVOICE_CONFIRM',reload:['bookings'],async send(c){await c.api.command('ConfirmPaperInvoice',{folioId:folioOf(c)});}},
    {type:'PAPER_INVOICE_REJECT',reload:['bookings'],precheck:reasonPrecheck,async send(c){await c.api.command('RejectPaperInvoice',{folioId:folioOf(c),reason:text(c.cmd.reason)});}},
    {type:'PAPER_BOOK_RECORD',reload:[],async send(c){await c.api.command('RecordPaperBook',{from:c.cmd.from,to:c.cmd.to,issuedTo:text(c.cmd.issuedTo),date:text(c.cmd.date)||null});}},
    {type:'PAPER_NO_UNCANCEL',reload:[],precheck:reasonPrecheck,async send(c){await c.api.command('UncancelPaperNumber',{no:text(c.cmd.no),reason:text(c.cmd.reason)});}},
    {type:'PAPER_STAY_RELEASE',reload:['bookings'],precheck:reasonPrecheck,async send(c){await c.api.command('ReleasePaperStay',{folioId:folioOf(c),reason:text(c.cmd.reason)});}},
    {type:'PAPER_NO_CANCEL',reload:[],precheck:reasonPrecheck,async send(c){await c.api.command('CancelPaperNumber',{no:text(c.cmd.no),reason:text(c.cmd.reason),date:text(c.cmd.date)||null});}},
  ],
};
