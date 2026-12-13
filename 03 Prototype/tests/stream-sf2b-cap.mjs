// SF2B-CAP · a company folio pays up to a fixed amount per night; the rest of the night goes to folio A (owner 2 Dec 2026, SFQ-2).
// Prototype twin of the server tests (BillingService.PostRoomNightAsync, StayRateCommands, SplitFolioRules). Fictional data. Integer paise.
export async function register({test,M,assert}){
  const {seed,execute,totals}=M;
  const T='[SF2B-CAP] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const reason=fn=>{try{fn();}catch(e){return e.details?.reason??e.code;}return 'none';};
  const live=(b,pred=()=>true)=>b.lines.filter(l=>l.kind==='room'&&!l.reversalOf&&!b.lines.some(r=>r.reversalOf===l.id)&&pred(l));
  const GST_X='27AAPFU0939F1ZV';
  /** In-house stay, 3 nights at `rate` paise, a company X pays the room on folio B with cap `cap` (undefined = no cap, null = no split at all). */
  function stay(rate,cap,nights=3,{post=true}={}){
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro Ltd (fictional)',gstin:GST_X,city:'Latur',creditLimit:90000000});
    const x=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Cap Guest (fictional)',room:'105',arrival:s.date,departure:addDays(s.date,nights),people:1});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s={...s,bookings:s.bookings.map(b=>b.id===id?{...b,rate}:b)};
    if(cap!==null)s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:x},routes:['room'],reason:'Company pays the room',...(cap?{capPerNight:cap}:{})});
    if(post)s=execute(s,'owner',{type:'POST_NIGHTS',id});
    return {s,id,x};
  }
  const sums=(s,id)=>{const b=bk(s,id);const t=totals(b);return {net:t.net,tax:t.tax};};

  test(T+'rate <= cap: one line on the company folio, identical to the uncapped stay (I1)',()=>{
    const a=stay(300000,300000),c=stay(300000,undefined);
    const b=bk(a.s,a.id);
    assert.equal(live(b).length,3);assert.ok(live(b).every(l=>!l.nightRestOf&&l.folio==='B'&&l.amount===300000));
    assert.deepEqual(sums(a.s,a.id),sums(c.s,c.id));
    assert.equal(b.lines.filter(l=>l.kind==='room').length,3);
  });
  test(T+'Rs 3,000 night with a Rs 2,000 cap: cap line on B, rest on A, both at the 5 % slab, labels, link',()=>{
    const {s,id}=stay(300000,200000);const b=bk(s,id);
    const cap=live(b,l=>!l.nightRestOf),rest=live(b,l=>!!l.nightRestOf);
    assert.equal(cap.length,3);assert.equal(rest.length,3);
    for(const c of cap){assert.equal(c.amount,200000);assert.equal(c.folio,'B');assert.equal(c.taxBps,500);assert.match(c.label,/Room night · \d{4}-\d{2}-\d{2} · company share/);}
    for(const r of rest){assert.equal(r.amount,100000);assert.equal(r.folio,'A');assert.equal(r.taxBps,500);assert.match(r.label,/guest share/);assert.ok(cap.some(c=>c.id===r.nightRestOf&&c.date===r.date));}
    assert.deepEqual(cap.map(c=>c.id),[...Array(3)].map((_,i)=>`night:${id}:${addDays(s.date,i)}`));
    assert.ok(rest.every(r=>r.id.endsWith(':rest')));
  });
  test(T+'stay totals equal the uncapped control: revenue, tax, and Σ folios (I2)',()=>{
    const a=stay(300000,200000),c=stay(300000,undefined);
    assert.deepEqual(sums(a.s,a.id),sums(c.s,c.id));
    const b=bk(a.s,a.id),vB=totals(M.sfView(b,'B')),vA=totals(M.sfView(b,'A'));
    assert.equal(vB.net,600000);assert.equal(vA.net,300000);assert.equal(vB.tax+vA.tax,totals(b).tax);
  });
  test(T+'across the 7,500 threshold: Rs 8,000 night, cap Rs 5,000: both lines at 18 %',()=>{
    const {s,id}=stay(800000,500000,1);const b=bk(s,id);
    const cap=live(b,l=>!l.nightRestOf)[0],rest=live(b,l=>!!l.nightRestOf)[0];
    assert.equal(cap.amount,500000);assert.equal(rest.amount,300000);assert.equal(cap.taxBps,1800);assert.equal(rest.taxBps,1800);
    assert.equal(totals(b).tax,144000);
  });
  test(T+'odd rate Rs 1,904.76, cap Rs 1,500: the pair\'s tax is the whole night\'s tax to the paisa',()=>{
    const a=stay(190476,150000,1),c=stay(190476,undefined,1);
    assert.deepEqual(sums(a.s,a.id),sums(c.s,c.id));
    const b=bk(a.s,a.id);assert.equal(live(b).length,2);
    assert.equal(M.gstLineTax(150000,500)+M.gstLineTax(40476,500),M.gstLineTax(190476,500));
  });
  test(T+'posting twice posts nothing more (per-date test sees a pair as one posted night)',()=>{
    let {s,id}=stay(300000,200000);const n=bk(s,id).lines.length;
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    assert.equal(bk(s,id).lines.length,n);
  });
  test(T+'cap set, changed and cleared: whole rupees only, company folio holding room only, audit line, not retroactive',()=>{
    let {s,id,x}=stay(300000,undefined,3,{post:false});
    const f=()=>bk(s,id).folios.find(q=>q.id==='B');
    assert.equal(reason(()=>execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'B',routes:['room'],reason:'Cap it',capPerNight:150050})),'SF_CAP_AMOUNT');
    assert.equal(reason(()=>execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'B',routes:['room'],reason:'Cap it',capPerNight:0})),'SF_CAP_AMOUNT');
    assert.equal(reason(()=>execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'B',routes:['room'],reason:'Cap it',capPerNight:-100})),'SF_CAP_AMOUNT');
    assert.equal(reason(()=>execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'A',routes:['room'],reason:'Cap it',capPerNight:100000})),'SF_CAP_NEEDS_ROOM');
    s=execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'B',routes:['room'],reason:'Cap the room',capPerNight:200000});
    assert.equal(f().capPerNight,200000);
    assert.ok(s.audit.some(a=>a.action==='NIGHT CAP'&&/none → /.test(a.detail)));
    // taking room away from a capped folio is refused; clearing the cap first (or in the same command) is fine
    assert.equal(reason(()=>execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'B',routes:[],reason:'No room now'})),'SF_CAP_NEEDS_ROOM');
    assert.equal(reason(()=>execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'A',routes:['room'],reason:'Guest pays the room'})),'SF_CAP_NEEDS_ROOM');
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    assert.equal(live(bk(s,id),l=>!!l.nightRestOf).length,3);
    s=execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'B',routes:['room'],reason:'Clear cap',capPerNight:null});
    assert.equal(f().capPerNight,undefined);
    assert.equal(live(bk(s,id),l=>!!l.nightRestOf).length,3,'posted nights are never re-cut');
    // a cap needs a company folio holding room
    assert.equal(reason(()=>execute(seed(),'owner',{type:'SF_FOLIO_OPEN',id:'x',payer:{kind:'guest',name:'Pays Extras'},routes:['room'],capPerNight:100000,reason:'no'})),'NOT_FOUND');
    const g=stay(300000,null);let t=g.s;
    assert.equal(reason(()=>execute(t,'owner',{type:'SF_FOLIO_OPEN',id:g.id,payer:{kind:'guest',name:'Aunt Pays'},routes:['room'],capPerNight:100000,reason:'no'})),'SF_CAP_NEEDS_ROOM');
    assert.equal(reason(()=>execute(t,'owner',{type:'SF_FOLIO_OPEN',id:g.id,payer:{kind:'company',ref:g.x},routes:['extras'],capPerNight:100000,reason:'no'})),'SF_CAP_NEEDS_ROOM');
  });
  test(T+'a cap set after some nights are posted applies to later nights only',()=>{
    let {s,id}=stay(300000,undefined,3,{post:false});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    assert.equal(live(bk(s,id),l=>!!l.nightRestOf).length,0);
    s=execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'B',routes:['room'],reason:'Cap later',capPerNight:200000});
    assert.equal(live(bk(s,id),l=>!!l.nightRestOf).length,0);
  });
  test(T+'bundled CP plan on a capped night: add-on follows the cap line, composite slab on both lines of the pair',()=>{
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro Ltd (fictional)',gstin:GST_X,city:'Latur',creditLimit:90000000});
    const x=s.groupsX.companies.at(-1).id;
    const plan=(M.catPlans(s).find(p=>p.gst==='bundled'&&p.active));
    assert.ok(plan,'the fixture has a bundled meal plan');
    s=execute(s,'owner',{type:'BOOK',guest:'Cap CP Guest (fictional)',room:'105',arrival:s.date,departure:addDays(s.date,1),people:1,plan:plan.code});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s={...s,bookings:s.bookings.map(b=>b.id===id?{...b,rate:300000}:b)};
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:x},routes:['room'],reason:'x',capPerNight:200000});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const b=bk(s,id);const rooms=live(b);const pl=b.lines.find(l=>l.planCode);
    assert.ok(pl,'plan line posted');assert.equal(pl.folio,'B');assert.equal(rooms.length,2);assert.ok(rooms.every(l=>l.taxBps===pl.taxBps));
  });
  test(T+'rate re-post: both lines reversed on their own folios, night re-posted cut by the cap in force (up, down, below the cap)',()=>{
    let {s,id}=stay(300000,200000,2);
    const before=sums(s,id);
    s=execute(s,'owner',{type:'STAY_RATE_CHANGE',booking:id,rate:500000,scope:'all',reason:'Upgrade to suite'});
    let b=bk(s,id);
    assert.deepEqual(live(b,l=>!l.nightRestOf).map(l=>[l.amount,l.folio]),[[200000,'B'],[200000,'B']]);
    assert.deepEqual(live(b,l=>!!l.nightRestOf).map(l=>[l.amount,l.folio]),[[300000,'A'],[300000,'A']]);
    assert.ok(b.lines.filter(l=>l.reversalOf).length>=4,'both halves of both nights reversed');
    assert.ok(b.lines.filter(l=>l.reversalOf&&l.kind==='adjustment').every(r=>M.sfLineFolio(b,r)===(b.lines.find(o=>o.id===r.reversalOf).folio)));
    assert.equal(sums(s,id).net,2*500000);
    s=execute(s,'owner',{type:'STAY_RATE_CHANGE',booking:id,rate:150000,scope:'all',reason:'Rate fixed lower'});
    b=bk(s,id);
    assert.deepEqual(live(b).map(l=>[l.amount,l.folio,!!l.nightRestOf]),[[150000,'B',false],[150000,'B',false]]);
    assert.equal(sums(s,id).net,2*150000);
    void before;
  });
  test(T+'rate re-post follows the cap NOW in force on the cap line\'s folio',()=>{
    let {s,id}=stay(300000,200000,1);
    s=execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'B',routes:['room'],reason:'Raise cap',capPerNight:250000});
    s=execute(s,'owner',{type:'STAY_RATE_CHANGE',booking:id,rate:400000,scope:'all',reason:'Rate fixed'});
    const b=bk(s,id);
    assert.deepEqual(live(b).map(l=>[l.amount,l.folio]).sort(),[[150000,'A'],[250000,'B']]);
  });
  test(T+'a correction (void) of either line reverses BOTH in the one approval',()=>{
    let {s,id}=stay(300000,200000,1);
    const rest=live(bk(s,id),l=>!!l.nightRestOf)[0];
    s=execute(s,'reception',{type:'CORRECTION_REQUEST',id,lineId:rest.id,reason:'Night posted by mistake'});
    s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    const b=bk(s,id);
    assert.equal(live(b).length,0);
    assert.equal(totals(b).net,0);assert.equal(totals(b).tax,0);
  });
  test(T+'a line of a capped pair cannot be moved to another folio (SF_MOVE_CAP_PAIR)',()=>{
    let {s,id}=stay(300000,200000,1);
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'guest',name:'Aunt Pays'},routes:['extras'],reason:'Aunt pays extras'});
    const b=bk(s,id);
    for(const l of live(b))assert.equal(reason(()=>execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:l.id,toFolio:'C',reason:'Move the night to the aunt'})),'SF_MOVE_CAP_PAIR');
  });
  test(T+'exposure of the company folio: min(rate, cap) + tax at the full-night slab, before and after each night',()=>{
    let {s,id}=stay(300000,200000,3,{post:false});
    const gst=100000;void gst;
    const night=200000+M.gstLineTax(200000,500);
    assert.equal(M.sfFolioExposure(s,bk(s,id),'B'),3*night);
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    assert.equal(M.sfFolioExposure(s,bk(s,id),'B'),3*night,'a fully posted stay: exactly the posted lines');
    assert.equal(M.sfFolioExposure(s,bk(s,id),'A'),3*(100000+M.gstLineTax(100000,500)));
  });
  test(T+'every night reader counts a pair as ONE night (3 nights, not 6) and keeps the rest line in the sums',()=>{
    const {s,id}=stay(300000,200000,3);const b=bk(s,id);
    assert.equal(b.lines.filter(l=>l.kind==='room').length,6);
    const from=s.date,to=addDays(s.date,2);
    const rep=M.catPlanReport(s,from,to);
    const row=rep.find(r=>r.bookings&&r.roomRevenue>=900000);
    assert.ok(row,'plan report row');
    assert.equal(rep.reduce((a,r)=>a+r.roomNights,0)>=3,true);
    const mine=rep.map(r=>r.roomNights).reduce((a,v)=>a+v,0);
    const ctrl=stay(300000,undefined,3);
    const c0=M.catPlanReport(ctrl.s,from,to).map(r=>r.roomNights).reduce((a,v)=>a+v,0);
    assert.equal(mine,c0,'same nights as the uncapped control');
    assert.equal(M.catPlanReport(s,from,to).reduce((a,r)=>a+r.roomRevenue,0),M.catPlanReport(ctrl.s,from,to).reduce((a,r)=>a+r.roomRevenue,0),'same room revenue');
  });
  test(T+'two companies where one holds room with a cap: the other company\'s folio is unaffected',()=>{
    let {s,id,x}=stay(300000,200000,1,{post:false});
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Marathwada Steels Ltd (fictional)',gstin:'27AABCM4521K1ZI',city:'Latur',creditLimit:90000000});
    const y=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:y},routes:['extras'],reason:'Steels pay the extras'});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const b=bk(s,id);
    assert.deepEqual(live(b).map(l=>[l.amount,l.folio]).sort(),[[100000,'A'],[200000,'B']]);
    assert.equal(M.sfStayExposureFor(s,b,x),totals(M.sfView(b,'B')).net+totals(M.sfView(b,'B')).tax);
    assert.equal(M.sfStayExposureFor(s,b,y),0);
    void y;
  });
  test(T+'a bill correction that changes a room rate on a capped night is refused (credit note instead)',()=>{
    let {s,id,x}=stay(300000,200000,1);void x;
    const balA=totals(M.sfView(bk(s,id),'A')).balance;
    s=execute(s,'owner',{type:'PAYMENT',id,amount:balA,method:'Cash',folio:'A'});
    s=execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id,folio:'B'});
    s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    s=execute(s,'owner',{type:'CHECKOUT',id});
    assert.equal(bk(s,id).status,'Departed');
    assert.ok(M.sfView(bk(s,id),'B').invoiceNo);
    assert.equal(reason(()=>execute(s,'owner',{type:'BILL_CORRECTION_REQUEST',id,folio:'B',reason:'Wrong rate',changes:[{kind:'room-rate',night:s.date,newRate:100000}]})),'SF_CAP_BILL_CORRECTION');
  });

  // ── fix round (audit 2026-12-13) ──
  /** Check out a stay whose company folio B pays by credit: guest folio A settled in cash first. */
  function checkout(s,id){
    const balA=totals(M.sfView(bk(s,id),'A')).balance;
    if(balA>0)s=execute(s,'owner',{type:'PAYMENT',id,amount:balA,method:'Cash',folio:'A'});
    s=execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id,folio:'B'});
    s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    return execute(s,'owner',{type:'CHECKOUT',id});
  }
  const invNo=x=>Number(String(x).match(/(\d+)$/)[1]);
  test(T+'audit 2: pair re-posted below the cap is a plain night: a room-rate bill correction is NOT refused as a cap pair',()=>{
    let {s,id}=stay(300000,200000,1);
    s=execute(s,'owner',{type:'STAY_RATE_CHANGE',booking:id,rate:150000,scope:'all',reason:'Rate fixed lower'});
    const b0=bk(s,id);
    assert.ok(b0.lines.some(l=>l.nightRestOf),'reversed pair history is still on the booking');
    assert.equal(live(b0,l=>!!l.nightRestOf).length,0);
    s=checkout(s,id);
    assert.ok(M.sfView(bk(s,id),'B').invoiceNo);
    const r=reason(()=>execute(s,'reception',{type:'BILL_CORRECTION_REQUEST',id,folio:'B',reason:'Wrong rate',changes:[{kind:'room-rate',night:s.date,newRate:100000}]}));
    assert.notEqual(r,'SF_CAP_BILL_CORRECTION');
  });
  test(T+'audit 2: a live pair still refuses it (control of the control)',()=>{
    let {s,id}=stay(300000,200000,1);s=checkout(s,id);
    assert.equal(reason(()=>execute(s,'reception',{type:'BILL_CORRECTION_REQUEST',id,folio:'B',reason:'Wrong rate',changes:[{kind:'room-rate',night:s.date,newRate:100000}]})),'SF_CAP_BILL_CORRECTION');
  });
  test(T+'audit 3: extend and shorten treat a pair as ONE posted date; a second post adds nothing',()=>{
    let {s,id}=stay(300000,200000,3);
    const nights=()=>live(bk(s,id),l=>!l.nightRestOf).length,rests=()=>live(bk(s,id),l=>!!l.nightRestOf).length;
    assert.equal(nights(),3);assert.equal(rests(),3);
    s=execute(s,'owner',{type:'MOVE',id,room:'105',departure:addDays(s.date,4)});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    assert.equal(nights(),4,'one new night, no repeat of the three posted dates');assert.equal(rests(),4);
    assert.equal(bk(s,id).lines.filter(l=>l.kind==='room').length,8);
    assert.throws(()=>execute(s,'owner',{type:'MOVE',id,room:'105',departure:addDays(s.date,2)}),/posted on or after/i);
    s=execute(s,'owner',{type:'POST_NIGHTS',id});assert.equal(nights(),4);
  });
  test(T+'audit 3: 3-night capped stay vs uncapped control: same revenue, tax, balanced trial balance; invoices B then A',()=>{
    let a=stay(300000,200000,3),c=stay(300000,undefined,3);
    a={...a,s:checkout(a.s,a.id)};c={...c,s:checkout(c.s,c.id)};
    const A=bk(a.s,a.id),C=bk(c.s,c.id);
    assert.deepEqual(sums(a.s,a.id),sums(C&&c.s,c.id));
    const docs=M.sfInvoiceDocs(A);assert.deepEqual(docs.map(d=>d.folio).sort(),['A','B']);
    assert.ok(invNo(docs.find(d=>d.folio==='B').no)<invNo(docs.find(d=>d.folio==='A').no),'company folio first (DEC-294)');
    const sum=ds=>ds.reduce((t,d)=>t+totals(d.view).net,0),sumT=ds=>ds.reduce((t,d)=>t+totals(d.view).tax,0);
    assert.equal(sum(docs),sum(M.sfInvoiceDocs(C)));assert.equal(sumT(docs),sumT(M.sfInvoiceDocs(C)));
    const day=a.s.date,end=addDays(day,4);
    const ta=M.accTrialBalance6(a.s,day,end,false),tc=M.accTrialBalance6(c.s,day,end,false);
    assert.ok(ta.balanced&&tc.balanced);
    const nonParty=t=>t.rows.filter(r=>!/^(1100|1110|1120|1200)/.test(r.account)).map(r=>[r.account,r.debit,r.credit]);
    const rev=t=>t.rows.filter(r=>r.credit>0&&r.debit===0).map(r=>[r.account,r.credit]);
    assert.deepEqual(rev(ta).filter(r=>r[0]!=='1100'),rev(tc).filter(r=>r[0]!=='1100'));void nonParty;
  });
  test(T+'audit 3: every other night reader (flash ADR, legacy analytics input, management pack, live-night test) counts 3 nights, keeps the revenue',async()=>{
    const {build}=await import('esbuild');
    const out='tests/.generated/sf2b-cap-readers.mjs';
    await build({stdin:{contents:`export {flashKpis} from './src/domain/reports/meas-daily/flash.ts';export {buildAnInput} from './src/domain/analytics/legacy-input.ts';export {packSummary} from './src/domain/reports/study-pack/management-pack.ts';export {isLiveNight} from './src/domain/reports/p2-a/common.ts';`,
      resolveDir:process.cwd(),loader:'ts'},bundle:true,platform:'node',format:'esm',outfile:out,logLevel:'error'});
    const R=await import('./.generated/sf2b-cap-readers.mjs');
    const a=stay(300000,200000,3),c=stay(300000,undefined,3);
    const A=bk(a.s,a.id),C=bk(c.s,c.id);
    assert.equal(A.lines.filter(l=>R.isLiveNight(A,l)).length,3);assert.equal(C.lines.filter(l=>R.isLiveNight(C,l)).length,3);
    const adr=s=>R.flashKpis(s,s.date).find(k=>k.kpi==='ADR').actual;
    assert.equal(adr(a.s),adr(c.s));
    const bill=(s,id)=>R.buildAnInput(s,{rooms:[],stays:[],bills:[],receipts:[]}).bills.find(x=>x.stay===id);
    assert.equal(bill(a.s,a.id).chargedNights,3);assert.equal(bill(a.s,a.id).roomChargePaise,bill(c.s,c.id).roomChargePaise);
    const pk=s=>R.packSummary(s,s.date,addDays(s.date,3)).fy;
    assert.equal(pk(a.s).chargedNights,pk(c.s).chargedNights);assert.equal(pk(a.s).roomRevenue,pk(c.s).roomRevenue);assert.equal(pk(a.s).adr,pk(c.s).adr);
  });
  test(T+'audit 5: a bad cap amount is refused first (SF_CAP_AMOUNT), before a route taken by another folio',()=>{
    let {s,id}=stay(300000,200000,1,{post:false});
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Marathwada Steels Ltd (fictional)',gstin:'27AABCM4521K1ZI',city:'Latur',creditLimit:90000000});
    const x=s.groupsX.companies.at(-1).id;
    assert.equal(reason(()=>execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:x},routes:['room'],capPerNight:150050,reason:'Second company'})),'SF_CAP_AMOUNT');
    assert.equal(reason(()=>execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'A',routes:['room'],capPerNight:150050,reason:'Guest pays the room'})),'SF_CAP_AMOUNT');
  });
  test(T+'audit 7: reversing one half of a pair is refused when the OTHER half\'s folio is already invoiced; nothing posts',()=>{
    let {s,id}=stay(300000,200000,1);
    const rest=live(bk(s,id),l=>!!l.nightRestOf)[0];
    s=execute(s,'reception',{type:'CORRECTION_REQUEST',id,lineId:rest.id,reason:'Night posted by mistake'});
    const aid=s.approvals.at(-1).id;
    const t={...s,bookings:s.bookings.map(b=>b.id===id?{...b,folios:b.folios.map(f=>f.id==='B'?{...f,invoiceNo:'HPE/2627/0999'}:f)}:b)};
    const n=bk(t,id).lines.length;
    assert.equal(reason(()=>execute(t,'owner',{type:'APPROVAL',id:aid,approve:true})),'SF_FOLIO_INVOICED');
    assert.equal(bk(t,id).lines.length,n);
    assert.equal(live(bk(execute(s,'owner',{type:'APPROVAL',id:aid,approve:true}),id)).length,0,'without the invoice both halves are reversed');
  });
}
