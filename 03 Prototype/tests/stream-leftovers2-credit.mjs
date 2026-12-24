// LEFTOVERS2 · tn2-AUDIT finding 3: the company-credit check of a SPLIT stay counts the company's other business in full.
// A split stay never takes the single-folio check (which subtracts the whole stay); it takes the per-folio check, which subtracts only
// the folio grpExposure counted. Server twin: CompanyCreditCheck.CreditAsync (exposure total less the stay's own counted item).
// Fictional data. Money is integer paise.
export function register({test,M,assert}){
  const {seed,execute,totals}=M;
  const T='[LEFTOVERS2-CREDIT] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const msg=fn=>{try{fn();}catch(e){return e.message;}return 'accepted';};
  function inHouse(s,room,plan){
    s=execute(s,'owner',{type:'BOOK',guest:'Credit Test Guest (fictional)',room,arrival:s.date,departure:addDays(s.date,2),people:1,...(plan?{plan}:{})});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=300000;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    return {s,id};
  }
  /** Company with one other stay billed to it (2 nights, nothing posted = 630000) and a split MAP stay whose company folio B pays the room only (the plan stays on the guest's folio A). */
  function fixture(){
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Split Credit Co (fictional)',gstin:'27AAPFU0939F1ZV',city:'Latur',creditLimit:50000000});
    const co=s.groupsX.companies.at(-1).id;
    let other=inHouse(s,'105');s=execute(other.s,'owner',{type:'BOOKING_COMPANY',id:other.id,account:co});
    const split=inHouse(s,'106','MAP');
    s=execute(split.s,'owner',{type:'SF_FOLIO_OPEN',id:split.id,payer:{kind:'company',ref:co},routes:['room'],reason:'Company pays'});
    s=execute(s,'owner',{type:'POST_NIGHTS',id:split.id});
    return {s,id:split.id,otherId:other.id,co};
  }
  const withLimit=(s,co,limit)=>({...s,groupsX:{...s.groupsX,companies:s.groupsX.companies.map(c=>c.id===co?{...c,creditLimit:limit}:c)}});

  test(T+'company credit on a split MAP stay: other business counts in full — allowed at the exact limit, refused one paisa below',()=>{
    const {s,id,otherId,co}=fixture();
    const bal=totals(M.sfView(bk(s,id),'B')).balance,other=M.sfStayExposureFor(s,bk(s,otherId),co);
    assert.equal(other,630000);
    assert.ok(bal>0);
    assert.ok(M.grpBookingExposure(s,bk(s,id))>M.sfStayExposureFor(s,bk(s,id),co),'the whole stay is more than grpExposure counted for it: subtracting it would understate the other business');
    const req=st=>execute(st,'reception',{type:'COMPANY_CREDIT_REQUEST',id,folio:'B'});
    assert.equal(msg(()=>req(withLimit(s,co,other+bal))),'accepted');
    assert.match(msg(()=>req(withLimit(s,co,other+bal-1))),/limit/i);
  });

  test(T+'changing the dates of a split stay: the refusal names the other business in full (Rs 6,300), and the decision is unchanged',()=>{
    let {s,id:firstId,otherId,co}=fixture();
    s=execute(s,'owner',{type:'BOOK',guest:'Credit Date Guest (fictional)',room:'101',arrival:addDays(s.date,3),departure:addDays(s.date,5),people:1,plan:'MAP'});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=300000;
    s=execute(s,'owner',{type:'BOOKING_COMPANY',id,account:co});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes:['room'],reason:'Company pays'});
    const b=bk(s,id),part=M.sfStayExposureFor(s,b,co);
    assert.ok(part>0&&M.grpBookingExposure(s,b)>part,'the guest folio holds the meal plan');
    const move=st=>execute(st,'owner',{type:'CHANGE_DATES',id,room:'101',arrival:b.arrival,departure:addDays(b.departure,1)});
    const used=M.grpExposure(s,s.groupsX.companies.find(c=>c.id===co))-part;
    const after=move(s),afterExp=M.grpExposure(after,after.groupsX.companies.find(c=>c.id===co));
    assert.equal(msg(()=>move(withLimit(s,co,afterExp))),'accepted','exactly at the limit');
    const refused=msg(()=>move(withLimit(s,co,afterExp-1)));
    assert.match(refused,/Credit limit exceeded/,'one paisa below');
    assert.ok(refused.includes(`already used by other business ${M.money(used)},`),refused);
    assert.equal(used,M.sfStayExposureFor(s,bk(s,otherId),co)+M.sfStayExposureFor(s,bk(s,firstId),co),'the two other stays, each as grpExposure counts it');
  });
}
