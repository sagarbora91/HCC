// SF2B meals20 · production sync of the line-by-line adjustment (SFQ-20, owner 2 Dec 2026): the discount names its charge (RequestAdjustment.LineChargeId, CAT_DISCOUNT's
// RequestReasonedDiscount.LineChargeId), a credit note over named lines goes as mode 'lines' with each line named by its folio charge (CreditLineRequest.ChargeId), and the
// folio read carries the link back (FolioLineView.AdjustsChargeId → Line.adjusts; a discount approval that names a charge → meta.lineId). Same fake server as sync-f8c-split.
import {build} from 'esbuild';
import {loadSync,fakeServer,startRuntime,capabilities,reply} from './_sync-harness.mjs';
await build({stdin:{contents:"export {approvalFromServer,lineFromServer} from './src/clients/sync/money/wire';",resolveDir:'.',loader:'ts'},bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/sf2b-meals20-wire.mjs',logLevel:'error'});
const W=await import('./.generated/sf2b-meals20-wire.mjs');

const BD='2026-10-24';
const item=(id,over={})=>({reservationId:id,publicNo:'HCC-'+id,version:'V'+id,status:'InHouse',guestName:'Guest '+id,phone:'+91 90000 11111',roomId:7,roomNo:'105',
  roomTypeId:2,roomType:'Deluxe',arrival:'2026-10-21',departure:BD,adults:2,children:0,source:'Corporate',nightlyRatePaise:300000,holdUntil:null,groupBlockId:null,
  restrictionOverride:null,cancelReason:null,notes:null,company:null,guestId:null,registered:true,stayId:500+id%100,stayVersion:'SV'+id,stayStatus:'InHouse',checkedInDate:'2026-10-21',
  checkedOutDate:null,segments:[],...over});
const line=(chargeId,kind,date,label,amountPaise,taxBps,over={})=>({chargeId,kind,serviceDate:date,label,amountPaise,taxBps,taxPaise:Math.sign(amountPaise)*Math.round(Math.abs(amountPaise)*taxBps/10000),reversesChargeId:null,reversed:false,...over});
const rcpt=(receiptId,kind,tender,amountPaise)=>({receiptId,kind,tender,amountPaise,businessDate:BD,reference:'R'+receiptId,refundOf:null,refundedPaise:0,refundablePaise:kind==='payment'?amountPaise:0});
function view(folioId,reservationId,status,lines,receipts,approvals=[]){
  const net=lines.reduce((a,l)=>a+l.amountPaise,0),tax=lines.reduce((a,l)=>a+l.taxPaise,0);
  const paid=receipts.filter(r=>r.kind==='payment').reduce((a,r)=>a+r.amountPaise,0);
  return {folioId,reservationId,reservationStatus:status,businessDate:BD,version:'FV'+folioId,lines,receipts,approvals,
    totals:{netPaise:net,taxPaise:tax,totalPaise:net+tax,paidPaise:paid,depositPaise:0,companyCreditPaise:0,balancePaise:net+tax-paid}};
}
const row=(folioId,seq,payerKind,routes,over={})=>({folioId,seq,letter:'ABCD'[seq-1],payerKind,payerName:null,payerGstin:null,companyId:null,customerKey:null,routes,
  netPaise:0,taxPaise:0,totalPaise:0,paidPaise:0,depositPaise:0,balancePaise:0,invoiceNo:null,removed:false,...over});
const DECCAN={payerName:'Deccan Agro Ltd (fictional)',payerGstin:'27AAPFU0939F1ZV',companyId:5};
const echo=name=>({body})=>({name,echo:body,folioVersion:'X'});

// HCC-1301 in house: guest folio A = laundry ₹500 @18 % (9001) + food ₹1,200 @5 % (9002) + a discount that names the laundry (9003, ₹100); company folio B = the nights.
// HCC-1302 departed: guest folio A (invoice 9101 with laundry and food) with one credit-note line already linked to the laundry.
const A1301=view(7201,1301,'InHouse',[line(9001,'service',BD,'Laundry',50000,1800),line(9002,'service',BD,'Room service food',120000,500),
  line(9003,'discount',BD,'Discount · Goodwill',-10000,1800,{adjustsChargeId:9001})],[]);
const B1301=view(7202,1301,'InHouse',[line(9101,'room','2026-10-23','Room night · 2026-10-23',300000,500)],[]);
const A1302=view(7301,1302,'Departed',[line(9201,'service','2026-10-23','Laundry',50000,1800),line(9202,'service','2026-10-23','Room service food',120000,500),
  line(9203,'correction','2026-10-24','Credit note CRN/2627/0001 · Service recovery',-20000,1800,{adjustsChargeId:9201})],[rcpt(7401,'payment','UPI',185000)]);
const B1302=view(7302,1302,'Departed',[line(9211,'room','2026-10-23','Room night',300000,500)],[]);
const VIEWS=Object.fromEntries([A1301,B1301,A1302,B1302].map(v=>[v.folioId,v]));
const PRIMARY={1301:A1301,1302:A1302};
const SUMMARY={1301:[row(7201,1,'guest',['extras']),row(7202,2,'company',['room'],DECCAN)],1302:[row(7301,1,'guest',['extras'],{invoiceNo:'HPE/2627/0201'}),row(7302,2,'company',['room'],DECCAN)]};
const INVOICES={7301:{invoiceId:9301,invoiceNo:'HPE/2627/0201',docType:'TAX_INVOICE',invoiceDate:'2026-10-23',sourceKind:'folio',sourceId:7301,totalPaise:185000,creditNotes:[]}};
const shift={shiftId:41,tillId:3,businessDate:BD,status:'Open',openingFloatPaise:500000,expectedPaise:null,countedPaise:null,approvalId:null,version:'SHFv1'};

export async function register({test,assert,M}){
  const S=await loadSync();
  const srv=fakeServer({
    'GET /me/capabilities':()=>capabilities({grants:[...capabilities().permissions.map(g=>[g.permissionId,'A']),['PERM-INV-002','A']]}),
    'GET /reservations':()=>({businessDate:BD,total:2,page:1,pageSize:500,items:[item(1301),item(1302,{status:'Departed',stayStatus:'Departed',checkedOutDate:BD,arrival:'2026-10-23'})]}),
    'GET /guests':()=>({total:0,page:1,pageSize:500,items:[]}),'GET /guests/credit':()=>[],'GET /groups':()=>[],
    'GET /configuration/requests':()=>({items:[]}),'GET /pos/void-requests':()=>[],'GET /admin/users':()=>({page:1,pageSize:100,total:0,items:[]}),
    'GET /cashier/desk':()=>({businessDate:BD,tills:[{till:{tillId:3,code:'FRONT',name:'Front desk',version:'T1'},active:{shift,submittedBy:null,differenceReason:null,closedBy:null,approval:null},expected:{expectedPaise:500000},lastClosed:null}]}),
    'GET /folios/by-reservation/:id':({params})=>{const id=Number(params.id);return {reservationId:id,stayId:500+id%100,stayVersion:'SV'+id,folio:PRIMARY[id]??null};},
    'GET /folios/by-reservation/:id/summary':({params})=>SUMMARY[Number(params.id)]??[],
    'GET /folios/:id':({params})=>VIEWS[Number(params.id)],
    'GET /invoices/by-source/folio/:id':({params})=>INVOICES[Number(params.id)]??reply(404,{code:'NOT_FOUND',message:'No invoice for this folio.'}),
    'GET /credit-note-requests':()=>[],
    'POST /commands/RequestAdjustment':echo('RequestAdjustment'),'POST /commands/RequestReasonedDiscount':echo('RequestReasonedDiscount'),'POST /commands/RequestCreditNote':echo('RequestCreditNote'),
  });
  const rt=await startRuntime(S,srv,{areas:S.AREAS.filter(a=>a.id!=='channels')});
  const bk=id=>rt.get().state.bookings.find(b=>b.id===id);
  const run=async cmd=>{srv.reset();const r=await rt.run(cmd);return {r,calls:[...srv.calls.filter(c=>c.method==='POST')]};};
  const T='[SF2B-MEALS20-SYNC] ';

  test(T+'read: a discount and a credit line that name a charge carry the link (Line.adjusts) with the folio read, and the cap per line is the same on the screens',()=>{
    const a=bk('1301'),d=a.lines.find(l=>l.id==='9003');if(!d)
    assert.equal(d.adjusts,'9001');assert.equal(d.folio,'A');
    assert.equal(a.lines.find(l=>l.id==='9001').adjusts,undefined);
    assert.equal(M.gstLineRemaining(M.sfView(a,'A'),a.lines.find(l=>l.id==='9001')).net,40000,'cap on the laundry line = 50,000 − 10,000 on the screens too');
    const c=bk('1302');assert.equal(c.lines.find(l=>l.id==='9203').adjusts,'9201');
  });

  test(T+'read: a discount approval that names its charge (target kind charge) carries meta.lineId; a folio-level discount and any other action do not',()=>{
    const base={approvalId:7,action:'discount',targetKind:'charge',targetId:9001,amountPaise:30000,status:'Pending',reason:'Goodwill',requestedBy:3,decidedBy:null,expiresUtc:'2026-10-25T05:00:00Z',resultId:null,version:'v'};
    const a=W.approvalFromServer(base,'1301');
    assert.equal(a.kind,undefined,'still a discount');assert.equal(a.meta.lineId,'9001');
    assert.equal(W.approvalFromServer({...base,targetKind:'folio',targetId:7201},'1301').meta.lineId,undefined);
    assert.equal(W.approvalFromServer({...base,action:'correction'},'1301').meta.lineId,undefined,'a correction names its line as the target, not as lineId');
    const l=W.lineFromServer({...line(9003,'discount',BD,'Discount · Goodwill',-10000,1800),adjustsChargeId:9001});
    assert.equal(l.adjusts,'9001');
    assert.equal(W.lineFromServer(line(9004,'discount',BD,'Discount · folio',-10000,1800)).adjusts,undefined);
  });

  const dsc=await run({type:'DISCOUNT',id:'1301',folio:'A',amount:10000,reason:'Goodwill',lineId:'9002',key:'sd:1'});
  const dscUnnamed=await run({type:'DISCOUNT',id:'1301',folio:'A',amount:5000,reason:'Goodwill',key:'sd:2'});
  test(T+'DISCOUNT {lineId} → RequestAdjustment with lineChargeId on the folio of the named line; no line: the body is exactly today’s',()=>{
    assert.ok(dsc.r.ok,dsc.r.text);
    assert.deepEqual(dsc.calls[0].body,{action:'discount',folioId:7201,targetId:null,amountPaise:10000,reason:'Goodwill',lineChargeId:9002,expectedVersion:'FV7201'});
    assert.deepEqual(dscUnnamed.calls[0].body,{action:'discount',folioId:7201,targetId:null,amountPaise:5000,reason:'Goodwill',expectedVersion:'FV7201'});
  });

  const cat=await run({type:'CAT_DISCOUNT',id:'1301',folio:'A',amount:10000,reasonCode:'GOODWILL',lineId:'9001',key:'sc:1'});
  const catUnnamed=await run({type:'CAT_DISCOUNT',id:'1301',amount:10000,reasonCode:'GOODWILL',key:'sc:2'});
  test(T+'CAT_DISCOUNT {lineId} → RequestReasonedDiscount with lineChargeId on the named line’s folio; without a line on a split stay it goes to the folio of `room` (B, as DISCOUNT does), not folio A',()=>{
    assert.ok(cat.r.ok,cat.r.text);
    assert.deepEqual([cat.calls[0].body.folioId,cat.calls[0].body.lineChargeId,cat.calls[0].body.amountPaise,cat.calls[0].body.reasonCode],[7201,9001,10000,'GOODWILL']);
    assert.deepEqual([catUnnamed.calls[0].body.folioId,catUnnamed.calls[0].body.lineChargeId],[7202,undefined]);
  });

  const cn=await run({type:'CREDIT_NOTE',id:'1302',folio:'A',amount:30000,lines:[{lineId:'9201',amount:10000},{lineId:'9202',amount:20000}],reason:'Service recovery',key:'cn:1'});
  const cnPlain=await run({type:'CREDIT_NOTE',id:'1302',folio:'A',amount:30000,reason:'Service recovery',key:'cn:2'});
  test(T+'CREDIT_NOTE {lines} → RequestCreditNote mode lines, each line named by its folio charge; an amount-only credit note keeps mode amount',()=>{
    assert.ok(cn.r.ok,cn.r.text);
    assert.deepEqual(cn.calls[0].body,{invoiceId:9301,mode:'lines',reason:'Service recovery',lines:[{invoiceLineNo:0,taxablePaise:10000,chargeId:9201},{invoiceLineNo:0,taxablePaise:20000,chargeId:9202}]});
    assert.deepEqual(cnPlain.calls[0].body,{invoiceId:9301,mode:'amount',reason:'Service recovery',amountPaise:30000});
  });
}
