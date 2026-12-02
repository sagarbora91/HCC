// SF2A-INVORDER (owner 2 Dec 2026, SFQ-15) in the production sync layer: "Issue invoice" after a check-out without the hotel GSTIN (SFQ-19)
// numbers the folios company first, then Udhaar, then guest (A after them), one IssueInvoice per folio with a per-folio step key; the loader's
// Booking.invoiceNo is folio A's number (else the first in invoice order), never simply the lowest. Fictional data; fake server.
import {loadSync,fakeServer,startRuntime,capabilities,reply} from './_sync-harness.mjs';

const BD='2026-10-24';
const item=(id,over={})=>({reservationId:id,publicNo:'HCC-'+id,version:'V'+id,status:'Departed',guestName:'Guest '+id,phone:'+91 90000 11111',roomId:7,roomNo:'105',
  roomTypeId:2,roomType:'Deluxe',arrival:'2026-10-23',departure:BD,adults:1,children:0,source:'Corporate',nightlyRatePaise:300000,holdUntil:null,groupBlockId:null,
  restrictionOverride:null,cancelReason:null,notes:null,company:null,guestId:null,registered:true,stayId:500+id%100,stayVersion:'SV'+id,stayStatus:'Departed',checkedInDate:'2026-10-23',
  checkedOutDate:BD,segments:[],...over});
const line=(chargeId,kind,label,amountPaise,taxBps)=>({chargeId,kind,serviceDate:'2026-10-23',label,amountPaise,taxBps,taxPaise:Math.round(amountPaise*taxBps/10000),reversesChargeId:null,reversed:false});
const rcpt=(receiptId,amountPaise)=>({receiptId,kind:'payment',tender:'UPI',amountPaise,businessDate:BD,reference:'R'+receiptId,refundOf:null,refundedPaise:0,refundablePaise:amountPaise});
function view(folioId,reservationId,lines,receipts){
  const net=lines.reduce((a,l)=>a+l.amountPaise,0),tax=lines.reduce((a,l)=>a+l.taxPaise,0),paid=receipts.reduce((a,r)=>a+r.amountPaise,0);
  return {folioId,reservationId,reservationStatus:'Departed',businessDate:BD,version:'FV'+folioId,lines,receipts,approvals:[],
    totals:{netPaise:net,taxPaise:tax,totalPaise:net+tax,paidPaise:paid,depositPaise:0,companyCreditPaise:0,balancePaise:net+tax-paid}};
}
const row=(folioId,seq,payerKind,over={})=>({folioId,seq,letter:'ABCD'[seq-1],payerKind,payerName:null,payerGstin:null,companyId:null,customerKey:null,routes:[],
  netPaise:0,taxPaise:0,totalPaise:0,paidPaise:0,depositPaise:0,balancePaise:0,invoiceNo:null,removed:false,...over});
const DECCAN={payerName:'Deccan Agro Ltd (fictional)',payerGstin:'27AAPFU0939F1ZV',companyId:5};
const ASHA={payerName:'Asha Rao',customerKey:'9820001111'};
const laundry=id=>line(id,'service','Laundry',50000,1800),night=id=>line(id,'room','Room night',300000,500);
// 1301: three folios (A guest, B Udhaar, C company) checked out without a hotel GSTIN — no folio invoice yet.
// 1302: the same shape invoiced in the new order (C 0201, B 0202, A 0203). 1303: folio A ₹0 (no invoice), B company invoiced 0301.
const V=[view(6301,1301,[laundry(1)],[rcpt(11,59000)]),view(6302,1301,[laundry(2)],[rcpt(12,59000)]),view(6303,1301,[night(3)],[rcpt(13,315000)]),
  view(6311,1302,[laundry(4)],[rcpt(14,59000)]),view(6312,1302,[laundry(5)],[rcpt(15,59000)]),view(6313,1302,[night(6)],[rcpt(16,315000)]),
  view(6321,1303,[],[]),view(6322,1303,[night(7)],[rcpt(17,315000)])];
const VIEWS=Object.fromEntries(V.map(v=>[v.folioId,v]));
const PRIMARY={1301:VIEWS[6301],1302:VIEWS[6311],1303:VIEWS[6321]};
const SUMMARY={
  1301:[row(6301,1,'guest'),row(6302,2,'udhaar',ASHA),row(6303,3,'company',DECCAN)],
  1302:[row(6311,1,'guest',{invoiceNo:'HPE/2627/0203'}),row(6312,2,'udhaar',{...ASHA,invoiceNo:'HPE/2627/0202'}),row(6313,3,'company',{...DECCAN,invoiceNo:'HPE/2627/0201'})],
  1303:[row(6321,1,'guest'),row(6322,2,'company',{...DECCAN,invoiceNo:'HPE/2627/0301'})],
};
const inv=(invoiceId,invoiceNo,sourceId,totalPaise)=>({invoiceId,invoiceNo,docType:'TAX_INVOICE',invoiceDate:BD,sourceKind:'folio',sourceId,totalPaise,creditNotes:[]});
const INVOICES={6311:inv(9203,'HPE/2627/0203',6311,59000),6312:inv(9202,'HPE/2627/0202',6312,59000),6313:inv(9201,'HPE/2627/0201',6313,315000),6322:inv(9301,'HPE/2627/0301',6322,315000)};

export async function register({test,assert,M}){
  const S=await loadSync();
  const srv=fakeServer({
    'GET /me/capabilities':()=>capabilities({grants:[...capabilities().permissions.map(g=>[g.permissionId,'A']),['PERM-INV-002','A']]}),
    'GET /reservations':()=>({businessDate:BD,total:3,page:1,pageSize:500,items:[item(1301),item(1302),item(1303)]}),
    'GET /guests':()=>({total:0,page:1,pageSize:500,items:[]}),
    'GET /guests/credit':()=>[],
    'GET /groups':()=>[],
    'GET /configuration/requests':()=>({items:[]}),'GET /pos/void-requests':()=>[],'GET /admin/users':()=>({page:1,pageSize:100,total:0,items:[]}),
    'GET /folios/by-reservation/:id':({params})=>{const id=Number(params.id);return {reservationId:id,stayId:500+id%100,stayVersion:'SV'+id,folio:PRIMARY[id]??null};},
    'GET /folios/by-reservation/:id/summary':({params})=>SUMMARY[Number(params.id)]??[],
    'GET /folios/:id':({params})=>VIEWS[Number(params.id)],
    'GET /invoices/by-source/folio/:id':({params})=>INVOICES[Number(params.id)]??reply(404,{code:'NOT_FOUND',message:'No invoice for this folio.'}),
    'GET /credit-note-requests':()=>[],
    'POST /commands/IssueInvoice':({body})=>({name:'IssueInvoice',echo:body}),
  });
  const rt=await startRuntime(S,srv,{areas:S.AREAS.filter(a=>a.id!=='channels')});
  const st=rt.get().state;
  const b=id=>st.bookings.find(x=>x.id===id);

  test('[SF2A-INVORDER] read: Booking.invoiceNo = folio A\'s number even when the company folio holds the lowest; A ₹0 → the first in invoice order',()=>{
    assert.deepEqual(b('1302').folios.map(f=>[f.id,f.payer.kind,f.invoiceNo]),[['A','guest','HPE/2627/0203'],['B','udhaar','HPE/2627/0202'],['C','company','HPE/2627/0201']]);
    assert.equal(b('1302').invoiceNo,'HPE/2627/0203');
    assert.deepEqual(M.sfInvoiceDocs(b('1302')).map(d=>[d.folio,d.no]),[['A','HPE/2627/0203'],['B','HPE/2627/0202'],['C','HPE/2627/0201']]);
    assert.equal(b('1303').folios.find(f=>f.id==='A').invoiceNo,undefined);
    assert.equal(b('1303').invoiceNo,'HPE/2627/0301');
    assert.equal(b('1301').invoiceNo,undefined,'nothing issued yet');
  });

  const run=async cmd=>{srv.reset();const r=await rt.run(cmd);return {r,calls:srv.calls.filter(c=>c.method==='POST')};};
  const issue=await run({type:'INVOICE_ISSUE',id:'1301',key:'invoice:1301'});
  const again=await run({type:'INVOICE_ISSUE',id:'1302',key:'invoice:1302'});
  test('[SF2A-INVORDER] INVOICE_ISSUE afterwards (SFQ-19) on company + Udhaar + guest: C, then B, then A — one IssueInvoice each, per-folio step keys; nothing left = refused before any call',()=>{
    assert.ok(issue.r.ok,issue.r.text);
    assert.deepEqual(issue.calls.map(c=>[c.body.sourceId,c.key]),[[6303,'invoice:1301:invoice-C'],[6302,'invoice:1301:invoice-B'],[6301,'invoice:1301:invoice-A']]);
    assert.deepEqual(issue.calls[0].body,{sourceKind:'folio',sourceId:6303,supplyType:'B2B',buyerName:'Deccan Agro Ltd (fictional)',buyerGstin:'27AAPFU0939F1ZV'});
    assert.deepEqual(issue.calls[1].body,{sourceKind:'folio',sourceId:6302},'Udhaar without a GSTIN: B2C');
    assert.equal(again.r.reason,'precheck');assert.equal(again.calls.length,0);
  });
}
