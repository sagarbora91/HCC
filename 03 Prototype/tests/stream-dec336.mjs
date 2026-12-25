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
    // a member billed to the block company itself: its extras count too, less what the guest paid: ₹5,900 − ₹2,000 = ₹3,900 (the server's figure)
    const own=execute(s,'owner',{type:'BOOKING_COMPANY',id:'HCC-1044',account:'CO-1'});
    assert.equal(used(execute(own,'reception',{type:'CHARGE',id:'HCC-1044',label:'Laundry',amount:500000}),'CO-1')-used(own,'CO-1'),390000);
  });

  // Audit 2: linking a member to the block company changes nothing (the guest's ₹2,000 never reduced the room), so the same night is refused with and without the link.
  test('[DEC-336] a member linked to the block company itself keeps the same figure',()=>{
    const s=seed(),own=execute(s,'owner',{type:'BOOKING_COMPANY',id:'HCC-1044',account:'CO-1'});
    assert.equal(used(own,'CO-1'),used(s,'CO-1'));
  });

  // Parity with the server (Hcc.Groups.Tests GroupExposureParitySqlTests: the same cases, the same paise). Only HCC-1044 is live; laundry ₹1,000 + 18 % = ₹1,180; room ₹6,300.
  // [who the member is billed to, split, guest payment, block company CO-1, member's own CO-3, third company CO-2]
  const PARITY=[];
  for(const paid of [50000,200000]){
    const rest=Math.max(0,118000-paid);
    PARITY.push(['none','unsplit',paid,630000,0,0],['none','guest',paid,630000,0,0],['none','company',paid,630000,0,118000],
      ['own','unsplit',paid,630000,rest,0],['own','guest',paid,630000,rest,0],['own','company',paid,630000,0,118000],
      ['block','unsplit',paid,630000+rest,0,0],['block','guest',paid,630000+rest,0,0],['block','company',paid,630000,0,118000]);
    // N2: room routed to guest folio B, discount ₹3,000 on folio A (more than the ₹2,100 night there): the room on A is −₹1,050, the rest ₹5,380 before the payment
    PARITY.push(['none','discount',paid,0,0,0],['own','discount',paid,0,538000-paid,0],['block','discount',paid,538000-paid,0,0]);
  }
  test('[DEC-336] parity table: member with no / own / block company, unsplit / guest folios / company folio, paid below and above the extras',()=>{
    for(const [who,split,paid,...want] of PARITY){
      let s=seed();
      if(who!=='none')s=execute(s,'owner',{type:'BOOKING_COMPANY',id:'HCC-1044',account:who==='own'?'CO-3':'CO-1'});
      if(split==='guest')s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id:'HCC-1044',payer:{kind:'guest',name:'Brother (fictional)'},routes:[],reason:'Brother pays'});
      if(split==='company')s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id:'HCC-1044',payer:{kind:'company',ref:'CO-2'},routes:['extras'],reason:'Company pays the extras'});
      if(split==='discount')s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id:'HCC-1044',payer:{kind:'guest',name:'Brother (fictional)'},routes:['room'],reason:'Brother pays the room'});
      s=structuredClone(execute(s,'reception',{type:'CHARGE',id:'HCC-1044',label:'Laundry',amount:100000}));
      if(split==='discount')bk(s,'HCC-1044').lines.push({id:'L-DSC',label:'Discount',amount:-300000,date:s.date,kind:'discount',taxBps:500,folio:'A'});
      bk(s,'HCC-1048').status='Cancelled';
      bk(s,'HCC-1044').receipts[0].amount=paid;
      const got=['CO-1','CO-3','CO-2'].map(c=>used(s,c)-M.grpCredit(s,co(s,c)).receivable);
      assert.deepEqual(got,want,`${who} / ${split} / paid ${paid}`);
    }
  });

  // N1 (lane A re-check): company credit on folio A of a split block member leaves out of the company figure only what it holds for this stay (the room, ₹2,100 here), at request, approval and checkout.
  // CO-1 without this stay: ₹62,000 + HCC-1048 ₹6,300 = ₹68,300. Folio A: ₹2,100 + extras − ₹2,000 paid.
  for(const linked of [false,true])for(const [extras,balance] of [[0,10000],[1000000,1190000]])test('[DEC-336] company credit on folio A of a split block member'+(linked?', billed to the block company':'')+(extras?', with ₹11,800 laundry':'')+': exact limit passes, one paisa less is refused',()=>{
    let s=seed();
    if(linked)s=execute(s,'owner',{type:'BOOKING_COMPANY',id:'HCC-1044',account:'CO-1'});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id:'HCC-1044',payer:{kind:'guest',name:'Brother (fictional)'},routes:[],reason:'Brother pays'});
    s=structuredClone(s);bk(s,'HCC-1044').departure=s.date; // only the 23 Oct night, posted; the guest leaves today
    if(extras)s=execute(s,'reception',{type:'CHARGE',id:'HCC-1044',label:'Laundry',amount:extras});
    const exact=6830000+balance,req={type:'COMPANY_CREDIT_REQUEST',id:'HCC-1044',folio:'A'},out={type:'CHECKOUT',id:'HCC-1044'};
    const refused=(st,cmd,by)=>assert.throws(()=>execute(limit(st,'CO-1',exact-1),by,cmd),/Credit limit exceeded/);
    refused(s,req,'reception');
    const asked=execute(limit(s,'CO-1',exact),'reception',req),a=asked.approvals.at(-1),ok={type:'APPROVAL',id:a.id,approve:true};
    assert.equal(a.amount,balance);
    refused(asked,ok,'owner'); // above ₹10,000 a company folio's credit is the Owner's to approve
    const approved=execute(asked,'owner',ok);
    refused(approved,out,'reception');
    assert.equal(bk(execute(approved,'reception',out),'HCC-1044').status,'Departed');
  });

  // Audit 3: a check-in at a dearer agreed rate is a rise too.
  test('[DEC-336] check-in at a higher agreed rate is held to the limit',()=>{
    let [s,id]=billed();
    s=structuredClone(execute(s,'owner',{type:'REGISTER',id}));
    const b=bk(s,id),g=(s.guests||[]).find(x=>x.id===b.guestId),type=s.rooms.find(r=>r.id===b.room).type;
    g.agreedRates=[{type,rate:b.rate+100000,setBy:'owner',at:s.clock}];
    judged(s,'CO-3',315000,{type:'CHECKIN',id,rate:'agreed'});
  });

  // Audit 4: a channel change is judged once, on the final dates and guests: fewer guests for one more night is a fall, so it passes at the old figure.
  test('[DEC-336] a channel change that lowers the figure is not refused',()=>{
    let s=execute(seed(),'reception',{type:'CHN_ACCEPT',id:'CHM-F1'});
    const m=M.chnSlice(s).messages.find(m=>m.id==='CHM-F1'),id=m.booking;
    s=execute(s,'owner',{type:'BOOKING_COMPANY',id,account:'CO-3'});
    s=execute(s,'reception',{type:'CAT_PLAN_SET',id,plan:'MAP'});
    s=structuredClone(s);
    const b=bk(s,id);b.rate=100000;b.people=2;delete b.children;b.departure=new Date(Date.parse(b.arrival+'T00:00:00Z')+3*864e5).toISOString().slice(0,10); // 2 guests × 3 nights = ₹7,875, then 1 guest × 4 nights = ₹7,350
    const before=used(s,'CO-3'),departure=new Date(Date.parse(b.departure+'T00:00:00Z')+864e5).toISOString().slice(0,10);
    M.chnSlice(s).messages.push({...m,id:'CHM-LOW',kind:'Modify',status:'Pending',adults:1,children:0,arrival:b.arrival,departure});
    const cmd={type:'CHN_ACCEPT',id:'CHM-LOW'},after=used(execute(limit(s,'CO-3',50000000),'reception',cmd),'CO-3');
    assert.deepEqual([before,after],[787500,735000]);
    assert.equal(used(execute(limit(s,'CO-3',0),'reception',cmd),'CO-3'),after);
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
