// SF2B meals20 · SFQ-3 (a meal plan posted as its own line is paid by the guest: routed as extras) and SFQ-20 (discount and credit note line by line on a mixed-rate
// folio with no room night). Fictional data on the BASE fixture; company GSTIN 27AAPFU0939F1ZV (fictional, valid check digit). Money is integer paise.
import {build} from 'esbuild';
await build({entryPoints:['tests/rpt-docs-entry.ts'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/sf2b-meals20-docs.mjs',logLevel:'error'});
const D=await import('./.generated/sf2b-meals20-docs.mjs'); // the document builders (folioDocument, creditNoteDocument)
export async function register({test,M,assert}){
  const {seed,execute,totals}=M;
  const T='[SF2B-MEALS20] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const withLimit=(s,co,limit)=>({...s,groupsX:{...s.groupsX,companies:s.groupsX.companies.map(c=>c.id===co?{...c,creditLimit:limit}:c)}});
  const err=fn=>{try{fn();}catch(e){return e;}return null;};
  const reasonOf=fn=>{const e=err(fn);return e?(e.details?.reason??e.code):'none';};
  const live=(b,l)=>!l.reversalOf&&!b.lines.some(r=>r.reversalOf===l.id);

  // ── SFQ-3: the meal plan ─────────────────────────────────────────────────────────────────────────────
  /** In-house stay, MAP plan (separate plan line ₹750 per guest night), company folio B pays the room (and optionally the extras), guest folio A the rest. */
  function planStay({routes=['room'],limit=5000000,plan='MAP',nights=2}={}){
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Plan Co (fictional)',gstin:'27AAPFU0939F1ZV',city:'Latur',creditLimit:limit});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Plan Test Guest',room:'105',arrival:s.date,departure:addDays(s.date,nights),people:1,plan});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes,reason:'Company pays the room'});
    return {s,id,co};
  }
  const plans=b=>b.lines.filter(l=>l.planCode&&!l.reversalOf);
  const nightsOf=b=>b.lines.filter(l=>l.kind==='room'&&!l.reversalOf);

  test(T+'night run: the plan line goes through the route of extras (guest folio A), the night stays on the company folio B',()=>{
    let {s,id}=planStay();
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const b=bk(s,id);
    assert.ok(plans(b).length>=2,'a plan line for every night');
    assert.deepEqual([...new Set(plans(b).map(l=>l.folio))],['A'],'every plan line is on the guest folio A');
    assert.deepEqual([...new Set(nightsOf(b).map(l=>l.folio))],['B'],'the nights are on the company folio B');
    assert.equal(M.sfRouteCategory(plans(b)[0]),'extras');assert.equal(M.sfRouteCategory(nightsOf(b)[0]),'room');
    const tA=totals(M.sfView(b,'A')),tB=totals(M.sfView(b,'B'));
    assert.equal(tA.net,plans(b).reduce((a,l)=>a+l.amount,0),'folio A holds exactly the plan lines');
    assert.equal(tB.net,nightsOf(b).reduce((a,l)=>a+l.amount,0),'folio B holds exactly the nights');
    assert.equal(tA.total+tB.total,totals(b).total,'I2: Σ folio totals = stay total');
  });

  test(T+'with extras routed to the company folio too, the plan line follows extras to B (the usual set-up, company = room only, is the test above)',()=>{
    let {s,id}=planStay({routes:['room','extras']});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    assert.deepEqual([...new Set(plans(bk(s,id)).map(l=>l.folio))],['B']);
  });

  test(T+'extend and room move: the new night and its plan line are posted by the night run; the plan line goes to A, the night to B',()=>{
    let {s,id}=planStay();
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const before=bk(s,id).lines.length,dep=bk(s,id).departure;
    const free=M.available?s.rooms.find(r=>r.id!==bk(s,id).room&&r.hk==='Ready'&&!r.blocked&&M.available(s,r.id,s.date,addDays(dep,1))):undefined;
    assert.ok(free,'a free ready room to move to');
    s=execute(s,'owner',{type:'MOVE',id,room:free.id,departure:addDays(dep,1)}); // extend by one night and change room
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const b=bk(s,id),fresh=b.lines.slice(before);
    const newPlan=fresh.filter(l=>l.planCode),newNight=fresh.filter(l=>l.kind==='room');
    assert.equal(newPlan.length,1);assert.equal(newNight.length,1);
    assert.equal(newPlan[0].folio,'A');assert.equal(newNight[0].folio,'B');
    // a night re-run posts nothing twice
    const again=execute(s,'owner',{type:'POST_NIGHTS',id});
    assert.equal(bk(again,id).lines.length,b.lines.length);
  });

  test(T+'lines already posted stay where they are: a change of routing moves nothing; only later plan lines follow it',()=>{
    let {s,id}=planStay();
    s=execute(s,'owner',{type:'NIGHT_POST'});
    const b0=bk(s,id),plan0=plans(b0)[0];
    assert.equal(plan0.folio,'A');
    // a third folio takes extras from A: the posted plan line stays on A
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'guest',name:'Brother (fictional)'},routes:['extras']});
    assert.equal(bk(s,id).lines.find(l=>l.id===plan0.id).folio,'A','the existing plan line stays on A');
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const later=plans(bk(s,id)).filter(l=>l.id!==plan0.id);
    assert.ok(later.length>=1);assert.deepEqual([...new Set(later.map(l=>l.folio))],['C'],'later plan lines go through the new extras route');
  });

  test(T+'a reversal of a plan line stays on that line’s own folio (SF-CONTRACT I4), not re-routed',()=>{
    let {s,id}=planStay();
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const p=plans(bk(s,id))[0];
    s=execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'B',routes:['room','extras'],reason:'Company pays the extras too'}); // extras now routed to B
    s=execute(s,'reception',{type:'CORRECTION_REQUEST',id,lineId:p.id,reason:'Plan not served'});
    s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    const rev=bk(s,id).lines.find(l=>l.reversalOf===p.id);
    assert.ok(rev);assert.equal(rev.folio,'A','the reversal sits on the plan line’s own folio');
  });

  test(T+'a stay with no plan line (EP, nothing separate) is exactly today’s: nights on B, nothing on A',()=>{
    let {s,id}=planStay({plan:'EP'});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const b=bk(s,id);
    assert.equal(plans(b).length,0,'no separate plan line');
    assert.deepEqual([...new Set(b.lines.map(l=>l.folio))],['B']);
    assert.equal(totals(M.sfView(b,'A')).net,0);
  });

  test(T+'the plan line of the night run is never stopped by the company limit, even on a company folio routed for extras (shown red, credit refused at check-out)',()=>{
    let {s,id,co}=planStay({routes:['room','extras']});
    s=withLimit(s,co,100); // far below what the folio will carry
    // any other posting onto the company folio is refused by D7 …
    assert.equal(err(()=>execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'}))?.code,'INVALID_TRANSITION');
    // … the night run is not, and its plan line is posted with the night on the company folio
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const b=bk(s,id);
    assert.deepEqual([...new Set(plans(b).map(l=>l.folio))],['B'],'the plan line sits on the company folio');
    assert.ok(totals(M.sfView(b,'B')).total>100,'the folio is over its limit');
    // company credit at check-out is refused until the Owner raises the limit
    assert.match(err(()=>execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id}))?.message??'',/Credit limit exceeded/);
  });

  test(T+'the estimate at SF_FOLIO_OPEN / SF_ROUTE_SET: a company folio with room routed leaves out the plan; with extras routed it gains the unposted nights’ plan lines',()=>{
    let {s,id}=planStay({routes:[]});
    const b=bk(s,id);
    const room=M.sfFolioExposure(s,{...b,folios:b.folios.map(f=>f.id==='B'?{...f,routes:['room']}:{...f,routes:['extras']})},'B');
    const both=M.sfFolioExposure(s,{...b,folios:b.folios.map(f=>f.id==='B'?{...f,routes:['room','extras']}:{...f,routes:[]})},'B');
    const extrasOnly=M.sfFolioExposure(s,{...b,folios:b.folios.map(f=>f.id==='B'?{...f,routes:['extras']}:{...f,routes:['room']})},'B');
    let plan=0;for(let d=b.arrival;d<b.departure;d=addDays(d,1)){const l=M.catPlanNightLine(s,b,d);plan+=l.amount+M.lineTax(l);}
    assert.ok(plan>0);
    assert.equal(extrasOnly,plan,'extras routed: exactly the plan lines of the unposted nights, GST per line');
    assert.equal(both-room,plan,'room + extras routed gains the plan on top of the room estimate');
    assert.ok(room>0&&room<both);
  });

  // ── SFQ-20: line by line ─────────────────────────────────────────────────────────────────────────────
  /** The golden stay (company folio B pays the room, guest folio A holds laundry ₹500 @18 % and food ₹1,200 @5 %, no room night). */
  function golden({limit=5000000}={}){
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro Ltd (fictional)',gstin:'27AAPFU0939F1ZV',city:'Latur',creditLimit:limit});
    const co=s.groupsX.companies.at(-1).id;
    const dep=addDays(s.date,3),room=s.rooms.find(r=>r.type==='Deluxe'&&r.rate===300000&&!r.blocked&&r.hk==='Ready'&&M.available(s,r.id,s.date,dep));
    s=execute(s,'owner',{type:'BOOK',guest:'Line Test Guest',room:room.id,arrival:s.date,departure:dep,people:1});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes:['room'],reason:'Company pays the room'});
    s=execute(s,'owner',{type:'PAYMENT',id,amount:100000,method:'UPI',reference:'UPI-LINE-1'});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Room service food',amount:120000,gst:'food'});
    return {s,id,co};
  }
  const lineOf=(s,id,label)=>bk(s,id).lines.find(l=>l.label===label&&!l.reversalOf);
  const disc=(s,id,lineId,amount,as='owner',folio='A')=>execute(s,as,{type:'DISCOUNT',id,folio,amount,reason:'Goodwill',...(lineId?{lineId}:{})});

  test(T+'discount on a named 18 % line and on a named 5 % line of the no-night folio: each at its own rate, tax to the paisa, linked to its line',()=>{
    const {s:s0,id}=golden();
    const lau=lineOf(s0,id,'Laundry'),food=lineOf(s0,id,'Room service food');
    assert.deepEqual([lau.taxBps,food.taxBps],[1800,500]);
    let s=disc(s0,id,lau.id,33333);
    let d1=bk(s,id).lines.find(l=>l.kind==='discount');
    assert.deepEqual([d1.taxBps,d1.amount,d1.adjusts,d1.folio],[1800,-33333,lau.id,'A']);
    assert.equal(M.lineTax(d1),-6000,'33333 × 18 % = 5999.94 → 6000 (half away from zero)');
    s=disc(s,id,food.id,33333);
    const d2=bk(s,id).lines.filter(l=>l.kind==='discount')[1];
    assert.deepEqual([d2.taxBps,d2.adjusts],[500,food.id]);
    assert.equal(M.lineTax(d2),-1667,'33333 × 5 % = 1666.65 → 1667');
    const tA=totals(M.sfView(bk(s,id),'A'));
    assert.equal(tA.net,170000-66666);assert.equal(tA.tax,15000-6000-1667,'tax per line, never on the folio sum');
    assert.equal(tA.net+tA.tax,totals(M.sfView(bk(s,id),'A')).total);
    assert.equal(totals(M.sfView(bk(s,id),'A')).total+totals(M.sfView(bk(s,id),'B')).total,totals(bk(s,id)).total,'I2');
  });

  test(T+'no line named on a mixed-rate folio with no room night is refused with ONE typed reason and words that tell the user to pick the line',()=>{
    const {s,id}=golden();
    assert.equal(reasonOf(()=>disc(s,id,undefined,10000)),'SF_ADJUST_PICK_LINE');
    const e=err(()=>disc(s,id,undefined,10000));
    assert.equal(e.message,M.GST_ADJUSTMENT_MIXED_MSG);assert.match(e.message,/pick the line/);assert.equal(e.code,'VALIDATION');
    assert.equal(e.message,"This folio has no room night and its lines carry different GST rates: pick the line the discount or credit note reduces (it takes that line's GST rate).",'the words the server uses (LineAdjustmentRules.PickLineText)');
  });

  test(T+'a named line that cannot be reduced is refused (SF_ADJUST_LINE): a line of another folio, a discount, a reversed line',()=>{
    let {s,id}=golden();
    const night=bk(s,id).lines.find(l=>l.kind==='room'),lau=lineOf(s,id,'Laundry');
    assert.equal(reasonOf(()=>disc(s,id,night.id,10000)),'SF_ADJUST_LINE','the night is on folio B');
    s=disc(s,id,lau.id,10000);
    const d=bk(s,id).lines.find(l=>l.kind==='discount');
    assert.equal(reasonOf(()=>disc(s,id,d.id,1000)),'SF_ADJUST_LINE','a discount cannot be reduced');
    assert.equal(reasonOf(()=>disc(s,id,'no-such-line',1000)),'SF_ADJUST_LINE');
    assert.equal(err(()=>disc(s,id,d.id,1000)).message,M.GST_ADJUST_LINE_MSG);
    // a reversed line
    s=execute(s,'reception',{type:'CORRECTION_REQUEST',id,lineId:lineOf(s,id,'Room service food').id,reason:'Posted twice'});
    s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    assert.equal(reasonOf(()=>disc(s,id,lineOf(s,id,'Room service food').id,1000)),'SF_ADJUST_LINE','a reversed line');
  });

  test(T+'cap per line: its net less earlier discounts on it; another line is not affected; the reason and words are typed',()=>{
    let {s,id}=golden();
    const lau=lineOf(s,id,'Laundry'),food=lineOf(s,id,'Room service food');
    s=disc(s,id,lau.id,30000);
    assert.equal(reasonOf(()=>disc(s,id,lau.id,30000)),'SF_ADJUST_CAP','only 20,000 is left of the laundry line');
    assert.equal(err(()=>disc(s,id,lau.id,30000)).message,M.GST_ADJUST_CAP_MSG);
    s=disc(s,id,lau.id,20000);
    assert.equal(reasonOf(()=>disc(s,id,lau.id,1)),'SF_ADJUST_CAP','nothing is left');
    s=disc(s,id,food.id,120000); // the whole food line is still there
    assert.equal(totals(M.sfView(bk(s,id),'A')).net,0);
    assert.equal(M.gstLineRemaining(M.sfView(bk(s,id),'A'),food).net,0);
  });

  test(T+'a discount above the requester’s limit carries its line in the approval and is checked again when approved',()=>{
    let {s,id}=golden();
    const lau=lineOf(s,id,'Laundry');
    s=execute(s,'reception',{type:'DISCOUNT',id,folio:'A',amount:30000,reason:'Service recovery',lineId:lau.id});
    const a=s.approvals.at(-1);
    assert.equal(a.meta.lineId,lau.id);assert.equal(a.meta.folio,'A');assert.equal(a.status,'Pending');
    // a refusal at the request: a mixed-rate folio without a line is not even filed
    assert.equal(reasonOf(()=>execute(s,'reception',{type:'DISCOUNT',id,folio:'A',amount:30000,reason:'x'})),'SF_ADJUST_PICK_LINE');
    const ok=execute(s,'manager',{type:'APPROVAL',id:a.id,approve:true});
    const d=bk(ok,id).lines.find(l=>l.kind==='discount');
    assert.deepEqual([d.taxBps,d.adjusts,d.amount,d.folio],[1800,lau.id,-30000,'A']);
    // the line was used up after the request: the approval re-checks the cap (the version is refreshed to reach the rule)
    let t=execute(s,'owner',{type:'DISCOUNT',id,folio:'A',amount:40000,reason:'Owner goodwill',lineId:lau.id});
    t={...t,approvals:t.approvals.map(x=>x.id===a.id?{...x,version:bk(t,id).version}:x)};
    assert.equal(reasonOf(()=>execute(t,'manager',{type:'APPROVAL',id:a.id,approve:true})),'SF_ADJUST_CAP');
  });

  test(T+'folios with a room night or a single rate keep today’s behaviour when no line is named; a named line works there too at that line’s rate',()=>{
    const {s,id}=golden();
    const dB=execute(s,'owner',{type:'DISCOUNT',id,folio:'B',amount:30000,reason:'Goodwill'}).bookings.find(b=>b.id===id).lines.find(l=>l.kind==='discount');
    assert.equal(dB.taxBps,500);assert.equal(dB.adjusts,undefined,'unnamed: no link, the room-night rate as before');
    // folio B named: the night's rate and its link
    const night=bk(s,id).lines.find(l=>l.kind==='room');
    const dN=execute(s,'owner',{type:'DISCOUNT',id,folio:'B',amount:30000,reason:'Goodwill',lineId:night.id}).bookings.find(b=>b.id===id).lines.find(l=>l.kind==='discount');
    assert.deepEqual([dN.taxBps,dN.adjusts],[500,night.id]);
    // a single-rate folio with no room night: unnamed posts at that one rate
    let t=seed();
    t=execute(t,'owner',{type:'BOOK',guest:'Single Rate Guest',room:'105',arrival:t.date,departure:addDays(t.date,1),people:1});
    const sid=t.bookings.at(-1).id;
    t=execute(t,'owner',{type:'REGISTER',id:sid});t=execute(t,'owner',{type:'CHECKIN',id:sid});t=execute(t,'owner',{type:'POST_NIGHTS',id:sid});
    const before=bk(t,sid).lines.length;
    t=execute(t,'owner',{type:'DISCOUNT',id:sid,amount:10000,reason:'Goodwill'});
    const ds=bk(t,sid).lines.at(-1);
    assert.equal(bk(t,sid).lines.length,before+1);assert.equal(ds.adjusts,undefined);assert.equal(ds.taxBps,bk(t,sid).lines.find(l=>l.kind==='room').taxBps);
  });

  // credit note: the stay departs with both folios settled
  function departed(extra){
    let {s,id,co}=golden();
    if(extra)s=extra(s,id);
    const balA=totals(M.sfView(bk(s,id),'A')).balance;
    if(balA>0)s=execute(s,'owner',{type:'PAYMENT',id,amount:balA,method:'Cash',folio:'A'});
    s=execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id});
    s=execute(s,'manager',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    s=execute(s,'owner',{type:'CHECKOUT',id});
    return {s,id,co};
  }
  const cn=(s,id,body,as='reception')=>execute(s,as,{type:'CREDIT_NOTE',id,folio:'A',reason:'Service recovery after departure',...body});

  test(T+'credit note over two lines at two rates: one credit line per named line at its own rate, tax per line to the paisa, one number, GSTR-1 and the document show each at its own rate',()=>{
    const {s:s0,id}=departed();
    const lau=lineOf(s0,id,'Laundry'),food=lineOf(s0,id,'Room service food');
    let s=cn(s0,id,{amount:53333,lines:[{lineId:lau.id,amount:33333},{lineId:food.id,amount:20000}]});
    const a=s.approvals.at(-1);
    assert.deepEqual(a.meta.lines,[{lineId:lau.id,amount:33333},{lineId:food.id,amount:20000}]);
    s=execute(s,'owner',{type:'APPROVAL',id:a.id,approve:true});
    const b=bk(s,id),credits=b.lines.filter(l=>l.approvalId===a.id);
    assert.equal(credits.length,2,'one credit line per named line');
    assert.deepEqual(credits.map(l=>[l.amount,l.taxBps,l.adjusts,l.folio]),[[-33333,1800,lau.id,'A'],[-20000,500,food.id,'A']]);
    assert.deepEqual(credits.map(l=>M.lineTax(l)),[-6000,-1000],'18 %: 5999.94 → 6000; 5 %: 1000');
    assert.equal(b.creditNotes.length,1);assert.equal(b.creditNotes[0].amount,53333);assert.equal(b.creditNotes[0].folio,'A');assert.match(b.creditNotes[0].no,/./);
    const tA=totals(M.sfView(b,'A'));
    assert.equal(tA.net,170000-53333);assert.equal(tA.tax,15000-7000);
    // GSTR-1: the note's lines, each at its own rate
    const notes=M.gstr1Documents(s,'2000-01-01','2099-12-31').notes.filter(n=>n.meta.booking===id);
    assert.equal(notes.length,1);
    assert.deepEqual(notes[0].lines.map(l=>[l.bps,l.taxable,l.cgst+l.sgst]),[[1800,33333,6000],[500,20000,1000]]);
    assert.notEqual(notes[0].lines[0].sac,undefined);
    // the credit-note document: one row per credit line at its own rate, and a total
    const doc=D.creditNoteDocument(s,'owner',id,b.creditNotes[0].id);
    const rows=doc.tables[0].rows;
    assert.deepEqual(rows.slice(0,2).map(r=>[r.cells?.rate??r.rate]),[[18],[5]]);
    assert.equal(rows.length,3);
  });

  test(T+'credit note: no line named on a mixed-rate folio is refused; caps per line; duplicates and a wrong sum have their own typed reason',()=>{
    const {s,id}=departed();
    const lau=lineOf(s,id,'Laundry'),food=lineOf(s,id,'Room service food');
    assert.equal(reasonOf(()=>cn(s,id,{amount:10000})),'SF_ADJUST_PICK_LINE');
    assert.equal(err(()=>cn(s,id,{amount:10000})).message,M.GST_ADJUSTMENT_MIXED_MSG);
    assert.equal(reasonOf(()=>cn(s,id,{amount:60000,lines:[{lineId:lau.id,amount:60000}]})),'SF_ADJUST_CAP','laundry is ₹500');
    assert.equal(reasonOf(()=>cn(s,id,{amount:20000,lines:[{lineId:lau.id,amount:10000},{lineId:lau.id,amount:10000}]})),'SF_ADJUST_TWICE');
    assert.equal(reasonOf(()=>cn(s,id,{amount:20000,lines:[{lineId:lau.id,amount:10000},{lineId:food.id,amount:5000}]})),'SF_ADJUST_SUM');
    assert.equal(reasonOf(()=>cn(s,id,{amount:20000,lines:[{lineId:'nope',amount:20000}]})),'SF_ADJUST_LINE');
    // cap per line after an earlier credit on it
    let t=cn(s,id,{amount:30000,lines:[{lineId:lau.id,amount:30000}]});t=execute(t,'owner',{type:'APPROVAL',id:t.approvals.at(-1).id,approve:true});
    assert.equal(reasonOf(()=>cn(t,id,{amount:30000,lines:[{lineId:lau.id,amount:30000}]})),'SF_ADJUST_CAP','20,000 is left on the laundry line');
    t=cn(t,id,{amount:20000,lines:[{lineId:lau.id,amount:20000}]});t=execute(t,'owner',{type:'APPROVAL',id:t.approvals.at(-1).id,approve:true});
    assert.equal(M.gstLineRemaining(M.sfView(bk(t,id),'A'),lau).net,0);
    // the whole line credited in pieces ends with exactly the tax still on it: laundry 9000 − 6000 − 3000 = 0
    assert.equal(totals(M.sfView(bk(t,id),'A')).tax,6000,'only the food line’s GST is left');
  });

  test(T+'credit note on a folio with a room night (folio B) keeps today’s rule: an unnamed amount at the room-night rate',()=>{
    const {s,id}=departed();
    const t=execute(s,'reception',{type:'CREDIT_NOTE',id,folio:'B',amount:100000,reason:'Rate dispute after departure'});
    const u=execute(t,'owner',{type:'APPROVAL',id:t.approvals.at(-1).id,approve:true});
    const c=bk(u,id).lines.filter(l=>l.approvalId===t.approvals.at(-1).id);
    assert.equal(c.length,1);assert.deepEqual([c[0].amount,c[0].taxBps,c[0].adjusts,c[0].folio],[-100000,500,undefined,'B']);
  });

  test(T+'the statement prints which charge a discount or credit line reduced',()=>{
    let {s,id}=golden();
    const lau=lineOf(s,id,'Laundry');
    s=disc(s,id,lau.id,10000);
    const doc=D.folioDocument(s,'owner',id+'#A','folio');
    const rows=doc.tables[0].rows.map(r=>r.cells?.desc??r.desc);
    assert.ok(rows.some(d=>/^Discount · Goodwill \(reduces Laundry\)$/.test(d)),'the discount row names its charge: '+JSON.stringify(rows));
  });

  // ── the move rules read the link ────────────────────────────────────────────────────────────────────
  test(T+'a charge moves with its named discount (the link follows to the new line); without it the move is refused; the discount of another line cannot ride along',()=>{
    let {s,id}=golden();
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'guest',name:'Brother (fictional)'},routes:[]});
    const lau=lineOf(s,id,'Laundry'),food=lineOf(s,id,'Room service food');
    s=disc(s,id,lau.id,10000);
    const dl=bk(s,id).lines.find(l=>l.kind==='discount');
    s=disc(s,id,food.id,20000);
    const df=bk(s,id).lines.filter(l=>l.kind==='discount')[1];
    const mv=body=>execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:lau.id,toFolio:'C',reason:'Brother pays his laundry',...body});
    assert.equal(reasonOf(()=>mv({})),'SF_MOVE_LEAVES_DISCOUNT','its discount would be stranded on A');
    assert.equal(reasonOf(()=>mv({alsoMove:[df.id]})),'SF_MOVE_LINE','the discount of the food line cannot ride along');
    const t=mv({alsoMove:[dl.id]});
    const b=bk(t,id),newLau=b.lines.find(l=>l.movedFrom===lau.id),newDisc=b.lines.find(l=>l.movedFrom===dl.id);
    assert.equal(newLau.folio,'C');assert.equal(newDisc.adjusts,newLau.id,'the moved discount names the moved charge');
    assert.equal(b.lines.find(l=>l.reversalOf===dl.id).adjusts,undefined,'a reversal never carries the link');
    assert.equal(M.gstLineRemaining(M.sfView(b,'C'),newLau).net,40000,'cap on the new line = 50,000 − 10,000');
    const more=execute(t,'owner',{type:'CHARGE',id,folio:'C',label:'Taxi',amount:100000,gst:'other'}); // so that the folio's own net cap does not answer first
    assert.equal(reasonOf(()=>execute(more,'owner',{type:'DISCOUNT',id,folio:'C',amount:40001,reason:'x',lineId:newLau.id})),'SF_ADJUST_CAP');
    // the food line and its discount stay on A with their link
    assert.equal(M.gstLineRemaining(M.sfView(b,'A'),food).net,100000);
  });

  test(T+'a discount without a link keeps the stage-1 move rule (any live charge at its rate covers it)',()=>{
    let {s,id}=golden();
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'guest',name:'Brother (fictional)'},routes:[]});
    const lau=lineOf(s,id,'Laundry'),food=lineOf(s,id,'Room service food');
    // a food (5 %) discount without a link: moving the laundry (18 %) leaves it covered by the food line at 5 %
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const foodDisc={id:'legacy-disc',label:'Discount · legacy',amount:-5000,date:s.date,kind:'discount',taxBps:500,folio:'A'};
    s={...s,bookings:s.bookings.map(b=>b.id===id?{...b,lines:[...b.lines,foodDisc]}:b)};
    const t=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:lau.id,toFolio:'C',reason:'Brother pays his laundry'});
    assert.ok(bk(t,id).lines.find(l=>l.movedFrom===lau.id));
    assert.equal(reasonOf(()=>execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:food.id,toFolio:'C',reason:'Brother pays the food'})),'SF_MOVE_LEAVES_DISCOUNT');
  });

  // ── no golden moves ─────────────────────────────────────────────────────────────────────────────────
  test(T+'the golden stay is unchanged: folio A 1,850, folio B 9,450, stay 11,300 (no separate plan line in it)',()=>{
    const {s,id}=golden();
    const b=bk(s,id);
    assert.deepEqual([totals(M.sfView(b,'A')).net,totals(M.sfView(b,'A')).tax,totals(M.sfView(b,'A')).total],[170000,15000,185000]);
    assert.deepEqual([totals(M.sfView(b,'B')).net,totals(M.sfView(b,'B')).tax,totals(M.sfView(b,'B')).total],[900000,45000,945000]);
    assert.equal(totals(b).total,1130000);
    assert.equal(b.lines.filter(l=>l.planCode).length,0);
  });
  // ── fix round 1 · finding 1: a BUNDLED plan (CP) stays with its night (owner SFQ-3: the CP rate stays whole on the company's folio) ──────────────────────────────────────
  /** CP stay at nightly `rate` (paise), company folio B = room, guest folio A = extras (or no split when `split` is false = the unsplit control). */
  function cpStay({rate=740000,split=true,routes=['room'],nights=2}={}){
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'CP Co (fictional)',gstin:'27AAPFU0939F1ZV',city:'Latur',creditLimit:50000000});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'CP Test Guest',room:'105',arrival:s.date,departure:addDays(s.date,nights),people:1,plan:'CP'});
    const id=s.bookings.at(-1).id;
    s={...s,bookings:s.bookings.map(b=>b.id===id?{...b,rate}:b)};
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    if(split)s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes,reason:'Company pays the room'});
    return {s,id,co};
  }
  test(T+'FIX1 CP (bundled) stay: night AND the CP add-on on the company folio B at the composite slab, nothing on A; stay tax = the unsplit control to the paisa; one composite supply on one invoice',()=>{
    let {s,id}=cpStay({rate:740000}); // 7,400 + 300 = 7,700 > 7,500: both lines 18 %
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    let c=cpStay({rate:740000,split:false});c.s=execute(c.s,'owner',{type:'POST_NIGHTS',id:c.id});
    const b=bk(s,id),n=nightsOf(b),p=plans(b);
    assert.ok(n.length>=2&&p.length===n.length,'a night and a plan line per night');
    assert.deepEqual([...new Set(n.map(l=>l.folio))],['B']);assert.deepEqual([...new Set(p.map(l=>l.folio))],['B'],'the CP add-on rides with its night');
    assert.ok(p.every(l=>l.planBundled)&&M.sfRouteCategory(p[0])==='room');
    assert.deepEqual([...new Set([...n,...p].map(l=>l.taxBps))],[1800],'both at the slab of room + meals (above 7,500)');
    assert.equal(totals(M.sfView(b,'A')).total,0,'nothing on the guest folio');
    assert.equal(totals(b).tax,totals(bk(c.s,c.id)).tax,'stay tax equals the unsplit control');assert.equal(totals(b).total,totals(bk(c.s,c.id)).total);
    const docs=M.sfInvoiceDocs?M.sfInvoiceDocs(b):[];if(docs.length)assert.ok(docs.every(d=>d.folio!=='B'||d.view.lines.some(l=>l.planCode)&&d.view.lines.some(l=>l.kind==='room')),'B invoice holds the night and the plan');
  });
  test(T+'FIX1 CP stay at 7,000 (7,300 with the add-on, 5 %): same placement, 5 % on both; with extras also routed to B the CP line still follows its night; a MAP stay still puts its plan on A',()=>{
    let {s,id}=cpStay({rate:700000,routes:['room']});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const b=bk(s,id);
    assert.deepEqual([...new Set(plans(b).map(l=>l.folio))],['B']);assert.deepEqual([...new Set([...nightsOf(b),...plans(b)].map(l=>l.taxBps))],[500]);
    // the CP line follows the night's folio even when extras sit on the guest folio and the company folio holds only extras? (room on A)
    let r=cpStay({rate:740000,routes:['extras']});r.s=execute(r.s,'owner',{type:'POST_NIGHTS',id:r.id});
    const rb=bk(r.s,r.id);assert.deepEqual([...new Set([...nightsOf(rb),...plans(rb)].map(l=>l.folio))],['A'],'room route on A: night and CP add-on both on A');
    let m=planStay();m.s=execute(m.s,'owner',{type:'POST_NIGHTS',id:m.id});assert.deepEqual([...new Set(plans(bk(m.s,m.id)).map(l=>l.folio))],['A'],'MAP: plan line on the guest folio');
  });
  test(T+'FIX1 estimate: a bundled add-on and its tax at the composite slab count on the folio holding room; the night itself uses that slab; a separate plan counts on extras only',()=>{
    let {s,id}=cpStay({rate:740000});
    const b=bk(s,id);
    const room=M.sfFolioExposure(s,b,'B'),extras=M.sfFolioExposure(s,{...b,folios:b.folios.map(f=>f.id==='B'?{...f,routes:['extras']}:{...f,routes:['room']})},'B');
    let want=0;for(let d=b.arrival;d<b.departure;d=addDays(d,1)){const l=M.catPlanNightLine(s,b,d);assert.equal(l.taxBps,1800);want+=b.rate+M.lineTax({amount:b.rate,taxBps:l.taxBps})+l.amount+M.lineTax(l);}
    assert.equal(room,want,'night + CP add-on, both at 18 %');
    assert.equal(extras,0,'a folio that holds only extras counts no bundled add-on');
  });
  // ── fix round 1 · findings 5 and 6 ───────────────────────────────────────────────────────────────────────────────────────────────────────
  test(T+'FIX5 a reversed original (and its reversal) is not a rate on the folio: with the 18 % laundry reversed the folio has one rate and an unnamed discount is accepted (server NeedsLine twin)',()=>{
    let {s,id}=golden();
    assert.equal(M.gstAdjustmentMixed(M.sfView(bk(s,id),'A')),true,'laundry 18 % and food 5 %: mixed');
    assert.equal(reasonOf(()=>disc(s,id,null,1000)),'SF_ADJUST_PICK_LINE');
    s=execute(s,'reception',{type:'CORRECTION_REQUEST',id,lineId:lineOf(s,id,'Laundry').id,reason:'Posted twice'});
    s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    assert.equal(M.gstAdjustmentMixed(M.sfView(bk(s,id),'A')),false,'only the food rate is left');
    s=disc(s,id,null,1000);assert.equal(bk(s,id).lines.filter(l=>l.kind==='discount').length,1);
    assert.equal(bk(s,id).lines.find(l=>l.kind==='discount').taxBps,500,'at the one remaining rate');
  });
  test(T+'FIX6 an earlier credit that names no line is spread over the lines (server RemainingTaxable): the per-line cap shrinks with it, rounded up, never above the server',()=>{
    const ln=(id,amount,taxBps,over={})=>({id,label:id,amount,taxBps,date:'2026-10-24',kind:'service',...over});
    const v={id:'X',folios:[{id:'A',payer:{kind:'guest',name:'g'},routes:['room','extras']}],lines:[ln('lau',50000,1800),ln('food',120000,500),ln('cr1',-17000,1800,{kind:'adjustment'})]};
    assert.equal(M.gstLineRemaining(v,v.lines[0]).net,45000,'50,000 less its 5,000 share');
    assert.equal(M.gstLineRemaining(v,v.lines[1]).net,108000,'120,000 less its 12,000 share');
    const lines=[...v.lines,{...ln('cr1r',17000,1800,{kind:'adjustment'}),reversalOf:'cr1'}];
    assert.equal(M.gstLineRemaining({...v,lines},lines[0]).net,50000,'a reversed credit gives it back');
    const named=[...v.lines.slice(0,2),ln('cr2',-10000,1800,{kind:'adjustment',adjusts:'lau'})];
    assert.equal(M.gstLineRemaining({...v,lines:named},named[0]).net,40000,'a credit that names the line works as before');
  });
}
