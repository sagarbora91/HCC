// PAP lanes 1-2 · paper bills re-entry in the production sync layer: PAPER_INVOICE_ENTER / CONFIRM / REJECT, PAPER_BOOK_RECORD and PAPER_NO_CANCEL map to the server commands (EnterPaperInvoice,
// ConfirmPaperInvoice, RejectPaperInvoice, RecordPaperBook, CancelPaperNumber); CHECKOUT {paper} checks out and enters the paper invoice, CHECKOUT {paperNeeded} marks the stay as waiting for it —
// neither ever calls IssueInvoice (a paper stay never gets a system number). Names prefixed [PAP-SYNC]. Fictional data; money = integer paise.
import {loadSync,fakeServer,startRuntime,capabilities} from './_sync-harness.mjs';

const BD='2026-10-24';
const item=(id)=>({reservationId:id,publicNo:'HCC-'+id,version:'V'+id,status:'InHouse',guestName:'Meera Joshi (fictional)',phone:'+91 90000 11111',roomId:7,roomNo:'105',
  roomTypeId:2,roomType:'Deluxe',arrival:'2026-10-22',departure:BD,adults:1,children:0,source:'Direct',nightlyRatePaise:200000,holdUntil:null,groupBlockId:null,
  restrictionOverride:null,cancelReason:null,notes:null,company:null,guestId:null,registered:true,stayId:500+id%100,stayVersion:'SV'+id,stayStatus:'InHouse',checkedInDate:'2026-10-22',
  checkedOutDate:null,segments:[],...{}});
const line=(chargeId,date)=>({chargeId,kind:'room',serviceDate:date,label:'Room night · '+date,amountPaise:200000,taxBps:500,taxPaise:10000,reversesChargeId:null,reversed:false});
const FOLIO={folioId:7101,reservationId:1301,reservationStatus:'InHouse',businessDate:BD,version:'FV7101',lines:[line(9501,'2026-10-22'),line(9502,'2026-10-23')],receipts:[],approvals:[],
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
    'GET /folios/by-reservation/:id/summary':()=>[],
    'GET /folios/:id':()=>FOLIO,
    'GET /invoices/by-source/folio/:id':()=>({status:404}),
    'GET /credit-note-requests':()=>[],
    'POST /commands/CheckoutStay':({body})=>({stayId:body.stayId,reservationId:1301,roomId:7,roomNo:'105',roomHk:'Dirty',businessDate:BD,outboxId:1,stayVersion:'SV2',invoiceNos:[]}),
    'POST /commands/EnterPaperInvoice':({body})=>({outcome:'Pending',invoiceNo:body.no,invoiceId:null,overBand:false,totalPaise:body.totalPaise}),
    'POST /commands/MarkPaperInvoiceNeeded':()=>({outcome:'Needed'}),
    'POST /commands/ConfirmPaperInvoice':()=>({outcome:'Confirmed',invoiceNo:'HPE/2627/M0012',invoiceId:77,overBand:false,totalPaise:420000}),
    'POST /commands/RejectPaperInvoice':()=>({outcome:'Rejected'}),
    'POST /commands/RecordPaperBook':()=>({outcome:'Recorded'}),
    'POST /commands/CancelPaperNumber':()=>({outcome:'Cancelled'}),
    'POST /commands/UncancelPaperNumber':()=>({outcome:'Restored'}),
    'POST /commands/ReleasePaperStay':()=>({outcome:'Released'}),
    'POST /commands/IssueInvoice':()=>({invoiceId:1,invoiceNo:'SHOULD-NOT-BE-CALLED',docType:'INV',invoiceDate:BD,totalPaise:420000,created:true}),
  });
  const rt=await startRuntime(S,srv,{areas:S.AREAS.filter(a=>a.id!=='channels')});
  const T='[PAP-SYNC] ';
  const run=async cmd=>{srv.reset();const r=await rt.run(cmd);return {r,calls:[...srv.calls.filter(c=>c.method==='POST')]};};
  const PAPER={no:'HPE/2627/M0012',date:BD,time:'14:05',copy:'Original',recipient:{type:'B2C',name:'Meera Joshi (fictional)'},
    lines:[{desc:'Room accommodation, 2 nights',sac:'996311',qty:2,bps:500,gross:420000,taxable:400000,cgst:10000,sgst:10000}],roundOff:0,total:420000};
  const BODY={folioId:7101,no:'HPE/2627/M0012',date:BD,time:'14:05',copy:'Original',recipient:{type:'B2C',name:'Meera Joshi (fictional)',gstin:null,address:null},
    lines:[{desc:'Room accommodation, 2 nights',sac:'996311',qty:2,bps:500,grossPaise:420000,taxablePaise:400000,cgstPaise:10000,sgstPaise:10000}],roundOffPaise:0,totalPaise:420000,varianceReason:null};

  // the runs are sequential (they share the fake server's call log); the tests below only read what each run did
  const enter=await run({type:'PAPER_INVOICE_ENTER',id:'1301',paper:PAPER,key:'pap:enter'});
  const noNo=await run({type:'PAPER_INVOICE_ENTER',id:'1301',paper:{...PAPER,no:''},key:'pap:e1'});
  const noLines=await run({type:'PAPER_INVOICE_ENTER',id:'1301',paper:{...PAPER,lines:[]},key:'pap:e2'});
  const nineLines=await run({type:'PAPER_INVOICE_ENTER',id:'1301',paper:{...PAPER,lines:Array(9).fill(PAPER.lines[0])},key:'pap:e3'});
  const conf=await run({type:'PAPER_INVOICE_CONFIRM',id:'1301',key:'pap:c'});
  const rej=await run({type:'PAPER_INVOICE_REJECT',id:'1301',reason:'number misread from the carbon copy',key:'pap:j'});
  const rejShort=await run({type:'PAPER_INVOICE_REJECT',id:'1301',reason:'short',key:'pap:jb'});
  const book=await run({type:'PAPER_BOOK_RECORD',from:1,to:50,issuedTo:'night desk',key:'pap:b'});
  const cancel=await run({type:'PAPER_NO_CANCEL',no:'HPE/2627/M0013',reason:'form torn while writing',key:'pap:n'});
  const coPaper=await run({type:'CHECKOUT',id:'1301',paper:PAPER,key:'pap:co1'});
  const coNeeded=await run({type:'CHECKOUT',id:'1301',paperNeeded:true,key:'pap:co2'});
  const coPlain=await run({type:'CHECKOUT',id:'1301',key:'pap:co3'});

  test(T+'every paper command has a mapper (one mapper per type)',()=>{
    for(const t of ['PAPER_INVOICE_ENTER','PAPER_INVOICE_CONFIRM','PAPER_INVOICE_REJECT','PAPER_BOOK_RECORD','PAPER_NO_CANCEL'])
      assert.equal(S.AREAS.flatMap(a=>a.commands).filter(c=>c.type===t).length,1,t);
  });
  test(T+'PAPER_INVOICE_ENTER sends EnterPaperInvoice with the folio, the number as typed, the paper date, the lines in paise and the written total',()=>{
    assert.deepEqual(enter.calls.map(c=>c.path),['/commands/EnterPaperInvoice']);assert.deepEqual(enter.calls[0].body,BODY);assert.ok(enter.r.ok,enter.r.text);
  });
  test(T+'PAPER_INVOICE_ENTER refuses an empty number and 0 or 9 lines before any request, in the prototype\'s words',()=>{
    for(const x of [noNo,noLines,nineLines]){assert.equal(x.r.reason,'precheck');assert.equal(x.calls.length,0);}
    assert.match(noNo.r.text,/hotel prefix/);assert.match(noLines.r.text,/one to eight invoice lines/);
  });
  test(T+'CONFIRM, REJECT, RecordPaperBook and CancelPaperNumber send their bodies; a short reason is refused before any request',()=>{
    assert.deepEqual([conf.calls[0].path,conf.calls[0].body],['/commands/ConfirmPaperInvoice',{folioId:7101}]);
    assert.deepEqual([rej.calls[0].path,rej.calls[0].body],['/commands/RejectPaperInvoice',{folioId:7101,reason:'number misread from the carbon copy'}]);
    assert.equal(rejShort.r.reason,'precheck');assert.equal(rejShort.calls.length,0);
    assert.deepEqual([book.calls[0].path,book.calls[0].body],['/commands/RecordPaperBook',{from:1,to:50,issuedTo:'night desk',date:null}]);
    assert.deepEqual([cancel.calls[0].path,cancel.calls[0].body],['/commands/CancelPaperNumber',{no:'HPE/2627/M0013',reason:'form torn while writing',date:null}]);
  });
  test(T+'CHECKOUT {paper} checks out and enters the paper invoice; CHECKOUT {paperNeeded} marks the stay as waiting; neither calls IssueInvoice',()=>{
    // FIX1 2: the server marks the stay "needs a paper invoice" inside CheckoutStay (paperBill:true), so a refused entry afterwards leaves it marked; the mapper sends no separate mark
    assert.deepEqual(coPaper.calls.map(c=>c.path),['/commands/CheckoutStay','/commands/EnterPaperInvoice']);assert.equal(coPaper.calls[0].body.paperBill,true);assert.deepEqual(coPaper.calls[1].body,BODY);assert.ok(coPaper.r.ok,coPaper.r.text);
    assert.deepEqual(coNeeded.calls.map(c=>c.path),['/commands/CheckoutStay']);assert.equal(coNeeded.calls[0].body.paperBill,true);
    assert.equal(coPlain.calls[0].body.paperBill,undefined,'an ordinary checkout does not carry the flag');
    assert.deepEqual(coPlain.calls.map(c=>c.path),['/commands/CheckoutStay','/commands/IssueInvoice'],'an ordinary checkout still issues the system invoice, as before');
  });

  // FIX1 1 / 3 / 4 / 7: prechecks and the two new commands
  const cmdOf=type=>S.AREAS.flatMap(a=>a.commands).find(c=>c.type===type);
  const base=rt.get().state,me={permIds:['PERM-INV-002','PERM-INV-007']};
  const stayWith=over=>({...base,bookings:base.bookings.map(b=>b.id==='1301'?{...b,...over}:b)});
  const un=await run({type:'PAPER_NO_UNCANCEL',no:'HPE/2627/M0013',reason:'cancelled the wrong number by mistake',key:'pap:u'});
  const rel=await run({type:'PAPER_STAY_RELEASE',id:'1301',reason:'not a paper bill, ordinary system invoice',key:'pap:r'});
  test(T+'FIX1 1: INVOICE_ISSUE is refused before any request on a stay that is Needed / Pending / Confirmed as a paper bill (the server refuses too)',()=>{
    const pre=over=>cmdOf('INVOICE_ISSUE').precheck({type:'INVOICE_ISSUE',id:'1301'},stayWith({status:'Departed',...over}),me);
    assert.match(pre({paperInvoiceNeeded:BD}),/waiting for its paper invoice|no system number|needs its invoice/i);
    assert.ok(pre({paperInvoice:{no:'X',status:'Pending'}}));assert.ok(pre({paperInvoice:{no:'X',status:'Confirmed'},invoiceNo:'X'}));
  });
  test(T+'FIX1 3: CHECKOUT {paper} / {paperNeeded} on a split stay is refused before any request, in the prototype\'s words',()=>{
    const folio=(id,kind)=>({id,payer:{kind,name:'Payer '+id},routes:[],invoiceNo:undefined});
    const st=stayWith({folios:[folio('A','guest'),folio('B','company')]});
    for(const cmd of [{type:'CHECKOUT',id:'1301',paper:PAPER},{type:'CHECKOUT',id:'1301',paperNeeded:true}])assert.match(cmdOf('CHECKOUT').precheck(cmd,st,me),/more than one folio/);
    assert.equal(cmdOf('CHECKOUT').precheck({type:'CHECKOUT',id:'1301',paper:PAPER},base,me),undefined,'a single-folio stay is fine');
  });
  test(T+'FIX1 7: CREDIT_NOTE on a paper stay is refused before any request',()=>{
    const r=cmdOf('CREDIT_NOTE').precheck({type:'CREDIT_NOTE',id:'1301',amount:1000,reason:'goodwill'},stayWith({status:'Departed',paperInvoice:{no:'X',status:'Confirmed'}}),me);
    assert.match(r,/billed on paper/);
  });
  test(T+'FIX1 4: PAPER_NO_UNCANCEL and PAPER_STAY_RELEASE send UncancelPaperNumber and ReleasePaperStay',()=>{
    assert.deepEqual([un.calls[0].path,un.calls[0].body],['/commands/UncancelPaperNumber',{no:'HPE/2627/M0013',reason:'cancelled the wrong number by mistake'}]);
    assert.deepEqual([rel.calls[0].path,rel.calls[0].body],['/commands/ReleasePaperStay',{folioId:7101,reason:'not a paper bill, ordinary system invoice'}]);
  });
}
