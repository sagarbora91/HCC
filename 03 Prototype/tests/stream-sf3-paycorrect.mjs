// SF3 paycorrect · "Correct payment type" (owner 2 Dec 2026, F8 answer RPQ-3; SF3-CONTRACT §7 B1). Fictional data; money is integer paise, checked to the paisa.
// Golden: Day D receipts on one stay, Rs 5,000.00 Cash and Rs 2,000.00 Card; the Cash receipt is corrected to UPI (reason "paid by UPI, entered as cash") and approved
// by the Manager: receipts total 7,000.00 unchanged, stay balance unchanged, closing summary by method Cash 0.00 / UPI 5,000.00 / Card 2,000.00, drawer expected cash
// falls by 5,000.00, one Journal Dr UPI-ledger / Cr Cash-ledger 5,000.00 on the approval day, 1100 and the trial-balance totals unchanged, one row in the report.
export async function register({test,M,assert}){
  const {seed,execute,totals}=M;
  const T='[SF3-PAYCORRECT] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const reason=fn=>{try{fn();}catch(e){return e.details?.reason??e.reason??e.code;}return 'none';};
  const codeOf=fn=>{try{fn();}catch(e){return e.code;}return 'none';};
  const msgOf=fn=>{try{fn();}catch(e){return e.message;}return 'none';};
  const REASON='paid by UPI, entered as cash';
  const CORR=(id,receiptId,method='UPI',over={})=>({type:'PAYMENT_TYPE_CORRECT',id,receiptId,method,reference:'UPI-REF-77',reason:REASON,...over});
  // one in-house stay with Rs 5,000.00 Cash and Rs 2,000.00 Card received today (Day D)
  function stay(extra=0){
    let s=seed();
    s=execute(s,'owner',{type:'BOOK',guest:'Pay Correct Guest',room:'106',arrival:s.date,departure:addDays(s.date,2),people:1});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'PAYMENT',id,amount:500000+extra,method:'Cash'});
    s=execute(s,'owner',{type:'PAYMENT',id,amount:200000,method:'Card',reference:'CARD-0001'});
    const b=bk(s,id);
    return {s,id,cash:b.receipts.find(r=>r.method==='Cash'&&r.kind==='payment'&&r.amount===500000+extra),card:b.receipts.find(r=>r.method==='Card')};
  }
  const tender=(s,d,m)=>M.reportPack(s,d,d).tabs.find(t=>t.id==='receipts').metrics.find(x=>x.id==='tender:'+m)?.value??0;
  const sumLedger=(s,d,pred)=>M.accLiveVouchers(s,d).reduce((a,v)=>a+v.entries.filter(e=>pred(e.account)).reduce((x,e)=>x+e.debit-e.credit,0),0);
  const day=s=>s.date;
  const nameOf=(s,u)=>s.users.find(x=>x.id===u).name.split(' · ')[0];
  const B0=seed(),base=m=>tender(B0,B0.date,m); // the seed's own receipts of the business day (the golden numbers are added on top)
  const mine=(s,d,m)=>tender(s,d,m)-base(m);

  test(T+'golden: Cash 5,000.00 to UPI approved by the Manager: totals, closing by method, drawer, vouchers, 1100, trial balance, report row',()=>{
    const {s:s0,id,cash,card}=stay(),d=day(s0);
    const t0=totals(bk(s0,id)),drawer0=M.drawer(s0),vs0=M.accLiveVouchers(s0,d),tb0=M.accTrialBalance6(s0,d,d,false);
    assert.deepEqual([mine(s0,d,'Cash'),mine(s0,d,'UPI'),mine(s0,d,'Card')],[500000,0,200000],'before: Cash 5,000.00, UPI 0, Card 2,000.00');
    assert.equal(M.runReport(s0,'owner','rpt.money.payment-corrections',{from:d,to:d},{all:true}).rows.length,0,'before: no correction in the report');
    let s=execute(s0,'reception',CORR(id,cash.id));
    const apr=s.approvals.at(-1);
    assert.deepEqual([apr.kind,apr.status,apr.amount,apr.target],['payment-type','Pending',500000,cash.id]);
    assert.equal(mine(s,d,'Cash'),500000,'a pending request changes nothing');assert.equal(M.drawer(s),drawer0);assert.equal((bk(s,id).methodChanges??[]).length,0);
    s=execute(s,'manager',{type:'APPROVAL',id:apr.id,approve:true});
    const b=bk(s,id),t1=totals(b),c=b.methodChanges[0];
    assert.equal(b.receipts.length,2,'no receipt row is added or removed');
    assert.deepEqual(b.receipts.find(r=>r.id===cash.id),cash,'the original receipt row is never edited');
    assert.equal(b.receipts.reduce((a,r)=>a+r.amount,0),700000,'receipts total still 7,000.00');
    assert.deepEqual([t1.paid,t1.balance,t1.total],[t0.paid,t0.balance,t0.total],'stay paid / balance / total unchanged');
    assert.deepEqual([c.from,c.to,c.amount,c.reason,c.requestedBy,c.approvedBy,c.date,c.receiptDate,c.kind,c.reference],['Cash','UPI',500000,REASON,'reception','manager',d,d,'payment','UPI-REF-77']);
    assert.equal(M.pcMethodOf(b,cash),'UPI');assert.equal(M.pcMethodOf(b,card),'Card');
    assert.deepEqual([mine(s,d,'Cash'),mine(s,d,'UPI'),mine(s,d,'Card')],[0,500000,200000],'closing summary by method: Cash 0.00, UPI 5,000.00, Card 2,000.00');
    assert.equal(mine(s,d,'Cash')+mine(s,d,'UPI')+mine(s,d,'Card'),700000,'total 7,000.00 before and after');
    assert.equal(M.drawer(s),drawer0-500000,'expected drawer cash falls by 5,000.00');
    const vs=M.accLiveVouchers(s,d),j=vs.filter(v=>v.source.sub==='method-change');
    assert.equal(j.length,1);assert.equal(j[0].type,'Journal');assert.equal(j[0].entries.length,2);
    const dr=j[0].entries.find(e=>e.debit),cr=j[0].entries.find(e=>e.credit);
    assert.deepEqual([dr.debit,cr.credit],[500000,500000]);assert.notEqual(dr.account,cr.account,'two different ledgers: the UPI side and the Cash side');
    assert.equal(vs.length,vs0.length+1,'exactly one new voucher');
    assert.equal(vs.filter(v=>v.source.sub!=='method-change').map(v=>v.no).join(),vs0.map(v=>v.no).join(),'every original voucher is untouched');
    assert.equal(sumLedger(s,d,a=>a.startsWith('1100')),sumLedger(s0,d,a=>a.startsWith('1100')),'guest ledger 1100 unchanged');
    const tb=M.accTrialBalance6(s,d,d,false);
    assert.equal(tb.balanced,true);
    assert.equal(tb.totals.debit,tb0.totals.debit+500000,'period debits grew by 5,000.00');assert.equal(tb.totals.credit,tb0.totals.credit+500000,'period credits grew by 5,000.00');
    assert.equal(tb.totals.closingDebit,tb0.totals.closingDebit,'closing totals unchanged');
    const row=(t,a)=>t.rows.find(r=>r.account===a)??{debit:0,credit:0};
    assert.equal(row(tb,cr.account.split('/')[0]).credit-row(tb0,cr.account.split('/')[0]).credit,500000,'the Cash ledger grew its credits by 5,000.00');
    assert.equal(row(tb,dr.account.split('/')[0]).debit-row(tb0,dr.account.split('/')[0]).debit,500000,'the UPI ledger grew its debits by 5,000.00');
    const rep=M.runReport(s,'owner','rpt.money.payment-corrections',{from:d,to:d},{all:true});
    const rows=rep.rows.filter(r=>r.kind==='row');assert.equal(rows.length,1,'positive control: exactly one row after the correction');
    assert.deepEqual([rows[0].cells.from,rows[0].cells.to,rows[0].cells.amount,rows[0].cells.reason,rows[0].cells.by,rows[0].cells.approvedBy,rows[0].cells.date,rows[0].cells.receiptDate],
      ['Cash','UPI',500000,REASON,nameOf(s,'reception'),nameOf(s,'manager'),d,d]);
    assert.equal(rep.rows.find(r=>r.kind==='total').cells.amount,500000);
  });

  test(T+'the original day is never edited: a receipt of an earlier day corrected today moves today\'s figures, yesterday\'s stay as closed',()=>{
    const {s:s0,id,cash}=stay(),d=day(s0),prev=addDays(d,-1);
    const s1=structuredClone(s0);for(const r of bk(s1,id).receipts)r.date=prev; // the receipts were entered yesterday
    const y0=[tender(s1,prev,'Cash'),tender(s1,prev,'UPI'),tender(s1,prev,'Card')],d0=[mine(s1,d,'Cash'),mine(s1,d,'UPI')],drawer0=M.drawer(s1);
    assert.deepEqual([y0,d0],[[tender(B0,prev,'Cash')+500000,tender(B0,prev,'UPI'),tender(B0,prev,'Card')+200000],[0,0]],'receipts entered yesterday: yesterday holds them, today none of mine');
    const s=execute(s1,'owner',CORR(id,cash.id)); // Owner requests and approves in the same step
    assert.deepEqual([tender(s,prev,'Cash'),tender(s,prev,'UPI'),tender(s,prev,'Card')],y0,'yesterday\'s figures stay as closed');
    assert.deepEqual([mine(s,d,'Cash'),mine(s,d,'UPI')],[-500000,500000],'today shows the movement: Cash -5,000.00, UPI +5,000.00');
    assert.equal(M.drawer(s),drawer0-500000);
    assert.equal(bk(s,id).methodChanges[0].receiptDate,prev);assert.equal(bk(s,id).methodChanges[0].date,d);
    const rep=M.runReport(s,'owner','rpt.money.payment-corrections',{from:prev,to:prev},{all:true});
    assert.equal(rep.rows.length,0,'positive control: filed under the day it was corrected, not the receipt day');
    const rep2=M.runReport(s,'owner','rpt.money.payment-corrections',{from:d,to:d},{all:true});
    assert.equal(rep2.rows.filter(r=>r.kind==='row')[0].cells.receiptDate,prev);
  });

  test(T+'who: Reception alone cannot complete it; the requester never approves their own; a Manager / Owner who asks approves in the same step; Reception cannot decide',()=>{
    const {s:s0,id,cash}=stay();
    let s=execute(s0,'reception',CORR(id,cash.id));const apr=s.approvals.at(-1);
    assert.equal(bk(s,id).methodChanges,undefined,'Reception alone: nothing is changed');
    assert.equal(codeOf(()=>execute(s,'reception',{type:'APPROVAL',id:apr.id,approve:true})),'FORBIDDEN');
    assert.equal(reason(()=>execute(s,'reception',CORR(id,cash.id))),'PC_PENDING','one pending request per receipt');
    const own=execute(s0,'manager',CORR(id,cash.id));
    assert.equal(own.approvals.at(-1).status,'Executed');assert.equal(own.approvals.at(-1).approver,'manager');assert.equal(bk(own,id).methodChanges.length,1);
    const rej=execute(s,'manager',{type:'APPROVAL',id:apr.id,approve:false});
    assert.equal(rej.approvals.at(-1).status,'Rejected');assert.equal(bk(rej,id).methodChanges,undefined,'a rejected request changes nothing');assert.equal(mine(rej,day(rej),'Cash'),500000);
    assert.equal(codeOf(()=>execute(s0,'housekeeper',CORR(id,cash.id))),'FORBIDDEN','housekeeping never touches money');
    const ok=execute(s,'owner',{type:'APPROVAL',id:apr.id,approve:true});assert.equal(bk(ok,id).methodChanges[0].approvedBy,'owner');
  });

  test(T+'refusals with typed reasons and the same words as the server: same method, unknown method, reason length, not a payment type, refund against it',()=>{
    const {s,id,cash,card}=stay();
    assert.equal(reason(()=>execute(s,'owner',CORR(id,cash.id,'Cash'))),'PC_SAME_METHOD');
    assert.equal(msgOf(()=>execute(s,'owner',CORR(id,cash.id,'Cash'))),'The receipt is already recorded as Cash. Choose a different payment type.');
    assert.equal(reason(()=>execute(s,'owner',CORR(id,cash.id,'Bitcoin'))),'PC_METHOD_UNKNOWN');
    assert.equal(msgOf(()=>execute(s,'owner',CORR(id,cash.id,''))),'Choose an active payment type from the payment-method master.');
    assert.equal(reason(()=>execute(s,'owner',CORR(id,cash.id,'UPI',{reason:'too short'}))),'PC_REASON');
    assert.equal(reason(()=>execute(s,'owner',CORR(id,cash.id,'UPI',{reason:'x'.repeat(201)}))),'PC_REASON');
    assert.equal(msgOf(()=>execute(s,'owner',CORR(id,cash.id,'UPI',{reason:''}))),'Give the reason for correcting the payment type (10 to 200 characters).');
    assert.equal(codeOf(()=>execute(s,'owner',CORR(id,'RCPT-nope'))),'NOT_FOUND');
    assert.equal(msgOf(()=>execute(s,'owner',CORR(id,cash.id,'UPI',{reference:''}))),'Enter the transaction reference for a non-cash payment.','UPI needs its reference');
    // the receipt kinds that are not payment types
    for(const kind of ['refund','deposit-return','company-credit','guest-credit','ota-credit','deposit-apply']){
      const x=structuredClone(s);bk(x,id).receipts.push({id:'R-'+kind,amount:1000,method:'Cash',date:x.date,kind,reference:'x',actor:'owner'});
      assert.equal(reason(()=>execute(x,'owner',CORR(id,'R-'+kind))),'PC_NOT_PAYMENT',kind);
    }
    assert.equal(msgOf(()=>execute((()=>{const x=structuredClone(s);bk(x,id).receipts.push({id:'R-rf',amount:1000,method:'Cash',date:x.date,kind:'refund',reference:'x',actor:'owner'});return x;})(),'owner',CORR(id,'R-rf'))),
      'Only a payment or an advance receipt has a payment type that can be corrected. A refund, a deposit return and a credit receipt are not payment types.');
    // positive control: the same stay with a payment receipt is accepted
    assert.equal(bk(execute(s,'owner',CORR(id,card.id,'UPI')),id).methodChanges.length,1);
    // a refund executed (or requested) against the receipt
    const r=structuredClone(s);bk(r,id).receipts.push({id:'R-ref',amount:1000,method:'Cash',date:r.date,kind:'refund',refundOf:cash.id,reference:'x',actor:'owner'});
    assert.equal(reason(()=>execute(r,'owner',CORR(id,cash.id))),'PC_HAS_REFUND');
    assert.equal(msgOf(()=>execute(r,'owner',CORR(id,cash.id))),'A refund has been paid or requested against this receipt, so its payment type is fixed.');
    const q=structuredClone(s);q.approvals.push({id:'APR-rq',booking:id,amount:1000,reason:'refund asked',status:'Pending',actor:'reception',version:1,kind:'refund',target:cash.id,expiresAt:'9999-01-01T00:00:00'});
    assert.equal(reason(()=>execute(q,'owner',CORR(id,cash.id))),'PC_HAS_REFUND');
  });

  test(T+'a locked accounting day refuses it (PC_LOCKED_PERIOD); the unlocked control passes',()=>{
    const {s:s0,id,cash}=stay(),prev=addDays(day(s0),-1);
    const s1=structuredClone(s0);for(const r of bk(s1,id).receipts)r.date=prev;s1.closedDates.push(prev); // the receipts were entered on a closed day
    assert.equal(bk(execute(s1,'owner',CORR(id,cash.id)),id).methodChanges.length,1,'control: closed but not locked passes');
    const locked=execute(s1,'owner',{type:'ACC_LOCK',date:prev});
    assert.equal(reason(()=>execute(locked,'owner',CORR(id,cash.id))),'PC_LOCKED_PERIOD');
    assert.match(msgOf(()=>execute(locked,'owner',CORR(id,cash.id))),new RegExp('^The receipt dated '+prev+' is in a locked accounting day or GST month\\. Unlock it first \\(Owner\\), then correct the payment type\\.$'));
    // the approval of a request filed before the lock is refused too (every rule runs again at the approval)
    const pend=execute(s1,'reception',CORR(id,cash.id)),apr=pend.approvals.at(-1),lk=execute(pend,'owner',{type:'ACC_LOCK',date:prev});
    assert.equal(reason(()=>execute(lk,'manager',{type:'APPROVAL',id:apr.id,approve:true})),'PC_LOCKED_PERIOD');
  });

  test(T+'a departed, invoiced stay may be corrected (payment type is not an invoice field); invoice, lines and totals unchanged',()=>{
    let s=seed();
    s=execute(s,'owner',{type:'BOOK',guest:'Departed Pay Guest',room:'106',arrival:s.date,departure:addDays(s.date,1),people:1});
    const id=s.bookings.at(-1).id;s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'PAYMENT',id,amount:totals(bk(s,id)).balance,method:'Cash'});
    s=execute(s,'owner',{type:'CHECKOUT',id});
    const b0=bk(s,id);assert.equal(b0.status,'Departed');assert.ok(b0.invoiceNo,'invoiced');
    const cash=b0.receipts.find(r=>r.method==='Cash'),inv=b0.invoiceNo,lines=JSON.stringify(b0.lines),t0=totals(b0);
    const x=execute(s,'owner',CORR(id,cash.id,'Card',{reference:'CARD-9'}));
    const b=bk(x,id);
    assert.deepEqual([b.invoiceNo,JSON.stringify(b.lines)],[inv,lines]);assert.deepEqual([totals(b).total,totals(b).balance],[t0.total,t0.balance]);assert.equal(b.methodChanges[0].to,'Card');
  });

  test(T+'a second correction chains from the current method and every step is kept; derived rows net to zero',()=>{
    const {s:s0,id,cash}=stay(),d=day(s0);
    let s=execute(s0,'owner',CORR(id,cash.id,'UPI'));
    assert.equal(reason(()=>execute(s,'owner',CORR(id,cash.id,'UPI'))),'PC_SAME_METHOD','same as the CURRENT method, not the entered one');
    s=execute(s,'owner',CORR(id,cash.id,'Card',{reference:'CARD-2'}));
    const b=bk(s,id);assert.deepEqual(b.methodChanges.map(c=>[c.from,c.to]),[['Cash','UPI'],['UPI','Card']]);
    assert.equal(M.pcMethodOf(b,cash),'Card');assert.equal(b.receipts.find(r=>r.id===cash.id).method,'Cash','entered-as is kept');
    assert.deepEqual([mine(s,d,'Cash'),mine(s,d,'UPI'),mine(s,d,'Card')],[0,0,700000]);
    assert.equal(M.pcReceiptsOf(b).filter(r=>r.methodChangeOf).reduce((a,r)=>a+r.amount,0),0);
    assert.equal(M.runReport(s,'owner','rpt.money.payment-corrections',{from:d,to:d},{all:true}).rows.filter(r=>r.kind==='row').length,2);
  });

  test(T+'a company folio is not paid in cash: correcting a company-folio receipt to Cash is refused (SF_COMPANY_FOLIO), UPI is allowed',()=>{
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Pay Correct Agro',gstin:'27AAPFU0939F1ZV',city:'Latur',creditLimit:50000000});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Co Pay Guest',room:'106',arrival:s.date,departure:addDays(s.date,2),people:1});
    const id=s.bookings.at(-1).id;s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes:['room'],reason:'Company pays the room'});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'PAYMENT',id,amount:100000,method:'Bank transfer',reference:'NEFT-1',folio:'B'});
    const r=bk(s,id).receipts.find(x=>x.folio==='B');
    assert.equal(reason(()=>execute(s,'owner',CORR(id,r.id,'Cash'))),'SF_COMPANY_FOLIO');
    assert.equal(msgOf(()=>execute(s,'owner',CORR(id,r.id,'Cash'))),'A company folio is not paid in cash (DEC-076): use bank transfer, UPI or card.');
    const ok=execute(s,'owner',CORR(id,r.id,'UPI'));assert.equal(bk(ok,id).methodChanges[0].folio,'B');
  });

  test(T+'the cash limit counts the corrected method: Rs 2,00,000 cash entered as UPI then corrected to Cash is refused; entered as Cash then corrected to UPI frees the limit',()=>{
    let s=seed();
    s=execute(s,'owner',{type:'BOOK',guest:'Cap Guest',room:'106',arrival:s.date,departure:addDays(s.date,2),people:1});
    const id=s.bookings.at(-1).id;s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'PAYMENT',id,amount:20000000,method:'UPI',reference:'U-BIG'});
    const big=bk(s,id).receipts.at(-1);
    assert.equal(reason(()=>execute(s,'owner',CORR(id,big.id,'Cash'))),'CASH_LIMIT','correcting TO cash is checked against the cash limit');
    let t=seed();
    t=execute(t,'owner',{type:'BOOK',guest:'Cap Guest 2',room:'106',arrival:t.date,departure:addDays(t.date,2),people:1});
    const id2=t.bookings.at(-1).id;t=execute(t,'owner',{type:'REGISTER',id:id2});t=execute(t,'owner',{type:'CHECKIN',id:id2});
    t=execute(t,'owner',{type:'PAYMENT',id:id2,amount:19000000,method:'Cash'});
    const c1=bk(t,id2).receipts.at(-1);
    assert.equal(reason(()=>execute(t,'owner',{type:'PAYMENT',id:id2,amount:1500000,method:'Cash'})),'CASH_LIMIT','control: another Rs 15,000 cash is over the limit');
    t=execute(t,'owner',CORR(id2,c1.id,'UPI'));
    assert.equal(reason(()=>execute(t,'owner',{type:'PAYMENT',id:id2,amount:1500000,method:'Cash'})),'none','after the correction the 1,90,000 no longer counts as cash');
  });

  test(T+'who sees the report: Owner, Manager, Accountant; never Reception, Cashier, housekeeping; registered as built',()=>{
    const d=M.reportDef('rpt.money.payment-corrections');assert.ok(d);assert.equal(d.status,'built');assert.equal(d.moneyFlag,true);assert.equal(d.moneyGate,'PERM-RPT-002');
    const s=seed();
    for(const u of ['owner','manager','accountant'])assert.ok(M.reportCatalogue(s,u).some(c=>c.id==='rpt.money.payment-corrections'),u);
    for(const u of ['reception','cashier','housekeeper'])assert.ok(!M.reportCatalogue(s,u).some(c=>c.id==='rpt.money.payment-corrections'),u);
    assert.deepEqual(d.columns.map(c=>c.label),['Date corrected','Receipt date','Stay / folio','Guest','Entered as','Corrected to','Amount','Reason','Requested by','Approved by','Approved at']);
  });

  // ── Fix round 1 (Opus audit of 18 Dec 2026) ──
  const fyOf=d=>{const y=+d.slice(0,4),m=+d.slice(5,7),a=m>=4?y:y-1;return a+'-'+String((a+1)%100).padStart(2,'0');};
  const earlier=(s0,id,date)=>{const s=structuredClone(s0);for(const r of bk(s,id).receipts)r.date=date;return s;}; // receipts entered on another day
  const lockDay=(s,date)=>{s.accountingX={...(s.accountingX??{}),locks:{...(s.accountingX?.locks??{}),[date]:{date,lockedAt:'2026-01-01T00:00:00',lockedBy:'owner',vouchers:[],debit:0,credit:0,count:0}}};return s;};
  const lockFy=(s,fy)=>{s.accYearX={years:[{fy,status:'locked'}],carryForwards:[]};return s;};

  test(T+'[fix1·2] only a full approve grant approves: Reception and Cashier only file the request (Pending), Manager and Owner approve in the same step, and the others cannot decide',()=>{
    const {s:s0,id,cash,card}=stay();
    for(const u of ['reception','cashier']){const s=execute(s0,u,CORR(id,cash.id));assert.equal(s.approvals.at(-1).status,'Pending',u);assert.equal(bk(s,id).methodChanges,undefined,u);}
    for(const u of ['manager','owner']){const s=execute(s0,u,CORR(id,card.id));assert.equal(s.approvals.at(-1).status,'Executed',u);assert.equal(s.approvals.at(-1).approver,u);}
    const pend=execute(s0,'reception',CORR(id,cash.id)),a=pend.approvals.at(-1);
    for(const u of ['reception','cashier'])assert.equal(codeOf(()=>execute(pend,u,{type:'APPROVAL',id:a.id,approve:true})),'FORBIDDEN',u);
    assert.equal(M.PC_APPROVER_TEXT,'A correction of a payment type is approved by a Manager or the Owner.','the words the server pins too');
  });

  test(T+'[fix1·3] a request to (or from) cash with no open shift is refused at the request, nothing is filed; with a shift open it is filed and a Manager approves it later',()=>{
    let s=seed();
    s=execute(s,'owner',{type:'BOOK',guest:'Shift Guest',room:'106',arrival:s.date,departure:addDays(s.date,2),people:1});
    const id=s.bookings.at(-1).id;s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'PAYMENT',id,amount:120000,method:'UPI',reference:'U-1'});s=execute(s,'owner',{type:'PAYMENT',id,amount:90000,method:'Cash'});
    const upi=bk(s,id).receipts.find(r=>r.method==='UPI'),cash=bk(s,id).receipts.find(r=>r.method==='Cash');
    const closed=structuredClone(s);closed.shiftOpen=false;const n0=closed.approvals.length;
    for(const [rc,to] of [[upi,'Cash'],[cash,'UPI']]){
      assert.equal(msgOf(()=>execute(closed,'reception',CORR(id,rc.id,to))),'The cash shift is closed. Open a cashier shift first.',rc.method+' to '+to);
      assert.equal(closed.approvals.length,n0,'nothing is filed');
    }
    const drawer0=M.drawer(s);
    const q=execute(s,'reception',CORR(id,upi.id,'Cash'));assert.equal(q.approvals.at(-1).status,'Pending');assert.equal(M.drawer(q),drawer0,'a pending request moves nothing');
    const ok=execute(q,'manager',{type:'APPROVAL',id:q.approvals.at(-1).id,approve:true});assert.equal(M.drawer(ok),drawer0+120000,'approved later: the drawer gains the cash');
  });

  test(T+'[fix1·4] a refund of a corrected receipt goes back by the CURRENT method when no method is named; an uncorrected receipt refunds by its own',()=>{
    const {s:s0,id,cash}=stay();
    let s=execute(s0,'owner',CORR(id,cash.id,'UPI'));
    s=execute(s,'cashier',{type:'REFUND_REQUEST',id,receiptId:cash.id,amount:60000,reason:'Guest left early'});
    const a=s.approvals.at(-1);s=execute(s,'manager',{type:'APPROVAL',id:a.id,approve:true});
    s=execute(s,'owner',{type:'REFUND_EXECUTE',approvalId:a.id,reference:'UPI-REFUND-1'});
    const r=bk(s,id).receipts.find(x=>x.kind==='refund');
    assert.deepEqual([r.method,r.amount,r.refundOf],['UPI',60000,cash.id]);
    const card=bk(s0,id).receipts.find(x=>x.method==='Card');
    let t=execute(s0,'cashier',{type:'REFUND_REQUEST',id,receiptId:card.id,amount:10000,reason:'Guest left early'});
    const b=t.approvals.at(-1);t=execute(t,'manager',{type:'APPROVAL',id:b.id,approve:true});t=execute(t,'owner',{type:'REFUND_EXECUTE',approvalId:b.id,reference:'CARD-REFUND-1'});
    assert.equal(bk(t,id).receipts.find(x=>x.kind==='refund').method,'Card');
  });

  test(T+'[fix1·5] the approval day is locked even when the receipt day is open: accounting day, GST month, financial year (and the receipt in a locked year)',()=>{
    const {s:s0,id,cash}=stay(),d=day(s0),prev=addDays(d,-1),far='2025-01-15';
    // (a) accounting day: the receipts were entered yesterday (open); TODAY, the approval day, is locked
    const a=lockDay(earlier(s0,id,prev),d);
    assert.equal(reason(()=>execute(a,'owner',CORR(id,cash.id))),'PC_LOCKED_PERIOD','approval day locked, receipt day open');
    assert.equal(msgOf(()=>execute(a,'owner',CORR(id,cash.id))),'The correction would be booked on '+d+', which is in a locked accounting day or GST month. Unlock it first (Owner), then correct the payment type.','[fix2·14] names the approval day (same words on the server)');
    assert.equal(bk(execute(earlier(s0,id,prev),'owner',CORR(id,cash.id)),id).methodChanges.length,1,'control: nothing locked passes');
    // (b) GST month: the receipt month (January 2025) is open, the month of the approval day is locked
    const m=earlier(s0,id,far);m.accountingX={...(m.accountingX??{}),monthLocks:{[d.slice(0,7)]:{lockedAt:'2026-01-01T00:00:00',lockedBy:'owner'}}};
    assert.equal(reason(()=>execute(m,'owner',CORR(id,cash.id))),'PC_LOCKED_PERIOD','approval day in a locked GST month, receipt month open');
    assert.match(msgOf(()=>execute(m,'owner',CORR(id,cash.id))),/locked accounting day or GST month/);
    // (c) financial year: the receipt year open and today's year locked; and the other way round
    const y=lockFy(earlier(s0,id,far),fyOf(d));
    assert.equal(reason(()=>execute(y,'owner',CORR(id,cash.id))),'PC_LOCKED_PERIOD','approval day in a locked financial year, receipt year open');
    assert.equal(msgOf(()=>execute(y,'owner',CORR(id,cash.id))),'The correction would be booked on '+d+', which is in a locked financial year '+fyOf(d)+'. Unlock it first (Owner), then correct the payment type.','[fix2·14] names the approval day');
    const y2=lockFy(earlier(s0,id,far),fyOf(far));
    assert.equal(reason(()=>execute(y2,'owner',CORR(id,cash.id))),'PC_LOCKED_PERIOD','receipt in a locked financial year, today open');
    assert.match(msgOf(()=>execute(y2,'owner',CORR(id,cash.id))),new RegExp('^The receipt dated '+far+' is in a locked financial year '+fyOf(far)));
    assert.equal(bk(execute(earlier(s0,id,far),'owner',CORR(id,cash.id)),id).methodChanges.length,1,'control: no lock passes');
  });

  test(T+'[fix1·5] between two drawer methods nothing moves in the drawer (cash to cash)',()=>{
    let s=seed();
    s=execute(s,'owner',{type:'MST_MASTER_SAVE',master:'bankAccounts',row:{code:'TILL-2',name:'Bar till',kind:'till'}});
    s=execute(s,'owner',{type:'MST_MASTER_SAVE',master:'paymentMethods',row:{code:'BARCASH',name:'Bar cash',kind:'cash',settlesTo:'TILL-2',needsReference:false,usableAt:['frontdesk','pos']}});
    assert.ok(M.mnyIsDrawer(s,'Bar cash')&&M.mnyIsDrawer(s,'Cash'),'two methods that settle to a till');
    s=execute(s,'owner',{type:'BOOK',guest:'Two Cash Guest',room:'106',arrival:s.date,departure:addDays(s.date,2),people:1});
    const id=s.bookings.at(-1).id;s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'PAYMENT',id,amount:300000,method:'Cash'});
    const cash=bk(s,id).receipts.find(r=>r.method==='Cash'),d=day(s),drawer0=M.drawer(s),cashBy0=tender(s,d,'Cash'),total0=totals(bk(s,id)).paid;
    const x=execute(s,'manager',CORR(id,cash.id,'Bar cash',{reference:''}));
    assert.equal(M.drawer(x),drawer0,'the drawer does not move: both methods settle to a till');
    assert.deepEqual([tender(x,d,'Cash')-cashBy0,tender(x,d,'Bar cash')],[-300000,300000],'the books by method follow');
    assert.equal(totals(bk(x,id)).paid,total0);
    // positive control: the same receipt corrected to UPI (not a drawer method) DOES take the cash out of the drawer
    assert.equal(M.drawer(execute(s,'manager',CORR(id,cash.id))),drawer0-300000);
    // and it needs no open shift (no drawer leg)
    const closed=structuredClone(s);closed.shiftOpen=false;
    assert.equal(bk(execute(closed,'manager',CORR(id,cash.id,'Bar cash',{reference:''})),id).methodChanges.length,1);
  });

  // ── Fix round 2 (Opus re-check, findings 13, 14, 18) ──
  // a Manager-based custom role (holds the coarse approve grant) whose PERM-APR-001 cell is narrowed by the Owner
  const narrowed=(s0,effect)=>{
    let s=execute(s0,'owner',{type:'ROL_CREATE',name:'Narrow approver',base:'Manager'});const rid=s.rolesX.roles.at(-1).id;
    s=execute(s,'owner',{type:'ROL_GRANT_SET',id:rid,perm:'PERM-APR-001',effect});
    s=M.rolSeedDemo(execute(s,'owner',{type:'USER_CREATE',name:'Narrow User',customRole:rid}));
    return {s,uid:s.users.find(u=>u.customRole===rid).id};
  };
  test(T+'[fix2·13·18] the approver is the PERM-APR-001 cell: a copy of the Manager narrowed to Request or Deny files a request and cannot decide; Manager and Owner still approve',()=>{
    const {s:s0,id,cash,card}=stay();
    for(const effect of ['request','deny']){
      const {s:s1,uid}=narrowed(s0,effect);
      assert.ok(M.can(s1,uid,'approve'),effect+': the coarse approve grant is still held (this is what the old check read)');
      assert.notEqual(M.authorize(s1,uid,'PERM-APR-001',{amount:0}).decision,'allow',effect);
      const q=execute(s1,uid,CORR(id,cash.id));
      assert.equal(q.approvals.at(-1).status,'Pending',effect+': only files the request');assert.equal(bk(q,id).methodChanges,undefined,effect);
      // the approval step's own check (finding 18): another narrowed user decides a request filed by Reception
      const p=execute(s1,'reception',CORR(id,cash.id)),a=p.approvals.at(-1);
      assert.equal(codeOf(()=>execute(p,uid,{type:'APPROVAL',id:a.id,approve:true})),'FORBIDDEN',effect);
      assert.equal(msgOf(()=>execute(p,uid,{type:'APPROVAL',id:a.id,approve:true})),M.PC_APPROVER_TEXT,effect+': the same words as the server');
      assert.equal(bk(p,id).methodChanges,undefined,effect+': nothing was booked');
    }
    for(const u of ['manager','owner']){
      const s=execute(s0,u,CORR(id,card.id));assert.equal(s.approvals.at(-1).status,'Executed',u);
      const p=execute(s0,'reception',CORR(id,cash.id));
      assert.equal(execute(p,u,{type:'APPROVAL',id:p.approvals.at(-1).id,approve:true}).approvals.at(-1).status,'Executed',u+' decides');
    }
  });

  test(T+'[fix2·14] when only the approval day is locked the refusal names the approval day; the receipt day keeps its own words (and wins when both are locked)',()=>{
    const {s:s0,id,cash}=stay(),d=day(s0),prev=addDays(d,-1);
    const w=(date,what)=>'The correction would be booked on '+date+', which is in a locked '+what+'. Unlock it first (Owner), then correct the payment type.';
    assert.equal(msgOf(()=>execute(lockDay(earlier(s0,id,prev),d),'owner',CORR(id,cash.id))),w(d,'accounting day or GST month'));
    assert.equal(msgOf(()=>execute(lockFy(earlier(s0,id,'2025-01-15'),fyOf(d)),'owner',CORR(id,cash.id))),w(d,'financial year '+fyOf(d)));
    assert.equal(msgOf(()=>execute(lockDay(earlier(s0,id,prev),prev),'owner',CORR(id,cash.id))),'The receipt dated '+prev+' is in a locked accounting day or GST month. Unlock it first (Owner), then correct the payment type.');
    assert.equal(msgOf(()=>execute(lockDay(lockDay(earlier(s0,id,prev),prev),d),'owner',CORR(id,cash.id))),'The receipt dated '+prev+' is in a locked accounting day or GST month. Unlock it first (Owner), then correct the payment type.','both locked: the receipt day is named first');
    assert.match(msgOf(()=>execute(lockDay(s0,d),'owner',CORR(id,cash.id))),/^The receipt dated /,'receipt day = approval day: the receipt wording');
  });
}
