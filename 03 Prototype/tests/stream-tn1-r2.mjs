// TN1 note 12 R2 · the phone "Who pays" card saves its plan step by step. A save that fails halfway must not leave the old room folio without its cap:
// the plan queues folio removals last, and mfRoutingUndo gives a cleared folio its routes and cap back while nobody else holds the room. Fictional data.
import {build} from 'esbuild';
export async function register({test,M,assert}){
  const {seed,execute}=M;
  const T='[TN1-R2] ';
  await build({entryPoints:['src/mobile/frontdesk/routing.ts'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/tn1-r2-routing.mjs',logLevel:'error'});
  const R=await import('./.generated/tn1-r2-routing.mjs?'+Date.now());
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  /** Stay whose room is paid by company X (folio B) with a Rs 2,000 cap; company Y exists and is ready to take over. */
  function stay(){
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro Ltd (fictional)',gstin:'27AAPFU0939F1ZV',city:'Latur',creditLimit:90000000});
    const x='company:'+s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Marathwada Tools Ltd (fictional)',gstin:'27AAACM1234C1Z5',city:'Latur',creditLimit:90000000});
    const y='company:'+s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'R2 Guest (fictional)',room:'105',arrival:s.date,departure:addDays(s.date,3),people:1});
    const id=s.bookings.at(-1).id;s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:x.slice(8)},routes:['room'],reason:'Company pays the room',capPerNight:200000});
    return {s,id,x,y};
  }
  const folioB=(s,id)=>bk(s,id).folios.find(f=>f.id==='B');

  // ── TN1 measurement twins (prototype side of the server fixes F-2 and the zero-amount night) ──
  await build({stdin:{contents:`export {pickupNights} from './src/domain/reports/meas-revenue/pickup-pace.ts';export {packSummary} from './src/domain/reports/study-pack/management-pack.ts';`,
    resolveDir:process.cwd(),loader:'ts'},bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/tn1-meas.mjs',logLevel:'error'});
  const X=await import('./.generated/tn1-meas.mjs?'+Date.now());
  test('[TN1-F2] pickup pace: a no-show booking leaves the books on its arrival date (as of an earlier date it still counts)',()=>{
    let s=seed();
    s=execute(s,'owner',{type:'BOOK',guest:'No Show Guest (fictional)',room:'105',arrival:s.date,departure:addDays(s.date,2),people:1});
    const id=s.bookings.at(-1).id;
    s={...s,bookings:s.bookings.map(b=>b.id===id?{...b,arrival:addDays(s.date,-1),departure:addDays(s.date,1)}:b)}; // the arrival day has passed
    const arr=bk(s,id).arrival,dep=bk(s,id).departure;
    const released=st=>X.pickupNights(st,'').filter(n=>n.night>=arr&&n.night<dep&&n.cancelled===arr).length;
    const before=released(s);
    s={...s,bookings:s.bookings.map(b=>b.id===id?{...b,status:'No show'}:b)};
    assert.equal(released(s)-before,2,'both nights of the no-show are released on the arrival date');
  });
  test('[TN1-ZERO] management pack summary: a Rs 0 room line is slept but not a charged night (ADR over charged nights)',()=>{
    let s=seed();
    s=execute(s,'owner',{type:'BOOK',guest:'Zero Night Guest (fictional)',room:'105',arrival:s.date,departure:addDays(s.date,2),people:1});
    const id=s.bookings.at(-1).id;
    const d0=addDays(s.date,-2),d1=addDays(s.date,-1);
    s={...s,bookings:s.bookings.map(b=>b.id===id?{...b,status:'Departed',lines:[{id:'z1',kind:'room',label:'Room night',amount:200000,date:d0,taxBps:500},{id:'z2',kind:'room',label:'Room night',amount:0,date:d1,taxBps:0}]}:b)};
    const sm=X.packSummary(s,d0,d1);
    const mine=sm.months.reduce((a,m)=>({n:a.n+m.roomNights,c:a.c+m.chargedNights,r:a.r+m.roomRevenue}),{n:0,c:0,r:0});
    assert.ok(mine.n>=2);
    const before=X.packSummary({...s,bookings:s.bookings.filter(b=>b.id!==id)},d0,d1).fy;
    assert.equal(sm.fy.roomNights-before.roomNights,2,'both nights slept');
    assert.equal(sm.fy.chargedNights-before.chargedNights,1,'only the Rs 2,000 night is charged');
    assert.equal(sm.fy.roomRevenue-before.roomRevenue,200000);
  });

  test('[TN1-ZERO] A4: a comped night that was already posted and a room night moved between folios are counted once, as the server pack counts them',()=>{
    // server (SqlStudyPackFacts.NightsSql excludes reversed_by_charge_id): comp-after-posting = 1 night slept, 0 charged, Rs 0; moved night = 1 slept, 1 charged, Rs 4,500
    const night=(s,id)=>bk(s,id).lines.filter(l=>l.kind==='room'&&!l.reversalOf)[0];
    // (a) comp after posting
    let s=execute(seed(),'owner',{type:'BOOK',guest:'Comp After Posting (fictional)',room:'106',arrival:seed().date,departure:addDays(seed().date,1),people:1});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=450000;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const d=night(s,id).date,empty=sm=>({n:sm.fy.roomNights,c:sm.fy.chargedNights,r:sm.fy.roomRevenue});
    const base=empty(X.packSummary({...s,bookings:s.bookings.filter(b=>b.id!==id)},d,d));
    const posted=empty(X.packSummary(s,d,d));
    assert.deepEqual([posted.n-base.n,posted.c-base.c,posted.r-base.r],[1,1,450000],'the posted night counts once');
    const c=execute(s,'manager',{type:'STAY_COMPLIMENTARY',id,reason:"owner's guest"});
    const comp=empty(X.packSummary(c,d,d));
    assert.deepEqual([comp.n-base.n,comp.c-base.c,comp.r-base.r],[1,0,0],'prototype = server: slept 1, charged 0, revenue Rs 0 (before the fix 1 / 1 / Rs 4,500: the memo value counted as revenue)');
    // (b) a room night moved between folios
    let t=execute(seed(),'owner',{type:'BOOK',guest:'Moved Night (fictional)',room:'105',arrival:seed().date,departure:addDays(seed().date,1),people:1});
    const mid=t.bookings.at(-1).id;t=structuredClone(t);bk(t,mid).rate=450000;
    t=execute(t,'owner',{type:'REGISTER',id:mid});t=execute(t,'owner',{type:'CHECKIN',id:mid});
    t=execute(t,'owner',{type:'SF_FOLIO_OPEN',id:mid,payer:{kind:'guest',name:'Brother (fictional)'},routes:[],reason:'Brother pays what is moved'});
    t=execute(t,'owner',{type:'POST_NIGHTS',id:mid});
    const rn=night(t,mid);
    t=execute(t,'owner',{type:'SF_LINE_MOVE',id:mid,lineId:rn.id,toFolio:'B',reason:'Brother pays the night'});
    const b0=empty(X.packSummary({...t,bookings:t.bookings.filter(b=>b.id!==mid)},rn.date,rn.date)),b1=empty(X.packSummary(t,rn.date,rn.date));
    assert.deepEqual([b1.n-b0.n,b1.c-b0.c,b1.r-b0.r],[1,1,450000],'prototype = server: the moved night is one slept, one charged night (before the fix 2 charged, Rs 9,000)');
  });

  test(T+'a swap of the room company plans give-back, open, and the removal of the old folio LAST',()=>{
    const {s,id,y}=stay();
    const plan=R.mfRoutingPlan(bk(s,id),{room:y,extras:'guest'},'k');
    assert.deepEqual(plan.map(c=>c.type),['SF_ROUTE_SET','SF_FOLIO_OPEN','SF_FOLIO_REMOVE']);
    assert.equal(plan[0].capPerNight,null);assert.deepEqual(plan[0].routes,[]);
    assert.equal(plan[2].folio,'B');
  });

  test(T+'step 2 (open the new company) fails after the give-back cleared the cap: the undo puts routes and cap back, B still holds the room, nothing is lost',()=>{
    let {s,id,y}=stay();
    const before=bk(s,id),plan=R.mfRoutingPlan(before,{room:y,extras:'guest'},'k');
    s=execute(s,'reception',plan[0]);                                             // step 1 ran: B gave the room back and its cap ended with it
    assert.equal(folioB(s,id).capPerNight,undefined);assert.deepEqual(folioB(s,id).routes,[]);
    const undo=R.mfRoutingUndo(before,plan,1,bk(s,id));                           // step 2 (index 1) failed
    assert.equal(undo.length,1);assert.equal(undo[0].folio,'B');assert.equal(undo[0].capPerNight,200000);assert.deepEqual(undo[0].routes,['room']);
    for(const u of undo)s=execute(s,'reception',u);
    assert.deepEqual([folioB(s,id).routes,folioB(s,id).capPerNight,!!folioB(s,id).removedAt],[['room'],200000,false]);
    assert.deepEqual(R.mfRoutingPlan(bk(s,id),{room:R.mfCurrentRouting(bk(s,id)).room,extras:'guest'},'k2'),[],'the booking is back to its old routing: nothing left to change');
  });

  test(T+'A6: when only the final folio removal fails, the routing already succeeded and the undo is skipped (a failure of the give-back step is still undone)',()=>{
    let {s,id}=stay();
    const before=bk(s,id),plan=R.mfRoutingPlan(before,{room:'guest',extras:'guest'},'k');      // the company gives the room back to the guest: give-back, then the removal
    assert.deepEqual(plan.map(c=>c.type),['SF_ROUTE_SET','SF_FOLIO_REMOVE']);
    s=execute(s,'reception',plan[0]);                                                          // step 1 ran; step 2 (the removal, index 1) failed
    assert.deepEqual(R.mfRoutingUndo(before,plan,1,bk(s,id)),[],'nothing is put back: the room stays with the guest, as the save intended');
    assert.equal(R.mfRoutingUndo(before,plan,2,bk(s,id)).length,0,'out of range (every step ran): nothing');
    // control: the same plan with a failure of the give-back itself (nothing ran yet) restores nothing either; a failed step AFTER the give-back that is not a removal would restore
    const plan2=[plan[0],{...plan[0],key:'k2'}];
    assert.equal(R.mfRoutingUndo(before,plan2,1,bk(s,id)).length,1,'a failed non-removal step after the give-back still puts the cap back');
  });

  test(T+'nothing to undo when the failing step is the first, when the room already went to someone else, or when the folio had no cap',()=>{
    let {s,id,y}=stay();
    const before=bk(s,id),plan=R.mfRoutingPlan(before,{room:y,extras:'guest'},'k');
    assert.deepEqual(R.mfRoutingUndo(before,plan,0,before),[],'step 1 itself failed: nothing ran');
    s=execute(s,'reception',plan[0]);s=execute(s,'reception',plan[1]);              // the new company took the room
    assert.deepEqual(R.mfRoutingUndo(before,plan,2,bk(s,id)),[],'the room is held by the new payer: the old cap legitimately ended');
    // a folio without a cap
    let t=stay();let s2=execute(t.s,'owner',{type:'SF_ROUTE_SET',id:t.id,folio:'B',routes:['room'],reason:'No cap any more',capPerNight:null});
    const b2=bk(s2,t.id),p2=R.mfRoutingPlan(b2,{room:t.y,extras:'guest'},'k3');
    assert.equal(p2[0].capPerNight,undefined);assert.deepEqual(R.mfRoutingUndo(b2,p2,1,b2),[]);
  });

  test('[TN1-PM] payment-method lookup order: current name, earlier names, code, name ignoring case (trimmed like the server)',()=>{
    const row=(id,code,name,sortOrder)=>({id,code,name,sortOrder,active:true,kind:'upi',settlesTo:M.MNY_BANK,needsReference:true,usableAt:['frontdesk'],ledger:'1010'});
    const hist=(id,rowId,code,old,nw)=>({id,master:'paymentMethods',rowId,code,field:'name',old,new:nw,by:'owner',at:'2026-10-21T10:00'});
    const s={...seed(),mastersX:{rows:{paymentMethods:[row('pm-qr','QR','UPI QR',10),row('pm-wal','WAL2','wallet',20),row('pm-cnt','COUNTER','Counter',30)]},
      history:[hist('h1','pm-qr','QR','Wallet','UPI QR'),hist('h2','pm-qr','QR','Counter UPI','UPI QR')]}};
    assert.equal(M.mnyMethod(s,'Wallet').id,'pm-qr','an earlier name beats the case-different current name of another row');
    assert.equal(M.mnyMethod(s,'wallet').id,'pm-wal','the exact current name wins for its own receipts');
    assert.equal(M.mnyMethod(s,'counter').id,'pm-cnt');
    assert.equal(M.mnyMethod(s,'Counter UPI').id,'pm-qr');
    assert.equal(M.mnyMethod(s,'  Counter UPI ').id,'pm-qr','A10: trimmed on every step');
    assert.equal(M.mnyMethod(s,'WAL2').id,'pm-wal');
    // CU-PAY-B example: an earlier name beats another row's code
    const s2={...seed(),mastersX:{rows:{paymentMethods:[row('pm-a','PAYTM','Paytm',10),row('pm-b','WALLET','Wallet Pay',20)]},history:[hist('h3','pm-a','PAYTM','Wallet','Paytm')]}};
    assert.equal(M.mnyMethod(s2,'Wallet').id,'pm-a');
    assert.equal(M.mnyMethod(s2,'WALLET').id,'pm-b','no earlier name matches: the code');
  });
}
