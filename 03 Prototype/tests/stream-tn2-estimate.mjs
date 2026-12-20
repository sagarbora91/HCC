// TN2 · inventory note 4 (a single-folio company stay under-counts meal plans in the estimate) and the flash report's Comps row (DEC-266 is built).
// Fictional data on the BASE fixture. Money is integer paise. Hand figures (stay of 2 nights at Rs 3,000.00 = 300000, room slab 5 %, food slab 5 %, 1 guest):
//   no plan:            2 × (3,000.00 + 150.00)                                   = 630000 (what the estimate showed before this fix, with or without a plan)
//   MAP (separate Rs 750.00 a guest night): 2 × (3,150.00 + 750.00 + 37.50)        = 787500
//   CP (bundled Rs 300.00, rides with the night, both at the slab of 3,300.00 = 5 %): 2 × (3,150.00 + 300.00 + 15.00) = 693000
export function register({test,M,assert}){
  const {seed,execute}=M;
  const T='[TN2-EST] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  /** In-house-to-be stay of 2 nights at 3,000.00 in room 105, billed to a new company account by the booking's own link (single folio: no company folio). */
  function companyStay(plan){
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Estimate Co (fictional)',gstin:'27AAPFU0939F1ZV',city:'Latur',creditLimit:5000000});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Estimate Test Guest',room:'105',arrival:s.date,departure:addDays(s.date,2),people:1,...(plan?{plan}:{})});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=300000;
    s=execute(s,'owner',{type:'BOOKING_COMPANY',id,account:co});
    return {s,id,co};
  }
  test(T+'a single-folio company stay counts a separate plan (MAP) for every unposted night: 787500, not 630000',()=>{
    const {s,id,co}=companyStay('MAP'),b=bk(s,id);
    assert.equal(M.catPlanNightLine(s,b,b.arrival).taxBps,500,'food slab 5 % (the hand figure below assumes it)');
    assert.equal(M.sfStayExposureFor(s,b,co),787500);
    assert.equal(M.grpBookingExposure(s,b),787500);
    assert.equal(M.grpExposure(s,M.grpSlice(s).companies.find(c=>c.id===co)),787500,'the company exposure counts the stay once, with its plan');
    assert.equal(M.grpBookingExposure(s,b,false),630000,'the group ledger member estimate never counted plans');
  });
  test(T+'a single-folio company stay counts a bundled plan (CP) with the night at the composite slab: 693000',()=>{
    const {s,id,co}=companyStay('CP'),b=bk(s,id);
    assert.equal(M.sfStayExposureFor(s,b,co),693000);
  });
  test(T+'a stay with no plan is unchanged (630000) and a posted night is not counted twice with its plan line',()=>{
    const {s:s0,id,co}=companyStay(undefined);
    assert.equal(M.sfStayExposureFor(s0,bk(s0,id),co),630000);
    let {s,id:id2,co:co2}=companyStay('MAP');
    s=execute(s,'owner',{type:'REGISTER',id:id2});s=execute(s,'owner',{type:'CHECKIN',id:id2});
    const before=M.sfStayExposureFor(s,bk(s,id2),co2);
    s=execute(s,'owner',{type:'POST_NIGHTS',id:id2});
    assert.equal(M.sfStayExposureFor(s,bk(s,id2),co2),before,'night + plan line posted = the same figure as agreed (no double count, no loss)');
  });
  test(T+'flash: the row is labelled Comps (no "pending DEC-266") and counts a stay only once its free night is posted; the untyped marker does not count',()=>{
    let s=seed();
    s=execute(s,'owner',{type:'BOOK',guest:'Comp Flash Guest',room:'106',arrival:s.date,departure:addDays(s.date,2),people:1});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=300000;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    const only=st=>{const c=structuredClone(st);c.bookings=c.bookings.filter(b=>b.id===id);return c;};
    const comps=st=>M.flashKpis(only(st),st.date).filter(k=>k.kpi.startsWith('Comps'));
    assert.deepEqual(comps(s).map(k=>[k.kpi,k.actual]),[['Comps',0]],'one row, plain label');
    assert.ok(!M.flashKpis(s,s.date).some(k=>/pending/i.test(k.kpi)));
    const marker=structuredClone(s);bk(marker,id).complimentary={reason:'old untyped marker'};
    assert.equal(comps(marker)[0].actual,0,'the untyped marker alone is not a complimentary night');
    let c=execute(s,'manager',{type:'STAY_COMPLIMENTARY',id,reason:"owner's guest"});
    assert.equal(comps(c)[0].actual,0,'marked but the night is not posted yet');
    c=execute(c,'owner',{type:'NIGHT_POST'});
    assert.equal(comps(c)[0].actual,1,'the free night is posted: one room slept free');
  });
}
