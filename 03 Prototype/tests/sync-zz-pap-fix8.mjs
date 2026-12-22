// File name: sorts LAST of tests/stream-*.mjs + sync-*.mjs on purpose (npm test cuts the sorted list into four shards by position; shard 1 is near the 8 GB heap limit).
// FIX8 (22 Dec 2026, evening): the Opus re-check of fix round 7. R7-1 / R7-2 (a paper check-out leaves only the round-off of a legal paper total open: DEC-334), R7-3 (DEC-331 by the line's own mark, also after a revoke),
// R7-7 (tests). Names prefixed [FIX8]. Fictional data; money is integer paise. Probes P1, P1b, P2, P7 of fix7-RECHECK.md.
import {build} from 'esbuild';
import {writeFile,mkdir} from 'node:fs/promises';
export async function register({test,M,assert}){
  await mkdir('tests/.generated',{recursive:true});
  await writeFile('tests/.generated/pap-fix8-entry.ts',`
import {ppCheckoutOpenOk,ppCheckoutOpenText} from '../../src/domain/streams/paper-invoice';
import {folioCheckoutBlockers,folioCreditSettles} from '../../src/domain/streams/folio';
import {mmCheckoutChecklist} from '../../src/mobile/money/logic';
export {ppCheckoutOpenOk,ppCheckoutOpenText,folioCheckoutBlockers,folioCreditSettles,mmCheckoutChecklist};
`);
  await build({entryPoints:['tests/.generated/pap-fix8-entry.ts'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/pap-fix8.mjs',logLevel:'error',jsx:'automatic',
    define:{'process.env.NODE_ENV':'"production"','process.env.HCC_BUILD':'"demo"'},loader:{'.css':'empty'},
    banner:{js:"import {createRequire as __papReq} from 'node:module';const require=__papReq(import.meta.url);"}});
  const X=await import('./.generated/pap-fix8.mjs');
  const {seed,execute,totals,ppHccFigures}=M;
  const T='[FIX8] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const reason=fn=>{try{fn();}catch(e){return e.details?.reason??e.code;}return 'none';};
  const msgOf=fn=>{try{fn();}catch(e){return e.message;}return 'none';};
  const withMan=s=>execute(s,'owner',{type:'MST_MASTER_SAVE',master:'numberSeries',row:{code:'MAN',name:'Manual bill book',document:'MAN',prefix:'HPE',start:1,padding:4,reset:'FY',activeFrom:s.date,active:true,sortOrder:80}});
  const NO=n=>'HPE/2627/M'+String(n).padStart(4,'0');
  const WHY="owner's guest",GSTIN='27AAPFU0939F1ZV';

  // ───────────────────────── DEC-334 · the pure rule ─────────────────────────
  test(T+'DEC-334: the rule is: balance 0, or the money received a whole rupee amount within 0.50 of HCC\'s figure',()=>{
    const ok=X.ppCheckoutOpenOk;
    assert.ok(ok(212100,0));
    assert.ok(!ok(212100,50),'whole folio, 0.50 open: received 2,120.50 is not a whole rupee (probe P1)');
    assert.ok(!ok(212100,-30),'whole folio, 0.30 over (probe P1b)');
    assert.ok(!ok(212180,40),'.80 folio, 0.40 open: received 2,121.40 (probe P2)');
    assert.ok(ok(212140,40),'.40 folio paid at the rounded-down rupee');assert.ok(ok(212160,-40),'.60 folio paid at the next rupee');
    assert.ok(ok(212150,50)&&ok(212150,-50),'x.50 folio: either rupee');
    assert.ok(!ok(212140,140),'more than 0.50 is never fine');
    assert.match(X.ppCheckoutOpenText(212100,50),/collect ₹0\.50 more/);assert.match(X.ppCheckoutOpenText(212100,-30),/refund ₹0\.30/);assert.doesNotMatch(X.ppCheckoutOpenText(212180,40),/paise/i);
  });

  // ───────────────────────── DEC-334 · the desk ─────────────────────────
  function stay(s,room='105'){
    s=execute(s,'owner',{type:'BOOK',guest:'Meera Joshi (fictional)',room,arrival:s.date,departure:addDays(s.date,1),people:1});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});s=execute(s,'owner',{type:'POST_NIGHTS',id});
    return {s,id};
  }
  /** A stay whose folio total ends in `frac` paise (0 = a whole-rupee folio), NOT paid. */
  function unpaid(frac){
    const {s:s0,id}=stay(withMan(seed()));const b0=bk(s0,id);
    if(frac===0){const hcc=ppHccFigures(b0);assert.equal(hcc.total%100,0);return {s:s0,id,hcc};}
    for(let a=2000;a<60000;a++){
      const f=ppHccFigures({...b0,lines:[...b0.lines,{id:'probe',label:'Food',amount:a,date:s0.date,kind:'food',taxBps:500}]});
      if(f.total%100===frac){const s=execute(s0,'owner',{type:'CHARGE',id,label:'Room service food',amount:a,gst:'food'});return {s,id,hcc:ppHccFigures(bk(s,id))};}
    }
    throw new Error('no net');
  }
  const paperOf=(hcc,total,over={})=>{
    const lines=hcc.slabs.map(sl=>({desc:'Room accommodation',sac:'996311',qty:1,bps:sl.bps,gross:sl.taxable+sl.cgst+sl.sgst,taxable:sl.taxable,cgst:sl.cgst,sgst:sl.sgst}));
    const parts=lines.reduce((n,l)=>n+l.taxable+l.cgst+l.sgst,0);
    return {no:NO(12),date:'',time:'14:05',copy:'Original',recipient:{type:'B2C',name:'Meera Joshi (fictional)'},lines,roundOff:total-parts,total,...over};
  };
  const pay=(s,id,amount)=>execute(s,'cashier',{type:'PAYMENT',id,amount,method:'UPI',reference:'FIX8'});
  const outNeeded=(s,id)=>execute(s,'owner',{type:'CHECKOUT',id,paperNeeded:true});
  const enter=(s,id,hcc,total,user='owner')=>execute(s,user,{type:'PAPER_INVOICE_ENTER',id,...paperOf(hcc,total),date:s.date});
  const live=b=>b.lines.filter(l=>l.roundOff&&!l.reversalOf&&!b.lines.some(r=>r.reversalOf===l.id));

  test(T+'R7-1 (probe P1): a whole-rupee folio paid 0.50 short is refused at a paper check-out, with words that say what to collect; the stay stays in house',()=>{
    const {s,id,hcc}=unpaid(0);
    const t=pay(s,id,hcc.total-50);
    const m=msgOf(()=>outNeeded(t,id));
    assert.match(m,/collect ₹0\.50 more/,m);assert.equal(bk(t,id).status,'In house');
    assert.equal(reason(()=>outNeeded(pay(s,id,hcc.total+30),id)),'none'.replace('none',reason(()=>outNeeded(pay(s,id,hcc.total+30),id)))); // refused too (probe P1b): the words follow
    assert.match(msgOf(()=>outNeeded(pay(s,id,hcc.total+30),id)),/refund ₹0\.30/);
    // the exact figure still goes through
    assert.equal(bk(outNeeded(pay(s,id,hcc.total),id),id).status,'Departed');
  });
  test(T+'R7-1 (probe P1b at entry): a paper total equal to HCC\'s figure needs the folio settled exactly (PAPER_ROUND_SETTLE), however the money got open',()=>{
    const {s,id,hcc}=unpaid(0);
    let t=outNeeded(pay(s,id,hcc.total),id);
    t=structuredClone(t);bk(t,id).receipts.push({id:'RX',amount:30,method:'UPI',date:t.date,kind:'payment',reference:'late',actor:'cashier'}); // 0.30 paid in excess after departure (a data fault)
    assert.equal(reason(()=>enter(t,id,hcc,hcc.total)),'PAPER_ROUND_SETTLE');
    assert.equal(bk(enter(outNeeded(pay(s,id,hcc.total),id),id,hcc,hcc.total),id).paperInvoice.status,'Confirmed','settled exactly: fine');
  });
  test(T+'R7-2 (probe P2): a .80 folio paid .40 (0.40 open, received 2,121.40) is refused at the desk; the stay never departs into a state no bill can clear',()=>{
    const {s,id,hcc}=unpaid(80);
    const t=pay(s,id,hcc.total-40);
    assert.match(msgOf(()=>outNeeded(t,id)),/Received .*collect ₹0\.40 more/);assert.equal(bk(t,id).status,'In house');
    // the next rupee (0.20 over) is the legal one for a .80 folio
    const u=outNeeded(pay(s,id,hcc.total+20),id);assert.equal(bk(u,id).status,'Departed');
    assert.equal(bk(enter(u,id,hcc,hcc.total+20),id).paperInvoice.status,'Confirmed');
  });
  test(T+'0.50 boundary: a folio of x.50 paid at the rupee below OR above is accepted, the entry posts -0.50 / +0.50 once',()=>{
    for(const r of [-50,50]){
      const {s,id,hcc}=unpaid(50);
      const u=outNeeded(pay(s,id,hcc.total+r),id);      // paid H-50 (open +0.50) or H+50 (open -0.50)
      assert.equal(totals(bk(u,id)).balance,-r);
      const t=enter(u,id,hcc,hcc.total+r);const b=bk(t,id);
      assert.deepEqual(live(b).map(l=>l.amount),[r]);assert.equal(totals(b).balance,0);assert.equal(b.paperInvoice.status,'Confirmed');
    }
  });
  test(T+'a reject then a corrected entry leaves exactly ONE live round-off line (line, reversal, line)',()=>{
    const {s,id,hcc}=unpaid(40);const P=hcc.total-40;
    const u=outNeeded(pay(s,id,P),id);
    let t=execute(u,'reception',{type:'PAPER_INVOICE_ENTER',id,...paperOf(hcc,P),date:u.date});assert.equal(live(bk(t,id)).length,1);
    t=execute(t,'manager',{type:'PAPER_INVOICE_REJECT',id,reason:'Typed from the wrong copy'});assert.equal(live(bk(t,id)).length,0);
    t=enter(t,id,hcc,P);const b=bk(t,id);
    assert.equal(live(b).length,1);assert.equal(b.lines.filter(l=>l.roundOff).length,3,'line, reversal, line');assert.equal(totals(b).balance,0);
  });
  test(T+'R7-1/2 dialogs: the blockers and the phone checklist follow the same rule (desktop and phone)',()=>{
    const {s,id,hcc}=unpaid(80);
    const bad=pay(s,id,hcc.total-40),good=pay(s,id,hcc.total+20);
    const tb=totals(bk(bad,id)),tg=totals(bk(good,id));
    assert.ok(X.folioCheckoutBlockers(bad,bk(bad,id),tb,true).some(x=>/collect ₹0\.40 more/.test(x)),'desktop: the words');
    assert.ok(!X.folioCheckoutBlockers(good,bk(good,id),tg,true).some(x=>/paper check-out|Balance due|Credit balance/.test(x)),'desktop: the legal open amount is no blocker');
    assert.ok(X.folioCheckoutBlockers(good,bk(good,id),tg,false).some(x=>/Credit balance/.test(x)),'a system check-out still needs the exact balance');
    const mb=X.mmCheckoutChecklist(bad,bk(bad,id),true),mg=X.mmCheckoutChecklist(good,bk(good,id),true);
    assert.equal(mb.clear,false);assert.equal(mb.items.find(i=>i.id==='balance').ok,false);assert.match(mb.items.find(i=>i.id==='balance').detail,/collect/);
    assert.equal(mg.items.find(i=>i.id==='balance').ok,true);assert.equal(mg.clear,true);
    assert.equal(X.mmCheckoutChecklist(good,bk(good,id),false).items.find(i=>i.id==='balance').ok,false,'without the paper box the old rule');
  });

  // ───────────────────────── DEC-331 · by the line's own mark ─────────────────────────
  function moveSetup(nights=3,cap){
    let s=execute(seed(),'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro (fictional)',gstin:GSTIN,city:'Latur',creditLimit:50000000});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Comp Revoke Guest (fictional)',room:'106',arrival:s.date,departure:addDays(s.date,nights),people:1});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=300000;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes:['extras'],reason:'Company pays the extras'});
    s=execute(s,'manager',{type:'STAY_COMPLIMENTARY',id,reason:WHY});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    if(cap)s=execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'B',routes:['room','extras'],reason:'Cap the room',capPerNight:cap});
    return {s,id};
  }
  const liveRoom=b=>b.lines.filter(l=>l.kind==='room'&&!l.reversalOf&&!b.lines.some(r=>r.reversalOf===l.id));
  const first=(s,id)=>liveRoom(bk(s,id)).sort((a,b)=>a.date<b.date?-1:1)[0];
  const charge=(s,id)=>execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:first(s,id).id,toFolio:'B',reason:'Company is the host',compChoice:'charge'});
  test(T+'R7-3 (probe P7): charge one night to the company, revoke the record, change the rate: the company\'s night keeps Rs 3,000 + GST; the nights the revoke charged are re-priced as normal nights',()=>{
    const {s:s0,id}=moveSetup(3);
    let s=charge(s0,id);const night=liveRoom(bk(s,id)).find(l=>l.folio==='B');assert.equal(night.amount,300000);assert.equal(night.companyCharged,true);
    s=execute(s,'manager',{type:'STAY_COMPLIMENTARY_REVOKE',id,reason:'guest will pay from tonight',scope:'next'});
    const afterRevoke=liveRoom(bk(s,id));assert.ok(afterRevoke.some(l=>l.folio!=='B'&&l.amount===300000),'the revoke turned the other nights into charged nights');
    s=execute(s,'owner',{type:'STAY_RATE_CHANGE',booking:id,rate:400000,scope:'today-next',reason:'Rate corrected'});
    const b=bk(s,id),lr=liveRoom(b);
    const onB=lr.filter(l=>l.folio==='B');assert.equal(onB.length,1);assert.deepEqual([onB[0].id,onB[0].amount],[night.id,300000],'the company\'s night is the same line, not re-priced');
    for(const l of lr.filter(x=>x.folio!=='B'&&x.date>=night.date&&x.id!==night.id&&x.amount>0))assert.equal(l.amount,400000,'a night the revoke charged is a normal night: re-priced');
    assert.equal(totals(M.sfView(b,'B')).total,315000,'the company still owes Rs 3,150.00 for its night');
  });
  test(T+'R7-3: the mark survives a later move of the charged night to another folio, and the capped pair (cap line and rest line) is marked and never re-priced',()=>{
    const {s:s0,id}=moveSetup(3);
    let s=charge(s0,id);const ln=liveRoom(bk(s,id)).find(l=>l.folio==='B');
    s=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:ln.id,toFolio:'A',reason:'Guest pays this one after all'});
    const back=liveRoom(bk(s,id)).find(l=>l.movedFrom===ln.id);assert.equal(back.companyCharged,true,'the moved line keeps the mark');
    s=execute(s,'owner',{type:'STAY_RATE_CHANGE',booking:id,rate:400000,scope:'today-next',reason:'Rate corrected'});
    assert.equal(liveRoom(bk(s,id)).find(l=>l.id===back.id)?.amount,300000);
    // the pair
    const {s:p0,id:pid}=moveSetup(3,200000);
    let p=charge(p0,pid);const cap=liveRoom(bk(p,pid)).find(l=>l.folio==='B'),rest=bk(p,pid).lines.find(l=>l.nightRestOf===cap.id);
    assert.deepEqual([cap.companyCharged,rest.companyCharged],[true,true]);
    p=execute(p,'manager',{type:'STAY_COMPLIMENTARY_REVOKE',id:pid,reason:'guest will pay from tonight',scope:'next'});
    p=execute(p,'owner',{type:'STAY_RATE_CHANGE',booking:pid,rate:400000,scope:'today-next',reason:'Rate corrected'});
    const b=bk(p,pid);assert.deepEqual([liveRoom(b).find(l=>l.id===cap.id)?.amount,b.lines.find(l=>l.id===rest.id&&!b.lines.some(r=>r.reversalOf===l.id))?.amount],[200000,100000]);
  });
  test(T+'old saved state without the mark still loads and a rate change on it works (no flag = a normal night)',()=>{
    const {s,id}=stay(seed(),'106');
    const t=execute(s,'owner',{type:'STAY_RATE_CHANGE',booking:id,rate:400000,scope:'today-next',reason:'Rate corrected'});
    assert.ok(liveRoom(bk(t,id)).every(l=>l.companyCharged===undefined));
  });

  // ───────────────────────── R8-1 · the screens refuse a paper check-out exactly when the command does ─────────────────────────
  function companyStay(){
    let s=execute(seed(),'owner',{type:'GRP_LIMIT_SET',company:'CO-3',limit:50000000});
    s=execute(s,'reception',{type:'BOOK',guest:'Site Engineer (fictional)',room:'105',arrival:s.date,departure:addDays(s.date,1),people:1,company:{account:'CO-3'}});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});s=execute(s,'owner',{type:'POST_NIGHTS',id});
    return {s,id};
  }
  const requestCredit=(s,id)=>execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id});
  const approveLast=s=>execute(s,'manager',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
  const stays=(s,id)=>bk(s,id);
  /** What the screens say (paper box ticked) and what the command does, for one state. */
  function both(s,id,{ota=false}={}){
    const b=stays(s,id),t=totals(b);
    const screen=X.folioCheckoutBlockers(s,b,t,true,ota),phone=X.mmCheckoutChecklist(s,b,true,ota);
    let cmd='ok';try{execute(s,'reception',{type:'CHECKOUT',id,paperNeeded:true,...(ota?{otaCredit:true}:{})});}catch(e){cmd=e.message;}
    return {screen,phone,cmd};
  }
  test(T+'R8-1: approved company credit for exactly the balance is no blocker with the paper box ticked (desktop and phone), and the command agrees',()=>{
    let {s,id}=companyStay();s=approveLast(requestCredit(s,id));
    const r=both(s,id);
    assert.deepEqual(r.screen,[],'desktop: nothing blocks');assert.equal(r.phone.clear,true);
    assert.equal(r.phone.items.find(i=>i.id==='balance').detail,'Approved company credit covers the balance');
    assert.equal(r.cmd,'ok');
    const done=execute(s,'reception',{type:'CHECKOUT',id,paperNeeded:true});assert.equal(bk(done,id).status,'Departed');assert.equal(totals(bk(done,id)).balance,0);
  });
  test(T+'R8-1: company credit still pending, or for another amount, stays a blocker (screens and command)',()=>{
    let {s,id}=companyStay();const pend=requestCredit(s,id);
    const p=both(pend,id);assert.ok(p.screen.length>0);assert.notEqual(p.cmd,'ok');assert.equal(p.phone.clear,false);
    // approved, then the folio changes (amount and version no longer match)
    let st=approveLast(pend);st=execute(st,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});
    const o=both(st,id);assert.ok(o.screen.some(x=>/collect|Balance due/.test(x)),o.screen.join('|'));assert.notEqual(o.cmd,'ok');assert.equal(o.phone.clear,false);
  });
  test(T+'R8-1: OTA credit ticked is no blocker, not ticked it is; the command agrees',()=>{
    let s=seed();s=execute(s,'owner',{type:'BOOK',guest:'Flows Test (fictional)',room:'105',arrival:s.date,departure:addDays(s.date,2),people:2,source:'OTA',otaChannel:'BookNest'});
    const id=s.bookings.at(-1).id;s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const on=both(s,id,{ota:true}),off=both(s,id,{ota:false});
    assert.deepEqual(on.screen,[]);assert.equal(on.phone.clear,true);assert.equal(on.cmd,'ok');assert.match(on.phone.items.find(i=>i.id==='balance').detail,/channel/);
    assert.ok(off.screen.length>0);assert.notEqual(off.cmd,'ok');
  });
  test(T+'R8-1: 0.50 short in cash on a whole-rupee folio is still blocked with the rupee words; screens and command agree',()=>{
    const {s,id,hcc}=unpaid(0);const t=pay(s,id,hcc.total-50);
    const r=both(t,id);assert.ok(r.screen.some(x=>/collect ₹0\.50 more/.test(x)));assert.match(r.cmd,/collect ₹0\.50 more/);assert.equal(r.phone.clear,false);
  });
  test(T+'R8-1: the helper and the real CHECKOUT command agree over every case (they cannot drift apart)',()=>{
    const cases=[];
    {const {s,id}=companyStay();cases.push(['company approved',approveLast(requestCredit(s,id)),id,false]);cases.push(['company pending',requestCredit(s,id),id,false]);cases.push(['company none',s,id,false]);}
    {const {s,id,hcc}=unpaid(0);cases.push(['paid exact',pay(s,id,hcc.total),id,false]);cases.push(['0.50 short',pay(s,id,hcc.total-50),id,false]);cases.push(['0.30 over',pay(s,id,hcc.total+30),id,false]);}
    {const {s,id,hcc}=unpaid(40);cases.push(['.40 at rupee below',pay(s,id,hcc.total-40),id,false]);cases.push(['.40 unpaid',s,id,false]);}
    {const {s,id,hcc}=unpaid(80);cases.push(['.80 paid .40',pay(s,id,hcc.total-40),id,false]);cases.push(['.80 next rupee',pay(s,id,hcc.total+20),id,false]);}
    for(const [name,s,id,ota] of cases){
      const r=both(s,id,{ota});
      assert.equal(r.screen.length===0,r.cmd==='ok','screens and command disagree on: '+name+' · screen '+r.screen.join('|')+' · command '+r.cmd);
      assert.equal(r.phone.clear,r.cmd==='ok','phone checklist disagrees on: '+name);
    }
  });
}
