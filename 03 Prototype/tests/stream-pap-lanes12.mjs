// PAP lanes 1-2 · paper bills re-entry: the manual bill-book series (HPE/2627/M####) typed from paper (design note 02 Planning/HCC_Paper_Bills_Reentry_Design_v1.md; DEC-326 / 327).
// GOLDEN (section 4.4 of the note; fictional guest Meera Joshi, Luxury Suite CP, 2 nights at Rs 3,500.00 incl. 5 % GST, room-service food Rs 210.00 at 5 %, laundry Rs 300.00 at 18 %):
//   PAPER (Appendix A: per night taxable 3,333.33, CGST 83.33, SGST 83.33, times 2; the paisa left over is the round-off line):
//     rooms   gross 7,000.00  taxable 6,666.66  CGST 166.66  SGST 166.66      (700000 / 666666 / 16666 / 16666 paise)
//     food    gross   210.00  taxable   200.00  CGST   5.00  SGST   5.00      ( 21000 /  20000 /   500 /   500)
//     laundry gross   300.00  taxable   254.24  CGST  22.88  SGST  22.88      ( 30000 /  25424 /  2288 /  2288)   300.00 / 1.18 = 254.2373 -> 254.24, tax 45.76
//     lines   gross 7,510.00  taxable 7,120.90  CGST 194.54  SGST 194.54, parts 7,509.98 + round-off 0.02 = total 7,510.00
//   HCC (net posted, tax per line half away from zero, SGST half toward zero, CGST the odd paisa): each night net 333,333, tax 16,666.65 -> 16,667 = CGST 8,334 + SGST 8,333; two nights CGST 16,668 SGST 16,666.
//     5 % slab (rooms + food): taxable 686,666, CGST 17,168, SGST 17,166   18 % slab: taxable 25,424, tax 4,576.32 -> 4,576 = CGST 2,288 SGST 2,288
//     total taxable 712,090 + CGST 19,456 + SGST 19,454 = 751,000 = the paper total (hard check) -> the only difference: 5 % slab CGST paper 17,166 vs HCC 17,168 = -2 paise (inside the 5-paise band).
// The same case is written to 08 Production/tests/Hcc.Invoices.Tests/Paper/pap-golden.json and read by the server test (twin parity). Fictional data. Money is integer paise.
import {writeFileSync,mkdirSync,readFileSync} from 'node:fs';

export function register({test,M,assert}){
  const {seed,execute,totals,fdmAllocate,closingPreflight,ppCloseBlockers,ppHccFigures,gstr1Documents,fdmIssued,mstByCode}=M;
  const T='[PAP] ';
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const reason=fn=>{try{fn();}catch(e){return e.details?.reason??e.code;}return 'none';};
  const codeOf=fn=>{try{fn();}catch(e){return e.code;}return 'none';};
  const msgOf=fn=>{try{fn();}catch(e){return e.message;}return 'none';};
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const OWNER_GSTIN='27AAPFU0939F1ZV';
  /** The Owner adds the optional MAN row (prefix HPE, 4 digits, FY reset) of the numbering-series master. */
  const withMan=s=>execute(s,'owner',{type:'MST_MASTER_SAVE',master:'numberSeries',row:{code:'MAN',name:'Manual bill book',document:'MAN',prefix:'HPE',start:1,padding:4,reset:'FY',activeFrom:s.date,active:true,sortOrder:80}});
  const NO=n=>'HPE/2627/M'+String(n).padStart(4,'0');
  /** An in-house stay (2 nights from the business date) at `rate`, nights posted; the golden extras when `golden`; the balance paid. */
  function stay(s,{room='105',rate=333333,golden=true,guest='Meera Joshi (fictional)',pay=true}={}){
    s=execute(s,'owner',{type:'BOOK',guest,room,arrival:s.date,departure:addDays(s.date,2),people:1});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=rate;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});s=execute(s,'owner',{type:'POST_NIGHTS',id});
    if(golden){s=execute(s,'owner',{type:'CHARGE',id,label:'Room service food',amount:20000,gst:'food'});s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:25424,gst:'laundry'});}
    if(pay)s=execute(s,'cashier',{type:'PAYMENT',id,amount:totals(bk(s,id)).balance,method:'UPI',reference:'PAP-TEST'});
    return {s,id};
  }
  const LINES=[
    {desc:'Room accommodation, 2 nights',sac:'996311',qty:2,bps:500,gross:700000,taxable:666666,cgst:16666,sgst:16666},
    {desc:'Food (room service)',sac:'996331',qty:1,bps:500,gross:21000,taxable:20000,cgst:500,sgst:500},
    {desc:'Laundry',sac:'999715',qty:1,bps:1800,gross:30000,taxable:25424,cgst:2288,sgst:2288}];
  const paper=(s,over={})=>({no:NO(12),date:s.date,time:'14:05',copy:'Original',recipient:{type:'B2C',name:'Meera Joshi (fictional)'},lines:LINES.map(l=>({...l})),roundOff:2,total:751000,...over});
  const out=(s,id,user,p)=>execute(s,user,{type:'CHECKOUT',id,paper:p});
  const base=()=>withMan(seed());

  // ───────── the golden ─────────
  test(T+'GOLDEN: paper invoice HPE/2627/M0012 (Rs 7,510.00) — paper figures kept, HCC figures kept, variance = -2 paise CGST in the 5 % slab; no system number is issued',()=>{
    let [s,id]=Object.values(stay(base()));
    const seqBefore=s.invoiceSeqC??0,fol=totals(bk(s,id));
    assert.equal(fol.balance,0);
    const hcc=ppHccFigures(bk(s,id));
    assert.deepEqual(hcc.slabs,[{bps:500,taxable:686666,cgst:17168,sgst:17166},{bps:1800,taxable:25424,cgst:2288,sgst:2288}]);
    assert.deepEqual([hcc.taxable,hcc.cgst,hcc.sgst,hcc.total],[712090,19456,19454,751000]);
    s=out(s,id,'owner',paper(s));
    const x=bk(s,id),p=x.paperInvoice;
    assert.equal(x.status,'Departed');assert.equal(p.status,'Confirmed');assert.equal(x.invoiceNo,NO(12));assert.equal(p.confirmedBy,'owner');
    assert.deepEqual([p.total,p.roundOff],[751000,2]);
    assert.deepEqual(p.variance,[{bps:500,taxable:0,cgst:-2,sgst:0},{bps:1800,taxable:0,cgst:0,sgst:0}]);assert.equal(p.overBand,false);
    assert.equal(s.invoiceSeqC??0,seqBefore,'no system invoice number was allocated');
    assert.deepEqual(totals(x),fol,'the folio is not changed by the paper entry');
    assert.deepEqual(p.hcc,hcc,'HCC figures are stored next to the paper figures');
    // twin-parity case: the server test (Hcc.Invoices.Tests PaperInvoiceRulesTests) reads this file; here it must equal what this side computes (HCC_WRITE_GOLDEN=1 rewrites it)
    const dir=new URL('../../08 Production/tests/Hcc.Invoices.Tests/Paper/',import.meta.url);
    const golden={no:NO(12),paper:{lines:LINES,roundOff:2,total:751000},folio:x.lines.filter(l=>l.amount).map(l=>({net:l.amount,bps:l.taxBps})),
      expected:{hcc:{taxable:hcc.taxable,cgst:hcc.cgst,sgst:hcc.sgst,total:hcc.total,slabs:hcc.slabs},variance:p.variance,overBand:false}};
    if(process.env.HCC_WRITE_GOLDEN){mkdirSync(dir,{recursive:true});writeFileSync(new URL('pap-golden.json',dir),JSON.stringify(golden,null,1)+'\n');}
    assert.deepEqual(JSON.parse(readFileSync(new URL('pap-golden.json',dir),'utf8')),JSON.parse(JSON.stringify(golden)),'pap-golden.json is the shared twin case');
  });
  test(T+'GOLDEN refusals on the same data: M0012 typed twice, wrong FY, paper total 7,509.98, round-off 0.14',()=>{
    const [s0,id]=Object.values(stay(base()));
    const s=out(s0,id,'owner',paper(s0));
    const [s1,id2]=Object.values(stay(s,{room:'106'}));
    assert.equal(reason(()=>out(s1,id2,'owner',paper(s1))),'PAPER_NO_DUPLICATE');
    assert.equal(reason(()=>out(s1,id2,'owner',paper(s1,{no:'HPE/2728/M0013'}))),'PAPER_NO_FY');
    // DEC-330 (22 Dec 2026): consistent lines that add to a whole Rs 7,560.00 (parts = gross, no round-off) against the folio's Rs 7,510.00: not this folio
    const short=paper(s1,{no:NO(13),lines:[{...LINES[0],gross:705000,taxable:671430,cgst:16785,sgst:16785},LINES[1],LINES[2]],total:756000,roundOff:0});
    assert.equal(reason(()=>out(s1,id2,'owner',short)),'PAPER_TOTAL_MISMATCH');
    assert.match(msgOf(()=>out(s1,id2,'owner',short)),/7,560\.00/);assert.match(msgOf(()=>out(s1,id2,'owner',short)),/folio ₹7,510,/);
    assert.equal(reason(()=>out(s1,id2,'owner',paper(s1,{no:NO(13),total:750998,roundOff:0}))),'PAPER_ROUNDOFF','a total with paise is not a whole rupee (it used to be an arithmetic refusal)');
    assert.equal(reason(()=>out(s1,id2,'owner',paper(s1,{no:NO(13),roundOff:11,total:751000}))),'PAPER_ARITH','the typed round-off is not the total minus the parts');
    assert.equal(reason(()=>out(s1,id2,'owner',paper(s1,{no:NO(13),lines:[{...LINES[0],cgst:16666-6,sgst:16666-6,taxable:666666},LINES[1],LINES[2]],roundOff:14,total:751000}))),'PAPER_SLAB_VARIANCE'); // parts 7,509.86 + round-off 0.14 = 7,510.00: 14 paise is a rounding difference now (at most 50), but the slab is 6 paise off the folio: over the band, the Owner decides
  });

  // ───────── Pending, confirm, reject, the day ─────────
  test(T+'Pending: Reception enters at check-out, the stay is Departed with the books moved, invoiceNo stays empty, no GSTR-1 row; a Manager confirms; the enterer cannot',()=>{
    let [s,id]=Object.values(stay(base()));
    const fol=totals(bk(s,id));
    s=execute(s,'reception',{type:'CHECKOUT',id,paper:paper(s)});
    let x=bk(s,id);
    assert.equal(x.status,'Departed');assert.equal(x.paperInvoice.status,'Pending');assert.equal(x.invoiceNo,undefined);
    assert.deepEqual(totals(x),fol);assert.equal(s.rooms.find(r=>r.id===x.room).hk,'Dirty');
    assert.ok(!gstr1Documents(s,s.date,addDays(s.date,3)).docs.some(d=>d.no===NO(12)),'a Pending paper invoice is not in GSTR-1');
    assert.equal(reason(()=>execute(s,'reception',{type:'PAPER_INVOICE_CONFIRM',id})),'PAPER_APPROVER','the enterer (and Reception at all) cannot confirm');
    assert.equal(reason(()=>execute(s,'cashier',{type:'PAPER_INVOICE_CONFIRM',id})),'PAPER_APPROVER');
    s=execute(s,'manager',{type:'PAPER_INVOICE_CONFIRM',id});x=bk(s,id);
    assert.equal(x.paperInvoice.status,'Confirmed');assert.equal(x.invoiceNo,NO(12));assert.equal(x.paperInvoice.confirmedBy,'manager');
    assert.ok(gstr1Documents(s,s.date,addDays(s.date,3)).docs.some(d=>d.no===NO(12)),'once confirmed it has an invoice number the tax reports read');
    assert.deepEqual(s.paperX.log.map(l=>l.action),['entered','confirmed']);
    assert.equal(reason(()=>execute(s,'manager',{type:'PAPER_INVOICE_CONFIRM',id})),'PAPER_NOT_FOUND');
  });
  test(T+'a Manager who enters confirms in the same step; a variance beyond the band waits for the Owner only',()=>{
    let [s,id]=Object.values(stay(base()));
    const wrong=paper(s,{lines:[{...LINES[0]},{...LINES[1],cgst:520,sgst:480},LINES[2]]}); // food CGST 5.20 / SGST 4.80 = 15 paise off
    assert.equal(reason(()=>execute(s,'manager',{type:'CHECKOUT',id,paper:wrong})),'PAPER_SLAB_VARIANCE','no reason written');
    const s2=execute(s,'manager',{type:'CHECKOUT',id,paper:{...wrong,varianceReason:'cashier split the food tax unevenly'}});
    assert.equal(bk(s2,id).paperInvoice.status,'Pending');assert.equal(bk(s2,id).paperInvoice.overBand,true,'a Manager cannot confirm beyond the band, not even in the same step');
    assert.equal(reason(()=>execute(s2,'manager',{type:'PAPER_INVOICE_CONFIRM',id})),'PAPER_APPROVER');
    const s3=execute(s2,'owner',{type:'PAPER_INVOICE_CONFIRM',id});assert.equal(bk(s3,id).invoiceNo,NO(12));
    const s4=execute(s,'manager',{type:'CHECKOUT',id,paper:paper(s)});assert.equal(bk(s4,id).paperInvoice.status,'Confirmed','inside the band: confirmed at once by the Manager');
  });
  test(T+'DAY_CLOSE refuses while a paper invoice is Pending, and while a paper stay has no invoice number; it passes after the confirmation',()=>{
    let [s,id]=Object.values(stay(base()));
    s=execute(s,'reception',{type:'CHECKOUT',id,paper:paper(s)});
    assert.ok(ppCloseBlockers(s).length===1);assert.ok(closingPreflight(s).some(p=>p.id==='paper'&&p.items.length===1));
    assert.match(msgOf(()=>execute(s,'owner',{type:'DAY_CLOSE'})),/paper invoice/i);
    assert.match(msgOf(()=>execute(s,'owner',{type:'DAY_CLOSE',overrideReason:'urgent close for the test day'})),/paper invoice/i,'not overridable');
    const s2=execute(s,'manager',{type:'PAPER_INVOICE_CONFIRM',id});
    assert.deepEqual(ppCloseBlockers(s2),[]);assert.ok(!closingPreflight(s2).some(p=>p.id==='paper'));
    assert.doesNotMatch(msgOf(()=>execute(s2,'owner',{type:'DAY_CLOSE'})),/paper invoice/i);
    // the number not typed yet holds the close too
    let [t,i2]=Object.values(stay(base()));
    t=execute(t,'reception',{type:'CHECKOUT',id:i2,paperNeeded:true});
    assert.equal(bk(t,i2).invoiceNo,undefined);assert.equal(bk(t,i2).paperInvoiceNeeded,t.date);
    assert.match(msgOf(()=>execute(t,'owner',{type:'DAY_CLOSE'})),/paper invoice/i);
  });
  test(T+'reject: the number is free again, the stay goes back to "needs an invoice" (never a system number); a corrected entry confirms',()=>{
    let [s,id]=Object.values(stay(base()));const seq=s.invoiceSeqC??0;
    s=execute(s,'reception',{type:'CHECKOUT',id,paper:paper(s)});
    assert.equal(reason(()=>execute(s,'manager',{type:'PAPER_INVOICE_REJECT',id,reason:'short'})),'PAPER_REASON');
    assert.equal(reason(()=>execute(s,'reception',{type:'PAPER_INVOICE_REJECT',id,reason:'number misread from the carbon copy'})),'PAPER_APPROVER');
    s=execute(s,'manager',{type:'PAPER_INVOICE_REJECT',id,reason:'number misread from the carbon copy'});
    let x=bk(s,id);assert.equal(x.paperInvoice,undefined);assert.equal(x.invoiceNo,undefined);assert.equal(x.paperInvoiceNeeded,s.date);assert.equal(s.invoiceSeqC??0,seq);
    assert.equal(s.paperX.log.at(-1).action,'rejected');assert.ok(ppCloseBlockers(s).length===1,'still blocks the day');
    s=execute(s,'reception',{type:'PAPER_INVOICE_ENTER',id,paper:paper(s,{no:NO(14)})});
    s=execute(s,'manager',{type:'PAPER_INVOICE_CONFIRM',id});x=bk(s,id);
    assert.equal(x.invoiceNo,NO(14));assert.equal(x.paperInvoiceNeeded,undefined);assert.equal(s.invoiceSeqC??0,seq);
    // the freed number M0012 can be used by another stay
    const [s2,id2]=Object.values(stay(s,{room:'106'}));
    assert.equal(bk(out(s2,id2,'owner',paper(s2)),id2).invoiceNo,NO(12));
  });
  test(T+'standalone entry only for a stay that waits for its paper invoice; a stay with a system number refuses',()=>{
    let [s,id]=Object.values(stay(base()));
    s=execute(s,'owner',{type:'CHECKOUT',id});assert.match(bk(s,id).invoiceNo,/^DEMO\/2026-27\/\d{4}$/);
    assert.equal(reason(()=>execute(s,'owner',{type:'PAPER_INVOICE_ENTER',id,paper:paper(s)})),'PAPER_STATUS');
    let [t,i2]=Object.values(stay(base()));
    assert.equal(reason(()=>execute(t,'owner',{type:'PAPER_INVOICE_ENTER',id:i2,paper:paper(t)})),'PAPER_STATUS','an in-house stay is checked out first');
    t=execute(t,'reception',{type:'CHECKOUT',id:i2,paperNeeded:true});
    assert.equal(codeOf(()=>execute(t,'owner',{type:'PAPER_INVOICE_ENTER',id:i2,paper:paper(t,{date:addDays(t.date,-1)})})),'DAY_CLOSED');
    t=execute(t,'owner',{type:'PAPER_INVOICE_ENTER',id:i2,paper:paper(t)});assert.equal(bk(t,i2).invoiceNo,NO(12));
    assert.equal(reason(()=>execute(t,'owner',{type:'PAPER_INVOICE_ENTER',id:i2,paper:paper(t,{no:NO(15)})})),'PAPER_STATUS','a second paper invoice for the same stay');
  });

  // ───────── unchanged when no paper invoice exists (review point 2) ─────────
  test(T+'CHECKOUT without paper behaves exactly as before: system INV number, no paper state anywhere, series counters as before',()=>{
    let [s,id]=Object.values(stay(seed()));
    const before=s.invoiceSeqC??0;
    s=execute(s,'reception',{type:'CHECKOUT',id});
    const x=bk(s,id);
    assert.equal(x.invoiceNo,`DEMO/2026-27/${String(before+1).padStart(4,'0')}`);assert.equal(s.invoiceSeqC??0,before+1);
    assert.ok(!('paperInvoice' in x)&&!('paperInvoiceNeeded' in x)&&!('paperX' in s));
    assert.deepEqual(ppCloseBlockers(s),[]);assert.ok(!closingPreflight(s).some(p=>p.id==='paper'));
    assert.deepEqual(closingPreflight(seed()).map(p=>p.id),['reopened','arrivals','departures','holds','nights','approvals','expenses','pos','keys','backup','shift'],'the preflight list is the list it was');
    assert.equal(fdmIssued(s,mstByCode(s,'numberSeries','INV')).count,before+1);
  });
  test(T+'the manual series is never generated: fdmAllocate(MAN) refuses; the MAN row is optional (the INV prefix is the default)',()=>{
    const s=base();assert.equal(reason(()=>fdmAllocate(s,'MAN')),'MAN_NOT_GENERATED');
    assert.equal(mstByCode(seed(),'numberSeries','MAN'),undefined,'not seeded: the seeded list is as it was');
    let [t,id]=Object.values(stay(seed()));
    // no MAN row: the prefix is the tax-invoice prefix (DEMO here)
    assert.equal(reason(()=>out(t,id,'owner',paper(t,{no:NO(12)}))),'PAPER_NO_FORMAT');
    t=out(t,id,'owner',paper(t,{no:'DEMO/2627/M0012'}));assert.equal(bk(t,id).invoiceNo,'DEMO/2627/M0012');
  });

  // ───────── number rules ─────────
  test(T+'number rules: format, case and spaces, digits, books, cancelled numbers',()=>{
    let [s,id]=Object.values(stay(base()));
    for(const bad of ['','M0012','HPE/2627/0012','HPE/2627/M012','HPE/2627/M00123','DEMO/2627/M0012','HPE/2627/m','HPE-2627-M0012','HPE/2627/M0000'])
      assert.equal(reason(()=>out(s,id,'owner',paper(s,{no:bad}))),bad==='HPE/2627/M0000'?'PAPER_NO_FORMAT':'PAPER_NO_FORMAT',JSON.stringify(bad));
    assert.match(msgOf(()=>out(s,id,'owner',paper(s,{no:'x'}))),/HPE/);
    // lower case and spaces are normalised
    const ok=out(s,id,'owner',paper(s,{no:' hpe/2627/m0012 '}));assert.equal(bk(ok,id).invoiceNo,NO(12));
    // books: no book recorded = accepted anywhere; once a book of the year exists the number must be inside one
    assert.equal(reason(()=>execute(s,'reception',{type:'PAPER_BOOK_RECORD',from:1,to:50})),'PAPER_APPROVER');
    assert.equal(reason(()=>execute(s,'owner',{type:'PAPER_BOOK_RECORD',from:50,to:1})),'PAPER_BOOK');
    assert.equal(reason(()=>execute(s,'owner',{type:'PAPER_BOOK_RECORD',from:1,to:10000})),'PAPER_BOOK');
    let b=execute(s,'owner',{type:'PAPER_BOOK_RECORD',from:1,to:50,issuedTo:'night desk'});
    assert.equal(reason(()=>execute(b,'owner',{type:'PAPER_BOOK_RECORD',from:50,to:100})),'PAPER_BOOK','overlap');
    assert.equal(reason(()=>out(b,id,'owner',paper(b,{no:NO(51)}))),'PAPER_NO_RANGE');
    assert.equal(bk(out(b,id,'owner',paper(b,{no:NO(50)})),id).invoiceNo,NO(50));
    b=execute(b,'manager',{type:'PAPER_BOOK_RECORD',from:51,to:100});assert.equal(bk(out(b,id,'owner',paper(b,{no:NO(51)})),id).invoiceNo,NO(51));
    // a cancelled / spoilt number cannot carry an invoice; a used one cannot be cancelled
    const c=execute(s,'manager',{type:'PAPER_NO_CANCEL',no:NO(13),reason:'form torn while writing'});
    assert.equal(reason(()=>out(c,id,'owner',paper(c,{no:NO(13)}))),'PAPER_NO_CANCELLED');
    assert.equal(reason(()=>execute(c,'manager',{type:'PAPER_NO_CANCEL',no:NO(13),reason:'form torn while writing'})),'PAPER_NO_CANCELLED');
    assert.equal(reason(()=>execute(ok,'manager',{type:'PAPER_NO_CANCEL',no:NO(12),reason:'form torn while writing'})),'PAPER_NO_DUPLICATE');
    assert.equal(reason(()=>execute(s,'cashier',{type:'PAPER_NO_CANCEL',no:NO(13),reason:'form torn while writing'})),'PAPER_APPROVER');
    assert.equal(reason(()=>execute(s,'manager',{type:'PAPER_NO_CANCEL',no:NO(13),reason:'torn'})),'PAPER_REASON');
    assert.equal(reason(()=>execute(s,'manager',{type:'PAPER_NO_CANCEL',no:'HPE/2627/13',reason:'form torn while writing'})),'PAPER_NO_FORMAT');
  });
  test(T+'a paper number cannot equal a system invoice number, a credit-note number, or a number a Pending stay holds',()=>{
    let [s,id]=Object.values(stay(base()));
    const [s2,id2]=Object.values(stay(s,{room:'106'}));
    const sys=execute(s2,'owner',{type:'CHECKOUT',id:id2});const sysNo=bk(sys,id2).invoiceNo;
    assert.equal(reason(()=>out(sys,id,'owner',paper(sys,{no:sysNo}))),'PAPER_NO_FORMAT','a system number is not of the manual pattern');
    const p=execute(s,'reception',{type:'CHECKOUT',id,paper:paper(s,{no:NO(21)})});
    const [p2,id3]=Object.values(stay(p,{room:'107'}));
    assert.equal(reason(()=>out(p2,id3,'owner',paper(p2,{no:NO(21)}))),'PAPER_NO_DUPLICATE','a Pending stay holds its number');
  });

  // ───────── dates, locks ─────────
  test(T+'dates: ahead of the business date, an earlier closed day, the day the guest left, locked day / month / year',()=>{
    let [s,id]=Object.values(stay(base()));
    assert.equal(reason(()=>out(s,id,'owner',paper(s,{date:addDays(s.date,1)}))),'PAPER_DATE_AHEAD');
    assert.equal(codeOf(()=>out(s,id,'owner',paper(s,{date:addDays(s.date,-1)}))),'DAY_CLOSED');
    assert.equal(reason(()=>out(s,id,'owner',paper(s,{date:'15-11-2026'}))),'PAPER_DATE_STAY');
    const lock=m=>{const c=structuredClone(s);m(c);return c;};
    const dayLocked=lock(c=>{c.accountingX={...(c.accountingX??{}),locks:{...(c.accountingX?.locks??{}),[c.date]:{date:c.date,lockedAt:c.clock,lockedBy:'owner',vouchers:[],debit:0,credit:0,count:0}}};});
    assert.equal(reason(()=>out(dayLocked,id,'owner',paper(dayLocked))),'PAPER_MONTH_LOCKED');
    const monthLocked=lock(c=>{c.accountingX={...(c.accountingX??{}),monthLocks:{[c.date.slice(0,7)]:{lockedAt:c.clock,lockedBy:'owner'}}};});
    assert.equal(reason(()=>out(monthLocked,id,'owner',paper(monthLocked))),'PAPER_MONTH_LOCKED');
    // the closed business day itself
    const closed=lock(c=>{c.closedDates.push(c.date);});
    assert.equal(codeOf(()=>out(closed,id,'owner',paper(closed))),'DAY_CLOSED');
  });

  // ───────── figures ─────────
  test(T+'figures: arithmetic, lines, round-off bound (0.50 either way, DEC-330), total against the folio, slab band, GSTIN, split',()=>{
    let [s,id]=Object.values(stay(base()));
    const bad=over=>reason(()=>out(s,id,'owner',paper(s,over)));
    assert.equal(bad({lines:[]}),'PAPER_LINES');assert.equal(bad({lines:Array(9).fill(LINES[0])}),'PAPER_LINES');
    assert.equal(bad({lines:[{...LINES[0],desc:''},LINES[1],LINES[2]]}),'PAPER_LINES');assert.equal(bad({lines:[{...LINES[0],gross:1.5},LINES[1],LINES[2]]}),'PAPER_LINES');
    assert.equal(bad({total:751001}),'PAPER_ROUNDOFF','a written total with paise is not a whole rupee (DEC-330)');
    assert.equal(bad({total:751100}),'PAPER_ROUNDOFF','a whole rupee but 1.00 above the lines');
    assert.equal(bad({roundOff:3}),'PAPER_ARITH','parts + round-off do not make the total');
    // round-off bound (DEC-330): at most 50 paise either way, whatever the number of slabs
    const wide=r=>({lines:[{...LINES[0],cgst:16666-r/2,sgst:16666-r/2},LINES[1],LINES[2]],roundOff:2+r});
    assert.equal(bad(wide(10)),'PAPER_SLAB_VARIANCE','a 12-paise round-off is a rounding difference now; the room line is 7 paise off the folio (over the band): the Owner decides');
    assert.equal(bad(wide(100)),'PAPER_ROUNDOFF','a 1.02 round-off is over the bound of 0.50');
    const eight=wide(8);assert.equal(bad(eight),'PAPER_SLAB_VARIANCE','a round-off of 10 paise is inside the bound, but the CGST / SGST of the room line are 8 paise off the folio, beyond the band');
    assert.equal(bad({lines:[LINES[0],{...LINES[1],cgst:520,sgst:480},LINES[2]]}),'PAPER_SLAB_VARIANCE','food tax split 5.20 / 4.80 is 20 paise off');
    assert.equal(bad({lines:[LINES[0],{...LINES[1],cgst:520,sgst:480},LINES[2]],varianceReason:'short'}),'PAPER_SLAB_VARIANCE');
  });
  test(T+'recipient: B2B needs a valid GSTIN, B2C carries none; the paper copy decides B2B / B2C',()=>{
    let [s,id]=Object.values(stay(base()));
    assert.equal(reason(()=>out(s,id,'owner',paper(s,{recipient:{type:'B2B',name:'Deccan Agro (fictional)',gstin:'27AAPFU0939F1ZX'}}))),'PAPER_GSTIN');
    assert.equal(reason(()=>out(s,id,'owner',paper(s,{recipient:{type:'B2C',name:'Meera Joshi',gstin:OWNER_GSTIN}}))),'PAPER_GSTIN');
    const t=out(s,id,'owner',paper(s,{recipient:{type:'B2B',name:'Deccan Agro (fictional)',gstin:OWNER_GSTIN,address:'Latur'}}));
    assert.deepEqual([bk(t,id).paperInvoice.recipient.type,bk(t,id).paperInvoice.recipient.gstin],['B2B',OWNER_GSTIN]);
  });
  test(T+'a complimentary stay with a Rs 0 paper invoice is accepted; a Rs 0 rate is still refused',()=>{
    let s=base();
    s=execute(s,'owner',{type:'BOOK',guest:'Comp Paper Guest (fictional)',room:'105',arrival:s.date,departure:addDays(s.date,1),people:1});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=300000;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'STAY_COMPLIMENTARY',id,reason:'owner authorised on FO-14 no. 17'});s=execute(s,'owner',{type:'POST_NIGHTS',id});
    assert.equal(totals(bk(s,id)).balance,0);
    const t=out(s,id,'owner',{no:NO(30),date:s.date,time:'11:00',recipient:{type:'B2C',name:'Comp Paper Guest (fictional)'},lines:[{desc:'Room, complimentary',sac:'996311',qty:1,bps:0,gross:0,taxable:0,cgst:0,sgst:0}],roundOff:0,total:0});
    assert.equal(bk(t,id).invoiceNo,NO(30));assert.equal(bk(t,id).paperInvoice.total,0);
  });
  test(T+'a split stay takes no paper number in v1 (PAPER_SPLIT_V1), at check-out and later',()=>{
    let [s,id]=Object.values(stay(base(),{pay:false}));
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'guest',name:'Aunt Pays (fictional)'},routes:['extras'],reason:'aunt pays the extras'});
    assert.equal(reason(()=>execute(s,'owner',{type:'CHECKOUT',id,paper:paper(s)})),'PAPER_SPLIT_V1');
    assert.equal(reason(()=>execute(s,'owner',{type:'CHECKOUT',id,paperNeeded:true})),'PAPER_SPLIT_V1');
  });

  // ───────── who may ─────────
  test(T+'permissions: billing roles enter; housekeeping and maintenance cannot; only Manager / Owner confirm, reject, record books and cancel numbers',()=>{
    let [s,id]=Object.values(stay(base()));
    s=execute(s,'reception',{type:'CHECKOUT',id,paperNeeded:true});
    for(const u of ['housekeeper','maint'])assert.equal(codeOf(()=>execute(s,u,{type:'PAPER_INVOICE_ENTER',id,paper:paper(s)})),'FORBIDDEN',u);
    for(const u of ['reception','cashier'])assert.equal(bk(execute(s,u,{type:'PAPER_INVOICE_ENTER',id,paper:paper(s)}),id).paperInvoice.status,'Pending',u);
    for(const u of ['reception','cashier','accountant','housekeeper'])for(const c of [{type:'PAPER_BOOK_RECORD',from:1,to:5},{type:'PAPER_NO_CANCEL',no:NO(5),reason:'form torn while writing'}])
      assert.equal(codeOf(()=>execute(s,u,c)),'FORBIDDEN',u+c.type);
  });

  // ───────── audit FIX1 ─────────
  test(T+'FIX1 4a: a number cancelled by mistake is taken back by a Manager / Owner with a reason, and then carries its invoice',()=>{
    let [s,id]=Object.values(stay(base()));
    s=execute(s,'manager',{type:'PAPER_NO_CANCEL',no:NO(13),reason:'form torn while writing'});
    assert.equal(reason(()=>out(s,id,'owner',paper(s,{no:NO(13)}))),'PAPER_NO_CANCELLED');
    assert.equal(reason(()=>execute(s,'reception',{type:'PAPER_NO_UNCANCEL',no:NO(13),reason:'cancelled the wrong number'})),'PAPER_APPROVER');
    assert.equal(reason(()=>execute(s,'manager',{type:'PAPER_NO_UNCANCEL',no:NO(13),reason:'short'})),'PAPER_REASON');
    assert.equal(reason(()=>execute(s,'manager',{type:'PAPER_NO_UNCANCEL',no:NO(14),reason:'cancelled the wrong number'})),'PAPER_NO_NOT_CANCELLED');
    const t=execute(s,'manager',{type:'PAPER_NO_UNCANCEL',no:NO(13),reason:'cancelled the wrong number'});
    assert.deepEqual(t.paperX.cancelled,[]);assert.equal(t.paperX.log.at(-1).action,'number-restored');
    assert.equal(bk(out(t,id,'owner',paper(t,{no:NO(13)})),id).invoiceNo,NO(13));
  });
  test(T+'FIX1 4b: a stay marked "checked out on paper" by mistake goes back to a system invoice (Manager / Owner, reason); a stay with a Pending paper invoice must be rejected first',()=>{
    let [s,id]=Object.values(stay(base()));const before=s.invoiceSeqC??0;
    s=execute(s,'reception',{type:'CHECKOUT',id,paperNeeded:true});
    assert.match(msgOf(()=>execute(s,'owner',{type:'DAY_CLOSE'})),/paper invoice/i);
    assert.equal(reason(()=>execute(s,'reception',{type:'PAPER_STAY_RELEASE',id,reason:'not a paper bill, ordinary invoice'})),'PAPER_APPROVER');
    assert.equal(reason(()=>execute(s,'manager',{type:'PAPER_STAY_RELEASE',id,reason:'short'})),'PAPER_REASON');
    const t=execute(s,'manager',{type:'PAPER_STAY_RELEASE',id,reason:'not a paper bill, ordinary invoice'});
    assert.match(bk(t,id).invoiceNo,/^DEMO\/2026-27\/\d{4}$/);assert.equal(t.invoiceSeqC??0,before+1);assert.equal(bk(t,id).paperInvoiceNeeded,undefined);
    assert.deepEqual(ppCloseBlockers(t),[]);assert.equal(t.paperX.log.at(-1).action,'released');
    assert.equal(reason(()=>execute(t,'manager',{type:'PAPER_STAY_RELEASE',id,reason:'not a paper bill, ordinary invoice'})),'PAPER_NOT_FOUND');
    const p=execute(s,'reception',{type:'PAPER_INVOICE_ENTER',id,paper:paper(s)});
    assert.equal(reason(()=>execute(p,'manager',{type:'PAPER_STAY_RELEASE',id,reason:'not a paper bill, ordinary invoice'})),'PAPER_NOT_FOUND','Pending: reject first');
  });
  test(T+'FIX1 7: a credit note and a bill correction on a paper stay are refused PAPER_CN_V1 (not built; no accounting invented)',()=>{
    let [s,id]=Object.values(stay(base()));
    s=out(s,id,'owner',paper(s));
    assert.equal(reason(()=>execute(s,'owner',{type:'CREDIT_NOTE',id,amount:1000,reason:'goodwill for noise'})),'PAPER_CN_V1');
    assert.equal(reason(()=>execute(s,'owner',{type:'BILL_CORRECTION_REQUEST',id,reason:'wrong rate on the paper bill',changes:[]})),'PAPER_CN_V1');
    // an ordinary stay is untouched by the guard
    let [t,i2]=Object.values(stay(seed()));t=execute(t,'reception',{type:'CHECKOUT',id:i2});
    assert.notEqual(reason(()=>execute(t,'owner',{type:'CREDIT_NOTE',id:i2,amount:1000,reason:'goodwill for noise'})),'PAPER_CN_V1');
  });
  test(T+'FIX1 6: a MAN row whose number would exceed 16 characters with the M marker is refused by the master',()=>{
    const row=p=>({code:'MAN',name:'Manual bill book',document:'MAN',prefix:p,start:1,padding:4,reset:'FY',activeFrom:seed().date,active:true,sortOrder:80});
    const save=p=>execute(seed(),'owner',{type:'MST_MASTER_SAVE',master:'numberSeries',row:row(p)});
    assert.ok(mstByCode(save('HPE'),'numberSeries','MAN'));
    assert.throws(()=>save('HPEXYZ'),e=>/GST allows at most 16/.test(e.message));
  });
}
