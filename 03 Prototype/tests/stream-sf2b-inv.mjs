// SF2B-INV · Rs 0 tax invoice (owner 2 Dec 2026, SFQ-8), cancel and re-issue of one folio's invoice on a split stay (SFQ-11), "Issue invoice" visibility,
// own-folio invoice number on the refunds register and the service-lines report. Prototype twin of the server tests (SplitCheckoutPort / BillCorrectionService).
export async function register({test,M,assert}){
  const {seed,execute,totals}=M;
  const T='[SF2B-INV] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const n=x=>Number(String(x).match(/(\d+)$/)[1]);
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const folio=(b,id)=>b.folios.find(f=>f.id===id);
  const run=(s,uid,id,p={})=>M.runReport(s,uid,id,p,{all:true});
  /** In-house 3-night stay in room 105 with a company account; nothing posted yet. */
  function stay(){
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro Ltd (fictional)',gstin:'27AAPFU0939F1ZV',city:'Latur',creditLimit:5000000});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Rs0 Invoice Guest (fictional)',room:'105',arrival:s.date,departure:addDays(s.date,3),people:1});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    return {s,id,co};
  }
  const openCo=(s,id,co,routes)=>execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes,reason:'Company pays'});
  function payAll(s,id){
    for(const f of bk(s,id).folios.filter(f=>!f.removedAt)){
      const bal=totals(M.sfView(bk(s,id),f.id)).balance;
      if(bal>0)s=execute(s,'owner',{type:'PAYMENT',id,amount:bal,method:'UPI',reference:'UPI-'+f.id,folio:f.id});
    }
    return s;
  }
  const nextInv=s=>{const c=structuredClone(s);return M.fdmAllocate(c,'INV');};
  /** Company folio B (room) ends at Rs 0 through a full discount; folio A has laundry. */
  function zeroB(){
    let {s,id,co}=stay();
    s=openCo(s,id,co,['room']);
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});
    const net=totals(M.sfView(bk(s,id),'B')).net;
    s=execute(s,'owner',{type:'DISCOUNT',id,amount:net,reason:'Complimentary company stay',folio:'B'});
    return {s,id,co};
  }
  /** Both folios carry money; checked out and invoiced: company B first, guest A second. */
  function invoiced(){
    let {s,id,co}=stay();
    s=openCo(s,id,co,['room']);
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});
    s=payAll(s,id);
    s=execute(s,'owner',{type:'CHECKOUT',id});
    return {s,id,co};
  }

  test(T+'a folio that ends at Rs 0 (night + full discount) gets a tax invoice in DEC-294 order; lines print, total 0.00',()=>{
    let {s,id}=zeroB();
    const vB=M.sfView(bk(s,id),'B');
    assert.equal(totals(vB).total,0,'folio B nets to 0');assert.ok(vB.lines.length>=2,'night and discount lines are posted');
    s=payAll(s,id);
    const first=nextInv(s);
    s=execute(s,'owner',{type:'CHECKOUT',id});
    const b=bk(s,id);
    assert.equal(folio(b,'B').invoiceNo,first,'company folio B is numbered first, at Rs 0');
    assert.equal(n(folio(b,'A').invoiceNo),n(first)+1,'guest folio A next');
    const docs=M.sfInvoiceDocs(b);assert.deepEqual(docs.map(d=>d.folio),['A','B']);
    assert.equal(n(nextInv(s)),n(first)+2,'exactly two numbers used');
  });

  test(T+'the Rs 0 invoice is listed in the register and documents-issued report and adds nothing to GSTR-1 taxable value or tax',()=>{
    let {s,id}=zeroB();
    s=payAll(s,id);s=execute(s,'owner',{type:'CHECKOUT',id});
    const b=bk(s,id),noB=folio(b,'B').invoiceNo,noA=folio(b,'A').invoiceNo;
    const g=M.gstr1Documents(s,'2000-01-01','2099-12-31').docs.filter(d=>d.meta.booking===id);
    assert.deepEqual(g.map(d=>d.no).sort(),[noA,noB].sort(),'both documents are issued');
    const sum=d=>d.lines.reduce((a,l)=>a+l.taxable+l.cgst+l.sgst,0);
    assert.equal(sum(g.find(d=>d.no===noB)),0,'the Rs 0 document carries 0 taxable value and 0 tax');
    const t=structuredClone(s);bk(t,id).departure=t.date; // a stay invoice is dated its departure: bring it inside the report range
    const reg=run(t,'owner','rpt.tax.invoice-register',{from:'2026-10-01',to:t.date});
    assert.ok(reg.rows.some(r=>JSON.stringify(r.cells).includes(noB)),'the invoice register lists it');
    const di=run(t,'owner','rpt.tax.documents-issued',{from:'2026-10-01',to:t.date});
    assert.ok(JSON.stringify(di.rows).includes(noB.slice(-4)),'documents issued runs with the Rs 0 document in its range');
    const gs=M.gstr1Summary(s,'2000-01-01','2099-12-31');
    const only=structuredClone(s);folio(bk(only,id),'B').invoiceNo=undefined;
    const g2=M.gstr1Summary(only,'2000-01-01','2099-12-31');
    const tot=x=>x.rates.reduce((a,r)=>a+r.taxable+r.cgst+r.sgst,0);
    assert.equal(tot(gs),tot(g2),'GSTR-1 value and tax equal the same stay without the Rs 0 invoice');
  });

  test(T+'a folio with no line at all gets no invoice; retry burns no number; a second checkout is refused',()=>{
    let {s,id,co}=stay();
    s=openCo(s,id,co,['room']);
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'guest',name:'Empty Payer (fictional)'},routes:[]});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});
    s=payAll(s,id);
    const first=nextInv(s);
    const once=execute(s,'owner',{type:'CHECKOUT',id,key:'co-1'});
    const b=bk(once,id);
    assert.equal(folio(b,'C').invoiceNo,undefined,'folio C has no line: no invoice');
    assert.equal(folio(b,'B').invoiceNo,first);assert.equal(n(folio(b,'A').invoiceNo),n(first)+1);
    assert.deepEqual(M.sfFoliosToInvoice(b),[],'nothing left to issue');
    assert.deepEqual(execute(once,'owner',{type:'CHECKOUT',id,key:'co-1'}),once,'same key: same state');
    assert.throws(()=>execute(once,'owner',{type:'CHECKOUT',id}));
    assert.equal(n(nextInv(once)),n(first)+2);
  });

  test(T+'"Issue invoice" button rule (pure helper): shown while a folio with lines has no number; single-folio stays keep their rule',()=>{
    const {s,id}=invoiced();
    const b=bk(s,id);
    assert.equal(M.sfIssueInvoiceDue(b),false,'every folio has its number');
    const part=structuredClone(b);folio(part,'B').invoiceNo=undefined;
    assert.equal(M.sfIssueInvoiceDue(part),true,'after a partial issue B is still to issue');
    assert.deepEqual(M.sfFoliosToInvoice(part).map(f=>f.id),['B']);
    assert.equal(M.sfIssueInvoiceDue({...b,status:'In house'}),false,'only after check-out');
    const single={status:'Departed',lines:[],invoiceNo:undefined};
    assert.equal(M.sfIssueInvoiceDue(single),true);assert.equal(M.sfIssueInvoiceDue({...single,invoiceNo:'X/1'}),false);
  });

  test(T+'re-issue on folio B: A untouched, B old number superseded, new number next in series, credit note then targets the new invoice',()=>{
    let {s,id}=invoiced();
    const b0=bk(s,id),noA=folio(b0,'A').invoiceNo,noB=folio(b0,'B').invoiceNo;
    const bNet0=totals(M.sfView(b0,'B')).net,bNight=M.sfView(b0,'B').lines.find(l=>l.kind==='room'&&l.date===b0.arrival).amount;
    const aTot=totals(M.sfView(b0,'A')),aLines=JSON.stringify(M.sfView(b0,'A').lines),night=b0.arrival;
    const next=nextInv(s);
    s=execute(s,'reception',{type:'BILL_CORRECTION_REQUEST',booking:id,folio:'B',reason:'Night rent billed wrong (fictional)',changes:[{kind:'room-rate',night,newRate:150000}]});
    const a=s.approvals.at(-1),c=s.billCorrectionX.corrections.at(-1);
    assert.equal(a.kind,'bill-correction');assert.equal(a.target,noB);assert.equal(a.meta.folio,'B');assert.equal(c.folio,'B');assert.equal(c.oldInvoiceNo,noB);
    assert.throws(()=>execute(s,'manager',{type:'APPROVAL',id:a.id,approve:true}),/approved by an Owner/,'same approval rule as a single-folio correction');
    s=execute(s,'owner',{type:'APPROVAL',id:a.id,approve:true});
    const b=bk(s,id),r=s.billCorrectionX.corrections.at(-1);
    assert.equal(r.status,'Issued');assert.equal(r.newInvoiceNo,next,'new number is the next in the INV series');
    assert.equal(folio(b,'B').invoiceNo,next);assert.deepEqual(folio(b,'B').invoiceRevisions.map(v=>v.no),[noB]);
    assert.equal(folio(b,'A').invoiceNo,noA,'folio A keeps its number');
    assert.deepEqual(totals(M.sfView(b,'A')),aTot,'folio A amounts untouched');assert.equal(JSON.stringify(M.sfView(b,'A').lines),aLines);
    assert.ok(r.creditNoteNo);assert.equal(b.creditNotes.at(-1).folio,'B');
    assert.match(M.blcInvoiceNote(s,noB),/Superseded by/);assert.match(M.blcInvoiceNote(s,next),/Supersedes/);
    assert.equal(totals(M.sfView(b,'B')).net,bNet0-bNight+150000,'folio B: the one night at its corrected rate, the other nights as billed');
    assert.equal(r.settlement,'refund-due');
    assert.ok(M.accLiveVouchers(s,s.date).every(M.accBalanced),'every voucher balanced');
    // the stay total is still Σ folios
    assert.equal(totals(b).total,totals(M.sfView(b,'A')).total+totals(M.sfView(b,'B')).total);
    // GSTR-1: old B, new B and A are three documents
    const g=M.gstr1Documents(s,'2000-01-01','2099-12-31').docs.filter(d=>d.meta.booking===id).map(d=>d.no).sort();
    assert.deepEqual(g,[noA,noB,next].sort());
    // a credit note on B afterwards targets the new invoice
    s=execute(s,'owner',{type:'CREDIT_NOTE',id,folio:'B',amount:10000,reason:'Goodwill after correction (fictional)'});
    assert.equal(s.approvals.at(-1).target,next);
  });

  test(T+'a second correction of the same folio supersedes the first (revision chain); the other folio can be corrected independently',()=>{
    let {s,id}=invoiced();
    const noA=folio(bk(s,id),'A').invoiceNo,night=bk(s,id).arrival;
    const fix=(folioId,rate,reason)=>{s=execute(s,'accountant',{type:'BILL_CORRECTION_REQUEST',booking:id,folio:folioId,reason,changes:[{kind:'room-rate',night,newRate:rate}]});
      s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});};
    const noB=folio(bk(s,id),'B').invoiceNo;
    fix('B',150000,'First correction (fictional)');const b1=folio(bk(s,id),'B').invoiceNo;
    fix('B',160000,'Second correction (fictional)');
    const f=folio(bk(s,id),'B');
    assert.deepEqual(f.invoiceRevisions.map(v=>v.no),[noB,b1]);assert.equal(f.invoiceRevisions[1].supersedes,noB);
    assert.equal(folio(bk(s,id),'A').invoiceNo,noA);
  });

  test(T+'refusals: folio without an invoice, unknown folio, stay still in house; a pending correction on B does not block A',()=>{
    let {s,id}=invoiced();
    const night=bk(s,id).arrival;
    const noInv=structuredClone(s);folio(bk(noInv,id),'B').invoiceNo=undefined;
    const lnd=M.sfView(bk(s,id),'A').lines.find(l=>l.label==='Laundry').id;
    const req=(st,folioId)=>execute(st,'reception',{type:'BILL_CORRECTION_REQUEST',booking:id,...(folioId?{folio:folioId}:{}),reason:'Rent billed wrong (fictional)',changes:folioId==='A'?[{kind:'remove-line',lineId:lnd}]:[{kind:'room-rate',night,newRate:150000}]});
    assert.throws(()=>req(noInv,'B'),/Folio B has no tax invoice yet/);
    try{req(noInv,'B');}catch(e){assert.equal(e.details?.reason,'SF_FOLIO_NO_INVOICE');}
    assert.throws(()=>req(s,'D'),/no open folio D/);
    const s2=req(s,'B');
    assert.throws(()=>req(s2,'B'),/already pending/);
    assert.doesNotThrow(()=>req(s2,'A'),'A is not blocked by a pending correction on B');
    const live=structuredClone(s);bk(live,id).status='In house';
    assert.throws(()=>req(live,'B'));
  });

  test(T+'a Rs 0 invoice cannot be corrected: refused at the request (SF_NIL_INVOICE_CORRECTION), no approval left, invoice and series untouched',()=>{
    let {s,id}=zeroB();
    s=payAll(s,id);s=execute(s,'owner',{type:'CHECKOUT',id});
    const b=bk(s,id),noB=folio(b,'B').invoiceNo,nApr=s.approvals.length,nCor=(s.billCorrectionX?.corrections??[]).length,next=nextInv(s);
    let err;try{execute(s,'reception',{type:'BILL_CORRECTION_REQUEST',booking:id,folio:'B',reason:'Complimentary stay billed later (fictional)',changes:[{kind:'add-line',label:'Tea',amount:10000,gstCategory:'food',date:b.arrival}]});}catch(e){err=e;}
    assert.ok(err);assert.equal(err.details?.reason,'SF_NIL_INVOICE_CORRECTION');
    assert.match(err.message,/This bill is for Rs 0, so there is nothing to credit\. Raise a new charge or ask the Owner\./);
    assert.equal(s.approvals.length,nApr);assert.equal((s.billCorrectionX?.corrections??[]).length,nCor);
    assert.equal(folio(bk(s,id),'B').invoiceNo,noB);assert.equal(nextInv(s),next);
  });

  test(T+'re-issued folio B invoice keeps the company buyer and GSTIN (B2B); numeric folioSeq 2 names folio B',()=>{
    let {s,id}=invoiced();
    const night=bk(s,id).arrival;
    s=execute(s,'reception',{type:'BILL_CORRECTION_REQUEST',booking:id,folioSeq:2,reason:'Rent billed wrong (fictional)',changes:[{kind:'room-rate',night,newRate:150000}]});
    assert.equal(s.billCorrectionX.corrections.at(-1).folio,'B');
    s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    const newNo=folio(bk(s,id),'B').invoiceNo;
    const d=M.gstr1Documents(s,'2000-01-01','2099-12-31').docs.find(x=>x.no===newNo);
    assert.equal(d.supply,'B2B');assert.equal(d.meta.gstin,'27AAPFU0939F1ZV');assert.equal(d.meta.party,'Deccan Agro Ltd (fictional)');
    assert.throws(()=>execute(s,'reception',{type:'BILL_CORRECTION_REQUEST',booking:id,folioSeq:9,reason:'x (fictional)',changes:[]}),/no open folio 9/);
  });

  test(T+'correction balance on a company folio: cash refused (DEC-076), unknown folio refused, UPI accepted on that folio',()=>{
    let {s,id}=invoiced();
    const night=bk(s,id).arrival;
    s=execute(s,'reception',{type:'BILL_CORRECTION_REQUEST',booking:id,folio:'B',reason:'Tea forgotten (fictional)',changes:[{kind:'add-line',label:'Tea',amount:20000,gstCategory:'food',date:night}]});
    s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    const bal=totals(M.sfView(bk(s,id),'B')).balance;assert.ok(bal>0);
    const pay=(extra)=>execute(s,'owner',{type:'PAYMENT',id,amount:bal,reference:'REF-1',...extra});
    let e1;try{pay({folio:'B',method:'Cash'});}catch(e){e1=e;}
    assert.equal(e1?.details?.reason,'SF_COMPANY_FOLIO');
    let e2;try{pay({folio:'Z',method:'UPI'});}catch(e){e2=e;}
    assert.equal(e2?.details?.reason,'SF_FOLIO_UNKNOWN');
    const t=pay({folio:'B',method:'UPI'});
    assert.equal(totals(M.sfView(bk(t,id),'B')).balance,0);
  });

  test(T+'service-lines report and refunds register show the invoice number of the folio the row belongs to',()=>{
    let {s,id,co}=stay();
    s=openCo(s,id,co,['room']);
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});            // extras -> A
    s=execute(s,'owner',{type:'CHARGE',id,label:'Minibar (fictional)',amount:20000,gst:'other',folio:'B'}); // explicit B
    s=payAll(s,id);s=execute(s,'owner',{type:'CHECKOUT',id});
    const b=bk(s,id),noA=folio(b,'A').invoiceNo,noB=folio(b,'B').invoiceNo;
    assert.notEqual(noA,noB);
    const sl=run(s,'owner','rpt.guests.service-lines',{from:b.arrival,to:s.date});
    const rowOf=label=>sl.rows.find(r=>r.kind==='row'&&r.cells.item===label);
    assert.equal(rowOf('Laundry').cells.billRef,noA);
    assert.equal(rowOf('Minibar (fictional)').cells.billRef,noB,'a folio B line shows B\'s number, not A\'s');
    // a refund receipt on folio B (fixture receipt: the report only reads it)
    const t=structuredClone(s),tb=bk(t,id);
    tb.receipts.push({id:'RCPT-SF2B-1',amount:1000,method:'UPI',date:t.date,kind:'refund',reference:'Refund fixture (fictional)',actor:'owner',folio:'B'});
    tb.receipts.push({id:'RCPT-SF2B-2',amount:1000,method:'UPI',date:t.date,kind:'refund',reference:'Refund fixture (fictional)',actor:'owner',folio:'A'});
    const rf=run(t,'owner','rpt.money.refunds',{from:t.date,to:t.date}).rows.filter(r=>r.kind==='row');
    assert.equal(rf.find(r=>r.cells.refundNo==='RCPT-SF2B-1').cells.billNo,noB);
    assert.equal(rf.find(r=>r.cells.refundNo==='RCPT-SF2B-2').cells.billNo,noA);
  });

  test(T+'bill-corrections report shows the folio letter on a split stay; single-folio stays are unchanged',()=>{
    let {s,id}=invoiced();
    const night=bk(s,id).arrival;
    s=execute(s,'reception',{type:'BILL_CORRECTION_REQUEST',booking:id,folio:'B',reason:'Rent billed wrong (fictional)',changes:[{kind:'room-rate',night,newRate:150000}]});
    s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    const rep=run(s,'owner','rpt.tax.bill-corrections',{from:'2026-10-01',to:s.date}).rows.filter(r=>r.kind==='row');
    assert.ok(rep.some(r=>/ · folio B$/.test(r.cells.room)));
  });

  // Merge rule (SFQ-8 with SFQ-5): a charge moved away to another folio is not a supply of the folio it left.
  test(T+'a folio emptied by moves gets no invoice and burns no number; a plain reversal (not a move) keeps the nil invoice',()=>{
    let {s,id}=stay();
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'guest',name:'Brother (fictional)'},routes:[],reason:'Brother pays what is moved'});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});
    const lau=bk(s,id).lines.find(l=>l.label==='Laundry'&&!l.reversalOf);
    s=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:lau.id,toFolio:'B',reason:'Brother asked to pay his laundry'});
    // contrast first: folio B holds the live moved-in line; a plain reversal (no movedTo) of it still counts as a line, so B keeps its nil invoice
    const nw=bk(s,id).lines.find(l=>l.movedFrom===lau.id);
    const plain=structuredClone(s);
    bk(plain,id).lines.push({...nw,id:'L-plain-rev',reversalOf:nw.id,movedFrom:undefined,movedTo:undefined,amount:-nw.amount,tax:-(nw.tax??0)});
    assert.equal(M.sfFolioHasLines(bk(plain,id),'B'),true,'night-less folio with a charge and a plain reversal has lines');
    assert.deepEqual(M.sfFoliosToInvoice(bk(plain,id)).map(f=>f.id).sort(),['A','B'],'the nil invoice of B is still due');
    // the move back empties B: its original is moved away, its reversal is the move reversal
    s=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:nw.id,toFolio:'A',reason:'Moved back after a mistake'});
    assert.equal(M.sfFolioHasLines(bk(s,id),'B'),false,'a folio emptied by moves has no live line');
    assert.equal(M.sfFolioHasLines(bk(s,id),'A'),true);
    s=payAll(s,id);
    const first=nextInv(s);
    s=execute(s,'owner',{type:'CHECKOUT',id});
    const b=bk(s,id);
    assert.equal(folio(b,'B').invoiceNo,undefined,'folio B gets no invoice');
    assert.equal(folio(b,'A').invoiceNo,first,'folio A is invoiced');
    assert.deepEqual(M.sfFoliosToInvoice(b),[],'nothing left to issue');
    assert.equal(n(nextInv(s)),n(first)+1,'exactly one number used');
  });

  test(T+'pickup-pace basis names the two sources of last year',()=>{
    assert.match(M.reportDef('rpt.revenue.pickup-pace').dateBasis,/Last-year rooms come from the stored snapshot[^.]*last-year revenue always comes from the bookings, INCLUDING GST/);
  });
}
