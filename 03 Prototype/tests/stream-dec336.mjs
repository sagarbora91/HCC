// DEC-336 (owner 25 Dec 2026): the company limit is judged on EVERY rise of a stay — guests added, the stay extended at the same rate, the meal plan changed — as on the server
// (08 Production Dec336StayRiseTests). Refused only when the figure rises AND ends above the limit; exactly at the limit passes; no override; nothing saved. Names prefixed [DEC-336].
export function register({test,M,assert}){
  const {seed,execute}=M;
  const co=(s,id)=>M.grpSlice(s).companies.find(c=>c.id===id);
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const used=(s,id)=>M.grpCredit(s,co(s,id)).exposure;
  const limit=(s,id,n)=>execute(s,'owner',{type:'GRP_LIMIT_SET',company:id,limit:n});
  const day=(s,n)=>new Date(Date.parse(s.date+'T00:00:00Z')+n*864e5).toISOString().slice(0,10);
  const inHouse=(s,id)=>execute(execute(s,'owner',{type:'REGISTER',id}),'owner',{type:'CHECKIN',id});
  /** The one rule, for any rising command `cmd`: refused one paisa under the new figure (nothing saved), accepted exactly at it; the company already over passes `flat`. */
  function judged(s,company,rise,cmd,by='owner'){
    const before=used(s,company),after=used(execute(limit(s,company,50000000),by,cmd),company);
    assert.equal(after-before,rise,'rise of the company figure');
    const low=limit(s,company,after-1),copy=JSON.stringify(low);
    assert.throws(()=>execute(low,by,cmd),/Credit limit exceeded/);
    assert.equal(JSON.stringify(low),copy,'nothing saved after the refusal');
    assert.equal(used(execute(limit(s,company,after),by,cmd),company),after,'exactly at the limit');
  }
  /** A stay billed to CO-3 (Sahyadri, nothing else used): room 105 at ₹3,000, three nights, one adult. */
  function billed(plan,arrival=0){
    let s=seed();
    s=execute(s,'owner',{type:'BOOK',guest:'Plan Test Guest (fictional)',room:'105',arrival:day(s,arrival),departure:day(s,arrival+3),people:1,...(plan?{plan}:{}),company:{account:'CO-3'}});
    return [s,s.bookings.at(-1).id];
  }

  test('[DEC-336] a child added on MAP: ₹11,812.50 → ₹14,175, held to the limit',()=>{
    let [s,id]=billed('MAP');
    s=structuredClone(inHouse(s,id));bk(s,id).rate=300000; // the server test's ₹3,000 room + MAP ₹750 a head, three nights
    assert.equal(used(s,'CO-3'),1181250);
    judged(s,'CO-3',236250,{type:'STAY_RATE_CHANGE',booking:id,children:1,scope:'today-next',reason:'Child joined'});
    // already over the limit: a change that raises nothing passes (here: taking the child away again)
    const added=execute(s,'owner',{type:'STAY_RATE_CHANGE',booking:id,children:1,scope:'today-next',reason:'Child joined'});
    assert.doesNotThrow(()=>execute(limit(added,'CO-3',0),'owner',{type:'STAY_RATE_CHANGE',booking:id,children:0,scope:'today-next',reason:'Child left'}));
  });

  test('[DEC-336] one more night at ₹2,000 + 5 % = +₹2,100 to the group’s company (extension by move)',()=>{
    const s=seed(),x=bk(s,'HCC-1044');
    const ext={type:'MOVE',id:'HCC-1044',room:x.room,departure:new Date(Date.parse(x.departure+'T00:00:00Z')+864e5).toISOString().slice(0,10)};
    judged(s,'CO-1',210000,ext,'reception');
    const over=limit(s,'CO-1',0); // already over: the same departure with no rise is accepted
    assert.doesNotThrow(()=>execute(over,'reception',{type:'MOVE',id:'HCC-1044',room:x.room,departure:x.departure}));
  });

  test('[DEC-336] a separate meal plan of ₹200 + 5 % for two nights = +₹420 to the company, 0 when extras are the guest’s',()=>{
    let s=seed();
    s=execute(s,'owner',{type:'MST_MASTER_SAVE',master:'mealPlans',row:{code:'MPX',name:'Extra meals (fictional)',meals:['B'],gst:'separate',addOn:[{amount:20000,effectiveFrom:s.date}]}});
    s=execute(s,'owner',{type:'BOOK',guest:'Plan Test Guest (fictional)',room:'105',arrival:day(s,0),departure:day(s,2),people:1,company:{account:'CO-3'}});
    const id=s.bookings.at(-1).id,set={type:'CAT_PLAN_SET',id,plan:'MPX'};
    judged(s,'CO-3',42000,set,'reception');
    const withPlan=execute(s,'reception',set);
    assert.doesNotThrow(()=>execute(limit(withPlan,'CO-3',0),'reception',{type:'CAT_PLAN_SET',id,plan:''}));
    // a member of the group with no account of its own: extras are the guest's, the company's figure does not move and a company at ₹0 headroom still accepts
    const tight=limit(s,'CO-1',0);
    assert.equal(used(execute(tight,'reception',{type:'CAT_PLAN_SET',id:'HCC-1044',plan:'MPX'}),'CO-1'),used(s,'CO-1'));
  });

  test('[DEC-336] a channel modification that adds a guest on MAP is held to the limit',()=>{
    let s=execute(seed(),'reception',{type:'CHN_ACCEPT',id:'CHM-F1'});
    const m=M.chnSlice(s).messages.find(m=>m.id==='CHM-F1'),id=m.booking;
    s=execute(s,'owner',{type:'BOOKING_COMPANY',id,account:'CO-3'});
    s=execute(s,'reception',{type:'CAT_PLAN_SET',id,plan:'MAP'});
    s=structuredClone(s);
    M.chnSlice(s).messages.push({...m,id:'CHM-MOD',kind:'Modify',status:'Pending',adults:bk(s,id).people,children:1,arrival:bk(s,id).arrival,departure:bk(s,id).departure});
    const cmd={type:'CHN_ACCEPT',id:'CHM-MOD'};
    const rise=used(execute(limit(s,'CO-3',50000000),'reception',cmd),'CO-3')-used(s,'CO-3');
    assert.ok(rise>0,'the child raises the figure');
    judged(s,'CO-3',rise,cmd,'reception');
  });

  test('[DEC-336] the group master is not charged what a guest with no company pays: laundry ₹1,000 + GST adds nothing',()=>{
    const s=seed(),after=execute(s,'reception',{type:'CHARGE',id:'HCC-1044',label:'Laundry',amount:100000});
    assert.equal(used(after,'CO-1'),used(s,'CO-1'));
    // the same charge on a member billed to the block company itself still counts whole (₹1,180)
    const own=execute(s,'owner',{type:'BOOKING_COMPANY',id:'HCC-1044',account:'CO-1'});
    assert.equal(used(execute(own,'reception',{type:'CHARGE',id:'HCC-1044',label:'Laundry',amount:100000}),'CO-1')-used(own,'CO-1'),118000);
  });

  // Audit N1 (defensive, not reachable from the screens): the block company also owns a folio of the member's stay. It is judged once, by the stay watch, not again by the split-folio check.
  test('[DEC-336] a block company that also holds a folio of the member is judged once on a rise',()=>{
    let s=structuredClone(execute(seed(),'owner',{type:'SF_FOLIO_OPEN',id:'HCC-1044',payer:{kind:'company',ref:'CO-3'},routes:['room'],reason:'Company pays the room'}));
    bk(s,'HCC-1044').folios.find(f=>f.payer.ref==='CO-3').payer.ref='CO-1'; // SF_FOLIO_OPEN refuses the block company, so the state is written directly
    const cmd={type:'STAY_RATE_CHANGE',booking:'HCC-1044',rate:400000,scope:'today-next',reason:'Rate corrected'};
    const after=used(execute(limit(s,'CO-1',50000000),'owner',cmd),'CO-1');
    assert.ok(after>used(s,'CO-1'));
    assert.throws(()=>execute(limit(s,'CO-1',after-1),'owner',cmd),/this booking needs/);
    assert.equal(used(execute(limit(s,'CO-1',after),'owner',cmd),'CO-1'),after);
  });
}
