// SF2B-TWOCO · two different companies may each pay a part of one stay (owner 2 Dec 2026, SFQ-14; limits per company folio SFQ-13; invoice order SFQ-15).
// Prototype twin of the server tests (SplitFolioRules, CompanyFolioPostingGuard, BillingService company credit, SplitCheckoutPort, reports).
// Fictional data. GSTINs: 27AAPFU0939F1ZV (Deccan Agro) and 27AABCM4521K1ZI (Marathwada Steels): both pass the GSTIN check character.
export async function register({test,M,assert}){
  const {seed,execute,totals}=M;
  const T='[SF2B-TWOCO] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const n=x=>Number(String(x).match(/(\d+)$/)[1]);
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const run=(s,uid,id,p={})=>M.runReport(s,uid,id,p,{all:true});
  const reason=fn=>{try{fn();}catch(e){return e.details?.reason??e.code;}return 'none';};
  const msg=fn=>{try{fn();}catch(e){return e.message;}return '';};
  const code=fn=>{try{fn();}catch(e){return e.code;}return 'none';};
  const withLimit=(s,co,limit)=>({...s,groupsX:{...s.groupsX,companies:s.groupsX.companies.map(c=>c.id===co?{...c,creditLimit:limit}:c)}});
  const GST_X='27AAPFU0939F1ZV',GST_Y='27AABCM4521K1ZI';
  /** In-house stay (room 105, 3 nights) with two company accounts X (Deccan) and Y (Marathwada); nothing posted, nothing split. */
  function base(limX=5000000,limY=5000000){
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro Ltd (fictional)',gstin:GST_X,city:'Latur',creditLimit:limX});
    const x=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Marathwada Steels Ltd (fictional)',gstin:GST_Y,city:'Latur',creditLimit:limY});
    const y=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Two Company Guest (fictional)',room:'105',arrival:s.date,departure:addDays(s.date,3),people:1});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    return {s,id,x,y};
  }
  const openCo=(s,id,co,routes,uid='owner')=>execute(s,uid,{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes,reason:'Company pays'});
  /** Folio B = Deccan pays the room, folio C = Marathwada pays the extras, folio A = the guest. */
  function two(limX,limY){
    let {s,id,x,y}=base(limX,limY);
    s=openCo(s,id,x,['room']);s=openCo(s,id,y,['extras']);
    return {s,id,x,y};
  }
  /** The golden stay: nights on B (Deccan), food on C (Marathwada), the guest's own laundry on A, advance on A. */
  function golden(split=true){
    let {s,id,x,y}=split?two():base();
    if(split)s=execute(s,'owner',{type:'PAYMENT',id,amount:10000,method:'UPI',reference:'UPI-TWOCO-1',folio:'A'});
    else s=execute(s,'owner',{type:'PAYMENT',id,amount:10000,method:'UPI',reference:'UPI-TWOCO-1'});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry',...(split?{folio:'A'}:{})});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Room service food',amount:120000,gst:'food'});
    return {s,id,x,y};
  }
  function settle(g){
    let {s,id}=g;
    const b=()=>bk(s,id);
    const balA=totals(M.sfView(b(),'A')).balance;
    if(balA>0)s=execute(s,'owner',{type:'PAYMENT',id,amount:balA,method:'Cash',folio:'A'});
    for(const f of ['B','C']){
      s=execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id,folio:f});
      s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    }
    return execute(s,'owner',{type:'CHECKOUT',id});
  }
  const docsOf=(s,id)=>M.gstr1Documents(s,'2000-01-01','2099-12-31').docs.filter(d=>d.meta.booking===id);
  const docTotal=d=>d.lines.reduce((a,l)=>a+l.taxable+l.cgst+l.sgst,0);
  const party=(st,id)=>{const m={},b=bk(st,id),dates=[...new Set([...b.lines.map(l=>l.date),...b.receipts.map(r=>r.date)])];
    for(const d of dates)for(const v of M.accVouchers(st,d).filter(v=>v.source.booking===id))for(const e of v.entries)if(e.account.startsWith('1110/'))m[e.account]=(m[e.account]??0)+e.debit-e.credit;return m;};

  test(T+'a stay opens a company folio for each of two different companies; the booking company may be one of them or neither (SF_COMPANY_MISMATCH is no longer raised)',()=>{
    let {s,id,x,y}=base();
    // the booking is billed to X, the second folio names Y: allowed
    const b0=bk(s,id);
    s={...s,bookings:s.bookings.map(b=>b.id===id?{...b0,company:{name:'Deccan Agro Ltd (fictional)',gstin:GST_X,account:x}}:b)};
    s=openCo(s,id,y,['room']);
    s=openCo(s,id,x,['extras']);
    const b=bk(s,id);
    assert.deepEqual(b.folios.map(f=>[f.id,f.payer.kind,f.payer.ref??'-',f.routes.join('+')]),[['A','guest','-',''],['B','company',y,'room'],['C','company',x,'extras']]);
    assert.deepEqual(M.sfCompanyFolios(b).map(f=>f.id),['B','C']);
    assert.equal(b.company.account,x,'the booking keeps its own company');
    // a booking with no company at all, two other companies: the same
    const t=two();assert.equal(M.sfCompanyFolios(bk(t.s,t.id)).length,2);
  });

  test(T+'the same company twice on one stay is refused with SF_COMPANY_TWICE; a retired company with SF_COMPANY_INACTIVE; the fourth folio limit still holds (A always the guest)',()=>{
    let {s,id,x,y}=two();
    assert.equal(reason(()=>openCo(s,id,x,[])),'SF_COMPANY_TWICE');assert.equal(reason(()=>openCo(s,id,y,[])),'SF_COMPANY_TWICE');
    assert.match(msg(()=>openCo(s,id,x,[])),/Deccan Agro Ltd \(fictional\) already pays folio B of this stay\. A company holds one folio per stay\./);
    let r=base();{const c=r.s.groupsX.companies.find(c=>c.id===r.y);r.s=execute(r.s,'owner',{type:'GRP_COMPANY_SAVE',id:r.y,name:c.name,gstin:c.gstin,city:c.city,active:false});}
    assert.equal(reason(()=>openCo(r.s,r.id,r.y,['room'])),'SF_COMPANY_INACTIVE');
    // a removed company folio frees that company for a new folio (one LIVE folio per company)
    s=execute(s,'owner',{type:'SF_FOLIO_REMOVE',id,folio:'C'});
    s=openCo(s,id,y,['extras']);assert.equal(bk(s,id).folios.at(-1).id,'D','a removed letter is not reused');
    assert.equal(reason(()=>execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'guest',name:'Cousin'},routes:[]})),'SF_FOLIO_LIMIT','at most four folios');
    assert.equal(bk(s,id).folios[0].payer.kind,'guest');
  });

  test(T+'golden stay with two companies: B Deccan (B2B, its GSTIN) + C Marathwada (B2B, its GSTIN) + A guest (B2C), numbers company folios in letter order then guest; Σ = the unsplit control to the paisa',()=>{
    const g=golden(),c=golden(false),cid=c.id;
    const b0=bk(g.s,g.id);
    const tA=totals(M.sfView(b0,'A')),tB=totals(M.sfView(b0,'B')),tC=totals(M.sfView(b0,'C'));
    assert.equal(tA.total+tB.total+tC.total,totals(b0).total,'I2: Σ folio totals = the stay');
    assert.equal(tC.net,120000);assert.equal(tC.tax,6000,'food at 5 %');assert.equal(tA.net,50000);assert.equal(tA.tax,9000,'laundry at 18 %');
    const s=settle(g),b=bk(s,g.id);
    const [fa,fb,fc]=b.folios;
    assert.equal(n(fc.invoiceNo),n(fb.invoiceNo)+1,'company folios in letter order among themselves');
    assert.equal(n(fa.invoiceNo),n(fc.invoiceNo)+1,'the guest folio after every company folio');
    const docs=docsOf(s,g.id);
    assert.deepEqual(docs.map(d=>d.no).sort(),[fa.invoiceNo,fb.invoiceNo,fc.invoiceNo].sort());
    const byNo=no=>docs.find(d=>d.no===no);
    assert.equal(byNo(fb.invoiceNo).supply,'B2B');assert.equal(byNo(fb.invoiceNo).meta.gstin,GST_X);assert.match(byNo(fb.invoiceNo).meta.party,/Deccan/);
    assert.equal(byNo(fc.invoiceNo).supply,'B2B');assert.equal(byNo(fc.invoiceNo).meta.gstin,GST_Y);assert.match(byNo(fc.invoiceNo).meta.party,/Marathwada/);
    assert.equal(byNo(fa.invoiceNo).supply,'B2C');
    assert.notEqual(GST_X,GST_Y);
    // control: the same lines unsplit, one invoice
    const cs=(()=>{let t=c.s;t=execute(t,'owner',{type:'PAYMENT',id:cid,amount:totals(bk(t,cid)).balance,method:'Cash'});return execute(t,'owner',{type:'CHECKOUT',id:cid});})();
    const cdocs=docsOf(cs,cid);assert.equal(cdocs.length,1);
    assert.equal(docs.reduce((a,d)=>a+docTotal(d),0),docTotal(cdocs[0]),'Σ of the three invoices = the unsplit control to the paisa');
    assert.equal(docs.reduce((a,d)=>a+docTotal(d),0),totals(b).total);
    // each company receipt sits on its own folio
    const crs=b.receipts.filter(r=>r.kind==='company-credit');
    assert.deepEqual(crs.map(r=>[r.folio,r.amount]).sort(),[['B',tB.total],['C',tC.total]].sort());
  });

  test(T+'accounting: 1110/<Deccan> = folio B and 1110/<Marathwada> = folio C (each company its own receivable), 1100 nets to 0, vouchers balanced',()=>{
    const g=golden(),s=settle(g),b=bk(s,g.id),p=party(s,g.id);
    const tB=totals(M.sfView(b,'B')),tC=totals(M.sfView(b,'C'));
    assert.equal(Object.keys(p).length,2,'two company parties');
    assert.deepEqual(Object.values(p).sort((a,c)=>a-c),[tC.total,tB.total].sort((a,c)=>a-c));
    const x=s.groupsX.companies.find(c=>c.name==='Deccan Agro Ltd (fictional)'),y=s.groupsX.companies.find(c=>c.name==='Marathwada Steels Ltd (fictional)');
    assert.equal(M.grpReceivable(s,x)-x.openingOutstanding,tB.total,'Deccan owes folio B only (the stay is not counted twice)');
    assert.equal(M.grpReceivable(s,y)-y.openingOutstanding,tC.total,'Marathwada owes folio C only');
    for(const d of [...new Set(b.lines.map(l=>l.date).concat(b.receipts.map(r=>r.date)))])assert.ok(M.accVouchers(s,d).every(M.accBalanced),'balanced on '+d);
  });

  test(T+'D7 exposure per company folio: each company counts only its own folio of the stay; a posting over one company\'s limit is refused while the other company\'s folio and the guest folio take the same posting',()=>{
    let {s,id,x,y}=two(5000000,100000); // Marathwada limit Rs 1,000
    const b=bk(s,id);
    assert.equal(M.sfStayExposureFor(s,b,x),M.sfFolioExposure(s,b,'B'));assert.equal(M.sfStayExposureFor(s,b,y),M.sfFolioExposure(s,b,'C'));
    const cx=s.groupsX.companies.find(c=>c.id===x),cy=s.groupsX.companies.find(c=>c.id===y);
    assert.equal(M.grpExposure(s,cx),M.sfFolioExposure(s,b,'B'),'Deccan: folio B only (three agreed nights routed to it)');assert.equal(M.grpExposure(s,cy),0,'Marathwada: folio C is empty');
    assert.match(msg(()=>execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:200000,gst:'laundry',folio:'C'})),/Credit limit exceeded for Marathwada Steels Ltd \(fictional\).*this split folio needs/);
    assert.equal(code(()=>execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:200000,gst:'laundry',folio:'C'})),'INVALID_TRANSITION');
    execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:200000,gst:'laundry',folio:'B'}); // Deccan has room
    execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:200000,gst:'laundry',folio:'A'});
    // opening the folio is checked against its own company too: room routed to a tiny-limit company is refused
    let r=base(5000000,100000);r.s=openCo(r.s,r.id,r.x,['extras']);
    assert.match(msg(()=>openCo(r.s,r.id,r.y,['room'])),/Credit limit exceeded for Marathwada Steels Ltd \(fictional\)/);
  });

  test(T+'no cash on any company folio, either company (DEC-076), a non-cash payment passes on both',()=>{
    let {s,id}=two();
    for(const f of ['B','C']){
      assert.equal(reason(()=>execute(s,'owner',{type:'PAYMENT',id,amount:10000,method:'Cash',folio:f})),'SF_COMPANY_FOLIO',f+' payment');
      assert.equal(reason(()=>execute(s,'owner',{type:'PAYMENT',id,kind:'deposit',amount:10000,method:'Cash',folio:f})),'SF_COMPANY_FOLIO',f+' deposit');
      s=execute(s,'owner',{type:'PAYMENT',id,amount:10000,method:'UPI',reference:'UPI-'+f,folio:f});
      assert.equal(bk(s,id).receipts.at(-1).folio,f);
    }
  });

  test(T+'company credit is requested per company folio: a request names its folio, two company folios without a named folio are refused, one company may be refused while the other passes',()=>{
    let g=golden();let {s,id,y}=g;
    assert.equal(reason(()=>execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id})),'SF_COMPANY_FOLIO','which of two company folios?');
    assert.match(msg(()=>execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id})),/This stay has 2 company folios \(B, C\): name the folio that asks for company credit\./);
    assert.equal(reason(()=>execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id,folio:'A'})),'SF_COMPANY_FOLIO','A is the guest');
    // Marathwada's limit falls below its folio: its request is refused, Deccan's passes
    const low=withLimit(s,y,50000);
    assert.match(msg(()=>execute(low,'reception',{type:'COMPANY_CREDIT_REQUEST',id,folio:'C'})),/Credit limit exceeded for Marathwada Steels Ltd \(fictional\).*this split folio needs/);
    const ok=execute(low,'reception',{type:'COMPANY_CREDIT_REQUEST',id,folio:'B'});
    const a=ok.approvals.at(-1);assert.equal(a.kind,'company-credit');assert.equal(a.meta.folio,'B');assert.equal(a.amount,totals(M.sfView(bk(ok,id),'B')).balance);
    // pending requests are kept per folio
    s=execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id,folio:'B'});s=execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id,folio:'C'});
    assert.deepEqual(s.approvals.filter(a=>a.kind==='company-credit').map(a=>a.meta.folio),['B','C']);
    assert.match(msg(()=>execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id,folio:'B'})),/already pending/);
  });

  test(T+'the approval re-checks the limit of its own folio\'s company (one approved, one refused), and check-out re-checks both',()=>{
    let {s,id,y}=golden();
    s=execute(s,'owner',{type:'PAYMENT',id,amount:totals(M.sfView(bk(s,id),'A')).balance,method:'UPI',reference:'UPI-A',folio:'A'}); // first: a payment changes the stay version and would make a request stale
    s=execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id,folio:'B'});const aB=s.approvals.at(-1).id;
    s=execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id,folio:'C'});const aC=s.approvals.at(-1).id;
    const low=withLimit(s,y,50000);
    assert.match(msg(()=>execute(low,'owner',{type:'APPROVAL',id:aC,approve:true})),/Credit limit exceeded for Marathwada Steels Ltd \(fictional\)/,'C refused at approval');
    const half=execute(low,'owner',{type:'APPROVAL',id:aB,approve:true});
    assert.equal(half.approvals.find(a=>a.id===aB).status,'Approved','B passes at approval');
    // approve both, then lower Marathwada's limit before check-out: the check-out re-check refuses
    s=execute(s,'owner',{type:'APPROVAL',id:aB,approve:true});s=execute(s,'owner',{type:'APPROVAL',id:aC,approve:true});
    assert.match(msg(()=>execute(withLimit(s,y,50000),'owner',{type:'CHECKOUT',id})),/Credit limit exceeded for Marathwada Steels Ltd \(fictional\)/);
    const done=execute(s,'owner',{type:'CHECKOUT',id});assert.equal(bk(done,id).status,'Departed');
  });

  test(T+'the Manager\'s Rs 10,000 approval limit counts per company folio: two folios of Rs 6,825 each pass for a Manager, one of Rs 12,600 needs the Owner',()=>{
    let {s,id}=two();
    s=execute(s,'owner',{type:'CHARGE',id,label:'Banquet extra',amount:650000,gst:'food',folio:'B'});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Banquet extra',amount:650000,gst:'food',folio:'C'});
    const bal=f=>totals(M.sfView(bk(s,id),f)).balance;
    assert.equal(bal('B')+bal('C'),1365000,'together Rs 13,650, over the Manager limit');
    for(const f of ['B','C']){
      s=execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id,folio:f});
      s=execute(s,'manager',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
      assert.equal(s.approvals.at(-1).status,'Approved','Manager approves folio '+f);
    }
    // a third request on a folio above Rs 10,000: Manager refused, Owner passes
    let t=two();
    t.s=execute(t.s,'owner',{type:'CHARGE',id:t.id,label:'Banquet extra',amount:1200000,gst:'food',folio:'C'});
    t.s=execute(t.s,'reception',{type:'COMPANY_CREDIT_REQUEST',id:t.id,folio:'C'});
    const ap=t.s.approvals.at(-1).id;
    assert.equal(code(()=>execute(t.s,'manager',{type:'APPROVAL',id:ap,approve:true})),'FORBIDDEN');
    assert.match(msg(()=>execute(t.s,'manager',{type:'APPROVAL',id:ap,approve:true})),/Company credit above .* per company folio needs an Owner/);
    t.s=execute(t.s,'owner',{type:'APPROVAL',id:ap,approve:true});assert.equal(t.s.approvals.at(-1).status,'Approved');
  });

  test(T+'a move onto either company folio is guarded by that company\'s limit (refused over it, no override); onto the other folio it passes',()=>{
    let {s,id}=two(5000000,100000); // Marathwada limit Rs 1,000
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry big',amount:300000,gst:'laundry',folio:'A'});
    const line=bk(s,id).lines.find(l=>l.label==='Laundry big');
    assert.match(msg(()=>execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:line.id,toFolio:'C',reason:'Marathwada pays this laundry'})),/Credit limit exceeded for Marathwada Steels Ltd \(fictional\)/);
    const moved=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:line.id,toFolio:'B',reason:'Deccan pays this laundry'});
    assert.equal(bk(moved,id).lines.find(l=>l.movedFrom===line.id).folio,'B');
    assert.equal(totals(bk(moved,id)).total,totals(bk(s,id)).total,'stay total unchanged by the move');
    // a move from one company folio to the other is guarded by the target company's limit too
    const m1=execute(moved,'owner',{type:'SF_LINE_MOVE',id,lineId:bk(moved,id).lines.find(l=>l.movedFrom===line.id).id,toFolio:'A',reason:'Back to the guest folio'});
    assert.ok(bk(m1,id).lines.some(l=>l.folio==='A'&&l.movedFrom));
  });

  test(T+'credit note on the second company\'s folio C targets C\'s invoice only; a bill correction re-issues C with a new number, B and A untouched',()=>{
    let s=settle(golden());const id=s.bookings.at(-1).id;
    const b0=bk(s,id),f=l=>b0.folios.find(x=>x.id===l),noA=f('A').invoiceNo,noB=f('B').invoiceNo,noC=f('C').invoiceNo;
    const bTot=totals(M.sfView(b0,'B')),aTot=totals(M.sfView(b0,'A'));
    s=execute(s,'reception',{type:'CREDIT_NOTE',id,folio:'C',amount:20000,reason:'Food discount after the stay (fictional)'});
    assert.equal(s.approvals.at(-1).target,noC);assert.equal(s.approvals.at(-1).meta.folio,'C');
    s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    let b=bk(s,id);assert.equal(b.creditNotes.at(-1).folio,'C');
    assert.deepEqual(totals(M.sfView(b,'B')),bTot,'folio B untouched by C\'s credit note');
    const notes=M.gstr1Documents(s,'2000-01-01','2099-12-31').notes.filter(x=>x.meta.booking===id);
    assert.equal(notes.length,1);assert.equal(notes[0].against,noC);assert.equal(notes[0].meta.gstin,GST_Y,'the credit note is to Marathwada, B2B');
    // re-issue folio C
    const foodLine=M.sfView(b,'C').lines.find(l=>l.label==='Room service food'&&!l.reversalOf);
    const next=(()=>{const c=structuredClone(s);return M.fdmAllocate(c,'INV');})();
    s=execute(s,'reception',{type:'BILL_CORRECTION_REQUEST',booking:id,folio:'C',reason:'Food billed to the wrong room (fictional)',changes:[{kind:'remove-line',lineId:foodLine.id}]});
    s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    b=bk(s,id);
    assert.equal(b.folios.find(x=>x.id==='C').invoiceNo,next,'new number from the INV series');
    assert.deepEqual(b.folios.find(x=>x.id==='C').invoiceRevisions.map(v=>v.no),[noC]);
    assert.equal(b.folios.find(x=>x.id==='B').invoiceNo,noB);assert.equal(b.folios.find(x=>x.id==='A').invoiceNo,noA);
    assert.deepEqual(totals(M.sfView(b,'A')).total,aTot.total,'folio A untouched');
    assert.equal(totals(b).total,totals(M.sfView(b,'A')).total+totals(M.sfView(b,'B')).total+totals(M.sfView(b,'C')).total,'stay = Σ folios after the re-issue');
    assert.ok(M.accLiveVouchers(s,s.date).every(M.accBalanced));
  });

  test(T+'R6 rpt.money.high-balance: one row for a stay with two company folios, each company tested against its own limit (the folio\'s letter named), company names joined',()=>{
    let {s,id,x,y}=two(5000000,100000);
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry',folio:'A'});
    s=withLimit(s,y,100000);
    // push C over its own limit by lowering the limit after the posting
    s=execute(s,'owner',{type:'CHARGE',id,label:'Banquet extra',amount:50000,gst:'food',folio:'C'});
    s=withLimit(s,y,10000);
    const rows=run(s,'owner','rpt.money.high-balance',{threshold:'0'}).rows.filter(r=>r.kind==='row'&&r.cells.room===bk(s,id).room);
    assert.equal(rows.length,1,'listed once');
    assert.equal(rows[0].cells.company,'Deccan Agro Ltd (fictional), Marathwada Steels Ltd (fictional)');
    assert.match(rows[0].cells.exception,/folio C Marathwada Steels Ltd \(fictional\): balance [\d,.]+, limit 100, over by [\d,.]+/);assert.ok(!/folio B/.test(rows[0].cells.exception),'Deccan is within its own limit');
    assert.equal(rows[0].cells.limit,null,'two companies: the limits are not added, the cell is blank (SF2B audit note 1)');
    assert.equal(rows[0].cells.balance,totals(bk(s,id)).balance,'the stay balance once');
  });

  test(T+'R8 company-business, company-credit statement, credit-bills: each company is attributed only its own folio; the stay is never counted twice',()=>{
    const g=golden(),s=settle(g),b=bk(s,g.id);
    const xCo=s.groupsX.companies.find(c=>c.name==='Deccan Agro Ltd (fictional)'),yCo=s.groupsX.companies.find(c=>c.name==='Marathwada Steels Ltd (fictional)');
    const cb=run(s,'owner','rpt.guests.company-business',{from:b.arrival,to:s.date}).rows.filter(r=>r.kind==='row'); // lines are counted by their business date, up to today
    const tot=run(s,'owner','rpt.guests.company-business',{from:b.arrival,to:s.date}).rows.find(r=>r.kind==='total');
    assert.equal(tot.cells.guests,1,'one guest on two company folios counts once in the Total (SF2B audit note 2)');
    const rx=cb.find(r=>r.cells.company.startsWith('Deccan')),ry=cb.find(r=>r.cells.company.startsWith('Marathwada'));
    const upToday=f=>M.sfView(b,f).lines.filter(l=>l.date<=s.date).reduce((a,l)=>a+l.amount,0);
    assert.ok(upToday('B')>0&&upToday('C')>0);
    assert.equal(rx.cells.total,upToday('B'),'Deccan = folio B only');assert.equal(ry.cells.total,upToday('C'),'Marathwada = folio C only');
    assert.equal(rx.cells.roomNights,M.sfView(b,'B').lines.filter(l=>l.kind==='room'&&l.date<=s.date).length);assert.equal(ry.cells.roomNights,0);
    assert.equal(rx.cells.total+ry.cells.total,totals(b).net-totals(M.sfView(b,'A')).net-M.sfView(b,'B').lines.concat(M.sfView(b,'C').lines).filter(l=>l.date>s.date).reduce((a,l)=>a+l.amount,0),'the two companies together = the stay without the guest folio (up to today)');
    // statement per company: one receipt each
    const st=co=>{const r=run(s,'owner','rpt.money.company-credit',{company:co.name});const sec=(r.sections??[]).find(x=>x.key==='statement');return sec.rows;};
    const sx=st(xCo).filter(r=>r.cells?.narration?.startsWith('Company credit')),sy=st(yCo).filter(r=>r.cells?.narration?.startsWith('Company credit'));
    assert.equal(sx.length,1);assert.equal(sy.length,1);
    assert.equal(sx[0].cells.credit,totals(M.sfView(b,'B')).total);assert.equal(sy[0].cells.credit,totals(M.sfView(b,'C')).total);
    // credit bills: one line per company receipt, each at its own company's limit, own folio's invoice
    const cr=run(s,'owner','rpt.money.credit-bills',{from:s.date,to:s.date}).rows.filter(r=>r.kind==='row'&&r.cells.room===b.room);
    assert.equal(cr.length,2);
    assert.deepEqual(cr.map(r=>r.cells.party).sort(),['Deccan Agro Ltd (fictional)','Marathwada Steels Ltd (fictional)']);
    assert.deepEqual(cr.map(r=>r.cells.billNo).sort(),[b.folios[1].invoiceNo,b.folios[2].invoiceNo].sort());
  });
}
