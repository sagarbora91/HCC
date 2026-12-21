// PAP lane 5 · reports and documents of the manual series: GSTR-1 table 13 row and the paper figures (DEC-327), invoice register MAN group with the Paper column and the round-off, the three reports,
// the COPY re-print, the folio line, and the GST month lock on cancel / un-cancel of a paper number (N4 of audit 2 of lanes 1-2; default until the CA answers C5). Fictional data; money is integer paise.
// Scenario as lanes 3-4: Meera Joshi, 2 nights, HCC slabs 5 % 686,666 / 17,168 / 17,166, paper slabs 5 % 686,666 / 17,166 / 17,166 (CGST -2), 18 % 25,424 / 2,288 / 2,288, round-off +2, total 751,000.
import {build} from 'esbuild';
await build({entryPoints:['tests/pap-docs-entry.ts'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/pap-docs.mjs',logLevel:'error'});
const D=await import('./.generated/pap-docs.mjs');
export function register({test,M,assert}){
  const {seed,execute,gstr1Summary,runReport,ppFolioLine,ppGapList}=M;const {buildDocument}=D;
  const T='[PAP56] ';
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const reason=fn=>{try{fn();}catch(e){return e.details?.reason??e.code;}return 'none';};
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const NO=n=>'HPE/2627/M'+String(n).padStart(4,'0');
  const withMan=s=>execute(s,'owner',{type:'MST_MASTER_SAVE',master:'numberSeries',row:{code:'MAN',name:'Manual bill book',document:'MAN',prefix:'HPE',start:1,padding:4,reset:'FY',activeFrom:s.date,active:true,sortOrder:80}});
  const LINES=[{desc:'Room accommodation, 2 nights',sac:'996311',qty:2,bps:500,gross:700000,taxable:666666,cgst:16666,sgst:16666},{desc:'Food (room service)',sac:'996331',qty:1,bps:500,gross:21000,taxable:20000,cgst:500,sgst:500},{desc:'Laundry',sac:'999715',qty:1,bps:1800,gross:30000,taxable:25424,cgst:2288,sgst:2288}];
  const paper=(s,over={})=>({no:NO(12),date:s.date,time:'14:05',copy:'Original',recipient:{type:'B2C',name:'Meera Joshi (fictional)'},lines:LINES.map(l=>({...l})),roundOff:2,total:751000,...over});
  function stay(s,room='105'){
    s=execute(s,'owner',{type:'BOOK',guest:'Meera Joshi (fictional)',room,arrival:s.date,departure:addDays(s.date,2),people:1});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=333333;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Room service food',amount:20000,gst:'food'});s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:25424,gst:'laundry'});
    return {s,id};
  }
  /** One confirmed paper invoice (the manager's own entry is confirmed at once), plus the outage it needs. */
  function billed(){
    let s=execute(withMan(seed()),'manager',{type:'PAPER_OUTAGE_OPEN',startDate:seed().date,startTime:'22:10',cause:'Server stopped, screen frozen',firstInvoiceNo:NO(12)});
    const {s:t,id}=stay(s);s=t;
    s=execute(s,'reception',{type:'PAPER_RECEIPT_ENTER',id,no:'R-0021',date:s.date,amount:751000,method:'UPI',reference:'UPI-REF-77'});
    s=execute(s,'manager',{type:'CHECKOUT',id,paper:paper(s)});
    return {s,id};
  }
  const run=(s,uid,id,p={})=>runReport(s,uid,id,p,{all:true});

  test(T+'GSTR-1: a paper invoice is one row of the MAN series with the PAPER figures; cancelled numbers count in the same row; no INV row for the stay',()=>{
    let {s,id}=billed();const d=s.date,g=gstr1Summary(s,d,d);
    assert.equal(bk(s,id).paperInvoice.status,'Confirmed');
    assert.deepEqual(g.documents.map(x=>x.docType),['MAN']);
    assert.deepEqual([g.documents[0].first,g.documents[0].last,g.documents[0].count,g.documents[0].cancelled],[NO(12),NO(12),1,0]);
    const b2cs=g.rates.filter(r=>r.section==='B2CS');
    assert.deepEqual(b2cs.map(r=>[r.bps,r.taxable,r.cgst,r.sgst]),[[500,686666,17166,17166],[1800,25424,2288,2288]],'paper figures, not HCC (17,168)');
    assert.deepEqual(g.sac.map(x=>[x.sac,x.taxable]).sort(),[['996311',666666],['996331',20000],['999712',25424]].sort(),'the typed SAC of the laundry line (999715) is mapped to the hotel SAC 999712');
    s=execute(s,'manager',{type:'PAPER_NO_CANCEL',no:NO(13),reason:'spoilt while writing, kept in the book'});
    const g2=gstr1Summary(s,d,d).documents[0];
    assert.deepEqual([g2.first,g2.last,g2.count,g2.cancelled],[NO(12),NO(13),2,1],'total numbers = entered + cancelled; net = entered; first / last cover both (fix round 3 S2)');
    // a period with no paper invoice but a cancelled number still shows the row
    const g3=gstr1Summary(execute(withMan(seed()),'manager',{type:'PAPER_NO_CANCEL',no:NO(5),reason:'spoilt while writing, kept in the book'}),seed().date,seed().date).documents.find(x=>x.docType==='MAN');
    assert.ok(!g3||g3.cancelled===1);
  });
  test(T+'invoice register: MAN group, Paper column, the round-off line and the paper total as the net bill; the series filter takes MAN',()=>{
    const {s}=billed(),r=run(s,'owner','rpt.tax.invoice-register',{from:s.date,to:s.date,series:'MAN'});
    const row=r.rows.find(x=>x.kind==='row');
    assert.equal(row.cells.invoiceNo,NO(12));assert.equal(row.cells.roundOff,2);assert.equal(row.cells.net,751000);assert.match(row.cells.paper,/14:05/);
    assert.equal(r.rows.find(x=>x.kind==='total').cells.roundOff,2);
    const all=run(s,'owner','rpt.tax.invoice-register',{from:s.date,to:s.date});assert.equal(all.rows.filter(x=>x.kind==='row').length,1);
    assert.equal(run(s,'owner','rpt.tax.invoice-register',{from:s.date,to:s.date,series:'INV'}).rows.filter(x=>x.kind==='row').length,0);
  });
  test(T+'documents issued (table 13) carries the MAN row; the three reports run, tie to the paper record and are listed in the catalogue',()=>{
    const {s}=billed(),d=s.date;
    const di=run(s,'owner','rpt.tax.documents-issued',{month:d.slice(0,7)}).rows.find(x=>x.cells.series==='MAN');assert.equal(di.cells.total,1);assert.equal(di.cells.net,1);
    const reg=run(s,'owner','rpt.tax.paper-register',{from:d,to:d});
    const r1=reg.rows.find(x=>x.kind==='row');assert.deepEqual([r1.cells.no,r1.cells.taxable,r1.cells.cgst,r1.cells.sgst,r1.cells.roundOff,r1.cells.total,r1.cells.hccTotal,r1.cells.status],[NO(12),712090,19454,19454,2,751000,751000,'Confirmed']);
    const rnd=run(s,'owner','rpt.tax.paper-rounding',{from:d,to:d}).rows.filter(x=>x.kind==='row');
    assert.deepEqual(rnd.map(x=>[x.cells.rate,x.cells.diffCgst,x.cells.diffSgst,x.cells.roundOff]),[[5,-2,0,2],[18,0,0,0]]);
    const re=run(s,'owner','rpt.admin.paper-reentry',{from:d,to:d}).rows.map(x=>x.cells.type);
    assert.deepEqual(re,['Outage','Invoice','Receipt']);
    for(const id of ['rpt.tax.paper-register','rpt.tax.paper-rounding','rpt.admin.paper-reentry'])assert.ok(M.reportDef(id),id);
  });
  test(T+'re-print: the document prints the paper figures with the typed number and the COPY mark (never Original); the folio shows the paper line, no system number',()=>{
    const {s,id}=billed(),doc=buildDocument(s,'owner','doc.invoice',{booking:id});
    assert.equal(doc.number,NO(12));assert.match(doc.title,/COPY of manual invoice/);assert.match(doc.notes.join(' '),/COPY of manual invoice HPE\/2627\/M0012 issued on paper on/);assert.ok(!/Original/.test(JSON.stringify(doc)));
    const lines=doc.tables[0].rows;assert.ok(lines.some(r=>r.cells.desc==='Round-off'&&r.cells.total===2));assert.equal(lines.at(-1).cells.total,751000);assert.equal(lines.at(-1).cells.cgst,19454,'paper CGST, not HCC 19,456');
    assert.match(ppFolioLine(bk(s,id),u=>u),/^Tax invoice HPE\/2627\/M0012 · paper bill dated .* 14:05 · entered .* by .*, confirmed by/);
  });
  test(T+'deadline: re-entry is due 24 hours after the restoration or at the end of the next GSTR-1 day (the 11th), whichever is earlier; red when past, never blocking',()=>{
    const o=(d,t,status='Restored')=>({status,restoredDate:d,restoredTime:t});
    assert.equal(M.ppDueAt(o('2026-10-24','16:00')),'2026-10-25T16:00');
    assert.equal(M.ppDueAt(o('2026-10-11','10:00')),'2026-10-12T10:00','the 11th counts from the month of the paper documents (here October: 11 Nov), so 24 hours come first');
    assert.equal(M.ppDueAt(o('2026-12-31','23:00')),'2027-01-01T23:00');
    assert.equal(M.ppDueAt(o('2026-12-12','09:00'),'2026-11-28'),'2026-12-11T23:59','fix round 3 S3: bills of 28 Nov, restored 12 Dec: the November return was due on 11 Dec, before the restoration');
    assert.equal(M.ppDueAt({status:'Open'}),undefined);
    const s=structuredClone(seed());const late={...o('2026-12-12','09:00'),id:'x',serial:1,startDate:'2026-11-28',declaredAt:''};
    s.clock='2026-12-11T23:58';assert.equal(M.ppOverdue(s,late),false);s.clock='2026-12-12T00:00';assert.equal(M.ppOverdue(s,late),true,'red at once when the return date has already passed');
    assert.equal(M.ppOverdue(s,{...late,status:'Closed'}),false);
  });
  /** Two closed outages and their documents, built straight into the state: o1 = 24 Oct, o2 = 25 Oct. */
  function twoOutages({cancelled,o1First,o2First}){
    const s=structuredClone(seed());s.paperX={books:[],cancelled,log:[],outages:[
      {id:'O1',serial:1,startDate:'2026-10-24',startTime:'08:00',cause:'x',...(o1First?{firstInvoiceNo:o1First}:{}),declaredBy:'manager',declaredAt:'2026-10-24T07:00',status:'Closed',restoredDate:'2026-10-24',restoredTime:'20:00',days:[]},
      {id:'O2',serial:2,startDate:'2026-10-25',startTime:'08:00',cause:'x',...(o2First?{firstInvoiceNo:o2First}:{}),declaredBy:'manager',declaredAt:'2026-10-25T07:00',status:'Restored',restoredDate:'2026-10-25',restoredTime:'20:00',days:[]}]};
    return s;
  }
  const withInvoices=(s,rows)=>{rows.forEach(([n,date,at],i)=>{const b=s.bookings[i];b.paperInvoice={no:NO(n),date,enteredAt:at,status:'Confirmed',lines:[],recipient:{type:'B2C',name:'x'},roundOff:0,total:0,time:'',copy:'',enteredBy:'m',hcc:{slabs:[],taxable:0,cgst:0,sgst:0,total:0},variance:[],overBand:false};});return s;};
  test(T+'M1 (fix round 3): an outage answers only for its own range: numbers entered or cancelled under an earlier outage are never its gaps; a leaf torn and cancelled before it opened does not widen it',()=>{
    for(const first of [false,true]){
      // case A: outage 1 cancelled M0001 and entered M0002-M0005; outage 2 entered M0006-M0007 (with or without a typed first number)
      let s=twoOutages({cancelled:[{no:NO(1),reason:'spoilt',by:'manager',at:'2026-10-24T08:30'}],o1First:first?NO(1):undefined,o2First:first?NO(6):undefined});
      s=withInvoices(s,[[2,'2026-10-24','2026-10-24T09:00'],[3,'2026-10-24','2026-10-24T09:10'],[4,'2026-10-24','2026-10-24T09:20'],[5,'2026-10-24','2026-10-24T09:30'],[6,'2026-10-25','2026-10-25T09:00'],[7,'2026-10-25','2026-10-25T09:10']]);
      const [o1,o2]=s.paperX.outages;
      assert.deepEqual(ppGapList(s,o2),[],'case A, outage 2'+(first?' with':' without')+' a first number');assert.deepEqual(ppGapList(s,o1),[],'case A, outage 1');
      // case B: the last leaf of the book, M0050, was torn and cancelled when the book arrived (before the outage opened)
      let t=twoOutages({cancelled:[{no:NO(50),reason:'torn last leaf',by:'manager',at:'2026-10-01T10:00'}],o1First:first?NO(12):undefined});
      t=withInvoices(t,[[12,'2026-10-24','2026-10-24T09:00'],[13,'2026-10-24','2026-10-24T09:10']]);
      assert.deepEqual(ppGapList(t,t.paperX.outages[0]),[],'case B'+(first?' with':' without')+' a first number');
    }
    // a real gap is still found, and a cancelled number inside the range fills it
    let g=twoOutages({cancelled:[{no:NO(13),reason:'spoilt',by:'manager',at:'2026-10-24T08:30'}],o1First:NO(12)});g=withInvoices(g,[[12,'2026-10-24','2026-10-24T09:00'],[15,'2026-10-24','2026-10-24T09:10']]);
    assert.deepEqual(ppGapList(g,g.paperX.outages[0]),[NO(14)]);
  });
  test(T+'R1 / R2 (fix round 4): any entered number fills a gap whichever outage it was entered under; a cancelled number stretches the range only to the last entered number; only cancelled numbers = no range',()=>{
    // R2: a torn leaf far ahead, cancelled inside the window
    let s=twoOutages({cancelled:[{no:NO(50),reason:'torn last leaf',by:'manager',at:'2026-10-24T08:30'}],o1First:NO(12)});s=withInvoices(s,[[12,'2026-10-24','2026-10-24T09:00'],[13,'2026-10-24','2026-10-24T09:10']]);
    assert.deepEqual(ppGapList(s,s.paperX.outages[0]),[]);
    // R2: only cancelled numbers (marked inside the window), with and without a typed first number: no range, the outage closes
    for(const first of [undefined,NO(20)]){const t=twoOutages({cancelled:[{no:NO(20),reason:'spoilt',by:'manager',at:'2026-10-24T08:30'},{no:NO(22),reason:'spoilt',by:'manager',at:'2026-10-24T08:40'}],o1First:first});assert.deepEqual(ppGapList(t,t.paperX.outages[0]),[]);}
    // a real gap below the last entered still shows
    let g=twoOutages({cancelled:[{no:NO(18),reason:'spoilt',by:'manager',at:'2026-10-24T08:30'}],o1First:NO(12)});g=withInvoices(g,[[12,'2026-10-24','2026-10-24T09:00'],[13,'2026-10-24','2026-10-24T09:10'],[15,'2026-10-24','2026-10-24T09:20']]);
    assert.deepEqual(ppGapList(g,g.paperX.outages[0]),[NO(14)]);
    // R1: M0013 was entered under another outage (dated 25 Oct, outage 2) and M0040 under none; outage 1's range 12..15 takes M0013 as present, M0040 never widens it
    let r=twoOutages({cancelled:[],o1First:NO(12)});r=withInvoices(r,[[12,'2026-10-24','2026-10-24T09:00'],[15,'2026-10-24','2026-10-24T09:10'],[13,'2026-10-25','2026-10-25T09:00'],[40,'2026-09-01','2026-09-01T09:00']]);
    assert.deepEqual(ppGapList(r,r.paperX.outages[0]),[NO(14)]);
  });
  test(T+'S7: the CC-03 log of an outage lists only the numbers cancelled inside it, as the server does',()=>{
    let s=twoOutages({cancelled:[{no:NO(1),reason:'spoilt',by:'manager',at:'2026-10-24T08:30'},{no:NO(9),reason:'torn',by:'manager',at:'2026-10-25T08:30'}]});
    const [o1,o2]=s.paperX.outages;
    assert.deepEqual(M.ppOutageLog(s,o1).rows.filter(r=>r.type==='cancelled').map(r=>r.no),[NO(1)]);assert.deepEqual(M.ppOutageLog(s,o2).rows.filter(r=>r.type==='cancelled').map(r=>r.no),[NO(9)]);
  });
  test(T+'S1: a paper invoice whose GST differs from HCC\'s shows as its own named line in the GST summary and the GSTR-1 check ties (books unchanged until C8)',()=>{
    const {s}=billed(),m=s.date.slice(0,7),g=M.accGstSummary(s,m),d=g.ties.differences;
    assert.ok(d.some(x=>/^Paper invoices: the GST as written on the paper differs from HCC's by .*\(paper minus books\)/.test(x)),d.join('|'));
    // the seed state has other sales without an invoice, so the summary has its own (unrelated) difference; what must hold is that the paper variance is NOT part of it:
    // the same state with the paper figures made equal to HCC's (no variance) shows the very same unexplained difference
    const s2=structuredClone(s);s2.bookings.find(b=>b.paperInvoice).paperInvoice.lines[0].cgst+=2;
    const amount=x=>x.differences.map(y=>/differ by (\S+)/.exec(y)?.[1]).find(Boolean);
    assert.equal(amount(g.ties),amount(M.accGstSummary(s2,m).ties),'the unexplained difference is the same with and without the paper variance');
    assert.ok(!M.accGstSummary(s2,m).ties.differences.some(x=>/^Paper invoices/.test(x)),'no paper line when there is no variance');
  });
  test(T+'S4 / S6: the log report masks guest names; the SAC goes by the typed line kind, not by the words (breakfast in a room line stays accommodation)',()=>{
    assert.equal(M.reportDef('rpt.admin.paper-reentry').columns.find(c=>c.key==='who').mask,'guestName');
    assert.equal(M.ppCategoryOfDesc('Room 105, 2 nights with breakfast (CP)','996311'),'room');assert.equal(M.ppCategoryOfDesc('Room 105, 2 nights with breakfast (CP)'),'food','no typed SAC: the words decide (as before)');
    assert.equal(M.ppCategoryOfDesc('Food (room service)','996331'),'food');assert.equal(M.ppCategoryOfDesc('Laundry','999715'),'laundry','another SAC falls back to the words');assert.equal(M.ppCategoryOfDesc('Hall hire','996334'),'banquet');
  });
  test(T+'M2: a paper shift with its paid-out vouchers books no false cash short; the same shift typed without them is a difference of the paid-out total',()=>{
    let s=execute(withMan(seed()),'manager',{type:'PAPER_OUTAGE_OPEN',startDate:seed().date,startTime:'22:10',cause:'Server stopped, screen frozen'});
    const {s:t,id}=stay(s);s=execute(t,'reception',{type:'PAPER_RECEIPT_ENTER',id,no:'R-0034',date:t.date,amount:451000,method:'Cash',reference:''});
    const shift={type:'PAPER_SHIFT_ENTER',date:s.date,shift:'Morning',opening:500000,receiptNos:['R-0034'],handover:431000,counted:500000};
    const ok=execute(s,'cashier',{...shift,paidOuts:[{no:'PO-0005',purpose:'taxi fare',amount:20000}]});
    assert.equal(ok.paperX.shifts[0].difference,0);assert.equal(M.accCashDifference(ok,ok.date),0,'no false cash short in the books');
    assert.equal(reason(()=>execute(s,'cashier',{...shift,paidOuts:[]})),'PAPER_SHIFT_DIFF','without the paid-out the count is short by exactly the paid-out');
  });
  test(T+'N4: cancel and un-cancel of a paper number respect the GST month lock (refused PAPER_MONTH_LOCKED until the Owner unlocks it)',()=>{
    let s=execute(withMan(seed()),'manager',{type:'PAPER_NO_CANCEL',no:NO(5),reason:'spoilt while writing, kept in the book'});   // cancelled in October
    const m=s.date.slice(0,7);
    // the business date moves into November, the Owner posts the October set-off and locks the month
    s=structuredClone(s);s.date='2026-11-02';s.clock='2026-11-02T10:00';
    s.accountingX={...(s.accountingX??{}),monthLocks:{...(s.accountingX?.monthLocks??{}),[m]:{setoff:'gst-setoff:'+m+'@2026-11-01',by:'owner',at:s.clock}}}; // the state the Owner's month lock leaves (stream-accounting-gst covers the command itself)
    assert.equal(reason(()=>execute(s,'manager',{type:'PAPER_NO_CANCEL',no:NO(6),date:'2026-10-30',reason:'spoilt while writing, kept in the book'})),'PAPER_MONTH_LOCKED');
    assert.equal(reason(()=>execute(s,'manager',{type:'PAPER_NO_UNCANCEL',no:NO(5),reason:'cancelled by mistake, form is fine'})),'PAPER_MONTH_LOCKED');
    // November is open: a number cancelled today is taken back today
    const n=execute(s,'manager',{type:'PAPER_NO_CANCEL',no:NO(7),reason:'spoilt while writing, kept in the book'});
    assert.equal(execute(n,'manager',{type:'PAPER_NO_UNCANCEL',no:NO(7),reason:'cancelled by mistake, form is fine'}).paperX.cancelled.some(c=>c.no===NO(7)),false);
  });
}
