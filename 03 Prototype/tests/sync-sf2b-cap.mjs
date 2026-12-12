// SF2B-CAP (SFQ-2) · production sync of a capped stay: the folio summary carries the company folio's per-night cap (nightCapPaise → capPerNight) and the folio read carries the
// rest line's link to its cap line (nightRestOfChargeId → nightRestOf), so a synced prototype counts nights and ADR once and knows which lines are a pair.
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
// Stay 1401: 3 nights at Rs 3,000; company folio B (cap Rs 2,000 per night, room) holds the cap lines, folio A (guest) the rest lines of Rs 1,000.
const NIGHTS=['2026-10-21','2026-10-22','2026-10-23'];
const A=view(8101,1401,NIGHTS.map((d,i)=>({...line(9810+i,'room',d,'Room night · '+d+' · guest share',100000,500),nightRestOfChargeId:9800+i})));
const B=view(8102,1401,NIGHTS.map((d,i)=>line(9800+i,'room',d,'Room night · '+d+' · company share',200000,500)));
const VIEWS=Object.fromEntries([A,B].map(v=>[v.folioId,v]));
const SUMMARY={1401:[row(8101,1,'guest',[]),row(8102,2,'company',['room'],{payerName:'Deccan Agro Ltd (fictional)',payerGstin:'27AAPFU0939F1ZV',companyId:5,nightCapPaise:200000})]};
export async function register({test,assert,M}){
  const S=await loadSync();
  const srv=fakeServer({
    'GET /me/capabilities':()=>capabilities({grants:[...capabilities().permissions.map(g=>[g.permissionId,'A']),['PERM-INV-002','A']]}),
    'GET /reservations':()=>({businessDate:BD,total:1,page:1,pageSize:500,items:[item(1401)]}),
    'GET /guests':()=>({total:0,page:1,pageSize:500,items:[]}),'GET /guests/credit':()=>[],'GET /groups':()=>[],
    'GET /configuration/requests':()=>({items:[]}),'GET /pos/void-requests':()=>[],'GET /admin/users':()=>({page:1,pageSize:100,total:0,items:[]}),
    'GET /folios/by-reservation/:id':({params})=>({reservationId:Number(params.id),stayId:500+Number(params.id)%100,stayVersion:'SV'+params.id,folio:A}),
    'GET /folios/by-reservation/:id/summary':({params})=>SUMMARY[Number(params.id)]??[],
    'GET /folios/:id':({params})=>VIEWS[Number(params.id)],
    'GET /invoices/by-source/folio/:id':()=>reply(404,{code:'NOT_FOUND',message:'No invoice for this folio.'}),
    'GET /credit-note-requests':()=>[],
  });
  const rt=await startRuntime(S,srv,{areas:S.AREAS.filter(a=>a.id!=='channels')});
  const b=rt.get().state.bookings.find(x=>x.id==='1401');
  const T='[SF2B-CAP-SYNC] ';
  test(T+'read: the company folio keeps its per-night cap; folio A has none',()=>{
    assert.equal(b.folios.find(f=>f.id==='B').capPerNight,200000);
    assert.equal(b.folios.find(f=>f.id==='A').capPerNight,undefined);
    assert.equal(M.sfNightCapFolio(b)?.cap,200000);
  });
  test(T+'read: each rest line points at its cap line (same date), so the pair is recognised and a pair line cannot be moved',()=>{
    const rests=b.lines.filter(l=>l.nightRestOf),caps=b.lines.filter(l=>!l.nightRestOf&&l.kind==='room');
    assert.equal(rests.length,3);assert.equal(caps.length,3);
    for(const r of rests){const c=caps.find(x=>x.id===r.nightRestOf);assert.ok(c,'the cap line exists');assert.equal(c.date,r.date);assert.equal(M.sfPairPartner(b,r).id,c.id);assert.equal(M.sfPairPartner(b,c).id,r.id);assert.ok(M.sfIsPairLine(b,r)&&M.sfIsPairLine(b,c));}
  });
  test(T+'read: a synced stay counts 3 nights (not 6) and keeps 9,000 of room revenue; folio sums reconcile',()=>{
    assert.equal(b.lines.filter(l=>l.kind==='room'&&!l.reversalOf&&!l.nightRestOf).length,3);
    assert.equal(M.totals(b).net,900000);
    assert.equal(M.totals(M.sfView(b,'A')).net+M.totals(M.sfView(b,'B')).net,M.totals(b).net);
    assert.equal(M.sfFolioExposure(rt.get().state,b,'B'),3*(200000+M.gstLineTax(200000,500)));
  });
}
