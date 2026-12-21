// F7-R7 · folio, tax invoice, credit note, receipt and quotation documents (prototype). Figures are the folio's own (totals / gstLineSplit / gstStayTax);
// nothing is re-derived. Viewed with the folio rights ('billing' or 'payments'; 'reservations' for the quotation). Housekeeping / maintenance / stock roles never.
// Invoice number only if issued; the QR text is a plain string (hotel | number | date | total) - no IRN (the hotel is below the e-invoice threshold, DEC-197).
import type {State,Booking,Line} from '../../types';
import {HccError} from '../../errors';
import {money,nights} from '../../money';
import {totals} from '../../selectors';
import {gstLineSplit,gstSplitLines,gstStayTax} from '../../gst';
import {bookingRef} from '../../bookingRef';
import {folioReceiptLabel} from '../../streams/folio';
import {hrAmountWords} from '../../streams/staff';
import {sfIsSplit,sfView,sfFolio,SF_PRIMARY,sfMoveDocSuffix} from '../../streams/folio-split'; // F8-SF-UI
import {ppCopyMark,ppCopyDate} from '../../streams/paper-invoice'; // PAP lane 5
import {type DocModel,T,R,canAny,docRequire} from './model';

const FOLIO_PERMS=['billing','payments'] as const;
// F8-SF-UI: a booking parameter may carry a folio, "<id>#B" (doc registry unchanged): the document is then drawn from sfView(b,'B') — one document per folio.
const splitId=(id:string):[string,string|undefined]=>{const i=id.indexOf('#');return i<0?[id,undefined]:[id.slice(0,i),id.slice(i+1)||undefined];};
const find=(s:State,id0:string):Booking=>{const id=splitId(id0)[0];const b=s.bookings.find(x=>x.id===id||x.publicNo===id);if(!b)throw new HccError('NOT_FOUND','No such booking.');return b;};
const prod=()=>process.env.HCC_BUILD==='production';
const qr=(s:State,no:string,date:string,total:number)=>`HCC|${s.settings.hotel}|${no}|${date}|${(total/100).toFixed(2)}`;

/** SF3-A1 / D27-2: the words of one charge line on every printed or previewed folio and invoice: the label, "(reduces X)" for a line-by-line discount or credit, and on a split stay the
 *  moved-charge words. The folio dialog's preview and the phone checkout preview use THIS function, so the screen, the Android print of it and the document builder read the same. */
export function folioLineDesc(s:State,whole:Booking,l:Line,split:boolean):string{
  const red=l.adjusts?whole.lines.find(x=>x.id===l.adjusts):undefined;
  return (red?`${l.label} (reduces ${red.label})`:l.label)+(split?sfMoveDocSuffix(s,whole,l):'');
}
/** PAP lane 5 (design 2.8): the re-print of a paper invoice. It prints the PAPER figures as issued (typed lines, round-off line, total) and the typed number, and is marked a COPY of the manual invoice: the
 *  mark is part of the document, never "Original", and cannot be switched off. */
export function paperInvoiceCopyDocument(s:State,b:Booking):DocModel{
  const p=b.paperInvoice!;
  const lines=p.lines.map(l=>R({desc:l.desc,date:p.date,net:l.taxable,rate:l.bps/100,cgst:l.cgst,sgst:l.sgst,total:l.taxable+l.cgst+l.sgst}));
  const net=p.lines.reduce((a,l)=>a+l.taxable,0),cgst=p.lines.reduce((a,l)=>a+l.cgst,0),sgst=p.lines.reduce((a,l)=>a+l.sgst,0);
  if(p.roundOff)lines.push(R({desc:'Round-off',date:p.date,net:0,rate:null,cgst:0,sgst:0,total:p.roundOff}));
  lines.push(R({desc:'Total',date:null,net,rate:null,cgst,sgst,total:p.total},'total'));
  const sum=[R({item:'Net charges',amount:net}),R({item:'CGST',amount:cgst}),R({item:'SGST',amount:sgst}),...(p.roundOff?[R({item:'Round-off',amount:p.roundOff})]:[]),R({item:'Total including GST',amount:p.total},'total')];
  return {id:'doc.invoice',title:'Tax invoice - COPY of manual invoice',number:p.no,property:s.settings.hotel,money:true,
    pairs:[['Guest',b.guest],['Room',b.room],['Booking',bookingRef(b)],['Arrival',b.arrival],['Departure',b.departure],['Bill to',p.recipient.name],['Buyer GSTIN',p.recipient.gstin??''],['Tax invoice no',p.no],['Paper bill date',p.date+(p.time?' '+p.time:'')],['Entered by',p.enteredBy],['Confirmed by',p.confirmedBy??'']],
    tables:[{key:'lines',title:'Charges as written on the paper invoice',columns:[T('desc','Description'),T('date','Date','date'),T('net','Net','money'),T('rate','GST rate','pct'),T('cgst','CGST','money'),T('sgst','SGST','money'),T('total','Total','money')],rows:lines},
      {key:'summary',title:'Summary',columns:[T('item','Item'),T('amount','Amount','money')],rows:sum}],
    notes:[ppCopyMark({no:p.no,date:ppCopyDate(p.date)}),'The original was issued on paper from the manual bill book and is held by the guest; this printout carries the figures of that paper invoice.'],
    sign:['Authorised signatory'],basis:'Paper invoice date.',qrText:qr(s,p.no,p.date,p.total)};
}
/** Folio summary (no invoice number yet) or the tax invoice of a checked-out stay. */
export function folioDocument(s:State,uid:string,bookingId:string,kind:'folio'|'invoice'='folio'):DocModel{
  docRequire(s,uid,canAny(s,uid,[...FOLIO_PERMS]),kind==='invoice'?'tax invoice':'folio');
  const whole=find(s,bookingId),fol=sfIsSplit(whole)?(splitId(bookingId)[1]??SF_PRIMARY):undefined; // F8-SF-UI
  if(kind==='invoice'&&whole.paperInvoice?.status==='Confirmed')return paperInvoiceCopyDocument(s,whole); // PAP lane 5
  const b=fol?sfView(whole,fol):whole,t=totals(b),sp=gstSplitLines(b.lines),inv=!!b.invoiceNo&&kind==='invoice';
  const lines=b.lines.map(l=>{const g=gstLineSplit(l); // SF2B-MEALS20 (SFQ-20): a line-by-line discount / credit prints the charge it reduces (in folioLineDesc)
    return R({desc:folioLineDesc(s,whole,l,!!fol),date:l.date,net:l.amount,rate:l.taxBps/100,cgst:g.cgst,sgst:g.sgst,total:l.amount+g.tax});});
  lines.push(R({desc:'Total',date:null,net:t.net,rate:null,cgst:sp.cgst,sgst:sp.sgst,total:t.total},'total'));
  const credit=b.receipts.filter(r=>r.kind==='company-credit').reduce((a,r)=>a+r.amount,0);
  const sum=[R({item:'Net charges',amount:t.net}),R({item:'CGST',amount:sp.cgst}),R({item:'SGST',amount:sp.sgst}),R({item:'Total including GST',amount:t.total},'total'),R({item:'Payments received (net)',amount:t.paid}),
    ...(credit?[R({item:'On company credit (receivable)',amount:credit})]:[]),R({item:'Balance',amount:t.balance},'total'),R({item:'Refundable deposit held separately',amount:t.deposit})];
  const pairs:[string,string][]=[['Guest',b.guest],['Room',b.room],['Booking',bookingRef(b)],['Arrival',b.arrival],['Departure',b.departure],['Nights',String(nights(b.arrival,b.departure))],
    ['Bill to',b.company?.name??(fol&&fol!==SF_PRIMARY?sfFolio(whole,fol)?.payer.name:undefined)??b.guest],['Buyer GSTIN',b.company?.gstin??''],[inv?'Tax invoice no':'Invoice no',b.invoiceNo??'Not yet issued'],...(fol?[['Folio',fol] as [string,string]]:[])];
  const cn=(b.creditNotes??[]).map(c=>`Credit note ${c.no} · ${c.date} · ${money(c.amount)} before tax · ${c.reason}`);
  return {id:inv?'doc.invoice':'doc.folio',title:inv?'Tax invoice':'Guest folio',number:inv?b.invoiceNo!:bookingRef(b)+(fol?'-'+fol:''),property:s.settings.hotel,pairs,money:true,
    tables:[{key:'lines',title:'Charges',columns:[T('desc','Description'),T('date','Date','date'),T('net','Net','money'),T('rate','GST rate','pct'),T('cgst','CGST','money'),T('sgst','SGST','money'),T('total','Total','money')],rows:lines},
      {key:'summary',title:'Summary',columns:[T('item','Item'),T('amount','Amount','money')],rows:sum}],
    notes:[...cn,prod()?'GST from the dated GST master, intra-state (CGST + SGST), per line, half away from zero. The issued tax invoice is the hotel server’s document.':'Demonstration - not a tax invoice. GST from the dated GST master, intra-state (CGST + SGST); illustrative, CA to confirm.'],
    sign:['Guest signature','Reception'],basis:'Charges by service date, receipts by receipt date.',...(inv?{qrText:qr(s,b.invoiceNo!,b.departure,t.total)}:{})};
}

/** Credit note `creditNoteId` (the note's id or number) of a booking's tax invoice. */
export function creditNoteDocument(s:State,uid:string,bookingId:string,creditNoteId:string):DocModel{
  docRequire(s,uid,canAny(s,uid,[...FOLIO_PERMS]),'credit note');
  const whole=find(s,bookingId),c=(whole.creditNotes??[]).find(x=>x.id===creditNoteId||x.no===creditNoteId);
  if(!c)throw new HccError('NOT_FOUND','No such credit note.');
  const b=sfIsSplit(whole)?{...sfView(whole,c.folio??SF_PRIMARY),lines:whole.lines}:whole; // F8-SF-UI: the credited folio's invoice and buyer
  const l=b.lines.find(x=>x.id===c.lineId),g=gstLineSplit({amount:c.amount,taxBps:l?.taxBps??0});
  // SF2B-MEALS20 (SFQ-20): a credit note over named lines shows one row per credit line, each at its own charge's rate; the total is the sum of the rows
  const named=whole.lines.filter(x=>x.approvalId===c.approvalId&&x.adjusts);
  const nrows=named.map(x=>{const q={amount:-x.amount,taxBps:x.taxBps},y=gstLineSplit(q);return R({desc:`${x.label} (reduces ${whole.lines.find(z=>z.id===x.adjusts)?.label??'a line'})`,net:q.amount,rate:x.taxBps/100,cgst:y.cgst,sgst:y.sgst,total:q.amount+y.tax});});
  const nsum=named.reduce((a,x)=>{const y=gstLineSplit({amount:-x.amount,taxBps:x.taxBps});return {net:a.net+(-x.amount),cgst:a.cgst+y.cgst,sgst:a.sgst+y.sgst,tax:a.tax+y.tax};},{net:0,cgst:0,sgst:0,tax:0});
  if(named.length)nrows.push(R({desc:'Total',net:nsum.net,rate:null,cgst:nsum.cgst,sgst:nsum.sgst,total:nsum.net+nsum.tax},'total'));
  return {id:'doc.credit-note',title:'Credit note',number:c.no,property:s.settings.hotel,money:true,
    pairs:[['Credit note no',c.no],['Date',c.date],['Against invoice',b.invoiceNo??''],['Guest',b.guest],['Bill to',b.company?.name??b.guest],['Buyer GSTIN',b.company?.gstin??''],['Reason',c.reason]],
    tables:[{key:'lines',title:'Credited',columns:[T('desc','Description'),T('net','Before GST','money'),T('rate','GST rate','pct'),T('cgst','CGST','money'),T('sgst','SGST','money'),T('total','Credit total','money')],
      rows:named.length?nrows:[R({desc:l?.label??c.reason,net:c.amount,rate:(l?.taxBps??0)/100,cgst:g.cgst,sgst:g.sgst,total:c.amount+g.tax},'total')]}],
    notes:[prod()?'Issued against the tax invoice shown; GST reversed at the rate of the original line.':'Demonstration credit note. GST reversed at the rate of the original line; illustrative, CA to confirm.'],
    sign:['Authorised signatory'],basis:'Credit note date.',qrText:qr(s,c.no,c.date,named.length?nsum.net+nsum.tax:c.amount+g.tax)};
}

/** One folio receipt (payment, advance, deposit, refund ...). */
export function receiptDocument(s:State,uid:string,bookingId:string,receiptId:string):DocModel{
  docRequire(s,uid,canAny(s,uid,[...FOLIO_PERMS]),'receipt');
  const b=find(s,bookingId),r=b.receipts.find(x=>x.id===receiptId);
  if(!r)throw new HccError('NOT_FOUND','No such receipt.');
  const refund=r.kind==='refund'||r.kind==='deposit-return';
  return {id:'doc.receipt',title:refund?'Payment voucher':'Receipt',number:r.id,property:s.settings.hotel,money:true,
    pairs:[['Receipt no',r.id],['Date',r.date],[refund?'Paid to':'Received from',b.guest],['Booking',bookingRef(b)],['Room',b.room],['Towards',folioReceiptLabel[r.kind]??r.kind],['Mode',r.method],['Reference',r.reference],['Amount',money(r.amount)],['In words',hrAmountWords(r.amount)]],
    tables:[],notes:['Subject to realisation of cheque or card payment. A tax invoice is issued at check-out.'],sign:['Guest','Cashier'],basis:'Receipt date.'};
}

/** Quotation / booking confirmation of a stay: nights x agreed rate, GST of the dated master, advance. */
export function quotationDocument(s:State,uid:string,bookingId:string):DocModel{
  docRequire(s,uid,canAny(s,uid,['reservations','billing']),'quotation');
  const b=find(s,bookingId),n=nights(b.arrival,b.departure),tax=gstStayTax(s,b.rate,b.arrival,b.departure),net=b.rate*n,paid=totals(b).paid;
  return {id:'doc.quotation',title:'Quotation',number:bookingRef(b),property:s.settings.hotel,money:true,
    pairs:[['Guest',b.guest],['Phone',b.phone??''],['Room',b.room],['Arrival',b.arrival],['Departure',b.departure],['Nights',String(n)],['Guests',String(b.people)],['Source',b.source],['Check-in from',s.settings.checkin],['Check-out by',s.settings.checkout]],
    tables:[{key:'quote',title:'Stay charges',columns:[T('desc','Description'),T('qty','Nights','int'),T('rate','Rate per night','money'),T('net','Before GST','money'),T('gst','GST','money'),T('total','Total','money')],
      rows:[R({desc:`Room ${b.room}`,qty:n,rate:b.rate,net,gst:tax,total:net+tax},'total')]},
      {key:'terms',title:'Payment',columns:[T('item','Item'),T('amount','Amount','money')],rows:[R({item:'Advance received',amount:paid}),R({item:'Balance on this quote',amount:net+tax-paid},'total')]}],
    notes:['A quotation, not a tax invoice. GST applies per the dated GST master on each night (illustrative, CA to confirm).'+(b.notes?` Notes: ${b.notes}`:'')],sign:['Guest','Reception'],basis:'Stay dates.'};
}
