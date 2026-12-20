// PAP lanes 3-4 · the production sync layer: the paper slice (GET /invoices/paper, /invoices/paper/outages) reaches the screens (audit N2: "Issue invoice" is hidden and the client prechecks fire on a paper stay), and the
// outage / receipt / shift commands map to their server commands. Names prefixed [PAP34-SYNC]. Fictional data; money = integer paise.
import {loadSync,fakeServer,startRuntime,capabilities} from './_sync-harness.mjs';

const BD='2026-10-24';
const item=(id)=>({reservationId:id,publicNo:'HCC-'+id,version:'V'+id,status:'Departed',guestName:'Meera Joshi (fictional)',phone:'+91 90000 11111',roomId:7,roomNo:'105',
  roomTypeId:2,roomType:'Deluxe',arrival:'2026-10-22',departure:BD,adults:1,children:0,source:'Direct',nightlyRatePaise:200000,holdUntil:null,groupBlockId:null,
  restrictionOverride:null,cancelReason:null,notes:null,company:null,guestId:null,registered:true,stayId:500+id%100,stayVersion:'SV'+id,stayStatus:'Departed',checkedInDate:'2026-10-22',
  checkedOutDate:BD,segments:[]});
const line=(chargeId,date)=>({chargeId,kind:'room',serviceDate:date,label:'Room night · '+date,amountPaise:200000,taxBps:500,taxPaise:10000,reversesChargeId:null,reversed:false});
const FOLIO={folioId:7101,reservationId:1301,reservationStatus:'Departed',businessDate:BD,version:'FV7101',lines:[line(9501,'2026-10-22'),line(9502,'2026-10-23')],receipts:[],approvals:[],
  totals:{netPaise:400000,taxPaise:20000,totalPaise:420000,paidPaise:420000,depositPaise:0,companyCreditPaise:0,balancePaise:0}};
const shift={shiftId:41,tillId:3,businessDate:BD,status:'Open',openingFloatPaise:500000,expectedPaise:null,countedPaise:null,approvalId:null,version:'SHFv1'};

export async function register({test,assert}){
  const S=await loadSync();
  const srv=fakeServer({
    'GET /me/capabilities':()=>capabilities({grants:[...capabilities().permissions.map(g=>[g.permissionId,'A']),['PERM-INV-002','A'],['PERM-INV-007','A']]}),
    'GET /reservations':()=>({businessDate:BD,total:1,page:1,pageSize:500,items:[item(1301)]}),
    'GET /guests':()=>({total:0,page:1,pageSize:500,items:[]}),'GET /guests/credit':()=>[],'GET /groups':()=>[],
    'GET /configuration/requests':()=>({items:[]}),'GET /pos/void-requests':()=>[],'GET /admin/users':()=>({page:1,pageSize:100,total:0,items:[]}),
    'GET /cashier/desk':()=>({businessDate:BD,tills:[{till:{tillId:3,code:'FRONT',name:'Front desk',version:'T1'},active:{shift,submittedBy:null,differenceReason:null,closedBy:null,approval:null},expected:{expectedPaise:500000},lastClosed:null}]}),
    'GET /folios/by-reservation/:id':({params})=>({reservationId:Number(params.id),stayId:500+Number(params.id)%100,stayVersion:'SV'+params.id,folio:FOLIO}),
    'GET /folios/by-reservation/:id/summary':()=>[],'GET /folios/:id':()=>FOLIO,'GET /invoices/by-source/folio/:id':()=>({status:404}),'GET /credit-note-requests':()=>[],
    'GET /invoices/paper':()=>[{reservationId:1301,folioId:7101,status:'Needed',invoiceNo:null,paperDate:null,totalPaise:null,overBand:false}],
    'GET /invoices/paper/outages':()=>[{outageId:4,serial:1,startDate:BD,startTime:'22:10',cause:'Server stopped',firstInvoiceNo:'HPE/2627/M0012',firstReceiptNo:'R-0021',firstGrcNo:null,declaredBy:2,status:'Restored',
      restoredDate:BD,restoredTime:'16:00',restoreNote:null,closeReason:null,closedBy:null,countersignedBy:null,days:[{date:BD,invoiceCount:1,invoiceTotalPaise:420000,collectionsPaise:420000}],gaps:['HPE/2627/M0013'],blockers:['Paper number HPE/2627/M0013 is neither entered nor marked cancelled']}],
    'POST /commands/OpenPaperOutage':()=>({outageId:5,status:'Open'}),'POST /commands/RestorePaperOutage':()=>({outageId:4,status:'Restored'}),'POST /commands/RecordPaperOutageDay':()=>({outageId:4,status:'Restored'}),
    'POST /commands/ClosePaperOutage':()=>({outageId:4,status:'Closed'}),'POST /commands/CountersignPaperOutage':()=>({outageId:4,status:'Closed'}),
    'POST /commands/RecordPaperReceipt':({body})=>({receiptId:88,no:body.no,date:body.date,amountPaise:body.amountPaise}),'POST /commands/EnterPaperShift':()=>({shiftId:9,expectedPaise:500000,differencePaise:0}),
  });
  const rt=await startRuntime(S,srv,{areas:S.AREAS.filter(a=>a.id!=='channels')});
  const T='[PAP34-SYNC] ';
  const run=async cmd=>{srv.reset();const r=await rt.run(cmd);return {r,calls:[...srv.calls.filter(c=>c.method==='POST')]};};
  const cmdOf=type=>S.AREAS.flatMap(a=>a.commands).find(c=>c.type===type);
  const open=await run({type:'PAPER_OUTAGE_OPEN',startDate:BD,startTime:'22:10',cause:'Server stopped',firstInvoiceNo:'HPE/2627/M0012',firstReceiptNo:'R-0021',key:'p34:o'});
  const restore=await run({type:'PAPER_OUTAGE_RESTORE',id:'4',restoredDate:BD,restoredTime:'16:00',note:'restarted',key:'p34:r'});
  const day=await run({type:'PAPER_OUTAGE_DAY',id:'4',date:BD,invoiceCount:1,invoiceTotal:420000,collections:420000,key:'p34:d'});
  const close=await run({type:'PAPER_OUTAGE_CLOSE',id:'4',reason:'the paper summary was added up wrongly',key:'p34:c'});
  const sign=await run({type:'PAPER_OUTAGE_COUNTERSIGN',id:'4',key:'p34:s'});
  const rcpt=await run({type:'PAPER_RECEIPT_ENTER',id:'1301',no:' r-0021 ',date:BD,amount:200000,method:'UPI',reference:'UPI-REF-77',key:'p34:rc'});
  const badRcpt=await run({type:'PAPER_RECEIPT_ENTER',id:'1301',no:'21',date:BD,amount:1,method:'UPI',key:'p34:rb'});
  const shiftR=await run({type:'PAPER_SHIFT_ENTER',date:BD,shift:'Morning',from:'06:00',to:'14:00',cashier:'Desk cashier (fictional)',opening:500000,handover:220000,counted:500000,receiptNos:['r-0034'],paidOuts:[{no:'PO-0005',purpose:'taxi fare',amount:20000}],key:'p34:sh'});
  const st=rt.get().state;

  test(T+'audit N2: the paper slice reaches the state: per-stay status by booking id, outages with days, gaps and blockers',()=>{
    assert.deepEqual(st.paperX.stays['1301'],{status:'Needed',overBand:false});
    const o=st.paperX.outages[0];
    assert.deepEqual([o.id,o.serial,o.status,o.firstInvoiceNo,o.restoredDate,o.days],['4',1,'Restored','HPE/2627/M0012',BD,[{date:BD,invoiceCount:1,invoiceTotal:420000,collections:420000}]]);
  });
  test(T+'audit N2: INVOICE_ISSUE and CREDIT_NOTE are refused by the client on a stay the server reports as paper (before any request); the Issue invoice button reads the same state',()=>{
    const me={permIds:['PERM-INV-002']};
    assert.match(cmdOf('INVOICE_ISSUE').precheck({type:'INVOICE_ISSUE',id:'1301'},st,me),/billed on paper|paper invoice/i);
    assert.match(cmdOf('CREDIT_NOTE').precheck({type:'CREDIT_NOTE',id:'1301',amount:1000,reason:'goodwill'},st,me),/billed on paper/);
    assert.equal(st.paperX.stays['1301'].status,'Needed');
  });
  test(T+'outage commands send their server commands with the right bodies',()=>{
    assert.deepEqual([open.calls[0].path,open.calls[0].body],['/commands/OpenPaperOutage',{startDate:BD,startTime:'22:10',cause:'Server stopped',firstInvoiceNo:'HPE/2627/M0012',firstReceiptNo:'R-0021',firstGrcNo:null}]);
    assert.deepEqual([restore.calls[0].path,restore.calls[0].body],['/commands/RestorePaperOutage',{outageId:4,restoredDate:BD,restoredTime:'16:00',note:'restarted'}]);
    assert.deepEqual([day.calls[0].path,day.calls[0].body],['/commands/RecordPaperOutageDay',{outageId:4,date:BD,invoiceCount:1,invoiceTotalPaise:420000,collectionsPaise:420000}]);
    assert.deepEqual([close.calls[0].path,close.calls[0].body],['/commands/ClosePaperOutage',{outageId:4,reason:'the paper summary was added up wrongly'}]);
    assert.deepEqual([sign.calls[0].path,sign.calls[0].body],['/commands/CountersignPaperOutage',{outageId:4}]);
  });
  test(T+'a paper receipt and a paper shift send RecordPaperReceipt / EnterPaperShift; a bad receipt number is refused before any request',()=>{
    assert.deepEqual([rcpt.calls[0].path,rcpt.calls[0].body],['/commands/RecordPaperReceipt',{folioId:7101,no:'R-0021',date:BD,amountPaise:200000,tender:'UPI',reference:'UPI-REF-77',kind:'payment'}]);
    assert.equal(badRcpt.r.reason,'precheck');assert.equal(badRcpt.calls.length,0);assert.match(badRcpt.r.text,/R- and four to six digits/);
    assert.deepEqual([shiftR.calls[0].path,shiftR.calls[0].body],['/commands/EnterPaperShift',{date:BD,shift:'Morning',from:'06:00',to:'14:00',cashier:'Desk cashier (fictional)',openingPaise:500000,handoverPaise:220000,countedPaise:500000,
      receiptNos:['R-0034'],paidOuts:[{no:'PO-0005',purpose:'taxi fare',amountPaise:20000}],differenceReason:null}]);
  });
}
