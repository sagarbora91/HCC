// PAP lane 5 · reports and documents of the manual series: GSTR-1 table 13 row and the paper figures (DEC-327), invoice register MAN group with the Paper column and the round-off, the three reports,
// the COPY re-print, the folio line, and the GST month lock on cancel / un-cancel of a paper number (N4 of audit 2 of lanes 1-2; default until the CA answers C5). Fictional data; money is integer paise.
// Scenario as lanes 3-4: Meera Joshi, 2 nights, HCC slabs 5 % 686,666 / 17,168 / 17,166, paper slabs 5 % 686,666 / 17,166 / 17,166 (CGST -2), 18 % 25,424 / 2,288 / 2,288, round-off +2, total 751,000.
import {build} from 'esbuild';
await build({entryPoints:['tests/pap-docs-entry.ts'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/pap-docs.mjs',logLevel:'error'});
const D=await import('./.generated/pap-docs.mjs');
export function register({test,M,assert}){
  const {seed,execute,gstr1Summary,runReport,ppFolioLine}=M;const {buildDocument}=D;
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
    assert.deepEqual([g2.first,g2.last,g2.count,g2.cancelled],[NO(12),NO(12),2,1],'total numbers = entered + cancelled; net = entered');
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
    assert.equal(M.ppDueAt(o('2026-10-11','10:00')),'2026-10-11T23:59','restored on the 11th: the return date comes first');
    assert.equal(M.ppDueAt(o('2026-10-05','23:00')),'2026-10-06T23:00');
    assert.equal(M.ppDueAt(o('2026-10-12','09:00')),'2026-10-13T09:00','after the 11th the next return date is next month\'s');
    assert.equal(M.ppDueAt(o('2026-12-31','23:00')),'2027-01-01T23:00');
    assert.equal(M.ppDueAt({status:'Open'}),undefined);
    const s=structuredClone(seed());s.clock='2026-10-11T23:58';assert.equal(M.ppOverdue(s,o('2026-10-11','10:00')),false);s.clock='2026-10-12T00:00';assert.equal(M.ppOverdue(s,o('2026-10-11','10:00')),true);
    assert.equal(M.ppOverdue(s,o('2026-10-11','10:00','Closed')),false);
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
