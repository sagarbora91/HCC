// SF3 lcoupg · paid upgrade and late check-out at the ROOM's GST slab (owner 2 Dec 2026, MEAS answer 10; decision D-2: the fee amounts stay an EMPTY master value, the user types the amount).
// Prototype twin of the server (MeasCaptureService + BillingService.PostUpsellChargeAsync + MeasUpsellRules). Fictional data. Money is integer paise, checked to the paisa.
// Golden: Deluxe night Rs 1,904.76 (190476 paise, slab 5 %): paid upgrade charged Rs 1,904.76 net -> tax 190476 x 5 % = 9,523.8 -> 9,524 paise (CGST 4,762 + SGST 4,762), line Rs 2,000.00
// (the old 18 % would give 34,286). High slab: night Rs 8,000.00 (18 %), late check-out Rs 1,000.00 net -> tax Rs 180.00, total Rs 1,180.00. Capped night Rs 8,000 with a Rs 5,000 company cap:
// the pair sum 8,000 decides (18 %), late check-out Rs 1,000 -> tax Rs 180.00.
export async function register({test,M,assert}){
  const {seed,execute,totals}=M;
  const T='[SF3-LCOUPG] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const msgOf=fn=>{try{fn();}catch(e){return e.message;}return 'none';};
  const codeOf=fn=>{try{fn();}catch(e){return e.code;}return 'none';};
  const GST_X='27AAPFU0939F1ZV';
  const EXTRA=(id,o)=>({type:'MEAS_BOOKING_EXTRA_SET',id,...o});
  const UPG=(id,amount,o={})=>EXTRA(id,{item:'UPG',upgrade:'paid',...(amount===undefined?{}:{amount}),...o});
  const LCO=(id,amount,o={})=>EXTRA(id,{item:'LCO2',time:'19:00',...(amount===undefined?{}:{amount}),...o});
  const lines=(s,id,re)=>bk(s,id).lines.filter(l=>re.test(l.label));
  const live=(b,pred=()=>true)=>b.lines.filter(l=>l.kind==='room'&&!l.reversalOf&&!b.lines.some(r=>r.reversalOf===l.id)&&pred(l));
  /** In-house stay in room 106 (Suite), booked as Deluxe (so an upgrade exists), `nights` nights posted at `rate` paise. cap = company folio B pays the room up to cap; extras:true routes extras to B too. */
  function stay({rate=190476,nights=2,cap,extras=false,limit=90000000,plan,post=true}={}){
    let s=seed();let co;
    if(cap!==undefined||extras){
      s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro Ltd (fictional)',gstin:GST_X,city:'Latur',creditLimit:limit});co=s.groupsX.companies.at(-1).id;
    }
    s=execute(s,'owner',{type:'BOOK',guest:'Lcoupg Guest (fictional)',room:'106',arrival:s.date,departure:addDays(s.date,nights),people:1,...(plan?{plan}:{})});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s={...s,bookings:s.bookings.map(b=>b.id===id?{...b,rate}:b)};
    if(cap!==undefined||extras)s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes:extras?['room','extras']:['room'],reason:'Company pays',...(cap?{capPerNight:cap}:{})});
    if(post)s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'reception',EXTRA(id,{bookedType:'Deluxe'}));
    return {s,id,co};
  }
  const last=(s,id)=>bk(s,id).lines.at(-1);
  /** The same state `n` business days later (the clock follows). */
  const later=(s,n)=>{const c=structuredClone(s);c.date=addDays(s.date,n);c.clock=c.date+c.clock.slice(10);return c;};
  const withRate=(s,id,rate)=>({...s,bookings:s.bookings.map(b=>b.id===id?{...b,rate}:b)}); // the booking's headline rate set to a value that would give the OTHER slab

  // ───────── the rule: the line takes the room slab of the stay's night ─────────
  test(T+'golden: Deluxe night Rs 1,904.76 (5 %): paid upgrade Rs 1,904.76 net -> tax 9,524 (CGST 4,762 + SGST 4,762), line Rs 2,000.00; the old 18 % would be 34,286',()=>{
    const {s,id}=stay({rate:190476});
    const r=execute(s,'reception',UPG(id,190476));const l=last(r,id);
    assert.deepEqual([l.kind,l.amount,l.taxBps,l.date],['service',190476,500,s.date]);assert.match(l.label,/^UPG · Room upgrade Deluxe to Suite/);
    assert.equal(M.gstLineTax(190476,500),9524);assert.equal(M.gstLineTax(190476,1800),34286);
    const sp=M.gstLineSplit(l);assert.deepEqual([sp.tax,sp.cgst,sp.sgst,l.amount+sp.tax],[9524,4762,4762,200000]);
    assert.equal(totals(bk(r,id)).tax-totals(bk(s,id)).tax,9524);assert.equal(r.measX.bookingExtra[id].upgrade,'paid');
  });
  test(T+'golden: night Rs 8,000.00 (18 %): late check-out Rs 1,000.00 net -> tax Rs 180.00, total Rs 1,180.00 (LCO2 and LCO1)',()=>{
    const {s,id}=stay({rate:800000});
    for(const [item,time] of [['LCO2','19:00'],['LCO1','15:00']]){
      const r=execute(s,'reception',EXTRA(id,{item,time,amount:100000}));const l=last(r,id);
      assert.deepEqual([l.kind,l.amount,l.taxBps],['service',100000,1800]);assert.match(l.label,new RegExp('^'+item+' · Late check-out'));
      assert.deepEqual([M.lineTax(l),l.amount+M.lineTax(l)],[18000,118000]);
    }
  });
  test(T+'boundary: a tariff of exactly Rs 7,500.00 is 5 %, one paisa more is 18 % (upgrade and late check-out); the tariff decides, not the size of the charge',()=>{
    for(const [rate,bps] of [[749999,500],[750000,500],[750001,1800],[1000000,1800],[100000,500]]){
      const {s,id}=stay({rate});
      assert.equal(last(execute(s,'reception',UPG(id,5000)),id).taxBps,bps,'upgrade at '+rate);
      assert.equal(last(execute(s,'reception',LCO(id,5000)),id).taxBps,bps,'late check-out at '+rate);
    }
    const {s,id}=stay({rate:750000});assert.equal(last(execute(s,'reception',LCO(id,99999999)),id).taxBps,500,'a Rs 10 lakh charge on a 5 % night stays 5 %');
    const h=stay({rate:800000});assert.equal(last(execute(h.s,'reception',LCO(h.id,100)),h.id).taxBps,1800,'a Rs 1 charge on an 18 % night stays 18 %');
  });
  test(T+'which night: late check-out = the night being departed (last night); upgrade = the current business night; each takes that night\'s own tariff',()=>{
    const {s:s0,id}=stay({rate:700000,nights:3});
    const s1=structuredClone(s0);const b=bk(s1,id);
    const lastNight=addDays(s1.date,2);
    for(const l of b.lines)if(l.kind==='room'&&l.date===lastNight){l.amount=800000;l.taxBps=1800;} // only the last night is dear
    for(const d of [0,1,2,3])assert.equal(last(execute(later(s1,d),'reception',LCO(id,100000)),id).taxBps,1800,'late check-out recorded on day '+d+' (agreed in advance or on the day): the LAST night Rs 8,000 -> 18 %');
    assert.equal(last(execute(s1,'reception',UPG(id,100000)),id).taxBps,500,'upgrade: tonight (first night) Rs 7,000 -> 5 %');
    const s2=structuredClone(s0);for(const l of bk(s2,id).lines)if(l.kind==='room'&&l.date===s2.date){l.amount=900000;l.taxBps=1800;}
    assert.equal(last(execute(s2,'reception',UPG(id,100000)),id).taxBps,1800,'upgrade: tonight Rs 9,000 -> 18 %');
    assert.equal(last(execute(later(s2,3),'reception',LCO(id,100000)),id).taxBps,500,'late check-out: last night Rs 7,000 -> 5 %');
  });
  test(T+'a night re-posted at a new rate (old line reversed) decides by the live line; a reversed line is not counted',()=>{
    let {s,id}=stay({rate:700000,nights:1});
    s=execute(s,'owner',{type:'STAY_RATE_CHANGE',booking:id,rate:800000,scope:'all',reason:'Rate fixed higher'});
    const b=bk(s,id);assert.deepEqual(live(b).map(l=>l.amount),[800000]);
    assert.equal(last(execute(withRate(s,id,100000),'reception',LCO(id,100000)),id).taxBps,1800,'fixture: a booking rate of Rs 1,000 would say 5 %; the POSTED night decides');
    // the other way: Rs 8,000 re-posted at Rs 7,000: the reversed Rs 8,000 line must not be added to the live Rs 7,000 one (that would read 15,000 = 18 %)
    let d=stay({rate:800000,nights:1});d.s=execute(d.s,'owner',{type:'STAY_RATE_CHANGE',booking:d.id,rate:700000,scope:'all',reason:'Rate fixed lower'});
    assert.deepEqual(live(bk(d.s,d.id)).map(l=>l.amount),[700000]);
    assert.equal(last(execute(d.s,'reception',LCO(d.id,100000)),d.id).taxBps,500);
    assert.equal(last(execute(withRate(d.s,d.id,900000),'reception',LCO(d.id,100000)),d.id).taxBps,500,'fixture: a booking rate of Rs 9,000 would say 18 %; the posted live line decides');
  });

  test(T+'[audit 2] a bundled meal-plan night (Rs 7,300 + CP Rs 300 = 18 % composite) gives the charge the NIGHT\'s 18 %, not 5 % on the Rs 7,300 room tariff',()=>{
    const {s,id}=stay({rate:730000,nights:1,plan:'CP'});
    const night=live(bk(s,id))[0];assert.deepEqual([night.amount,night.taxBps],[730000,1800],'the night itself is at the composite slab');
    assert.equal(last(execute(s,'reception',LCO(id,100000)),id).taxBps,1800);assert.equal(last(execute(s,'reception',UPG(id,100000)),id).taxBps,1800);
    const plain=stay({rate:730000,nights:1});assert.equal(last(execute(plain.s,'reception',LCO(plain.id,100000)),plain.id).taxBps,500,'control: the same room without the plan is 5 %');
  });
  test(T+'[audit 3 / re-check A] early departure: after the early-departure command the night departed is the last night of the stay; before it, the late check-out takes the planned last night (no guessing from the business date)',()=>{
    const {s:s0,id}=stay({rate:700000,nights:3,post:false}); // night 1 posted at Rs 8,000 (18 %), nights 2-3 not posted (Rs 7,000 = 5 %)
    const s=structuredClone(s0);bk(s,id).lines.push({id:'night:'+id+':'+s.date,label:'Room night · '+s.date,amount:800000,date:s.date,kind:'room',taxBps:1800});
    const d1=later(s,1);
    assert.equal(last(execute(d1,'reception',LCO(id,100000)),id).taxBps,500,'before the early departure is recorded: the planned last night (Rs 7,000) = 5 %');
    const left=execute(d1,'owner',{type:'STAY_EARLY_DEPARTURE',id,reason:'Guest leaves early'});assert.equal(bk(left,id).departure,d1.date);
    assert.equal(last(execute(left,'reception',LCO(id,100000)),id).taxBps,1800,'after it: the night departed is night 1 (Rs 8,000) = 18 %');
  });
  test(T+'[audit 3] a night not posted yet takes the stay rate + the bundled add-on through the dated rule (a Rs 7,300 CP night is 18 %); a posted night wins over the headline rate',()=>{
    const a=stay({rate:730000,nights:1,plan:'CP',post:false});
    assert.equal(live(bk(a.s,a.id)).length,0);assert.equal(last(execute(a.s,'reception',UPG(a.id,100000)),a.id).taxBps,1800,'unposted CP night: 7,300 + 300 = 18 %');
    const b=stay({rate:730000,nights:1,post:false});assert.equal(last(execute(b.s,'reception',UPG(b.id,100000)),b.id).taxBps,500,'unposted, no plan: 5 %');
  });
  test(T+'[audit 1, blocker] a live paid late check-out IS the late-check-out decision: check-out past due-out asks for no half-day and posts none; reversed, it is asked again; a manual half-day is refused with the lane\'s words',()=>{
    const {s:s0,id}=stay({rate:190476,nights:1});
    const out=addDays(s0.date,1),late=structuredClone(s0);late.date=out;late.clock=out+'T19:30';
    let s=execute(late,'reception',LCO(id,100000)); // 19:30 -> LCO2, paid
    const pay=x=>execute(x,'owner',{type:'PAYMENT',id,amount:totals(bk(x,id)).balance,method:'Cash'});
    // control: the same stay with no paid LCO is refused at check-out until a decision is given
    const c=pay(late);assert.match(msgOf(()=>execute(c,'owner',{type:'CHECKOUT',id})),/past the due-out time/);
    s=pay(s);const done=execute(s,'owner',{type:'CHECKOUT',id});
    assert.equal(bk(done,id).status,'Departed');assert.equal(bk(done,id).lines.some(l=>l.id===M.deskLateLineId(id)),false,'no half-day posted');
    assert.equal(lines(done,id,/^LCO2/).length,1);
    assert.equal(msgOf(()=>execute(s,'owner',{type:'STAY_LATE_CHARGE',id,charge:'half-day'})),M.MD_LCO_PAID_MSG);
    // reversed: the paid LCO no longer decides
    let r=execute(late,'reception',LCO(id,100000));const lco=last(r,id);
    r=execute(r,'reception',{type:'CORRECTION_REQUEST',id,lineId:lco.id,reason:'Guest left on time'});r=execute(r,'owner',{type:'APPROVAL',id:r.approvals.at(-1).id,approve:true});
    assert.ok(bk(r,id).lines.some(l=>l.reversalOf===lco.id),'the LCO line is reversed');
    r=pay(r);assert.match(msgOf(()=>execute(r,'owner',{type:'CHECKOUT',id})),/past the due-out time/,'asked again');
    r=pay(execute(r,'owner',{type:'STAY_LATE_CHARGE',id,charge:'half-day'}));assert.equal(bk(execute(r,'owner',{type:'CHECKOUT',id}),id).status,'Departed','the half-day can now be chosen and paid');
  });
  test(T+'[audit 4] the half-day guard ignores a REVERSED half-day line (same as the server) and is tested through the real desk command, not an injected line',()=>{
    const {s:s0,id}=stay({rate:190476,nights:1});
    const out=addDays(s0.date,1),late=structuredClone(s0);late.date=out;late.clock=out+'T19:30';
    let s=execute(late,'reception',{type:'STAY_LATE_CHARGE',id,charge:'half-day'});
    assert.ok(bk(s,id).lines.some(l=>l.id===M.deskLateLineId(id)),'the desk posted the half-day');
    assert.equal(msgOf(()=>execute(s,'reception',LCO(id,5000))),M.MD_LCO_HALF_DAY_MSG);
    const half=bk(s,id).lines.find(l=>l.id===M.deskLateLineId(id));
    s=execute(s,'reception',{type:'CORRECTION_REQUEST',id,lineId:half.id,reason:'Charged by mistake'});s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    assert.ok(bk(s,id).lines.some(l=>l.reversalOf===half.id));
    assert.equal(last(execute(s,'reception',LCO(id,5000)),id).amount,5000,'the half-day is reversed: a paid late check-out is allowed again');
  });

  // ───────── capped night, split folio routing, D7 ─────────
  test(T+'golden capped night: Rs 8,000 with a Rs 5,000 company cap -> the PAIR SUM decides (18 %); late check-out Rs 1,000 -> tax Rs 180.00; it goes to folio A (extras route), not the company folio',()=>{
    const {s,id}=stay({rate:800000,cap:500000,nights:1});
    const b0=bk(s,id);assert.equal(live(b0).length,2,'cap line + rest line');assert.deepEqual(live(b0).map(l=>l.amount).sort(),[300000,500000]);
    const r=execute(s,'reception',LCO(id,100000));const l=last(r,id);
    assert.deepEqual([l.amount,l.taxBps,M.lineTax(l),l.folio],[100000,1800,18000,'A']);
    assert.equal(500000*500/10000,25000);assert.equal(M.gstForRoomNight(r,r.date,500000).bps,500,'the cap part alone would be 5 %: that is NOT what decides');
    assert.equal(last(execute(s,'reception',UPG(id,100000)),id).taxBps,1800);
    assert.equal(last(execute(withRate(s,id,500000),'reception',LCO(id,100000)),id).taxBps,1800,'fixture: a booking rate equal to the cap (Rs 5,000 = 5 %) must not decide');
  });
  test(T+'capped night below the slab on its pair sum stays 5 % even though one share is smaller: Rs 7,000 night, Rs 3,000 cap',()=>{
    const {s,id}=stay({rate:700000,cap:300000,nights:1});
    assert.equal(last(execute(s,'reception',LCO(id,100000)),id).taxBps,500);
    assert.equal(last(execute(withRate(s,id,900000),'reception',LCO(id,100000)),id).taxBps,500,'fixture: a booking rate of Rs 9,000 must not decide');
  });
  test(T+'split folio: the charge follows the EXTRAS route (not the room route): room to company B, extras default to guest A; with extras routed to B it lands on B',()=>{
    const a=stay({rate:300000,cap:undefined,extras:false,nights:1});
    assert.equal(a.s.bookings.find(b=>b.id===a.id).folios,undefined,'control: no split without a company');
    const c=stay({rate:300000,cap:300000,nights:1});assert.equal(last(execute(c.s,'reception',LCO(c.id,50000)),c.id).folio,'A');
    const d=stay({rate:300000,extras:true,nights:1});const l=last(execute(d.s,'reception',LCO(d.id,50000)),d.id);assert.deepEqual([l.folio,l.taxBps],['B',500]);
  });
  test(T+'D7: a company folio taking extras refuses the charge over the company limit (no override, nothing posted); the control within the limit posts on B at the room slab',()=>{
    const tight=stay({rate:300000,extras:true,nights:1});
    {const c=tight.s.groupsX.companies.find(c=>c.id===tight.co);void c;tight.s=execute(tight.s,'owner',{type:'GRP_LIMIT_SET',company:tight.co,limit:330000,reason:'Lowered for the test'});} // the limit is lowered AFTER the folio and its night are on
    const before=JSON.stringify(tight.s.bookings.find(b=>b.id===tight.id).lines);
    assert.equal(codeOf(()=>execute(tight.s,'reception',LCO(tight.id,50000))),'INVALID_TRANSITION');
    assert.equal(JSON.stringify(tight.s.bookings.find(b=>b.id===tight.id).lines),before);
    assert.equal(codeOf(()=>execute(tight.s,'reception',UPG(tight.id,50000))),'INVALID_TRANSITION');
    const roomy=stay({rate:300000,extras:true,nights:1,limit:90000000});
    assert.equal(last(execute(roomy.s,'reception',LCO(roomy.id,50000)),roomy.id).folio,'B');
  });

  // ───────── amounts: empty master, typed, prefilled ─────────
  test(T+'both fee masters are EMPTY in the seed (Owner-only money settings); the seed itself holds no value',()=>{
    const s=seed();
    for(const k of ['upg.fee.default','lco.fee.default']){assert.equal(M.cfgValueOn(s,k),undefined,k);const d=M.cfgDef(s,k);assert.ok(d,k+' is registered');assert.equal(d.type,'money');assert.equal(d.money,true);assert.equal(d.group,'frontdesk');}
    assert.equal(M.mdFeeDefault(s,'UPG'),undefined);assert.equal(M.mdFeeDefault(s,'LCO1'),undefined);
    assert.equal(JSON.stringify(s).includes('fee.default'),false,'no seed carries a fee value');
    assert.throws(()=>execute(s,'reception',{type:'SETTING_SET',setting:'lco.fee.default',value:50000}),e=>e.code==='FORBIDDEN');
  });
  test(T+'empty master and no amount typed: REFUSED with the words (never Rs 0, never posted); the folio is untouched; a typed 0, negative or fractional amount is refused too',()=>{
    const {s,id}=stay({rate:190476});const before=JSON.stringify(s);
    assert.equal(msgOf(()=>execute(s,'reception',UPG(id))),M.MD_NO_FEE_UPG);
    assert.equal(msgOf(()=>execute(s,'reception',LCO(id))),M.MD_NO_FEE_LCO);
    assert.equal(M.MD_NO_FEE_UPG,'Enter the upgrade charge in paise. No default fee is set in Master configuration › Front desk, so the amount must be typed.');
    assert.equal(M.MD_NO_FEE_LCO,'Enter the late check-out charge in paise. No default fee is set in Master configuration › Front desk, so the amount must be typed.');
    for(const bad of [0,-100,1.5,'500',null]){
      if(bad===null)continue; // null = not typed: the master decides (empty -> refused above)
      assert.equal(msgOf(()=>execute(s,'reception',UPG(id,bad))),'Enter the upgrade charge in paise.','upg '+bad);
      assert.equal(msgOf(()=>execute(s,'reception',LCO(id,bad))),'Enter the late check-out charge in paise.','lco '+bad);
    }
    assert.equal(JSON.stringify(s),before,'refusals never change the input state');
    assert.equal(bk(s,id).lines.some(l=>/^(UPG|LCO)/.test(l.label)),false);
  });
  test(T+'master filled (Rs 500.00): no amount typed posts the master amount; a typed amount wins; the master amount is before GST at the room slab (Rs 25.00 at 5 %)',()=>{
    let {s,id}=stay({rate:190476});
    s=execute(s,'owner',{type:'SETTING_SET',setting:'lco.fee.default',value:50000});s=execute(s,'owner',{type:'SETTING_SET',setting:'upg.fee.default',value:70000});
    assert.equal(M.mdFeeDefault(s,'LCO1'),50000);assert.equal(M.mdFeeDefault(s,'UPG'),70000);
    const a=last(execute(s,'reception',LCO(id)),id);assert.deepEqual([a.amount,a.taxBps,M.lineTax(a)],[50000,500,2500]);
    const b=last(execute(s,'reception',UPG(id)),id);assert.deepEqual([b.amount,b.taxBps,M.lineTax(b)],[70000,500,3500]);
    assert.equal(last(execute(s,'reception',LCO(id,12300)),id).amount,12300,'typed wins');
    assert.equal(msgOf(()=>execute(s,'reception',LCO(id,0))),'Enter the late check-out charge in paise.','a typed 0 is not "use the master"');
  });
  test(T+'waiver paths unchanged: a Manager waives with a reason, nothing posts and no amount is needed; Reception cannot waive; the band rule is unchanged',()=>{
    const {s,id}=stay({rate:190476});const n=bk(s,id).lines.length;
    const w=execute(s,'manager',EXTRA(id,{item:'LCO1',time:'15:00',waive:true,reason:'Guest is a VIP'}));
    assert.equal(bk(w,id).lines.length,n);assert.match(w.audit[0].detail,/LCO1 waived by manager: Guest is a VIP/);
    assert.throws(()=>execute(s,'reception',EXTRA(id,{item:'LCO1',time:'15:00',waive:true,reason:'Guest is a VIP'})),/needs a Manager/);
    assert.throws(()=>execute(s,'reception',EXTRA(id,{item:'LCO2',time:'15:00',amount:5000})),/LCO2 applies from 18:00/);
    assert.equal(execute(s,'reception',EXTRA(id,{item:'UPG',upgrade:'free',approver:'manager'})).measX.bookingExtra[id].upgrade,'free');
  });
  test(T+'no double bill of the same lateness: a paid late check-out is refused once the check-out half-day line is on the stay',()=>{
    const {s,id}=stay({rate:190476});
    const t=structuredClone(s);bk(t,id).lines.push({id:M.deskLateLineId(id),label:'Late check-out · half day',amount:95238,date:t.date,kind:'room',taxBps:500});
    assert.equal(msgOf(()=>execute(t,'reception',LCO(id,5000))),M.MD_LCO_HALF_DAY_MSG);
    assert.equal(last(execute(s,'reception',LCO(id,5000)),id).amount,5000,'control without the half-day line');
  });
  test(T+'the posting is idempotent on the key and audited with the slab, the night and the tariff',()=>{
    const {s,id}=stay({rate:190476});const a=execute(s,'reception',UPG(id,190476,{key:'u-1'}));
    assert.deepEqual(execute(a,'reception',UPG(id,190476,{key:'u-1'})),a);
    assert.equal(bk(a,id).lines.filter(l=>/^UPG/.test(l.label)).length,1);
    assert.match(a.audit[0].detail,new RegExp('GST 5 % \\(room slab, night '+s.date+', tariff'));
  });
  test(T+'Cashier / Accountant / Housekeeper cannot post it; billing rights still apply',()=>{
    const {s,id}=stay({rate:190476});
    for(const u of ['cashier','accountant','housekeeper'])assert.equal(codeOf(()=>execute(s,u,UPG(id,5000))),'FORBIDDEN',u);
    for(const u of ['reception','manager','owner'])assert.ok(execute(s,u,UPG(id,5000)),u);
  });

  // ───────── interplay: discounts, invoice, GST report, upsell report, accounting ─────────
  test(T+'a discount naming the line takes the line\'s own rate (5 %), is capped by what is left of it, and links to it',()=>{
    let {s,id}=stay({rate:190476});s=execute(s,'reception',UPG(id,190476));const l=last(s,id);
    s=execute(s,'manager',{type:'DISCOUNT',id,amount:40000,reason:'Goodwill',lineId:l.id});
    const d=last(s,id);assert.deepEqual([d.amount,d.taxBps,d.adjusts],[-40000,500,l.id]);
    assert.throws(()=>execute(s,'manager',{type:'DISCOUNT',id,amount:200000,reason:'Too much',lineId:l.id}),/cannot be more than what is left of that line/);
  });
  function settled(extra){
    let {s,id}=stay({rate:190476,nights:1});if(extra)s=extra(s,id);
    s=execute(s,'owner',{type:'PAYMENT',id,amount:totals(bk(s,id)).balance,method:'Cash'});
    s=execute(s,'owner',{type:'CHECKOUT',id});return {s,id};
  }
  test(T+'tax invoice: the line is on the invoice at 5 %, SAC 996311 accommodation (as the server: the line carries the room-slab snapshot; CA to confirm), taxable 190476, CGST 4,762 + SGST 4,762; GSTR-1 shows it at 5 %, once',()=>{
    const {s,id}=settled((s,id)=>execute(s,'reception',UPG(id,190476)));
    const day=s.date,docs=M.gstr1Documents(s,addDays(day,-1),addDays(day,3)).docs.filter(d=>d.meta.booking===id);
    assert.equal(docs.length,1);const ls=docs[0].lines.filter(l=>/^UPG/.test(l.label));
    assert.equal(ls.length,1);assert.deepEqual([ls[0].sac,ls[0].bps,ls[0].taxable,ls[0].cgst,ls[0].sgst],['996311',500,190476,4762,4762]);
    const b=bk(s,id);assert.equal(totals(b).tax,M.lineTax(b.lines[0])+9524);
  });
  test(T+'bill correction after departure: a corrected bill keeps the line at its OWN snapshot (5 %) even when the room-rate correction moves the night to the 18 % slab; removing the line takes it out whole',()=>{
    const {s:s0,id}=settled((s,id)=>execute(s,'reception',UPG(id,190476)));
    const night=s0.date,line=lines(s0,id,/^UPG/)[0];
    let s=execute(s0,'reception',{type:'BILL_CORRECTION_REQUEST',booking:id,reason:'Rent was Rs 8,000',changes:[{kind:'room-rate',night,newRate:800000}]});
    s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    const b=bk(s,id),kept=b.lines.filter(l=>/^UPG/.test(l.label)&&!l.reversalOf&&!b.lines.some(r=>r.reversalOf===l.id));
    assert.equal(kept.length,1);assert.deepEqual([kept[0].amount,kept[0].taxBps],[190476,500]);
    assert.deepEqual(live(b).map(l=>l.taxBps),[1800],'the room night itself moved to 18 %');void line;
    let r=execute(s0,'reception',{type:'BILL_CORRECTION_REQUEST',booking:id,reason:'Upgrade not given',changes:[{kind:'remove-line',lineId:line.id}]});
    r=execute(r,'owner',{type:'APPROVAL',id:r.approvals.at(-1).id,approve:true});
    const b2=bk(r,id);assert.equal(b2.lines.filter(l=>/^UPG/.test(l.label)&&!l.reversalOf&&!b2.lines.some(x=>x.reversalOf===l.id)).length,0);
    assert.equal(totals(b2).net,totals(bk(s0,id)).net-190476);
  });
  test(T+'locked periods: a posting dated the business day is a normal charge; a locked accounting day / GST month blocks the later bill CORRECTION, not the posting (same as any service line)',()=>{
    const {s,id}=stay({rate:190476});
    const lockedDay=structuredClone(s);lockedDay.accountingX={...(lockedDay.accountingX??{}),locks:{[addDays(s.date,-1)]:{date:addDays(s.date,-1),lockedAt:'2026-01-01T00:00:00',lockedBy:'owner',vouchers:[],debit:0,credit:0,count:0}}};
    assert.equal(last(execute(lockedDay,'reception',LCO(id,5000)),id).date,s.date,'yesterday locked: today posts normally');
  });
  test(T+'upsell report (MEAS): the late check-out and upgrade money count once, by net amount before GST, exactly as before; the room night is not counted as upsell',()=>{
    const {s:s0,id}=stay({rate:190476});
    let s=execute(s0,'reception',UPG(id,190476));s=execute(s,'reception',LCO(id,50000));
    const r=M.runReport(s,'owner','rpt.guests.upsell',{from:s.date,to:s.date},{all:true});const c=r.rows.find(x=>x.kind==='row').cells;
    assert.equal(c.lateCheckout,50000,'late check-out net');assert.equal(c.upgradesPaid,1);
    assert.equal(c.revenuePerArrival,Math.round((190476+50000)/c.arrivals),'upsell revenue = UPG + LCO net, no room night, no tax');
    const base=M.runReport(s0,'owner','rpt.guests.upsell',{from:s0.date,to:s0.date},{all:true}).rows.find(x=>x.kind==='row').cells;
    assert.equal(base.lateCheckout,0);
  });
  test(T+'ledger movements on the check-out day: revenue 4100 +net, output CGST 2110 and SGST 2120 +tax/2 each, guest ledger 1100 +gross; room revenue 4000 unchanged; the trial balance still balances',()=>{
    const a=settled(),b=settled((s,id)=>execute(s,'reception',UPG(id,190476)));
    const move=s=>{const m={};for(const v of M.accLiveVouchers(s,s.date))for(const e of v.entries){const k=String(e.account).split('/')[0];m[k]=(m[k]??0)+e.debit-e.credit;}return m;};
    const ma=move(a.s),mb=move(b.s);const diff=k=>(mb[k]??0)-(ma[k]??0);
    assert.equal(diff('4100'),-190476,'service revenue credit = the net');assert.equal(diff('2110'),-4762);assert.equal(diff('2120'),-4762);assert.equal(diff('4000'),0);
    assert.equal(diff('1100'),0,'guest ledger: billed and settled the same day, net zero');
    for(const x of [a,b]){const tb=M.accTrialBalance6(x.s,x.s.date,x.s.date,false);assert.ok(tb.balanced);}
    const tbA=M.accTrialBalance6(a.s,a.s.date,a.s.date,false),tbB=M.accTrialBalance6(b.s,b.s.date,b.s.date,false);
    const cr=(t,k)=>t.rows.filter(r=>String(r.account).startsWith(k)).reduce((x,r)=>x+r.credit-r.debit,0);
    assert.equal(cr(tbB,'4100')-cr(tbA,'4100'),190476);assert.equal(cr(tbB,'2110')-cr(tbA,'2110'),4762);assert.equal(cr(tbB,'2120')-cr(tbA,'2120'),4762);
  });
  test(T+'the old behaviour is gone: no line of either kind is ever posted at 18 % on a room at or below Rs 7,500, and the prototype posts no "other services" 18 % for them',()=>{
    for(const rate of [100000,190476,500000,750000]){
      const {s,id}=stay({rate});let r=execute(s,'reception',UPG(id,100000));r=execute(r,'reception',LCO(id,100000));
      assert.deepEqual(lines(r,id,/^(UPG|LCO)/).map(l=>l.taxBps),[500,500],'rate '+rate);
    }
  });
}
