// DEC-076 (audit A05-01, A03a-05) · company credit limits: Owner only, enforced where company billing happens. Mock rules = production
// (08 Production CompanyCredit / CompanyCreditRules: same exposure definition, same refusal wording). Names prefixed [CREDIT].
// BASE figures used below (worked by hand):
//   CO-1 Deccan Pharma: limit ₹1,50,000; opening receivable ₹62,000 + its GB-1 members HCC-1044 and HCC-1048 (in house 23–26 Oct at ₹2,000,
//     the 23 Oct night posted at 5 %, ₹2,000 paid). DEC-336: neither has an account of its own, so the block company is charged each whole room, 3 × ₹2,100 = ₹6,300 (the guest's
//     ₹2,000 does not reduce it, as on the server) → exposure ₹74,600. HCC-1044's folio balance ₹100.
//   CO-2 Godavari Agro: limit ₹1,00,000; opening receivable ₹88,000, no stays → ₹88,000 used, ₹12,000 remaining.
//   CO-3 Sahyadri Infra: limit ₹2,00,000, nothing used.
const LIMIT_TAIL=' Only the Owner can raise the limit (Groups & corporate › Companies › Credit limit).';
export function register({test,M,assert}){
  const {seed,execute,loadScenario,totals}=M;
  const co=(s,id)=>M.grpSlice(s).companies.find(c=>c.id===id);
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const fails=(fn)=>{try{fn();}catch(e){return e;}assert.fail('expected a refusal');};

  test('[CREDIT] exposure worked by hand: receivable + open stays, remaining, and a company payment frees credit',()=>{
    let s=seed();
    const c1=M.grpCredit(s,co(s,'CO-1'));
    assert.deepEqual([c1.exposure,c1.receivable,c1.stays,c1.available],[7460000,6200000,1260000,7540000]);
    assert.equal(M.grpAccountOf(s,bk(s,'HCC-1044')).id,'CO-1'); // a member of the bill-to-company block GB-1
    assert.equal(M.grpAccountOf(s,bk(s,'HCC-1041')),undefined);
    // CO-1 pays ₹10,000 of its opening receivable by bank transfer: receivable ₹52,000, exposure ₹64,600, remaining ₹85,400.
    s=execute(s,'cashier',{type:'GRP_COMPANY_PAYMENT',company:'CO-1',amount:1000000,method:'Bank transfer',reference:'NEFT-DEMO-1',invoice:'demo/2627/0007'});
    const p=M.grpSlice(s).payments.at(-1);
    assert.deepEqual([p.company,p.amount,p.method,p.invoice,p.date],['CO-1',1000000,'Bank transfer','DEMO/2627/0007','2026-10-24']);
    const c2=M.grpCredit(s,co(s,'CO-1'));
    assert.deepEqual([c2.exposure,c2.receivable,c2.available],[6460000,5200000,8540000]);
    assert.match(s.audit[0].detail,/receivable ₹62,000 → ₹52,000/);
  });

  test('[CREDIT] company payment: non-cash, at most what the company owes, payments roles only',()=>{
    const s=seed();
    assert.equal(fails(()=>execute(s,'cashier',{type:'GRP_COMPANY_PAYMENT',company:'CO-2',amount:100,method:'Cash',reference:'x'})).code,'VALIDATION');
    assert.equal(fails(()=>execute(s,'cashier',{type:'GRP_COMPANY_PAYMENT',company:'CO-2',amount:100,method:'UPI',reference:''})).code,'VALIDATION');
    const over=fails(()=>execute(s,'cashier',{type:'GRP_COMPANY_PAYMENT',company:'CO-2',amount:8800001,method:'UPI',reference:'UPI-1'}));
    assert.equal(over.message,'Payment cannot exceed what Godavari Agro Inputs (fictional) owes on company credit (₹88,000).');
    const none=fails(()=>execute(s,'owner',{type:'GRP_COMPANY_PAYMENT',company:'CO-3',amount:100,method:'UPI',reference:'UPI-1'}));
    assert.equal([none.code,none.message].join(' · '),'INVALID_TRANSITION · Sahyadri Infra Projects (fictional) owes nothing on company credit.');
    for(const u of ['housekeeper','accountant','supervisor'])assert.equal(fails(()=>execute(s,u,{type:'GRP_COMPANY_PAYMENT',company:'CO-2',amount:100,method:'UPI',reference:'UPI-1'})).code,'FORBIDDEN',u);
  });

  test('[CREDIT] only the Owner decides a credit-limit request; the Manager requests (A05-01)',()=>{
    let s=seed();
    // Before DEC-076 the Manager approved GLR-1 (Reception's request for CO-2, ₹1,00,000 → ₹1,50,000).
    const e=fails(()=>execute(s,'manager',{type:'GRP_LIMIT_DECIDE',id:'GLR-1',approve:true}));
    assert.equal([e.code,e.message].join(' · '),'FORBIDDEN · Only the Owner approves or rejects a company credit-limit request (DEC-076).');
    s=execute(s,'manager',{type:'GRP_LIMIT_SET',company:'CO-3',limit:25000000,reason:'Annual contract renewal'});
    assert.equal(co(s,'CO-3').creditLimit,20000000);assert.equal(M.grpSlice(s).requests.at(-1).status,'Pending');
    s=execute(s,'owner',{type:'GRP_LIMIT_DECIDE',id:'GLR-1',approve:true});assert.equal(co(s,'CO-2').creditLimit,15000000);
    s=execute(s,'owner',{type:'GRP_LIMIT_DECIDE',id:M.grpSlice(s).requests.at(-1).id,approve:false,note:'Next quarter'});assert.equal(co(s,'CO-3').creditLimit,20000000);
  });

  test('[CREDIT] company credit beyond the remaining credit is refused with limit, used and remaining; a payment frees it',()=>{
    let s=seed();
    // The Owner lowers CO-1 to ₹68,350. HCC-1044's ₹100 balance: used = ₹74,600 − ₹6,300 (the stay itself) = ₹68,300; 68,300 + 100 > 68,350.
    s=execute(s,'owner',{type:'GRP_LIMIT_SET',company:'CO-1',limit:6835000});
    const e=fails(()=>execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id:'HCC-1044'}));
    assert.equal(e.code,'INVALID_TRANSITION');
    assert.equal(e.message,'Credit limit exceeded for Deccan Pharma Distributors (fictional): limit ₹68,350, already used by other business ₹68,300, headroom ₹50; this stay on company credit needs ₹100.'+LIMIT_TAIL);
    // CO-1 pays ₹100: used ₹68,200; 68,200 + 100 = 68,300 ≤ 68,350 → the request goes through, the approval re-checks and passes.
    s=execute(s,'cashier',{type:'GRP_COMPANY_PAYMENT',company:'CO-1',amount:10000,method:'UPI',reference:'UPI-CO1-1'});
    s=execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id:'HCC-1044'});
    const a=s.approvals.at(-1);assert.deepEqual([a.kind,a.amount,a.meta.company],['company-credit',10000,'Deccan Pharma Distributors (fictional)']);
    // DEC-336: a ₹100 laundry charge on HCC-1048 (18 %: ₹118) is that guest's own (extras are not routed to the group), so the company's figure does not move (before: ₹66,318 refused).
    const late=execute(s,'reception',{type:'CHARGE',id:'HCC-1048',label:'Laundry',amount:10000});
    assert.equal(M.grpCredit(late,co(late,'CO-1')).exposure,M.grpCredit(s,co(s,'CO-1')).exposure);
    // The approval re-checks: a limit lowered one paisa under ₹68,300 refuses it.
    const lowered=execute(late,'owner',{type:'GRP_LIMIT_SET',company:'CO-1',limit:6829999});
    assert.match(fails(()=>execute(lowered,'manager',{type:'APPROVAL',id:a.id,approve:true})).message,/already used by other business ₹68,200, headroom ₹99\.99; this stay on company credit needs ₹100\./);
    assert.equal(execute(s,'manager',{type:'APPROVAL',id:a.id,approve:true}).approvals.at(-1).status,'Approved');
  });

  test('[CREDIT] company credit needs a booking billed to a company account; BOOKING_COMPANY links it within the limit',()=>{
    let s=seed();
    // HCC-1041 (in house, ₹100 due, no company) is billed to CO-3: the account's name and GSTIN go on the booking.
    s=execute(s,'owner',{type:'BOOKING_COMPANY',id:'HCC-1041',account:'CO-3'});
    assert.deepEqual(bk(s,'HCC-1041').company,{name:'Sahyadri Infra Projects (fictional)',gstin:'27ZZFIC0003F1Z3',account:'CO-3'});
    // Its estimate 3 × ₹2,100 − ₹2,000 = ₹4,300 is now CO-3's exposure.
    assert.equal(M.grpCredit(s,co(s,'CO-3')).exposure,430000);
    s=execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id:'HCC-1041'});assert.equal(s.approvals.at(-1).amount,10000);
    const t=seed();
    const free=execute(t,'owner',{type:'BOOK',guest:'Invoice Only Guest',room:'105',arrival:'2026-11-10',departure:'2026-11-12',people:1,company:{name:'Godavari Agro Inputs (fictional)'}});
    assert.equal(free.bookings.at(-1).company.account,undefined);
    assert.equal(M.grpCredit(free,co(free,'CO-2')).exposure,8800000); // a typed company name is invoice details, not billed to the account
    // S4's stay with the account link removed (invoice details only): company credit is refused until it is billed to an account again.
    const s4=execute(loadScenario('S4'),'reception',{type:'BOOKING_COMPANY',id:'HCC-1052',account:''});
    const r=fails(()=>execute(s4,'reception',{type:'COMPANY_CREDIT_REQUEST',id:'HCC-1052'}));
    assert.equal([r.code,r.message].join(' · '),'INVALID_TRANSITION · This booking is not billed to a company account. Link the booking to the company account before requesting company credit.');
    // Linking HCC-1042 (₹4,300) to CO-2 (₹12,000 left) fits; unlinking frees it again.
    let u=execute(t,'reception',{type:'BOOKING_COMPANY',id:'HCC-1042',account:'CO-2'});
    assert.equal(M.grpCredit(u,co(u,'CO-2')).exposure,9230000);
    u=execute(u,'reception',{type:'BOOKING_COMPANY',id:'HCC-1042',account:''});
    assert.equal(M.grpCredit(u,co(u,'CO-2')).exposure,8800000);assert.equal(bk(u,'HCC-1042').company.account,undefined);
    assert.equal(fails(()=>execute(t,'housekeeper',{type:'BOOKING_COMPANY',id:'HCC-1042',account:'CO-2'})).code,'FORBIDDEN');
  });

  test('[CREDIT] a booking billed to a company account is a guarantee: refused beyond the limit, amendments that raise it too',()=>{
    let s=seed();
    // Deluxe at ₹3,000 + 5 % = ₹3,150 a night; 10–12 Nov = ₹6,300. CO-2 has ₹12,000 left.
    s=execute(s,'reception',{type:'BOOK',guest:'Dealer One (fictional)',room:'103',arrival:'2026-11-10',departure:'2026-11-12',people:1,company:{account:'CO-2'}});
    const first=s.bookings.at(-1);
    assert.deepEqual(first.company,{name:'Godavari Agro Inputs (fictional)',gstin:'27ZZFIC0002F1Z4',account:'CO-2'});
    assert.equal(M.grpCredit(s,co(s,'CO-2')).exposure,9430000);
    // A second ₹6,300 booking: already used by other business ₹94,300, headroom ₹5,700 → refused, nothing booked.
    const e=fails(()=>execute(s,'reception',{type:'BOOK',guest:'Dealer Two (fictional)',room:'104',arrival:'2026-11-10',departure:'2026-11-12',people:1,company:{account:'CO-2'}}));
    assert.equal(e.message,'Credit limit exceeded for Godavari Agro Inputs (fictional): limit ₹1,00,000, already used by other business ₹94,300, headroom ₹5,700; this booking needs ₹6,300.'+LIMIT_TAIL);
    // Moving the first booking to 10–15 Nov (5 nights = ₹15,750): used ₹88,000 + 15,750 > ₹1,00,000 → refused; one night less always passes.
    assert.match(fails(()=>execute(s,'reception',{type:'CHANGE_DATES',id:first.id,room:'103',arrival:'2026-11-10',departure:'2026-11-15'})).message,/already used by other business ₹88,000, headroom ₹12,000; this booking needs ₹15,750\./);
    s=execute(s,'reception',{type:'CHANGE_DATES',id:first.id,room:'103',arrival:'2026-11-10',departure:'2026-11-11'});
    assert.equal(M.grpCredit(s,co(s,'CO-2')).exposure,9115000);
    // A limit of 0 is no credit: CO-4-like zero accounts refuse even ₹1.
    const z=execute(seed(),'owner',{type:'GRP_LIMIT_SET',company:'CO-3',limit:0});
    assert.match(fails(()=>execute(z,'reception',{type:'BOOK',guest:'Site Engineer (fictional)',room:'105',arrival:'2026-11-10',departure:'2026-11-11',people:1,company:{account:'CO-3'}})).message,
      /^Credit limit exceeded for Sahyadri Infra Projects \(fictional\): limit ₹0 \(no credit\), already used by other business ₹0, headroom ₹0; this booking needs ₹2,100\./);
  });

  test('[CREDIT] S4 checkout: company credit becomes the account receivable; re-checked at checkout; the company pays it',()=>{
    let s=loadScenario('S4');const id='HCC-1052';
    assert.equal(M.grpCredit(s,co(s,'CO-4')).exposure,630000); // ₹6,000 + 5 % = ₹6,300 due, nothing paid
    s=execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id});s=execute(s,'manager',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    // The Owner lowers CO-4 to ₹5,000 before checkout: the checkout's re-check refuses the credit (nothing changes).
    const low=execute(s,'owner',{type:'GRP_LIMIT_SET',company:'CO-4',limit:500000});
    assert.match(fails(()=>execute(low,'reception',{type:'CHECKOUT',id})).message,/limit ₹5,000, already used by other business ₹0, headroom ₹5,000; this stay on company credit needs ₹6,300\./);
    s=execute(s,'reception',{type:'CHECKOUT',id});
    assert.equal(bk(s,id).status,'Departed');assert.equal(totals(bk(s,id)).balance,0);
    const c=M.grpCredit(s,co(s,'CO-4'));assert.deepEqual([c.exposure,c.receivable,c.available],[630000,630000,4370000]);
    s=execute(s,'cashier',{type:'GRP_COMPANY_PAYMENT',company:'CO-4',amount:630000,method:'Bank transfer',reference:'NEFT-S4',invoice:bk(s,id).invoiceNo});
    assert.deepEqual([M.grpCredit(s,co(s,'CO-4')).exposure,M.grpCredit(s,co(s,'CO-4')).available],[0,5000000]);
  });

  test('[CREDIT] rooming list beyond the remaining credit is refused for every role (no override, DEC-076)',()=>{
    const s=seed(),rows=n=>Array.from({length:n},(_,i)=>({guest:'Dealer Guest '+(i+1),type:'Classic',people:1}));
    // Classic at the ₹1,800 block rate, 30 Oct–1 Nov: 2 × (₹1,800 + 5 %) = ₹3,780 a guest. 3 guests: 88,000 + 11,340 = ₹99,340 ≤ ₹1,00,000.
    assert.ok(execute(s,'reception',{type:'GRP_ROOMING',block:'GB-2',rows:rows(3)}));
    for(const u of ['reception','manager','owner']){
      const e=fails(()=>execute(s,u,{type:'GRP_ROOMING',block:'GB-2',rows:rows(4),override:true,overrideReason:'Advance cheque received (simulated)'}));
      assert.equal(e.code,'INVALID_TRANSITION',u);
      assert.equal(e.message,'Credit limit exceeded for Godavari Agro Inputs (fictional): limit ₹1,00,000, already used by other business ₹88,000, headroom ₹12,000; this rooming list needs ₹15,120.'+LIMIT_TAIL);
    }
    const n=execute(execute(s,'owner',{type:'GRP_LIMIT_SET',company:'CO-2',limit:12000000}),'reception',{type:'GRP_ROOMING',block:'GB-2',rows:rows(4)});
    assert.equal(M.grpSlice(n).overrides.length,0);assert.equal(M.grpCredit(n,co(n,'CO-2')).exposure,8800000+4*378000);
  });

  // DEC-335 audit F5: HCC-1044 is in CO-1's bill-to-company block GB-1. Billed to CO-3 as well, CO-1 keeps the room and CO-3 gets only the rest.
  test('[CREDIT] a block member billed to another company counts only its own share there (F5)',()=>{
    let s=seed();
    s=execute(s,'reception',{type:'CHARGE',id:'HCC-1044',label:'Laundry',amount:100000}); // ₹1,000 + 18 % = ₹1,180, the guest's side of the master
    const before=M.grpCredit(s,co(s,'CO-1')).exposure;
    s=execute(s,'owner',{type:'BOOKING_COMPANY',id:'HCC-1044',account:'CO-3'});
    // CO-1 keeps the room: 3 × ₹2,100 = ₹6,300 (the ₹2,000 paid is the guest's side). CO-3: ₹1,180 − ₹2,000 paid → nothing owed.
    assert.equal(M.sfStayExposureFor(s,bk(s,'HCC-1044'),'CO-1'),630000);
    assert.equal(M.sfStayExposureFor(s,bk(s,'HCC-1044'),'CO-3'),0);
    assert.equal(M.grpCredit(s,co(s,'CO-1')).exposure,before); // DEC-336: before the link the member already counted only its room on CO-1 (the laundry was never CO-1's)
    s=execute(s,'reception',{type:'CHARGE',id:'HCC-1044',label:'Laundry',amount:100000}); // ₹2,360 of extras − ₹2,000 paid = ₹360 on CO-3
    assert.equal(M.grpCredit(s,co(s,'CO-3')).exposure,36000);
    // Company credit for the folio balance (₹2,100 + ₹2,360 − ₹2,000 = ₹2,460) is CO-3's: used elsewhere ₹0; refused one paisa under the balance, accepted at it.
    const low=execute(s,'owner',{type:'GRP_LIMIT_SET',company:'CO-3',limit:245999});
    assert.match(fails(()=>execute(low,'reception',{type:'COMPANY_CREDIT_REQUEST',id:'HCC-1044'})).message,/already used by other business ₹0, headroom ₹2,459\.99; this stay on company credit needs ₹2,460\./);
    const at=execute(s,'owner',{type:'GRP_LIMIT_SET',company:'CO-3',limit:246000});
    assert.equal(execute(at,'reception',{type:'COMPANY_CREDIT_REQUEST',id:'HCC-1044'}).approvals.at(-1).amount,246000);
  });

  // DEC-335 audit F1 in the app: the app has no group master transfer, so room and laundry both stay in the figure and the credit is refused.
  test('[CREDIT] a member billed to the block company: room and laundry both count against its limit (F1)',()=>{
    let s=seed();
    s=execute(s,'owner',{type:'BOOKING_COMPANY',id:'HCC-1044',account:'CO-1'});
    s=execute(s,'reception',{type:'CHARGE',id:'HCC-1044',label:'Laundry',amount:100000});
    const used=M.grpCredit(s,co(s,'CO-1')).exposure-M.sfStayExposureFor(s,bk(s,'HCC-1044'),'CO-1'),balance=totals(bk(s,'HCC-1044')).balance;
    const low=execute(s,'owner',{type:'GRP_LIMIT_SET',company:'CO-1',limit:used+balance-1});
    assert.match(fails(()=>execute(low,'reception',{type:'COMPANY_CREDIT_REQUEST',id:'HCC-1044'})).message,/Credit limit exceeded for Deccan Pharma/);
  });

  // DEC-335 audit N1: company credit of a block member billed to another company is that company's receivable, on the statement as in the figure.
  test('[CREDIT] the company statement closes at the receivable for a block member billed to another company (N1)',()=>{
    let s=seed();
    s=execute(s,'owner',{type:'BOOKING_COMPANY',id:'HCC-1044',account:'CO-3'});
    s=structuredClone(s); // the company-credit receipt a checkout leaves
    bk(s,'HCC-1044').receipts.push({id:'RCPT-N1',amount:246000,method:'Company credit',date:s.date,kind:'company-credit',reference:'demo',actor:'reception'});
    for(const id of ['CO-1','CO-3'])assert.equal(M.companyStatement(s,id).at(-1).cells.balance,M.grpReceivable(s,co(s,id)),id);
  });

  // DEC-335 audit N2: a date change of a member raises the block company's figure even though the booking names no account of its own.
  test('[CREDIT] a date change of a block member is held to the block company limit (N2)',()=>{
    let s=seed();
    s=execute(s,'reception',{type:'GRP_ROOMING',block:'GB-2',rows:[{guest:'Dealer Guest 1',type:'Classic',people:1}]});
    const m=s.bookings.at(-1),used=M.grpCredit(s,co(s,'CO-2')).exposure;
    s=execute(s,'owner',{type:'GRP_LIMIT_SET',company:'CO-2',limit:used});
    const move={type:'CHANGE_DATES',id:m.id,room:m.room,arrival:m.arrival,departure:'2026-11-02'};
    assert.match(fails(()=>execute(s,'reception',move)).message,/Credit limit exceeded for Godavari Agro/);
    assert.ok(execute(s,'reception',{...move,departure:'2026-10-31'})); // fewer nights always pass
  });

  test('[CREDIT] refusal text matches the server (CompanyCreditRules.Message)',()=>{
    const c={name:'Deccan Pharma',creditLimit:440000};
    assert.equal(M.grpCreditRefusal(c,430000,10000,'stay on company credit'),undefined); // exactly the limit passes
    assert.equal(M.grpCreditRefusal(c,430000,10001,'stay on company credit'),
      'Credit limit exceeded for Deccan Pharma: limit ₹4,400, already used by other business ₹4,300, headroom ₹100; this stay on company credit needs ₹100.01.'+LIMIT_TAIL);
    assert.equal(M.grpCreditRefusal(c,900000,0,'booking'),undefined); // nothing added: never refused
  });
  // DEC-335: app/server parity. The same world as the server's GroupNightExposureSqlTests: two members of a bill-to-company block, 3 nights at ₹2,000 + 5 %,
  // the first night posted, nothing paid → ₹12,600 on both sides (the server's master figure; the app counts the member stays).
  test('[CREDIT] DEC-335 parity: a bill-to-company block counts both members’ posted and agreed nights: ₹12,600, as the server',()=>{
    const s=seed();
    for(const id of ['HCC-1044','HCC-1048'])bk(s,id).receipts=[];
    const c=M.grpCredit(s,co(s,'CO-1'));
    assert.equal(c.stays,1260000);
  });

  // DEC-335 / tn2 finding 6: CP (bundled, ₹300 a night) across the ₹7,500 slab, as the server's A_bundled_plan_takes_the_slab_of_rate_plus_add_on test.
  for(const [rate,want] of [[730000,1793600],[720000,1575000]])test('[CREDIT] DEC-335 slab: CP night at ₹'+rate/100+' + ₹300, two nights = '+want,()=>{
    let s=execute(seed(),'owner',{type:'BOOK',guest:'Slab Test Guest',room:'105',arrival:seed().date,departure:new Date(Date.parse(seed().date+'T00:00:00Z')+2*864e5).toISOString().slice(0,10),people:1,plan:'CP'});
    const b=s.bookings.at(-1);b.rate=rate;
    assert.equal(M.grpBookingExposure(s,b),want);
    // tn2 finding 5: a night reversed and not posted again brings neither room nor plan, on both sides
    b.lines.push({id:'L-R',kind:'room',date:b.arrival,label:'Room night',amount:0,taxBps:500});
    assert.equal(M.grpBookingExposure(s,b),want/2);
  });

  // DEC-335 with FIX10 point 11: cases 1 and 2 of the server's Dec335GroupRateTests. An in-house rate increase of a member of a bill-to-company block is held to the block company's limit.
  for(const capped of [false,true])test('[CREDIT] DEC-335 rate rise of a group member'+(capped?', room on a capped second-company folio':'')+': one paisa over the block company limit is refused, exactly at it passes',()=>{
    let s=structuredClone(seed());
    const b=bk(s,'HCC-1044');b.receipts=[];b.lines=[];b.rate=300000;
    if(capped){
      s=M.execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Cap Co (fictional)',gstin:'27AABCM4521K1ZI',city:'Latur',creditLimit:50000000});
      s=M.execute(s,'owner',{type:'SF_FOLIO_OPEN',id:'HCC-1044',payer:{kind:'company',ref:s.groupsX.companies.at(-1).id},routes:['room'],capPerNight:250000,reason:'Company pays to a cap'});
    }
    const x=bk(s,'HCC-1044'),nights=(Date.parse(x.departure)-Date.parse(x.arrival))/864e5,used=M.grpExposure(s,co(s,'CO-1')),limit=used+nights*105000;
    const RISE={type:'STAY_RATE_CHANGE',booking:'HCC-1044',rate:400000,scope:'today-next',reason:'Rate corrected'};
    const at=n=>M.execute(s,'owner',{type:'GRP_LIMIT_SET',company:'CO-1',limit:n});
    const over=at(limit-1);
    assert.throws(()=>M.execute(over,'owner',RISE),/Credit limit exceeded/);
    assert.equal(bk(over,'HCC-1044').rate,300000);
    const ok=M.execute(at(limit),'owner',RISE);
    assert.equal(M.grpExposure(ok,co(ok,'CO-1')),limit);
  });
}
