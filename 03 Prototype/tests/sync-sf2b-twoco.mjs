// SF2B-TWOCO (SFQ-14) · production sync of a stay with two company folios: the read keeps each company on its own folio (payer, GSTIN, company id), the commands
// send company credit per named folio (two company folios without a named folio are refused before any request, in the prototype's words), the same company
// twice is refused before any request (prototype words), and CHECKOUT passes both folios' approvals.
import {loadSync,fakeServer,startRuntime,capabilities,reply} from './_sync-harness.mjs';

const BD='2026-10-24';
const item=(id,over={})=>({reservationId:id,publicNo:'HCC-'+id,version:'V'+id,status:'InHouse',guestName:'Guest '+id,phone:'+91 90000 11111',roomId:7,roomNo:'105',
  roomTypeId:2,roomType:'Deluxe',arrival:'2026-10-21',departure:BD,adults:2,children:0,source:'Corporate',nightlyRatePaise:300000,holdUntil:null,groupBlockId:null,
  restrictionOverride:null,cancelReason:null,notes:null,company:null,guestId:null,registered:true,stayId:500+id%100,stayVersion:'SV'+id,stayStatus:'InHouse',checkedInDate:'2026-10-21',
  checkedOutDate:null,segments:[],...over});
const line=(chargeId,kind,date,label,amountPaise,taxBps)=>({chargeId,kind,serviceDate:date,label,amountPaise,taxBps,taxPaise:Math.round(amountPaise*taxBps/10000),reversesChargeId:null,reversed:false});
function view(folioId,reservationId,lines,approvals=[]){
  const net=lines.reduce((a,l)=>a+l.amountPaise,0),tax=lines.reduce((a,l)=>a+l.taxPaise,0);
  return {folioId,reservationId,reservationStatus:'InHouse',businessDate:BD,version:'FV'+folioId,lines,receipts:[],approvals,
    totals:{netPaise:net,taxPaise:tax,totalPaise:net+tax,paidPaise:0,depositPaise:0,companyCreditPaise:0,balancePaise:net+tax}};
}
const row=(folioId,seq,payerKind,routes,over={})=>({folioId,seq,letter:'ABCD'[seq-1],payerKind,payerName:null,payerGstin:null,companyId:null,customerKey:null,routes,
  netPaise:0,taxPaise:0,totalPaise:0,paidPaise:0,depositPaise:0,balancePaise:0,invoiceNo:null,removed:false,...over});
const DECCAN={payerName:'Deccan Agro Ltd (fictional)',payerGstin:'27AAPFU0939F1ZV',companyId:5};
const MARATH={payerName:'Marathwada Steels Ltd (fictional)',payerGstin:'27AABCM4521K1ZI',companyId:6};
const approval=(approvalId,amountPaise,who)=>({approvalId,action:'credit',targetKind:'folio',targetId:0,amountPaise,status:'Approved',reason:'Company credit · '+who,requestedBy:3,decidedBy:1,
  expiresUtc:'2026-10-25T04:30:00.000Z',resultId:null,version:'AV'+approvalId});
// Stay 1301: A guest (laundry), B Deccan (3 nights @5 %), C Marathwada (food) — each company folio has its own approved company credit.
const A=view(7101,1301,[line(9501,'service',BD,'Laundry',50000,1800)]);
const B=view(7102,1301,['2026-10-21','2026-10-22','2026-10-23'].map((d,i)=>line(9601+i,'room',d,'Room night · '+d,300000,500)),[approval(901,945000,'Deccan')]);
const C=view(7103,1301,[line(9701,'service',BD,'Room service food',120000,500)],[approval(902,126000,'Marathwada')]);
const VIEWS=Object.fromEntries([A,B,C].map(v=>[v.folioId,v]));
const SUMMARY={1301:[row(7101,1,'guest',[]),row(7102,2,'company',['room'],DECCAN),row(7103,3,'company',['extras'],MARATH)]};
const shift={shiftId:41,tillId:3,businessDate:BD,status:'Open',openingFloatPaise:500000,expectedPaise:null,countedPaise:null,approvalId:null,version:'SHFv1'};
const echo=name=>({body})=>({name,echo:body,folioVersion:'X'});

export async function register({test,assert,M}){
  const S=await loadSync();
  const srv=fakeServer({
    'GET /me/capabilities':()=>capabilities({grants:[...capabilities().permissions.map(g=>[g.permissionId,'A']),['PERM-INV-002','A']]}),
    'GET /reservations':()=>({businessDate:BD,total:1,page:1,pageSize:500,items:[item(1301)]}),
    'GET /guests':()=>({total:0,page:1,pageSize:500,items:[]}),'GET /guests/credit':()=>[],'GET /groups':()=>[],
    'GET /configuration/requests':()=>({items:[]}),'GET /pos/void-requests':()=>[],'GET /admin/users':()=>({page:1,pageSize:100,total:0,items:[]}),
    'GET /cashier/desk':()=>({businessDate:BD,tills:[{till:{tillId:3,code:'FRONT',name:'Front desk',version:'T1'},active:{shift,submittedBy:null,differenceReason:null,closedBy:null,approval:null},expected:{expectedPaise:500000},lastClosed:null}]}),
    'GET /folios/by-reservation/:id':({params})=>({reservationId:Number(params.id),stayId:500+Number(params.id)%100,stayVersion:'SV'+params.id,folio:A}),
    'GET /folios/by-reservation/:id/summary':({params})=>SUMMARY[Number(params.id)]??[],
    'GET /folios/:id':({params})=>VIEWS[Number(params.id)],
    'GET /invoices/by-source/folio/:id':()=>reply(404,{code:'NOT_FOUND',message:'No invoice for this folio.'}),
    'GET /credit-note-requests':()=>[],
    'POST /commands/OpenFolio':({body})=>({reservationId:body.reservationId,folioId:7999,seq:4,letter:'D',payerKind:body.payerKind,routes:body.routes,removed:false}),
    'POST /commands/RequestAdjustment':echo('RequestAdjustment'),
    'POST /commands/CheckoutStay':({body})=>({stayId:body.stayId,reservationId:1301,roomId:7,roomNo:'105',roomHk:'Dirty',businessDate:BD,outboxId:1,stayVersion:'SV2',invoiceNos:['HPE/2627/0201','HPE/2627/0202','HPE/2627/0203']}),
  });
  const rt=await startRuntime(S,srv,{areas:S.AREAS.filter(a=>a.id!=='channels')});
  const b=rt.get().state.bookings.find(x=>x.id==='1301');
  const T='[SF2B-TWOCO-SYNC] ';
  test(T+'read: two company folios keep their own company (id, name, GSTIN) and routes; the stay is the sum of the three folios to the paisa',()=>{
    assert.deepEqual(b.folios.map(f=>[f.id,f.payer.kind,f.payer.name,f.payer.ref??null,f.payer.gstin??null,f.routes]),[
      ['A','guest','Guest 1301',null,null,[]],['B','company','Deccan Agro Ltd (fictional)','5','27AAPFU0939F1ZV',['room']],['C','company','Marathwada Steels Ltd (fictional)','6','27AABCM4521K1ZI',['extras']]]);
    assert.deepEqual(M.sfCompanyFolios(b).map(f=>f.id),['B','C']);
    const t=f=>M.totals(M.sfView(b,f)).total;
    assert.equal(t('A')+t('B')+t('C'),M.totals(b).total);
    assert.equal(M.sfView(b,'C').company.gstin,'27AABCM4521K1ZI','the invoice party of folio C is Marathwada, B2B');
    assert.equal(M.sfView(b,'B').company.gstin,'27AAPFU0939F1ZV');
  });
  const run=async cmd=>{srv.reset();const r=await rt.run(cmd);return {r,calls:[...srv.calls.filter(c=>c.method==='POST')]};};
  const ccB=await run({type:'COMPANY_CREDIT_REQUEST',id:'1301',folio:'B',key:'cc:b'});
  const ccC=await run({type:'COMPANY_CREDIT_REQUEST',id:'1301',folio:'C',key:'cc:c'});
  const ccNone=await run({type:'COMPANY_CREDIT_REQUEST',id:'1301',key:'cc:none'});
  const ccA=await run({type:'COMPANY_CREDIT_REQUEST',id:'1301',folio:'A',key:'cc:a'});
  test(T+'COMPANY_CREDIT_REQUEST names its company folio: each request carries that folio\'s id, balance and company; two company folios without a named folio are refused before any request (prototype words); folio A refused',()=>{
    assert.deepEqual(ccB.calls[0].body,{action:'credit',folioId:7102,targetId:null,amountPaise:945000,reason:'Company credit · Deccan Agro Ltd (fictional)',expectedVersion:'FV7102'});
    assert.deepEqual(ccC.calls[0].body,{action:'credit',folioId:7103,targetId:null,amountPaise:126000,reason:'Company credit · Marathwada Steels Ltd (fictional)',expectedVersion:'FV7103'});
    assert.equal(ccNone.r.reason,'precheck');assert.match(ccNone.r.text,/This stay has 2 company folios \(B, C\): name the folio that asks for company credit\./);assert.equal(ccNone.calls.length,0);
    assert.equal(ccA.r.reason,'precheck');assert.match(ccA.r.text,/company folio only/);assert.equal(ccA.calls.length,0);
  });
  const twice=await run({type:'SF_FOLIO_OPEN',id:'1301',payer:{kind:'company',ref:'5'},routes:[],key:'sf:twice'});
  test(T+'SF_FOLIO_OPEN of the same company twice is refused before any request, in the prototype\'s words (the server answers SF_COMPANY_TWICE)',()=>{
    assert.equal(twice.r.reason,'precheck');assert.match(twice.r.text,/already pays folio B of this stay\. A company holds one folio per stay\./);assert.equal(twice.calls.length,0);
  });
  const co=await run({type:'CHECKOUT',id:'1301',key:'co:1'});
  test(T+'CHECKOUT passes the approvals of BOTH company folios (creditApprovalIds) and numbers nothing on the client',()=>{
    assert.deepEqual(co.calls.map(c=>c.path),['/commands/CheckoutStay']);
    assert.deepEqual(co.calls[0].body,{stayId:501,creditApprovalIds:[901,902],desk:true,expectedVersion:'SV1301'});
    assert.ok(co.r.ok,co.r.text);
  });
}
