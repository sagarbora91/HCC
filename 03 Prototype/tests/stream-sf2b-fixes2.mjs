// SF2B stage-2 fix round (Opus audit `sf2b-stage2-fixes-AUDIT.md`): finding 1 (move: the target folio must not end below zero), 2 (D7 exemption only for night plan lines),
// 4 (known difference: per-line cap after an unnamed credit), 7 (reason limits on the folio view, folio defaults to the named line's folio). Fictional data; money in paise.
export async function register({test,M,assert}){
  const {seed,execute,totals}=M;
  const T='[SF2B-FIX2] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const err=fn=>{try{fn();}catch(e){return e;}return null;};
  const reasonOf=fn=>{const e=err(fn);return e?(e.details?.reason??e.code):'none';};
  const withLimit=(s,co,limit)=>({...s,groupsX:{...s.groupsX,companies:s.groupsX.companies.map(c=>c.id===co?{...c,creditLimit:limit}:c)}});
  const lineOf=(s,id,label)=>bk(s,id).lines.find(l=>l.label===label&&!l.reversalOf);

  /** In-house stay, company folio B pays the room, guest folio A holds laundry(es) at 18 % and no room night. */
  function stay({limit=5000000,plan,extraLaundry=false,food=false}={}){
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Fix2 Co (fictional)',gstin:'27AAPFU0939F1ZV',city:'Latur',creditLimit:limit});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Fix2 Guest',room:'105',arrival:s.date,departure:addDays(s.date,2),people:1,...(plan?{plan}:{})});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes:['room'],reason:'Company pays the room'});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry 1',amount:30000,gst:'laundry'});
    if(extraLaundry)s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry 2',amount:30000,gst:'laundry'});
    if(food)s=execute(s,'owner',{type:'CHARGE',id,label:'Room service food',amount:120000,gst:'food'});
    return {s,id,co};
  }
  const MV=(id,lineId,also,reason='Brother pays this laundry')=>({type:'SF_LINE_MOVE',id,lineId,toFolio:'B',reason,...(also?{alsoMove:also}:{})});

  // ── finding 1 ──
  test(T+'1 an alsoMove discount larger than its charge is refused (target folio would go below zero); one no larger passes (stage-2 audit probe)',()=>{
    // the audit's probe: two laundries Rs 300 (18 %) and an unlinked Rs 500 discount; the stay has nights on B so A is a single-rate folio
    let {s,id}=stay({extraLaundry:true});
    s=execute(s,'owner',{type:'DISCOUNT',id,folio:'A',amount:50000,reason:'Goodwill'});
    const lau=lineOf(s,id,'Laundry 1'),disc=bk(s,id).lines.find(l=>l.kind==='discount');
    assert.equal(disc.taxBps,1800);assert.equal(disc.adjusts,undefined,'an unlinked discount');
    const e=err(()=>execute(s,'owner',MV(id,lau.id,[disc.id])));
    assert.equal(e?.details?.reason,'SF_MOVE_DISCOUNT_EXCEEDS');assert.equal(e.code,'INVALID_TRANSITION');
    assert.match(e.message,/more than the charge, so the target folio would go below zero/);
    // nothing moved, B untouched
    assert.equal(bk(s,id).lines.filter(l=>l.movedTo||l.movedFrom).length,0);
    // a discount no larger than the charge passes: Rs 200 on a Rs 300 laundry → B gets 100.00 net
    const st=stay({extraLaundry:true});
    let u=execute(st.s,'owner',{type:'DISCOUNT',id:st.id,folio:'A',amount:20000,reason:'Goodwill'});
    const b0=totals(M.sfView(bk(u,st.id),'B'));
    const l1=lineOf(u,st.id,'Laundry 1'),d1=bk(u,st.id).lines.find(l=>l.kind==='discount');
    u=execute(u,'owner',MV(st.id,l1.id,[d1.id]));
    const vb=totals(M.sfView(bk(u,st.id),'B'));
    assert.equal(vb.net-b0.net,10000,'30,000 − 20,000 lands on B');
    assert.equal(vb.tax-b0.tax,1800,'18 % of 10,000');
  });
  test(T+'1 the same refusal when Reception requests the move (the approval path re-runs the same check; the moved amounts cannot change after the request)',()=>{
    let {s,id}=stay({extraLaundry:true});
    s=execute(s,'owner',{type:'DISCOUNT',id,folio:'A',amount:50000,reason:'Goodwill'});
    const lau=lineOf(s,id,'Laundry 1'),disc=bk(s,id).lines.find(l=>l.kind==='discount');
    assert.equal(reasonOf(()=>execute(s,'reception',MV(id,lau.id,[disc.id]))),'SF_MOVE_DISCOUNT_EXCEEDS');
  });

  // ── finding 2 ──
  test(T+'2 a plan line MOVED onto an over-limit company folio is refused with the D7 text',()=>{
    let {s,id,co}=stay({plan:'MAP',limit:5000000});
    const plan=bk(s,id).lines.find(l=>l.planCode&&!l.reversalOf);
    assert.ok(plan,'the night run posted a plan line');assert.equal(plan.folio,'A');
    const tight=withLimit(s,co,100);
    const e=err(()=>execute(tight,'owner',{...MV(id,plan.id,undefined,'Company will pay the meals'),toFolio:'B'}));
    assert.equal(e?.code,'INVALID_TRANSITION');assert.match(e.message,/Credit limit exceeded/);
    // within the limit the same move passes
    const ok=execute(s,'owner',{...MV(id,plan.id,undefined,'Company will pay the meals'),toFolio:'B'});
    assert.equal(bk(ok,id).lines.find(l=>l.movedFrom===plan.id).folio,'B');
  });

  // ── finding 4 (recorded as a known difference, SF-CONTRACT §6) ──
  test(T+'4 per-line cap after an unnamed credit then a named credit: the prototype rebuilds the share today (8,333 / 41,666); the server stored 5,000 / 5,000 — known difference, the folio-level cap holds',()=>{
    const ln=(id,amount,taxBps,over={})=>({id,label:id,amount,taxBps,date:'2026-10-24',kind:'service',...over});
    const v={id:'X',folios:[{id:'A',payer:{kind:'guest',name:'g'},routes:['room','extras']}],lines:[ln('L1',50000,1800),ln('L2',50000,1800),
      ln('cr1',-10000,1800,{kind:'adjustment'}),ln('cr2',-40000,1800,{kind:'adjustment',adjusts:'L1'})]};
    assert.equal(M.gstLineRemaining(v,v.lines[0]).net,8333,'L1: 50,000 − 40,000 named − a rebuilt share of the 10,000 (server: 5,000)');
    assert.equal(M.gstLineRemaining(v,v.lines[1]).net,41666,'L2: 50,000 − a rebuilt share (server: 45,000)');
    // the folio-level cap holds on both sides: what is left in all is the same
    assert.ok(M.gstLineRemaining(v,v.lines[0]).net+M.gstLineRemaining(v,v.lines[1]).net<=100000-10000-40000+1);
  });

  // ── finding 7 ──
  const golden=()=>{const r=stay({food:true});return r;};
  test(T+'7 CAT_DISCOUNT: the reason cap is computed on the folio the discount lands on (A: 10 % of 150,000 = 15,000), not on the whole stay',()=>{
    const {s,id}=golden();
    const lau=lineOf(s,id,'Laundry 1');
    const a=totals(M.sfView(bk(s,id),'A')).net;assert.equal(a,150000);
    assert.ok(totals(bk(s,id)).net>a,'the stay holds the nights too');
    const e=err(()=>execute(s,'owner',{type:'CAT_DISCOUNT',id,folio:'A',amount:20000,reasonCode:'REPEAT',lineId:lau.id}));
    assert.ok(e,'20,000 is over 10 % of folio A');assert.match(e.message,/allows at most 10 %/);
    const ok=execute(s,'owner',{type:'CAT_DISCOUNT',id,folio:'A',amount:15000,reasonCode:'REPEAT',lineId:lau.id});
    assert.equal(bk(ok,id).lines.filter(l=>l.kind==='discount').length,1);
  });
  test(T+'7 a discount that names a line without `folio` defaults to the line\'s folio (A), as the sync does — not route(room) = B',()=>{
    const {s,id}=golden();
    const lau=lineOf(s,id,'Laundry 1');
    const t=execute(s,'owner',{type:'DISCOUNT',id,amount:1000,reason:'Goodwill',lineId:lau.id});
    const d=bk(t,id).lines.find(l=>l.kind==='discount');
    assert.deepEqual([d.folio,d.adjusts,d.taxBps],['A',lau.id,1800]);
    const u=execute(s,'owner',{type:'CAT_DISCOUNT',id,amount:1000,reasonCode:'REPEAT',lineId:lau.id});
    assert.equal(bk(u,id).lines.find(l=>l.kind==='discount').folio,'A');
  });
}
