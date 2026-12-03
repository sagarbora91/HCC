// SF2A-INVORDER · invoice numbers on a split stay: company folios first, then Udhaar, then guest-payer folios, letter order within each
// (owner 2 Dec 2026, SFQ-15; SF-CONTRACT §5.2). Prototype twin of server SplitFolioRules.InvoiceRank / SplitCheckoutPort. Fictional data on BASE.
export async function register({test,M,assert}){
  const {seed,execute,totals}=M;
  const T='[SF2A-INVORDER] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const n=x=>Number(String(x).match(/(\d+)$/)[1]);
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const folio=(b,id)=>b.folios.find(f=>f.id===id);
  /** In-house 3-night stay in room 105, a company account (₹50,000 limit) and an Udhaar credit guest; nothing posted yet. */
  function stay(){
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro Ltd (fictional)',gstin:'27AAPFU0939F1ZV',city:'Latur',creditLimit:5000000});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Invoice Order Guest (fictional)',room:'105',arrival:s.date,departure:addDays(s.date,3),people:1});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    const ug=(s.guests??[]).find(g=>g.id!==bk(s,id).guestId);
    s=execute(s,'owner',{type:'GUEST_CREDIT_ACCOUNT_SET',guestId:ug.id,limit:1000000,active:true});
    return {s,id,co,ug:ug.id};
  }
  const openCo=(s,id,co,routes)=>execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes,reason:'Company pays'});
  const openUd=(s,id,ug,routes)=>execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'udhaar',ref:ug},routes,reason:'Udhaar customer pays'});
  const openGuest=(s,id,name,routes)=>execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'guest',name},routes});
  /** Settle every folio of the stay with UPI (allowed on any folio, also a company folio: DEC-076 refuses only cash there). */
  function payAll(s,id){
    for(const f of bk(s,id).folios.filter(f=>!f.removedAt)){
      const bal=totals(M.sfView(bk(s,id),f.id)).balance;
      if(bal>0)s=execute(s,'owner',{type:'PAYMENT',id,amount:bal,method:'UPI',reference:'UPI-'+f.id,folio:f.id});
    }
    return s;
  }
  /** The next INV number the series would give (on a copy): proves no number was burnt or skipped. */
  const nextInv=s=>{const c=structuredClone(s);return M.fdmAllocate(c,'INV');};

  test(T+'pure order: company, Udhaar, guest; letter order within each; A after the payers; Booking.invoiceNo helper = A\'s, else the first in invoice order',()=>{
    const f=(id,kind,invoiceNo)=>({id,payer:{kind,name:id},routes:[],openedAt:'',openedBy:'',...(invoiceNo?{invoiceNo}:{})});
    assert.deepEqual(M.sfInvoiceOrder([f('A','guest'),f('B','company')]).map(x=>x.id),['B','A']);
    assert.deepEqual(M.sfInvoiceOrder([f('A','guest'),f('B','udhaar'),f('C','company')]).map(x=>x.id),['C','B','A']);
    assert.deepEqual(M.sfInvoiceOrder([f('A','guest'),f('B','guest'),f('C','udhaar'),f('D','company')]).map(x=>x.id),['D','C','A','B'],'guest-payer folios in letter order');
    assert.deepEqual(M.sfInvoiceOrder([f('A','guest'),f('B','udhaar'),f('C','udhaar')]).map(x=>x.id),['B','C','A'],'Udhaar folios in letter order');
    assert.deepEqual(M.sfInvoiceOrder([f('A','guest')]).map(x=>x.id),['A'],'single folio unchanged');
    assert.equal(M.sfStayInvoiceNo([f('A','guest','X/0002'),f('B','company','X/0001')]),'X/0002','folio A\'s number');
    assert.equal(M.sfStayInvoiceNo([f('A','guest'),f('B','udhaar','X/0002'),f('C','company','X/0001')]),'X/0001','A not invoiced: the first in invoice order');
    assert.equal(M.sfStayInvoiceNo([f('A','guest')]),undefined);
  });

  test(T+'two folios (golden shape, room 105 rate): company folio B takes n, guest folio A n+1; amounts per folio unchanged; Booking.invoiceNo = A\'s',()=>{
    let {s,id,co}=stay();
    s=openCo(s,id,co,['room']);
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Room service food',amount:120000,gst:'food'});
    let b=bk(s,id);
    const tB0=totals(M.sfView(b,'B')).total;
    assert.equal(totals(M.sfView(b,'A')).total,185000,'A = laundry ₹590 + food ₹1,260 = ₹1,850 (the golden folio A)');
    assert.equal(totals(M.sfView(b,'A')).total+tB0,totals(b).total,'Σ folios = the stay');
    s=payAll(s,id);
    const first=nextInv(s);
    s=execute(s,'owner',{type:'CHECKOUT',id});
    b=bk(s,id);
    assert.equal(folio(b,'B').invoiceNo,first,'the company folio takes the next number of the series');
    assert.equal(n(folio(b,'A').invoiceNo),n(first)+1,'the guest folio follows');
    assert.equal(b.invoiceNo,folio(b,'A').invoiceNo);
    assert.equal(n(nextInv(s)),n(first)+2,'gap-free: two numbers used');
    const docs=M.gstr1Documents(s,'2000-01-01','2099-12-31').docs.filter(d=>d.meta.booking===id);
    const byNo=Object.fromEntries(docs.map(d=>[d.no,d]));
    const sum=d=>d.lines.reduce((a,l)=>a+l.taxable+l.cgst+l.sgst,0);
    assert.deepEqual([byNo[folio(b,'B').invoiceNo].supply,sum(byNo[folio(b,'B').invoiceNo])],['B2B',tB0]);
    assert.deepEqual([byNo[folio(b,'A').invoiceNo].supply,sum(byNo[folio(b,'A').invoiceNo])],['B2C',185000]);
  });

  test(T+'three folios company + Udhaar + guest: C (company) n, B (Udhaar) n+1, A (guest) n+2; gap-free',()=>{
    let {s,id,co,ug}=stay();
    s=openUd(s,id,ug,['extras']);   // B = Udhaar
    s=openCo(s,id,co,['room']);     // C = company
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'}); // extras → B
    s=execute(s,'owner',{type:'CHARGE',id,label:'Minibar',amount:20000,gst:'other',folio:'A'});
    let b=bk(s,id);
    assert.deepEqual(b.folios.map(f=>[f.id,f.payer.kind]),[['A','guest'],['B','udhaar'],['C','company']]);
    assert.ok(['A','B','C'].every(f=>totals(M.sfView(b,f)).total>0),'every folio has charges');
    s=payAll(s,id);
    const first=nextInv(s);
    s=execute(s,'owner',{type:'CHECKOUT',id});b=bk(s,id);
    assert.deepEqual(['C','B','A'].map(f=>n(folio(b,f).invoiceNo)),[n(first),n(first)+1,n(first)+2]);
    assert.deepEqual([folio(b,'C').invoiceNo,b.invoiceNo],[first,folio(b,'A').invoiceNo]);
    assert.equal(n(nextInv(s)),n(first)+3,'gap-free');
  });

  test(T+'four folios A guest, B guest, C company, D Udhaar: C, D, A, B (guest-payer folios in letter order)',()=>{
    let {s,id,co,ug}=stay();
    s=openGuest(s,id,'Brother (fictional)',[]); // B
    s=openCo(s,id,co,['room']);                  // C
    s=openUd(s,id,ug,['extras']);                // D
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'}); // → D
    s=execute(s,'owner',{type:'CHARGE',id,label:'Minibar',amount:20000,gst:'other',folio:'A'});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Minibar',amount:10000,gst:'other',folio:'B'});
    s=payAll(s,id);
    const first=nextInv(s);
    s=execute(s,'owner',{type:'CHECKOUT',id});
    const b=bk(s,id);
    assert.deepEqual(['C','D','A','B'].map(f=>n(folio(b,f).invoiceNo)),[0,1,2,3].map(i=>n(first)+i));
  });

  test(T+'a folio with no line at all still gets no invoice (SFQ-8: only a folio WITH lines is invoiced, also at Rs 0); Booking.invoiceNo falls back to the first number in invoice order',()=>{
    let {s,id,co,ug}=stay();
    s=openUd(s,id,ug,['extras']);  // B
    s=openCo(s,id,co,['room']);    // C
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});
    assert.equal(totals(M.sfView(bk(s,id),'A')).total,0,'folio A has nothing');
    s=payAll(s,id);
    const first=nextInv(s);
    s=execute(s,'owner',{type:'CHECKOUT',id});
    const b=bk(s,id);
    assert.equal(folio(b,'A').invoiceNo,undefined,'no invoice for a folio with no line');
    assert.deepEqual([folio(b,'C').invoiceNo,n(folio(b,'B').invoiceNo)],[first,n(first)+1]);
    assert.equal(b.invoiceNo,folio(b,'C').invoiceNo,'Booking.invoiceNo = the company invoice (A has none)');
    assert.equal(n(nextInv(s)),n(first)+2);
  });

  test(T+'retry: the same checkout key returns the same state (no number burnt or reordered); a second checkout is refused and changes nothing',()=>{
    let {s,id,co,ug}=stay();
    s=openUd(s,id,ug,['extras']);s=openCo(s,id,co,['room']);
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Minibar',amount:20000,gst:'other',folio:'A'});
    s=payAll(s,id);
    const first=nextInv(s);
    const once=execute(s,'owner',{type:'CHECKOUT',id,key:'checkout-retry'});
    const again=execute(once,'owner',{type:'CHECKOUT',id,key:'checkout-retry'});
    assert.deepEqual(again,once,'idempotent replay');
    const snap=JSON.stringify(once);
    assert.throws(()=>execute(once,'owner',{type:'CHECKOUT',id,key:'checkout-other'}),/not in house/);
    assert.equal(JSON.stringify(once),snap,'refusal leaves the state untouched');
    const b=bk(again,id);
    assert.deepEqual(['C','B','A'].map(f=>n(folio(b,f).invoiceNo)),[n(first),n(first)+1,n(first)+2]);
    assert.equal(n(nextInv(again)),n(first)+3,'gap-free after the retry');
  });

  test(T+'credit notes still refer to their own folio\'s invoice (guest folio A and company folio B), GSTR-1 notes and the folio views too',()=>{
    let {s,id,co}=stay();
    s=openCo(s,id,co,['room']);
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});
    s=payAll(s,id);
    s=execute(s,'owner',{type:'CHECKOUT',id});
    const invA=folio(bk(s,id),'A').invoiceNo,invB=folio(bk(s,id),'B').invoiceNo;
    assert.equal(n(invA),n(invB)+1);
    const night=bk(s,id).lines.find(l=>l.kind==='room').amount;
    s=execute(s,'manager',{type:'CREDIT_NOTE',id,folio:'B',amount:night,reason:'One night not used'});
    const aB=s.approvals.at(-1);assert.equal(aB.target,invB);assert.equal(aB.meta.folio,'B');
    s=execute(s,'owner',{type:'APPROVAL',id:aB.id,approve:true});
    s=execute(s,'manager',{type:'CREDIT_NOTE',id,folio:'A',amount:10000,reason:'Laundry late'});
    const aA=s.approvals.at(-1);assert.equal(aA.target,invA);assert.equal(aA.meta.folio,'A');
    s=execute(s,'owner',{type:'APPROVAL',id:aA.id,approve:true});
    const b=bk(s,id);
    const cnB=b.creditNotes.find(c=>c.folio==='B'),cnA=b.creditNotes.find(c=>c.folio==='A');
    assert.ok(cnA&&cnB);
    assert.deepEqual([M.sfView(b,'B').invoiceNo,M.sfView(b,'A').invoiceNo],[invB,invA],'the view the credit-note print reads (documents/folio.ts)');
    const notes=M.gstr1Documents(s,'2000-01-01','2099-12-31').notes.filter(x=>x.meta.booking===id);
    assert.deepEqual(Object.fromEntries(notes.map(x=>[x.no,x.against])),{[cnB.no]:invB,[cnA.no]:invA});
  });

  test(T+'single-folio stay unchanged: one invoice, the next number of the series, Booking.invoiceNo = it',()=>{
    let {s,id}=stay();
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'PAYMENT',id,amount:totals(bk(s,id)).balance,method:'UPI',reference:'UPI-1'});
    const first=nextInv(s);
    s=execute(s,'owner',{type:'CHECKOUT',id});
    const b=bk(s,id);
    assert.equal(b.folios,undefined);assert.equal(b.invoiceNo,first);assert.equal(n(nextInv(s)),n(first)+1);
  });
}
