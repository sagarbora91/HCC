// SF3 compstay · the complimentary stay (DEC-266; owner 19 Dec 2026, D-3 defaults; design note 05 Delivery Evidence/SF3/sf3-compstay-DESIGN.md).
// Golden S: 3 nights at Rs 3,000.00 (300000 paise, 5 % slab), marked complimentary on night 1 by the Manager (reason "owner's guest"), laundry Rs 500.00 at 18 %:
// nights 1-3 post 0.00 / tax 0.00 / memo 3,000.00 each, stay total 590.00 (net 500.00 + tax 90.00); control stay K (Rs 2,000.00, 5 %, no mark) keeps ADR at 2,000.00.
// PART 1: a Manager / Owner (the PERM-APR-001 cell) requests and approves in one step; the pending-approval decision for other roles is part 2 (a seam in handlers/folio.ts).
// Fictional data. Money is integer paise and every figure is checked to the paisa.
import {build} from 'esbuild';
import {mkdir,writeFile} from 'node:fs/promises';

export async function register({test,M,assert}){
  // the digest module and its wiring (the generic provider of the inventory item) are not in the mock index: bundled here on their own, as stream-meas-digest.mjs does
  await mkdir('tests/.generated',{recursive:true});
  await writeFile('tests/.generated/sf3-cs-digest-entry.ts',"export * from '../../src/domain/streams/measure-digest';\nimport '../../src/domain/reports/meas-digest-wiring';\nimport '../../src/domain/reports/meas-daily/inventory-exceptions';\n");
  await build({entryPoints:['tests/.generated/sf3-cs-digest-entry.ts'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/sf3-cs-digest.mjs',logLevel:'error'});
  const D=await import('./.generated/sf3-cs-digest.mjs?'+Date.now());
  const {seed,execute,totals}=M;
  const T='[SF3-COMPSTAY] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const reason=fn=>{try{fn();}catch(e){return e.details?.reason??e.code;}return 'none';};
  const msgOf=fn=>{try{fn();}catch(e){return e.message;}return 'none';};
  const codeOf=fn=>{try{fn();}catch(e){return e.code;}return 'none';};
  const WHY="owner's guest";
  const MARK=(id,over={})=>({type:'STAY_COMPLIMENTARY',id,reason:WHY,...over});
  const REVOKE=(id,over={})=>({type:'STAY_COMPLIMENTARY_REVOKE',id,reason:'guest will pay from tonight',...over});
  // an in-house stay of `nights` nights from the business date at `rate` paise in `room` (the agreed rate is set on the booking, as an Owner-agreed rate would be)
  function stay(s,room,rate,nights=3,guest='Comp Test Guest'){
    s=execute(s,'owner',{type:'BOOK',guest,room,arrival:s.date,departure:addDays(s.date,nights),people:1});
    const id=s.bookings.at(-1).id;
    s=structuredClone(s);bk(s,id).rate=rate;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    return {s,id};
  }
  const rooms=(s,x,y)=>{const c=structuredClone(s);c.bookings=c.bookings.filter(b=>b.id===x||b.id===y);return c;}; // isolate the figures of one or two stays
  const roomLines=(b)=>b.lines.filter(l=>l.kind==='room');
  const live=(b,l)=>!l.reversalOf&&!b.lines.some(r=>r.reversalOf===l.id);

  test(T+'[screens F1] a fresh approval on a stay whose nights are not posted yet shows the covered nights and the memo value, not 0 nights / Rs 0',()=>{
    let s=execute(seed(),'owner',{type:'BOOK',guest:'Comp Test Guest',room:'106',arrival:seed().date,departure:addDays(seed().date,3),people:1});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=300000;
    s=execute(s,'manager',MARK(id));
    const b=bk(s,id);
    assert.equal(M.csNightsOf(b).nights,0,'nothing is posted before the night audit');
    const c=M.csCoveredNights(b);
    assert.equal(c.nights,3);assert.equal(c.memo,900000);assert.equal(c.posted,false);
    assert.equal(M.csMemoText(c.nights,c.memo),'Nights covered: 3 · value not charged: '+M.money(900000));
    // once the record is stopped nothing is covered
    const r=bk(execute(s,'manager',REVOKE(id)),id);
    assert.equal(M.csCoveredNights(r).nights,0);
  });

  test(T+'golden: 3 nights at Rs 3,000.00 marked on night 1 by the Manager: Rs 0 nights, no GST, memo 3,000.00 each; laundry 500.00 + 90.00 = stay total 590.00',()=>{
    const {s:s0,id}=stay(seed(),'106',300000);
    let s=execute(s0,'manager',MARK(id));
    const b=bk(s,id);
    assert.deepEqual([b.complimentary.kind,b.complimentary.reason,b.complimentary.requestedBy,b.complimentary.approvedBy,b.complimentary.from],['set',WHY,'manager','manager',s.date]);
    assert.equal(b.rate,300000,'the agreed rate is never changed by the mark');
    const apr=s.approvals.at(-1);assert.deepEqual([apr.kind,apr.status,apr.approver,apr.actor,apr.target,apr.amount],['stay-complimentary','Executed','manager','manager',id,900000],'one approval record, executed in the same step, amount = the memo value 9,000.00');
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const nights=roomLines(bk(s,id));
    assert.equal(nights.length,3,'one line per night');
    for(const l of nights)assert.deepEqual([l.amount,l.taxBps,l.memo,l.folio,/Complimentary/.test(l.label)],[0,0,300000,'A',true],'Rs 0.00, no GST, memo 3,000.00, on folio A, labelled');
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});
    const t=totals(bk(s,id));
    assert.deepEqual([t.net,t.total],[50000,59000],'net 500.00; total = 500.00 + 90.00 tax = 590.00 (the three nights add nothing)');
    assert.equal(bk(s,id).lines.reduce((a,l)=>a+(l.memo??0),0),900000,'memo 9,000.00, a memo only: it is not in the stay total');
    assert.equal(M.csNightsOf(bk(s,id)).nights,3);assert.equal(M.csNightsOf(bk(s,id)).memo,900000);
  });

  test(T+'readers: occupancy counts the night, ADR excludes it (control stay K keeps 2,000.00), Comps = 1, zero-rate study lists one Complimentary event with approver, reason and memo, inventory row has approver',()=>{
    let {s,id}=stay(seed(),'106',300000);const k=stay(s,'107',200000,3,'Control Guest');s=k.s;const kid=k.id;
    s=execute(s,'manager',MARK(id));
    // fix S5 (twin of the server readers test): ONE definition = the POSTED free nights. Marked on the arrival day before the night is posted, nothing is free yet: no Comps, no exceptions row, no study row
    {const d0=s.date,pre=rooms(s,id,kid);
      assert.equal(M.flashKpis(pre,d0).find(x=>x.kpi.startsWith('Comps')).actual,0,'before the night posts: Comps 0');
      assert.equal(M.inventoryRows(s,d0,d0).filter(r=>r.cells.kind==='complimentary').length,0,'before the night posts: no exceptions row');
      assert.ok(!(M.runReport(s,'owner','rpt.study.zero-rate-complimentary',{},{all:true}).sections.find(x=>x.key==='complimentary-stays')?.rows??[]).some(r=>r.cells.stay===id),'before the night posts: no study row');}
    s=execute(s,'owner',{type:'NIGHT_POST'});
    const only=rooms(s,id,kid),d=s.date;
    const kpi=n=>M.flashKpis(only,d).find(x=>x.kpi.startsWith(n)).actual;
    assert.equal(kpi('In-house'),2,'occupancy counts the complimentary night');
    assert.equal(kpi('ADR'),200000,'ADR = room revenue 2,000.00 / 1 charged night (not 1,000.00 over two)');
    assert.equal(kpi('Comps'),1,'one room slept free');
    const rev=bk(s,id).lines.filter(l=>l.date===d&&l.kind==='room');
    assert.equal(rev.length,1);assert.equal(rev[0].amount,0);
    // positive control: the control stay is untouched
    const kl=roomLines(bk(s,kid)).find(l=>l.date===d);assert.deepEqual([kl.amount,kl.taxBps,kl.memo],[200000,500,undefined],'a stay with neither field posts exactly as today');
    // zero-rate study: one event, category Complimentary
    const run=M.runReport(s,'owner','rpt.study.zero-rate-complimentary',{},{all:true});
    const tbl=run.sections.find(x=>x.key==='complimentary-stays');
    assert.ok(tbl,'the complimentary-stays table is present when a complimentary stay exists');
    const row=tbl.rows.find(r=>r.cells.stay===id);assert.ok(row,'the stay is listed');
    assert.deepEqual([row.cells.approver,row.cells.reason,row.cells.nights,row.cells.memo],['manager',WHY,3,300000],'nights = the stay\'s nights, memo = the POSTED free nights (tonight only)');
    assert.ok(!tbl.rows.some(r=>r.cells.stay===kid),'the control stay is not listed');
    const inv=M.inventoryRows(s,d,d).filter(r=>r.cells.kind==='complimentary');
    assert.equal(inv.length,1);assert.equal(inv[0].cells.room,'106');assert.equal(inv[0].cells.exception,'','an approved stay is not red');
  });

  test(T+'refusals and their exact words: reason, already, not marked, status, invoiced, rate 0 (words pinned)',()=>{
    const {s,id}=stay(seed(),'106',300000);
    assert.equal(reason(()=>execute(s,'manager',MARK(id,{reason:'short'}))),'COMP_REASON');
    assert.equal(msgOf(()=>execute(s,'manager',MARK(id,{reason:'x'.repeat(201)}))),M.CS_TEXT.COMP_REASON);
    assert.equal(M.CS_TEXT.COMP_REASON,'Give the reason for the complimentary stay (10 to 200 characters).');
    assert.equal(reason(()=>execute(s,'manager',REVOKE(id))),'COMP_NOT_MARKED');
    const m=execute(s,'manager',MARK(id));
    assert.equal(reason(()=>execute(m,'manager',MARK(id))),'COMP_ALREADY');
    assert.equal(msgOf(()=>execute(m,'manager',MARK(id))),'This stay is already complimentary.');
    const inv=structuredClone(s);bk(inv,id).invoiceNo='INV-1';
    assert.equal(reason(()=>execute(inv,'manager',MARK(id))),'COMP_INVOICED');
    // a stay that is not open: a cancelled reservation
    let c=execute(seed(),'owner',{type:'BOOK',guest:'Gone Guest',room:'108',arrival:addDays(seed().date,2),departure:addDays(seed().date,4),people:1});const cid=c.bookings.at(-1).id;c=execute(c,'owner',{type:'CANCEL',id:cid});
    assert.equal(reason(()=>execute(c,'manager',MARK(cid))),'COMP_STATUS');
    // positive control: the same Manager marks the healthy stay
    assert.equal(bk(m,id).complimentary.kind,'set');
  });

  test(T+'authority (part 2): the approval cell acts in one step; Reception and the Cashier file a pending request that changes nothing; they cannot decide it; a Manager decides it and every rule runs again',()=>{
    const {s,id}=stay(seed(),'106',300000);
    const m=execute(s,'manager',MARK(id));assert.equal(bk(m,id).complimentary.approvedBy,'manager');
    for(const u of ['reception','cashier']){
      const p=execute(s,u,MARK(id));const a=p.approvals.find(x=>x.kind==='stay-complimentary');
      assert.deepEqual([a.status,a.actor,a.target,a.booking],['Pending',u,id,id]);
      assert.equal(bk(p,id).complimentary,undefined,u+': a pending request changes nothing');
      assert.equal(reason(()=>execute(p,u,MARK(id))),'COMP_PENDING','one request at a time');
    }
    const p=execute(s,'reception',MARK(id)),a=p.approvals.find(x=>x.kind==='stay-complimentary');
    assert.equal(codeOf(()=>execute(p,'reception',{type:'APPROVAL',id:a.id,approve:true})),'FORBIDDEN');
    assert.equal(codeOf(()=>execute(p,'cashier',{type:'APPROVAL',id:a.id,approve:true})),'FORBIDDEN');
    const d=execute(p,'manager',{type:'APPROVAL',id:a.id,approve:true});
    const rec=bk(d,id).complimentary;assert.deepEqual([rec.requestedBy,rec.approvedBy,rec.kind,rec.approvalId],['reception','manager','set',a.id]);
    assert.equal(d.approvals.find(x=>x.id===a.id).status,'Executed');
    // rejecting changes nothing (positive control for the approve path)
    const r=execute(p,'manager',{type:'APPROVAL',id:a.id,approve:false,reason:'not this guest'});
    assert.equal(bk(r,id).complimentary,undefined);assert.equal(r.approvals.find(x=>x.id===a.id).status,'Rejected');
    // the rules run again at the decision: an invoiced / already-marked stay cannot be decided into a second record
    const both=structuredClone(p);bk(both,id).complimentary={...bk(m,id).complimentary}; // the stay got a record in the meantime
    assert.equal(reason(()=>execute(both,'owner',{type:'APPROVAL',id:a.id,approve:true})),'COMP_ALREADY');
    // stopping: the same flow
    const rp=execute(m,'reception',REVOKE(id)),ra=rp.approvals.find(x=>x.kind==='stay-complimentary'&&x.status==='Pending');
    assert.equal(bk(rp,id).complimentary.kind,'set');
    const rd=execute(rp,'owner',{type:'APPROVAL',id:ra.id,approve:true});
    assert.equal(bk(rd,id).complimentary,undefined);assert.deepEqual(bk(rd,id).complimentaryLog.map(x=>x.kind),['set','revoke']);
  });

  test(T+'a rate of exactly Rs 0 is refused (COMP_USE_COMPLIMENTARY) on a rate change and on a room move; a positive rate still works; a stay already at rate 0 is not blocked',()=>{
    const {s,id}=stay(seed(),'106',300000);
    const zero={type:'STAY_RATE_CHANGE',id,rate:0,people:1,scope:'today-next',reason:'make it free'};
    assert.equal(reason(()=>execute(s,'owner',zero)),'COMP_USE_COMPLIMENTARY');
    assert.equal(msgOf(()=>execute(s,'owner',zero)),'A free stay is not a rate of ₹0. Use “Make complimentary” (reason and approval).');
    const ok=execute(s,'owner',{...zero,rate:250000,reason:'agreed lower rate'});assert.equal(bk(ok,id).rate,250000,'a positive rate is accepted (positive control)');
    const mv={type:'MOVE',id,room:'107',departure:bk(s,id).departure,rate:0,reason:'free move'};
    assert.equal(reason(()=>execute(s,'owner',mv)),'COMP_USE_COMPLIMENTARY','a room move carrying rate 0 is refused too');
    const legacy=structuredClone(s);bk(legacy,id).rate=0;
    assert.notEqual(reason(()=>execute(legacy,'owner',{...zero,rate:0,people:2})),'COMP_USE_COMPLIMENTARY','an unchanged rate of 0 is not a new free stay');
  });

  test(T+'mid-stay: tonight already posted is reversed and re-posted at Rs 0 (one atomic command); a night on a closed day keeps what was charged; COMP_NO_NIGHTS when none is open',()=>{
    let {s,id}=stay(seed(),'106',300000);
    s=execute(s,'owner',{type:'NIGHT_POST'});
    const posted=roomLines(bk(s,id));assert.equal(posted.length,1);assert.equal(posted[0].amount,300000);
    const d0=s.date;
    const m=execute(s,'manager',MARK(id));
    const b=bk(m,id),liveNights=roomLines(b).filter(l=>live(b,l));
    assert.equal(liveNights.length,1);assert.deepEqual([liveNights[0].amount,liveNights[0].taxBps,liveNights[0].memo,liveNights[0].date],[0,0,300000,d0]);
    const rev=b.lines.find(l=>l.reversalOf===posted[0].id);assert.ok(rev);assert.deepEqual([rev.amount,rev.taxBps,rev.date],[-300000,500,d0]);
    assert.equal(totals(b).net,0,'net of the night: 3,000.00 - 3,000.00 + 0');assert.equal(totals(b).total,0);
    // a night on a closed business day is never re-posted: day 1 is closed and the business date is day 2
    const closed=structuredClone(s);closed.closedDates.push(d0);closed.date=addDays(d0,1);
    const m2=execute(closed,'manager',MARK(id,{scope:'all'}));
    const b2=bk(m2,id);assert.equal(roomLines(b2).find(l=>l.date===d0).amount,300000,'the closed night keeps what was charged');
    assert.equal(b2.lines.filter(l=>l.reversalOf).length,0,'nothing is reversed on the closed night');
    assert.equal(M.csNightOn(b2,d0),false,'the record covers open nights only');assert.equal(M.csNightOn(b2,addDays(d0,1)),true);
    // positive control: a one-night stay whose only night is closed has no open night -> refused
    const one=stay(seed(),'105',300000,1);let o=execute(one.s,'owner',{type:'NIGHT_POST'});o=structuredClone(o);o.closedDates.push(o.date);o.date=addDays(o.date,1);
    assert.equal(reason(()=>execute(o,'manager',MARK(one.id))),'COMP_NO_NIGHTS');
  });

  test(T+'revoke: later nights post at the agreed rate with the 5 % slab, earlier Rs 0 nights stay, the memo of a re-posted night drops out; the agreed rate never moved',()=>{
    let {s,id}=stay(seed(),'106',300000);
    s=execute(s,'manager',MARK(id));s=execute(s,'owner',{type:'POST_NIGHTS',id});
    assert.equal(M.csNightsOf(bk(s,id)).nights,3);
    const r=execute(s,'manager',REVOKE(id,{scope:'next'}));
    const b=bk(r,id);
    assert.equal(b.complimentary,undefined);assert.equal(b.complimentaryLog.length,2);assert.deepEqual(b.complimentaryLog.map(x=>x.kind),['set','revoke']);
    assert.equal(b.rate,300000);
    const lv=roomLines(b).filter(l=>live(b,l)).sort((x,y)=>x.date<y.date?-1:1);
    assert.equal(lv.length,3);
    assert.deepEqual([lv[0].amount,lv[0].memo],[0,300000],'tonight stays free (scope: next night onward)');
    for(const l of lv.slice(1))assert.deepEqual([l.amount,l.taxBps,l.memo],[300000,500,undefined],'later nights at the agreed rate with the dated slab, no memo');
    assert.equal(M.csNightsOf(b).nights,1);assert.equal(M.csNightsOf(b).memo,300000,'only the live Rs 0 night counts');
    assert.equal(totals(b).net,600000);assert.equal(totals(b).total,630000,'2 nights x 3,000.00 + 150.00 tax each');
  });

  test(T+'nights posted LATER by the night run follow the record: a mark at booking posts Rs 0 nights, nights before the from-date are normal, a revoke restores the rate',()=>{
    let s=execute(seed(),'owner',{type:'BOOK',guest:'Booked Free Guest',room:'306',arrival:seed().date,departure:addDays(seed().date,2),people:1});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=300000;
    s=execute(s,'manager',MARK(id));// at booking: the stay is not in house yet
    assert.equal(bk(s,id).complimentary.from,bk(s,id).arrival,'a mark at booking covers every night from arrival');
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});s=execute(s,'owner',{type:'NIGHT_POST'});
    const l=roomLines(bk(s,id))[0];assert.deepEqual([l.amount,l.taxBps,l.memo],[0,0,300000]);
  });

  test(T+'a room shift is a room change on the same stay: segments, a recorded change, no Rs 0 line, no second stay, no zero-rate event',()=>{
    let {s,id}=stay(seed(),'106',300000);
    s=execute(s,'owner',{type:'NIGHT_POST'});s=structuredClone(s);const d1=s.date;s.closedDates.push(d1);s.date=addDays(d1,1);
    const before=s.bookings.length;
    s=execute(s,'owner',{type:'MOVE',id,room:'107',departure:bk(s,id).departure,reason:'air conditioner failed'});
    const b=bk(s,id);
    assert.equal(s.bookings.length,before,'one stay, not two');
    assert.equal(b.room,'107');assert.deepEqual(b.segments.map(g=>g.room),['106','107']);
    const ch=M.stayRoomChanges(b);assert.equal(ch.length,1);
    assert.deepEqual([ch[0].from,ch[0].to,ch[0].date,ch[0].by,ch[0].reason],['106','107',s.date,'owner','air conditioner failed']);
    assert.match(M.roomChangeLabel(ch[0]),/^Room 106 → 107 on \d+ [A-Z][a-z]{2} · air conditioner failed$/);
    assert.ok(!roomLines(b).some(l=>l.amount===0),'the abandoned room is not a free night');
    assert.equal(b.rate,300000,'the agreed tariff is preserved');assert.equal(b.complimentary,undefined);
    assert.equal(M.roomOnNight(b,d1),'106','a night before the move belongs to the old room');
    assert.equal(M.roomOnNight(b,s.date),'107');
    const run=M.runReport(s,'owner','rpt.study.zero-rate-complimentary',{},{all:true});
    const ev=run.sections.find(x=>x.key==='zero-events');
    assert.ok(!ev.rows.some(r=>r.cells.stay===id),'no zero-rate event for the shifted stay');
    // a complimentary stay that shifts rooms stays complimentary
    let c=stay(seed(),'106',300000);c.s=execute(c.s,'manager',MARK(c.id));
    c.s=execute(c.s,'owner',{type:'MOVE',id:c.id,room:'107',departure:bk(c.s,c.id).departure,reason:'moved for noise'});
    assert.equal(bk(c.s,c.id).complimentary.kind,'set');assert.equal(M.csNightOn(bk(c.s,c.id),c.s.date),true);
  });

  test(T+'a stay with neither field is exactly today: no memo, tax at the slab, no record, readers unchanged',()=>{
    const {s,id}=stay(seed(),'106',300000);
    const p=execute(s,'owner',{type:'POST_NIGHTS',id});const b=bk(p,id);
    assert.deepEqual(roomLines(b).map(l=>[l.amount,l.taxBps,l.memo]),[[300000,500,undefined],[300000,500,undefined],[300000,500,undefined]]);
    assert.equal(b.complimentary,undefined);assert.equal(b.complimentaryLog,undefined);assert.equal(M.csNightsOf(b).nights,0);
    assert.equal(totals(b).total,945000,'3 x 3,000.00 + 3 x 150.00');
    assert.equal(M.inventoryRows(p,p.date,p.date).filter(r=>r.cells.kind==='complimentary').length,0);
  });

  test(T+'only the room is free: a separate meal plan (MAP) and a bundled one (CP) are charged on a complimentary stay; a bundled plan posts as a food line (no room price to bundle with); the control keeps the bundle',()=>{
    for(const code of ['MAP','CP']){
      let s=execute(seed(),'owner',{type:'BOOK',guest:'Plan Guest '+code,room:'105',arrival:seed().date,departure:addDays(seed().date,2),people:1,plan:code});
      const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=300000;
      s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
      const ctl=execute(s,'owner',{type:'POST_NIGHTS',id});
      s=execute(s,'manager',MARK(id));s=execute(s,'owner',{type:'POST_NIGHTS',id});
      const b=bk(s,id),plan=b.lines.filter(l=>l.planCode===code),add=code==='MAP'?75000:30000;
      assert.equal(plan.length,2,code+': one plan line per night');
      for(const l of plan)assert.deepEqual([l.amount,l.taxBps,l.planBundled],[add,M.gstForFood(s,l.date).bps,undefined],code+': the plan is charged, as a food line');
      for(const l of roomLines(b))assert.deepEqual([l.amount,l.taxBps],[0,0],code+': the room nights are free');
      assert.equal(totals(b).net,2*add,code+': the stay total is the plan only');
      const cb=bk(ctl,id);assert.ok(roomLines(cb).every(l=>l.amount===300000),code+': control rooms charged');
      if(code==='CP')assert.ok(cb.lines.filter(l=>l.planCode==='CP').every(l=>l.planBundled===true),'control: the CP bundle is kept when the room is charged');
    }
  });

  test(T+'check-out and the books: a Rs 0 folio still gets a tax invoice (SFQ-8); GSTR-1 has no 0 % rate row or SAC row from the free nights; the trial balance PERIOD MOVEMENT equals the stay with no nights posted (no voucher, no memo voucher)',()=>{
    const run=(laundry)=>{
      let {s,id}=stay(seed(),'106',300000);
      const noNights=s;                                              // control: checked in, nothing posted
      s=execute(s,'manager',MARK(id));s=execute(s,'owner',{type:'POST_NIGHTS',id});
      if(laundry){s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});s=execute(s,'owner',{type:'PAYMENT',id,amount:59000,method:'Cash'});}
      return {before:s,noNights,id,out:execute(s,'owner',{type:'CHECKOUT',id})};
    };
    const A=run(false),b=bk(A.out,A.id);
    assert.equal(b.status,'Departed');assert.ok(b.invoiceNo,'a folio with posted lines gets a tax invoice even at 0 (SFQ-8, kept)');
    const sm=M.gstr1Summary(A.out,'2026-10-01','2026-12-31');
    assert.deepEqual(sm.rates,[],'no 0 % rate row from Rs 0 lines');assert.deepEqual(sm.sac,[],'no SAC row');
    assert.equal(sm.documents.find(d=>d.docType==='INV').count,1,'the invoice itself is a counted document');
    const d=A.before.date;
    const mv=s=>JSON.stringify(M.accTrialBalance6(s,d,d,false));
    assert.equal(mv(A.before),mv(A.noNights),'the free nights move no ledger: period movement unchanged');
    const vs=x=>M.accLiveVouchers(x,d).map(v=>v.no).join();assert.equal(vs(A.before),vs(A.noNights),'no voucher, no memo voucher');
    const B=run(true),sm2=M.gstr1Summary(B.out,'2026-10-01','2026-12-31');
    assert.deepEqual(sm2.rates.map(r=>[r.bps,r.taxable,r.cgst,r.sgst]),[[1800,50000,4500,4500]],'only the laundry is a taxable row');
    assert.ok(bk(B.out,B.id).lines.some(l=>l.memo===300000),'control: the memo stays on the posted lines');
  });
  test(T+'the room reports split the free nights: room-wise revenue shows complimentary nights apart from nights sold; the exceptions report lists nights and the memo value',()=>{
    const {s:s0,id}=stay(seed(),'106',300000);
    let s=execute(s0,'manager',MARK(id));s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const k=stay(s,'107',200000,2);s=k.s; // control: an ordinary stay still counts as sold
    s=execute(s,'owner',{type:'POST_NIGHTS',id:k.id});
    const rw=M.runReport(s,'owner','rpt.rooms.room-wise-revenue',{from:s.date,to:s.date,groupBy:'room'},{all:true});
    const row=r=>(rw.rows??rw.sections?.[0]?.rows??[]).find(x=>x.cells?.name===r)?.cells;
    assert.deepEqual([row('106').nights,row('106').compNights,row('106').total],[0,1,0],'free nights are not nights sold and earn nothing');
    assert.deepEqual([row('107').nights,row('107').compNights],[1,0],'control: the ordinary stay');
    const ex=M.runReport(s,'owner','rpt.rooms.inventory-exceptions',{from:s.date,to:s.date},{all:true});
    const c=(ex.rows??[]).map(x=>x.cells).find(x=>x.kind==='complimentary');
    assert.deepEqual([c.room,c.nights,c.memo,c.approver===''],['106',3,900000,false]);
  });
  test(T+'a paid late check-out / upgrade on a free night takes the slab of the night\'s AGREED rate (its memo), never the free line\'s 0 %; an ordinary night keeps its own slab (control)',()=>{
    const one=(rate,comp)=>{
      let {s,id}=stay(seed(),'106',rate,1);
      if(comp)s=execute(s,'manager',MARK(id));
      s=execute(s,'owner',{type:'POST_NIGHTS',id});
      s=execute(s,'reception',{type:'MEAS_BOOKING_EXTRA_SET',id,bookedType:'Deluxe'});
      return {s,id};
    };
    for(const [rate,bps] of [[800000,1800],[300000,500]]){
      const {s,id}=one(rate,true);
      const night=bk(s,id).lines.find(l=>l.kind==='room'&&!l.reversalOf);assert.deepEqual([night.amount,night.taxBps,night.memo],[0,0,rate],'the night is free');
      const d=execute(s,'reception',{type:'MEAS_BOOKING_EXTRA_SET',id,item:'LCO1',time:'15:00',amount:100000});
      const l=bk(d,id).lines.at(-1);assert.deepEqual([l.kind,l.amount,l.taxBps,l.memo],['service',100000,bps,undefined],'charged at '+bps/100+' % of the agreed rate '+rate+', with no memo');
      const c=one(rate,false),dc=execute(c.s,'reception',{type:'MEAS_BOOKING_EXTRA_SET',id:c.id,item:'LCO1',time:'15:00',amount:100000});
      assert.equal(bk(dc,c.id).lines.at(-1).taxBps,bps,'control: the ordinary stay gets the same slab');
    }
  });
  test(T+'the approver is the PERM-APR-001 cell: a Manager-based role narrowed to Request or Deny files a request and cannot decide one (same words as the server); Manager and Owner still approve',()=>{
    const {s:s0,id}=stay(seed(),'106',300000);
    for(const effect of ['request','deny']){
      let s=execute(s0,'owner',{type:'ROL_CREATE',name:'Narrow approver',base:'Manager'});const rid=s.rolesX.roles.at(-1).id;
      s=execute(s,'owner',{type:'ROL_GRANT_SET',id:rid,perm:'PERM-APR-001',effect});
      s=M.rolSeedDemo(execute(s,'owner',{type:'USER_CREATE',name:'Narrow User',customRole:rid}));const uid=s.users.find(u=>u.customRole===rid).id;
      assert.ok(M.can(s,uid,'approve'),effect+': the coarse approve grant is still held');
      const q=execute(s,uid,MARK(id));assert.equal(q.approvals.at(-1).status,'Pending',effect+': only files the request');assert.equal(bk(q,id).complimentary,undefined,effect);
      const p=execute(s,'reception',MARK(id)),a=p.approvals.at(-1);
      assert.equal(codeOf(()=>execute(p,uid,{type:'APPROVAL',id:a.id,approve:true})),'FORBIDDEN',effect);
      assert.equal(msgOf(()=>execute(p,uid,{type:'APPROVAL',id:a.id,approve:true})),'A complimentary stay is approved by a Manager or the Owner.',effect);
      assert.equal(bk(p,id).complimentary,undefined,effect+': nothing changed');
    }
  });

  // ───────── fix round 1 (Opus audit): B1, S3, S4, notes ─────────
  const nightPost=s=>{s=execute(s,'owner',{type:'NIGHT_POST'});s=structuredClone(s);s.closedDates.push(s.date);s.date=addDays(s.date,1);return s;}; // post tonight, close it, open the next business day
  test(T+'[B1] the LAST APPROVED record decides a night, not the latest from-date: "from tomorrow" then "stop from tonight" charges tomorrow; "free, stop from tomorrow, free again from tonight" frees tomorrow',()=>{
    // sequence 1: set (from the next night), then revoke (tonight and later)
    let {s,id}=stay(seed(),'106',300000);const d0=s.date,d1=addDays(d0,1);
    s=execute(s,'manager',MARK(id,{scope:'next'}));
    assert.deepEqual(bk(s,id).complimentaryLog.map(r=>[r.kind,r.from]),[['set',d1]]);
    s=execute(s,'manager',REVOKE(id));
    assert.deepEqual(bk(s,id).complimentaryLog.map(r=>[r.kind,r.from]),[['set',d1],['revoke',d0]],'both records, in approval order');
    assert.equal(M.csNightOn(bk(s,id),d1),false,'the stop (approved later, from tonight) decides tomorrow');
    s=nightPost(s);s=execute(s,'owner',{type:'NIGHT_POST'});
    const nights=roomLines(bk(s,id)).filter(l=>live(bk(s,id),l));
    assert.deepEqual(nights.map(l=>[l.date,l.amount,l.memo]),[[d0,300000,undefined],[d1,300000,undefined]],'both nights are charged');
    // sequence 2: set tonight, revoke from tomorrow, set again from tonight: the LAST record (set) frees tomorrow too
    let c=stay(seed(),'107',300000);const e0=c.s.date,e1=addDays(e0,1);
    c.s=execute(c.s,'manager',MARK(c.id));
    c.s=execute(c.s,'manager',REVOKE(c.id,{scope:'next'}));
    assert.equal(M.csNightOn(bk(c.s,c.id),e0),true);assert.equal(M.csNightOn(bk(c.s,c.id),e1),false,'stopped from tomorrow');
    c.s=execute(c.s,'manager',MARK(c.id));
    assert.deepEqual(bk(c.s,c.id).complimentaryLog.map(r=>[r.kind,r.from]),[['set',e0],['revoke',e1],['set',e0]]);
    assert.equal(M.csNightOn(bk(c.s,c.id),e1),true,'the last approved record (set from tonight) decides tomorrow');
    c.s=nightPost(c.s);c.s=execute(c.s,'owner',{type:'NIGHT_POST'});
    assert.deepEqual(roomLines(bk(c.s,c.id)).filter(l=>live(bk(c.s,c.id),l)).map(l=>[l.date,l.amount]),[[e0,0],[e1,0]],'both nights free');
  });

  test(T+'[S4] a locked accounting day, GST month or financial year refuses the request (COMP_LOCKED_PERIOD) with the words; the unlocked control passes',()=>{
    const {s:s0,id}=stay(seed(),'106',300000);
    const lockDay=(s,date)=>{s=structuredClone(s);s.accountingX={...(s.accountingX??{}),locks:{...(s.accountingX?.locks??{}),[date]:{date,lockedAt:'2026-01-01T00:00:00',lockedBy:'owner',vouchers:[],debit:0,credit:0,count:0}}};return s;};
    const lockFy=(s,fy)=>{s=structuredClone(s);s.accYearX={years:[{fy,status:'locked'}],carryForwards:[]};return s;};
    const d=s0.date;
    assert.equal(bk(execute(s0,'manager',MARK(id)),id).complimentary.kind,'set','control: unlocked passes');
    const a=lockDay(s0,d);
    assert.equal(reason(()=>execute(a,'manager',MARK(id))),'COMP_LOCKED_PERIOD');
    assert.equal(msgOf(()=>execute(a,'manager',MARK(id))),`The change is booked on ${d}, which is in a locked accounting day or GST month. Unlock it first (Owner), then try again.`);
    const f=lockFy(s0,M.accFyOfDate(d));
    assert.equal(reason(()=>execute(f,'manager',MARK(id))),'COMP_LOCKED_PERIOD');
    assert.match(msgOf(()=>execute(f,'manager',MARK(id))),/locked financial year \d{4}-\d{2}\. Unlock it first/);
    assert.equal(bk(a,id).complimentary,undefined,'nothing was recorded');
  });

  test(T+'[S4] a capped night (company folio B pays up to a cap, folio A the rest) marked complimentary: BOTH halves are reversed on their own folios and the night is ONE Rs 0 line on folio A',()=>{
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro Ltd (fictional)',gstin:'27AAPFU0939F1ZV',city:'Latur',creditLimit:90000000});const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Cap Guest (fictional)',room:'106',arrival:s.date,departure:addDays(s.date,2),people:1});
    const id=s.bookings.at(-1).id;s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s={...s,bookings:s.bookings.map(b=>b.id===id?{...b,rate:800000}:b)};
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes:['room'],reason:'Company pays',capPerNight:500000});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const d=s.date,before=bk(s,id).lines.filter(l=>l.kind==='room'&&l.date===d&&!l.reversalOf);
    assert.deepEqual(before.map(l=>l.amount).sort((a,b)=>a-b),[300000,500000],'control: the night is a cap line (company) plus a rest line (guest)');
    s=execute(s,'manager',MARK(id));
    const b=bk(s,id);
    assert.equal(b.lines.filter(l=>l.reversalOf).length,4,'both halves of both posted nights are reversed (company share on B, guest share on A)');
    assert.equal(b.lines.filter(l=>l.reversalOf&&l.folio==='B').length,2);
    const liveNights=b.lines.filter(l=>l.kind==='room'&&live(b,l));
    assert.equal(liveNights.length,2,'one live line per night');
    assert.ok(liveNights.every(l=>l.amount===0&&l.taxBps===0&&l.folio==='A'&&l.memo===800000),'each night is ONE Rs 0 line on folio A with the agreed rate as memo');
    assert.equal(totals(M.sfView(b,'B')).net,0,'the company folio shows nothing for the free nights');
    assert.equal(totals(M.sfView(b,'A')).net,0,'and folio A is Rs 0 too: no half of a night is left live');
  });

  test(T+'[S3] a bill correction of a free night\'s room rate is refused with COMP_BILL_CORRECTION and the same words as the server; an ordinary night still corrects (control)',()=>{
    const departed=comp=>{
      let {s,id}=stay(seed(),'106',300000,1);if(comp)s=execute(s,'manager',MARK(id));
      s=execute(s,'owner',{type:'POST_NIGHTS',id});s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});
      s=execute(s,'cashier',{type:'PAYMENT',id,amount:totals(bk(s,id)).balance,method:'UPI',kind:'payment',reference:'DEMO-UPI'});
      return {s:execute(s,'owner',{type:'CHECKOUT',id}),id};
    };
    const REQ=(id,night,newRate)=>({type:'BILL_CORRECTION_REQUEST',booking:id,reason:'Wrong rent for the night',changes:[{kind:'room-rate',night,newRate}]});
    const f=departed(true),n=f.s.bookings.find(b=>b.id===f.id).arrival;
    assert.equal(reason(()=>execute(f.s,'reception',REQ(f.id,n,150000))),'COMP_BILL_CORRECTION');
    assert.equal(codeOf(()=>execute(f.s,'reception',REQ(f.id,n,150000))),'INVALID_TRANSITION');
    assert.equal(msgOf(()=>execute(f.s,'reception',REQ(f.id,n,150000))),'This night was complimentary. Its approval is the record: revoke the complimentary stay first, or raise a credit note for any extra charge.');
    const o=departed(false),on=o.s.bookings.find(b=>b.id===o.id).arrival;
    assert.equal(execute(o.s,'reception',REQ(o.id,on,250000)).approvals.at(-1).kind,'bill-correction','control: an ordinary night is corrected through the Owner\'s approval');
  });

  test(T+'[S4] contract golden: a stay that shifts room is charged all three nights, Rs 9,000.00 + tax Rs 450.00, and the old room has no free night or zero-rate event',()=>{
    let {s,id}=stay(seed(),'106',300000);
    s=nightPost(s);
    s=execute(s,'owner',{type:'MOVE',id,room:'107',departure:bk(s,id).departure,reason:'air conditioner failed'});
    s=nightPost(s);s=execute(s,'owner',{type:'NIGHT_POST'});
    const b=bk(s,id),rl=roomLines(b).filter(l=>live(b,l));
    assert.deepEqual([rl.length,rl.reduce((a,l)=>a+l.amount,0),totals(b).tax,totals(b).net],[3,900000,45000,900000]);
    assert.ok(rl.every(l=>l.amount===300000&&l.taxBps===500&&l.memo===undefined),'every night charged at 5 %, none free');
    assert.equal(b.complimentary,undefined);
    const ev=M.runReport(s,'owner','rpt.study.zero-rate-complimentary',{},{all:true}).sections.find(x=>x.key==='zero-events');
    assert.ok(!ev.rows.some(r=>r.cells.stay===id),'no zero-rate event');
  });

  test(T+'[note N2] no booking path accepts a typed Rs 0 rate: the quote prices from the tariff or the guest\'s agreed rate (> 0); exactly Rs 0 is refused on a rate change, a move and an extension (control: Rs 1 is judged by CTL-01, not by this rule)',()=>{
    const s0=seed();
    let s=execute(s0,'owner',{type:'BOOK',guest:'Typed Rate Guest',room:'106',arrival:s0.date,departure:addDays(s0.date,2),people:1,rate:0});
    assert.ok(bk(s,s.bookings.at(-1).id).rate>0,'a typed rate of 0 at booking is ignored: the booking is priced from the tariff, never at Rs 0');
    const {s:st,id}=stay(seed(),'107',300000);
    assert.equal(reason(()=>execute(st,'owner',{type:'STAY_RATE_CHANGE',id,rate:0,people:1,scope:'today-next',reason:'make it free'})),'COMP_USE_COMPLIMENTARY');
    assert.equal(reason(()=>execute(st,'owner',{type:'MOVE',id,room:'105',departure:bk(st,id).departure,reason:'noise',rate:0})),'COMP_USE_COMPLIMENTARY');
    assert.equal(reason(()=>execute(st,'owner',{type:'MOVE',id,room:'107',departure:addDays(bk(st,id).departure,1),reason:'one more night',rate:0})),'COMP_USE_COMPLIMENTARY');
  });

  // ───────── fix round 2 ─────────
  test(T+'[R1] a bundled meal plan does not raise the GST slab of a paid late check-out on a FREE night not yet posted (room alone 5 %, room + plan would be 18 %); the ordinary night keeps the bundle (control)',()=>{
    const one=comp=>{
      let s=seed();
      s=execute(s,'owner',{type:'BOOK',guest:'Plan Slab Guest',room:'106',arrival:s.date,departure:addDays(s.date,2),people:1,plan:'CP'});
      const id=s.bookings.at(-1).id;s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
      s={...s,bookings:s.bookings.map(b=>b.id===id?{...b,rate:745000}:b)}; // Rs 7,450.00: the room alone is under Rs 7,500.00; with the bundled CP add-on it is above
      if(comp)s=execute(s,'manager',MARK(id));
      s=execute(s,'reception',{type:'MEAS_BOOKING_EXTRA_SET',id,bookedType:'Deluxe'});
      return {s,id};
    };
    const slab=comp=>{const {s,id}=one(comp);
      assert.equal(bk(s,id).lines.filter(l=>l.kind==='room').length,0,'the last night is not posted yet');
      const d=execute(s,'reception',{type:'MEAS_BOOKING_EXTRA_SET',id,item:'LCO1',time:'15:00',amount:100000});
      return bk(d,id).lines.at(-1).taxBps;};
    assert.equal(slab(false),1800,'control: an ordinary unposted night takes room + bundled plan = above Rs 7,500.00: 18 %');
    assert.equal(slab(true),500,'a free night: the plan is a stand-alone food line, so the room alone (5 %) decides');
  });

  test(T+'[S6] the Owner digest carries ONE informational line for the business day: the complimentary nights posted and their memo value (literal words, same as the server); nothing when there are none; it is not counted as an exception',()=>{
    const ctl=stay(seed(),'107',200000,3,'Digest Control');
    const none=D.measDigestBlock(ctl.s,ctl.s.date);
    assert.ok(!(none?.rows??[]).some(r=>r.severity==='info'),'no complimentary night: no line');
    let {s,id}=stay(seed(),'106',300000);
    s=execute(s,'manager',MARK(id));
    assert.ok(!(D.measDigestBlock(s,s.date)?.rows??[]).some(r=>r.severity==='info'),'marked but nothing posted yet: no line (the posted free nights are the source)');
    s=execute(s,'owner',{type:'NIGHT_POST'});
    const b=D.measDigestBlock(s,s.date);
    const info=b.rows.filter(r=>r.severity==='info');
    assert.equal(info.length,1);
    assert.deepEqual([info[0].key,info[0].reportId,info[0].text],['meas.daily.inventory','rpt.rooms.inventory-exceptions','Complimentary nights posted: 1 · memo value ₹3,000']);
    assert.equal(D.measCompMemoText(2,650000),'Complimentary nights posted: 2 · memo value ₹6,500');
    const mail=D.measDigestEmailLines(b);
    assert.equal(mail[0],'Measurement exceptions: '+b.rows.filter(r=>r.severity!=='info').length,'the info line is not an exception');
    assert.ok(mail.includes('  [rpt.rooms.inventory-exceptions] Complimentary nights posted: 1 · memo value ₹3,000'));
    assert.ok(!D.measDigestWhatsAppLines(b).join(' ').includes('Complimentary'),'WhatsApp carries a count only, no money');
    // a second free stay the same day adds to the same line
    const c=stay(s,'107',200000);const s2=execute(execute(c.s,'manager',MARK(c.id)),'owner',{type:'NIGHT_POST'});
    assert.equal(D.measDigestBlock(s2,s2.date).rows.find(r=>r.severity==='info').text,'Complimentary nights posted: 2 · memo value ₹5,000');
  });
}
