// PAP lanes 3-4 · paper receipts (FO-09), paper shifts (FO-10), the outage (CC-01) and its re-entry log (CC-03) (design note sections 2.7, 2.9; owner rulings DEC-326 / 327).
// Scenario (fictional, Case A: HCC's business date is still the first outage day): outage declared 22:10, first numbers M0012 / R-0021 / G-0107; Meera Joshi, 2 nights Rs 3,500.00 incl. 5 %, food Rs 210.00, laundry Rs 300.00
// (folio Rs 7,510.00): advance R-0021 Rs 3,000.00 UPI, balance R-0034 Rs 4,510.00 cash, paper invoice HPE/2627/M0012 (variance -2 paise CGST, as lanes 1-2). Paper shift "Morning": opening Rs 5,000.00, cash receipts 4,510.00,
// handed to the owner 4,510.00, counted 5,000.00, difference 0. FO-23 of the day: 1 invoice Rs 7,510.00, collections Rs 7,510.00. Money is integer paise.
export function register({test,M,assert}){
  const {seed,execute,totals,drawer,ppGapList,ppOutageBlockers,ppOutageLog,ppOverdue,ppReceipts,ppOpenOutage}=M;
  const T='[PAP34] ';
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const reason=fn=>{try{fn();}catch(e){return e.details?.reason??e.code;}return 'none';};
  const codeOf=fn=>{try{fn();}catch(e){return e.code;}return 'none';};
  const msgOf=fn=>{try{fn();}catch(e){return e.message;}return 'none';};
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const NO=n=>'HPE/2627/M'+String(n).padStart(4,'0');
  const withMan=s=>execute(s,'owner',{type:'MST_MASTER_SAVE',master:'numberSeries',row:{code:'MAN',name:'Manual bill book',document:'MAN',prefix:'HPE',start:1,padding:4,reset:'FY',activeFrom:s.date,active:true,sortOrder:80}});
  const open=s=>execute(s,'manager',{type:'PAPER_OUTAGE_OPEN',startDate:s.date,startTime:'22:10',cause:'Server stopped, screen frozen',firstInvoiceNo:NO(12),firstReceiptNo:'R-0021',firstGrcNo:'G-0107'});
  const LINES=[{desc:'Room accommodation, 2 nights',sac:'996311',qty:2,bps:500,gross:700000,taxable:666666,cgst:16666,sgst:16666},{desc:'Food (room service)',sac:'996331',qty:1,bps:500,gross:21000,taxable:20000,cgst:500,sgst:500},{desc:'Laundry',sac:'999715',qty:1,bps:1800,gross:30000,taxable:25424,cgst:2288,sgst:2288}];
  const paper=(s,over={})=>({no:NO(12),date:s.date,time:'14:05',copy:'Original',recipient:{type:'B2C',name:'Meera Joshi (fictional)'},lines:LINES.map(l=>({...l})),roundOff:2,total:751000,...over});
  /** An in-house stay with the golden folio (Rs 7,510.00 unpaid). */
  function stay(s,room='105'){
    s=execute(s,'owner',{type:'BOOK',guest:'Meera Joshi (fictional)',room,arrival:s.date,departure:addDays(s.date,2),people:1});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=333333;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Room service food',amount:20000,gst:'food'});s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:25424,gst:'laundry'});
    return {s,id};
  }
  const rcpt=(s,id,no,amount,method,over={})=>execute(s,'reception',{type:'PAPER_RECEIPT_ENTER',id,no,date:s.date,amount,method,reference:method==='Cash'?'':'UPI-REF-77',...over});
  const FO23=(s,over={})=>({type:'PAPER_OUTAGE_DAY',id:ppOpenOutage(s).id,date:s.date,invoiceCount:1,invoiceTotal:751000,collections:751000,...over});
  /** The whole golden outage day entered, outage restored (not yet closed). */
  function golden(){
    let s=open(withMan(seed()));let {s:t,id}=stay(s);s=t;
    s=rcpt(s,id,'R-0021',300000,'UPI');s=rcpt(s,id,'R-0034',451000,'Cash');
    s=execute(s,'manager',{type:'CHECKOUT',id,paper:paper(s)});
    s=execute(s,'cashier',{type:'PAPER_SHIFT_ENTER',date:s.date,shift:'Morning',from:'06:00',to:'14:00',cashier:'Desk cashier (fictional)',opening:500000,receiptNos:['R-0034'],paidOuts:[],handover:451000,counted:500000});
    s=execute(s,'reception',FO23(s));
    s=execute(s,'manager',{type:'PAPER_OUTAGE_RESTORE',id:ppOpenOutage(s).id,restoredDate:s.date,restoredTime:'16:00',note:'service restarted'});
    return {s,id};
  }

  test(T+'outage: a Manager / Owner declares it with the first numbers; one at a time; the first number must be of the manual pattern',()=>{
    const s0=withMan(seed());
    assert.equal(reason(()=>execute(s0,'reception',{type:'PAPER_OUTAGE_OPEN',cause:'Server stopped'})),'PAPER_APPROVER');
    assert.equal(reason(()=>execute(s0,'manager',{type:'PAPER_OUTAGE_OPEN',cause:'x'})),'PAPER_REASON');
    assert.equal(reason(()=>execute(s0,'manager',{type:'PAPER_OUTAGE_OPEN',cause:'Server stopped',firstInvoiceNo:'M0012'})),'PAPER_NO_FORMAT');
    assert.equal(reason(()=>execute(s0,'manager',{type:'PAPER_OUTAGE_OPEN',cause:'Server stopped',firstReceiptNo:'21'})),'PAPER_RECEIPT_NO');
    const s=open(s0),o=ppOpenOutage(s);
    assert.deepEqual([o.serial,o.status,o.firstInvoiceNo,o.firstReceiptNo,o.firstGrcNo],[1,'Open',NO(12),'R-0021','G-0107']);
    assert.equal(reason(()=>open(s)),'PAPER_OUTAGE_STATUS');
  });
  test(T+'PAPER_NOT_OUTAGE: once an outage is on record a paper document needs an open outage covering its date; with none on record nothing changes',()=>{
    let s=open(withMan(seed()));const {s:t,id}=stay(s);s=t;
    s=execute(s,'cashier',{type:'PAYMENT',id,amount:totals(bk(s,id)).balance,method:'UPI',reference:'PAP34-NOT-OUTAGE'});
    assert.equal(codeOf(()=>rcpt(s,id,'R-0021',300000,'UPI',{date:addDays(s.date,-1)})),'DAY_CLOSED','an earlier closed day needs the Owner\'s reopen');
    // an outage that is closed no longer takes paper documents
    const closed=structuredClone(s);ppOpenOutage(closed).status='Closed';
    assert.equal(reason(()=>rcpt(closed,id,'R-0021',300000,'UPI')),'PAPER_NOT_OUTAGE');
    assert.equal(reason(()=>execute(closed,'manager',{type:'CHECKOUT',id,paper:paper(closed)})),'PAPER_NOT_OUTAGE');
    // no outage on record (lanes 1-2 behaviour): fine
    const {s:plain,id:pid}=stay(withMan(seed()));assert.equal(bk(rcpt(plain,pid,'R-0021',300000,'UPI'),pid).receipts.at(-1).paperNo,'R-0021');
  });
  test(T+'paper receipt: stored with its number, paper date and reference; counts toward the folio; duplicate, format, method, reference and stay rules; never in the live drawer',()=>{
    let s=open(withMan(seed()));const {s:t,id}=stay(s);s=t;const drawerBefore=drawer(s),fol=totals(bk(s,id));
    const u=rcpt(s,id,'R-0021',300000,'UPI');const r=bk(u,id).receipts.at(-1);
    assert.deepEqual([r.paperNo,r.paperDate,r.amount,r.method,r.kind,r.date],['R-0021',s.date,300000,'UPI','payment',s.date]);assert.equal(totals(bk(u,id)).balance,fol.balance-300000);
    const c=rcpt(u,id,'r-0034',451000,'Cash');assert.equal(bk(c,id).receipts.at(-1).paperNo,'R-0034','case and spaces normalised');
    assert.equal(drawer(c),drawerBefore,'a paper cash receipt is not in the live drawer');
    assert.equal(totals(bk(c,id)).balance,0);
    assert.equal(reason(()=>rcpt(u,id,'R-0021',1000,'UPI')),'PAPER_RECEIPT_DUP');
    for(const bad of ['','0021','R-21','RC-0021','R-1234567'])assert.equal(reason(()=>rcpt(u,id,bad,1000,'UPI')),'PAPER_RECEIPT_NO',bad);
    assert.equal(codeOf(()=>rcpt(s,id,'R-0022',1000,'UPI',{reference:''})),'VALIDATION','a UPI receipt needs its reference');
    assert.equal(codeOf(()=>rcpt(s,id,'R-0022',0,'UPI')),'VALIDATION');
    assert.equal(codeOf(()=>execute(s,'housekeeper',{type:'PAPER_RECEIPT_ENTER',id,no:'R-0022',date:s.date,amount:1000,method:'UPI',reference:'x'})),'FORBIDDEN');
    assert.equal(reason(()=>rcpt(s,id,'R-0022',1000,'UPI',{date:addDays(s.date,1)})),'PAPER_DATE_AHEAD');
  });
  test(T+'paper shift: a closed FO-10 sheet; expected = opening + cash receipts - paid-outs - handover; a difference needs a reason; above the Manager limit the Owner; each receipt on one shift only',()=>{
    let {s,id}=golden();
    const sh=s.paperX.shifts[0];assert.deepEqual([sh.expected,sh.counted,sh.difference,sh.handover,sh.receiptNos],[500000,500000,0,451000,['R-0034']]);
    const t=open(withMan(seed()));let {s:u,id:i}=stay(t);u=rcpt(u,i,'R-0034',451000,'Cash');u=rcpt(u,i,'R-0021',300000,'UPI');
    const E=over=>({type:'PAPER_SHIFT_ENTER',date:u.date,shift:'Morning',opening:500000,receiptNos:['R-0034'],paidOuts:[],handover:451000,counted:500000,...over});
    assert.equal(reason(()=>execute(u,'cashier',E({counted:499000}))),'PAPER_SHIFT_DIFF','short by Rs 10 with no reason');
    const short=execute(u,'cashier',E({counted:499000,differenceReason:'a Rs 10 note was missing at the count'}));assert.equal(short.paperX.shifts[0].difference,-1000);
    assert.equal(reason(()=>execute(u,'cashier',E({counted:400000,differenceReason:'a big shortage, counted twice'}))),'PAPER_SHIFT_DIFF','above the Manager limit: the Owner decides');
    assert.equal(execute(u,'owner',E({counted:400000,differenceReason:'a big shortage, counted twice'})).paperX.shifts[0].difference,-100000);
    assert.equal(reason(()=>execute(u,'cashier',E({receiptNos:['R-0021']}))),'PAPER_SHIFT','a UPI receipt is not cash');
    assert.equal(reason(()=>execute(u,'cashier',E({receiptNos:['R-9999']}))),'PAPER_SHIFT');
    assert.equal(reason(()=>execute(short,'cashier',E({shift:'Evening'}))),'PAPER_SHIFT','R-0034 is already on the morning shift');
    assert.equal(reason(()=>execute(short,'cashier',E())),'PAPER_SHIFT','the morning shift is entered once');
    const paidOut=execute(u,'cashier',E({paidOuts:[{no:'PO-0005',purpose:'taxi fare',amount:20000}],handover:431000}));assert.equal(paidOut.paperX.shifts[0].expected,500000);
    assert.equal(codeOf(()=>execute(u,'housekeeper',E())),'FORBIDDEN');
  });
  test(T+'GOLDEN day: re-entry log (CC-03), gap list, close blockers, Manager closes, the Owner countersigns',()=>{
    let {s,id}=golden();const o=ppOpenOutage(s);
    assert.equal(o.status,'Restored');assert.deepEqual(ppOutageBlockers(s,o),{hard:[],totals:[]},'everything entered, nothing pending, FO-23 agrees');
    const log=ppOutageLog(s,o);
    assert.equal(log.rows.filter(r=>r.type==='shift').length,1,'D29-T3: the paper shift sheet is a row of the log');
    assert.deepEqual(log.rows.filter(r=>r.type!=='shift').map(r=>[r.type,r.no,r.amount,r.status]),[['invoice',NO(12),751000,'Confirmed'],['receipt','R-0021',300000,'Entered'],['receipt','R-0034',451000,'Entered']]);
    assert.deepEqual([log.manualTotal,log.hccTotal,log.gaps],[751000,751000,[]]);
    assert.equal(reason(()=>execute(s,'reception',{type:'PAPER_OUTAGE_CLOSE',id:o.id})),'PAPER_APPROVER');
    const m=execute(s,'manager',{type:'PAPER_OUTAGE_CLOSE',id:o.id});const c=m.paperX.outages[0];
    assert.deepEqual([c.status,c.closedBy,c.countersignedBy],['Closed','manager',undefined]);
    assert.equal(reason(()=>execute(m,'manager',{type:'PAPER_OUTAGE_COUNTERSIGN',id:o.id})),'PAPER_APPROVER');
    const k=execute(m,'owner',{type:'PAPER_OUTAGE_COUNTERSIGN',id:o.id});assert.equal(k.paperX.outages[0].countersignedBy,'owner');
    assert.equal(execute(s,'owner',{type:'PAPER_OUTAGE_CLOSE',id:o.id}).paperX.outages[0].countersignedBy,'owner','the Owner closes and countersigns in one step');
    assert.equal(ppOpenOutage(m),undefined);
    const {s:z,id:zid}=stay(m,'106');assert.equal(reason(()=>rcpt(z,zid,'R-0050',1000,'UPI')),'PAPER_NOT_OUTAGE','a closed outage takes no more paper documents');
  });
  test(T+'close blockers: a number gap, a Pending invoice, a cash receipt on no shift, a missing FO-23 day: each refuses the close and says which',()=>{
    let s=open(withMan(seed()));const {s:t,id}=stay(s);s=t;
    s=rcpt(s,id,'R-0021',300000,'UPI');s=rcpt(s,id,'R-0034',451000,'Cash');
    s=execute(s,'reception',{type:'CHECKOUT',id,paper:paper(s,{no:NO(15)})}); // Pending, M0012-M0014 never used
    s=execute(s,'manager',{type:'PAPER_OUTAGE_RESTORE',id:ppOpenOutage(s).id,restoredDate:s.date});
    let o=ppOpenOutage(s);
    assert.deepEqual(ppGapList(s,o),[NO(12),NO(13),NO(14)],'the outage started at M0012: M0012 to M0014 are neither entered nor cancelled');
    const b=ppOutageBlockers(s,o).hard.join(' | ');
    for(const re of [/waits for confirmation/,/M0012 is neither/,/M0014 is neither/,/R-0034 is on no paper shift/,new RegExp('FO-23\\) of '+s.date)])assert.match(b,re);
    assert.equal(reason(()=>execute(s,'owner',{type:'PAPER_OUTAGE_CLOSE',id:o.id,reason:'close it anyway please'})),'PAPER_OUTAGE_OPEN_ITEMS','the Owner cannot close over hard items');
    assert.match(msgOf(()=>execute(s,'manager',{type:'PAPER_OUTAGE_CLOSE',id:o.id})),/cannot be closed yet/);
    // clear them one by one
    s=execute(s,'manager',{type:'PAPER_INVOICE_CONFIRM',id});
    for(const n of [12,13,14])s=execute(s,'manager',{type:'PAPER_NO_CANCEL',no:NO(n),reason:'forms spoilt while writing, kept'});
    assert.deepEqual(ppGapList(s,o),[]);
    s=execute(s,'cashier',{type:'PAPER_SHIFT_ENTER',date:s.date,shift:'Morning',opening:500000,receiptNos:['R-0034'],paidOuts:[],handover:451000,counted:500000});
    s=execute(s,'reception',FO23(s,{invoiceCount:1,invoiceTotal:751000,collections:751000}));
    o=ppOpenOutage(s);assert.deepEqual(ppOutageBlockers(s,o).hard,[]);assert.equal(execute(s,'manager',{type:'PAPER_OUTAGE_CLOSE',id:o.id}).paperX.outages[0].status,'Closed');
  });
  test(T+'FO-23 totals that differ from HCC: a Manager cannot close; the Owner closes with the difference explained (recorded)',()=>{
    let {s}=golden();s=execute(s,'reception',FO23(s,{invoiceTotal:750000,collections:751100}));const o=ppOpenOutage(s);
    const b=ppOutageBlockers(s,o);assert.equal(b.hard.length,0);assert.equal(b.totals.length,2);assert.match(b.totals.join('|'),/paper invoices 1 for .*7,500.*HCC 1 for .*7,510/);
    assert.equal(reason(()=>execute(s,'manager',{type:'PAPER_OUTAGE_CLOSE',id:o.id})),'PAPER_OUTAGE_OPEN_ITEMS');
    assert.equal(reason(()=>execute(s,'owner',{type:'PAPER_OUTAGE_CLOSE',id:o.id})),'PAPER_REASON');
    const c=execute(s,'owner',{type:'PAPER_OUTAGE_CLOSE',id:o.id,reason:'the paper summary was added up wrongly'}).paperX.outages[0];
    assert.deepEqual([c.status,c.closeReason],['Closed','the paper summary was added up wrongly']);
  });
  test(T+'the 24-hour re-entry clock: overdue after restoration + 24 h, shown, never blocking an entry',()=>{
    let {s}=golden();const o=ppOpenOutage(s);assert.equal(ppOverdue(s,o),false);
    const late=structuredClone(s);late.clock=addDays(s.date,2)+'T09:00';assert.equal(ppOverdue(late,ppOpenOutage(late)),true);
    const {s:z,id:zid}=stay(late,'106');assert.equal(bk(rcpt(z,zid,'R-0050',100,'UPI'),zid).receipts.at(-1).paperNo,'R-0050','overdue: shown red, never blocking');
  });

  // ───────── audit fix round 2 (lanes 3-4) ─────────
  const advance=s=>{const c=structuredClone(s);c.closedDates.push(c.date);c.date=addDays(c.date,1);return c;}; // the business date moves one day (stands in for the day close)
  test(T+'M1 two-day outage: declared on day 1, restored on day 3 while the business date is still day 1; days 1, 2 and 3 are entered in order, FO-23 for all three days, closed and countersigned',()=>{
    let s=open(withMan(seed()));const d1=s.date,d2=addDays(d1,1),d3=addDays(d1,2),oid=ppOpenOutage(s).id;
    let {s:t,id}=stay(s);s=t;
    s=rcpt(s,id,'R-0021',300000,'UPI');s=rcpt(s,id,'R-0034',451000,'Cash');
    s=execute(s,'manager',{type:'CHECKOUT',id,paper:paper(s)});
    s=execute(s,'cashier',{type:'PAPER_SHIFT_ENTER',date:d1,shift:'Morning',opening:500000,receiptNos:['R-0034'],paidOuts:[],handover:451000,counted:500000});
    s=execute(s,'reception',FO23(s));
    // HCC comes back on day 3; nobody could close a day meanwhile, so the business date is still day 1 (the plan's case A)
    s=structuredClone(s);s.clock=d3+'T09:00';assert.equal(s.date,d1);
    assert.equal(reason(()=>execute(s,'manager',{type:'PAPER_OUTAGE_RESTORE',id:oid,restoredDate:addDays(d3,1)})),'PAPER_OUTAGE_STATUS','not after the calendar day');
    s=execute(s,'manager',{type:'PAPER_OUTAGE_RESTORE',id:oid,restoredDate:d3,restoredTime:'09:00'});
    assert.equal(ppOpenOutage(s).restoredDate,d3);assert.equal(ppOverdue(s,ppOpenOutage(s)),false);
    const late=structuredClone(s);late.clock=addDays(d3,1)+'T10:00';assert.equal(ppOverdue(late,ppOpenOutage(late)),true,'the 24-hour clock runs from the true restoration (day 3, 09:00)');
    assert.deepEqual(ppOutageBlockers(s,ppOpenOutage(s)).hard.map(x=>x.replace(/\d{4}-\d{2}-\d{2}/,'D')),['The paper day summary (FO-23) of D is not entered','The paper day summary (FO-23) of D is not entered'],'days 2 and 3 are still to type');
    // day 2: the business date moves on, nothing happened, FO-23 zero
    s=advance(s);s=execute(s,'reception',FO23(s,{date:d2,invoiceCount:0,invoiceTotal:0,collections:0}));
    // day 3: a second stay, entered on its own paper date
    s=advance(s);assert.equal(s.date,d3);
    const {s:u,id:id2}=stay(s,'106');s=u;
    s=rcpt(s,id2,'R-0035',300000,'UPI');s=rcpt(s,id2,'R-0036',451000,'Cash');
    s=execute(s,'manager',{type:'CHECKOUT',id:id2,paper:paper(s,{no:NO(13)})});
    s=execute(s,'cashier',{type:'PAPER_SHIFT_ENTER',date:d3,shift:'Morning',opening:500000,receiptNos:['R-0036'],paidOuts:[],handover:451000,counted:500000});
    s=execute(s,'reception',FO23(s,{date:d3}));
    const o=ppOpenOutage(s);assert.deepEqual(ppOutageBlockers(s,o),{hard:[],totals:[]});
    assert.deepEqual(o.days.map(d=>[d.date,d.invoiceCount,d.invoiceTotal,d.collections]),[[d1,1,751000,751000],[d2,0,0,0],[d3,1,751000,751000]]);
    s=execute(s,'manager',{type:'PAPER_OUTAGE_CLOSE',id:o.id});s=execute(s,'owner',{type:'PAPER_OUTAGE_COUNTERSIGN',id:o.id});
    assert.deepEqual([s.paperX.outages[0].status,s.paperX.outages[0].countersignedBy,s.paperX.outages[0].restoredDate],['Closed','owner',d3]);
    // note 2: the next outage cannot start on or before the last restoration date
    s=advance(s);const next=addDays(d3,1);assert.equal(s.date,next);
    assert.equal(reason(()=>execute(s,'manager',{type:'PAPER_OUTAGE_OPEN',startDate:d3,cause:'Server stopped again'})),'PAPER_OUTAGE_START');
    assert.equal(ppOpenOutage(execute(s,'manager',{type:'PAPER_OUTAGE_OPEN',startDate:s.date,cause:'Server stopped again'})).serial,2);
  });
  test(T+'R1: a second outage may start on the restoration day at or after the restored time; each document of the shared day belongs to the outage open when it was entered, and each outage counts only its own',()=>{
    let {s}=golden();const d=s.date,o1=ppOpenOutage(s).id;
    s=structuredClone(s);s.clock=d+'T16:30';
    s=execute(s,'manager',{type:'PAPER_OUTAGE_CLOSE',id:o1});s=execute(s,'owner',{type:'PAPER_OUTAGE_COUNTERSIGN',id:o1});
    // restored 16:00: a second outage before that time, or with no time, is refused; at 18:00 it is accepted
    s.clock=d+'T18:05';
    assert.equal(reason(()=>execute(s,'manager',{type:'PAPER_OUTAGE_OPEN',startDate:d,startTime:'15:00',cause:'Server stopped again'})),'PAPER_OUTAGE_START');
    assert.equal(reason(()=>execute(s,'manager',{type:'PAPER_OUTAGE_OPEN',startDate:d,cause:'Server stopped again'})),'PAPER_OUTAGE_START');
    assert.equal(reason(()=>execute(s,'manager',{type:'PAPER_OUTAGE_OPEN',startDate:addDays(d,-1),startTime:'18:00',cause:'Server stopped again'})),'PAPER_OUTAGE_START');
    s=execute(s,'manager',{type:'PAPER_OUTAGE_OPEN',startDate:d,startTime:'18:00',cause:'Server stopped again',firstInvoiceNo:NO(13),firstReceiptNo:'R-0040'});
    const o2=ppOpenOutage(s);assert.equal(o2.serial,2);
    // the evening documents of the same day are entered into the second outage
    let {s:t,id}=stay(s,'106');s=t;
    s=rcpt(s,id,'R-0040',751000,'UPI');s=execute(s,'manager',{type:'CHECKOUT',id,paper:paper(s,{no:NO(13)})});
    s=execute(s,'reception',FO23(s));
    s=execute(s,'manager',{type:'PAPER_OUTAGE_RESTORE',id:o2.id,restoredDate:d,restoredTime:'20:00'});
    const a=s.paperX.outages.find(x=>x.id===o1),b=s.paperX.outages.find(x=>x.id===o2.id);
    // each outage sees only its own documents: no gaps, no day-total difference, one log row of each kind
    assert.deepEqual([ppGapList(s,a),ppGapList(s,b)],[[],[]]);
    assert.deepEqual(ppOutageBlockers(s,a),{hard:[],totals:[]});assert.deepEqual(ppOutageBlockers(s,b),{hard:[],totals:[]});
    assert.deepEqual([ppOutageLog(s,a).rows.filter(r=>r.type==='invoice').map(r=>r.no),ppOutageLog(s,b).rows.filter(r=>r.type==='invoice').map(r=>r.no)],[[NO(12)],[NO(13)]]);
    assert.deepEqual([ppOutageLog(s,a).rows.filter(r=>r.type==='receipt').map(r=>r.no).sort(),ppOutageLog(s,b).rows.filter(r=>r.type==='receipt').map(r=>r.no)],[['R-0021','R-0034'],['R-0040']]);
    s=execute(s,'manager',{type:'PAPER_OUTAGE_CLOSE',id:b.id});s=execute(s,'owner',{type:'PAPER_OUTAGE_COUNTERSIGN',id:b.id});
    assert.deepEqual(s.paperX.outages.map(x=>x.status),['Closed','Closed']);
  });
  test(T+'S1: every paper check-out door needs an open outage once one is on record; a Needed row already marked takes its number without the guard',()=>{
    let s=open(withMan(seed()));let {s:t,id}=stay(s);s=t;
    s=execute(s,'cashier',{type:'PAYMENT',id,amount:totals(bk(s,id)).balance,method:'UPI',reference:'PAP34-S1'});
    const closed=structuredClone(s);ppOpenOutage(closed).status='Closed';
    assert.equal(reason(()=>execute(closed,'reception',{type:'CHECKOUT',id,paperNeeded:true})),'PAPER_NOT_OUTAGE');
    assert.equal(reason(()=>execute(closed,'manager',{type:'CHECKOUT',id,paper:paper(closed)})),'PAPER_NOT_OUTAGE');
    // inside the outage: the stay is marked; a Pending entry rejected after the outage was restored goes back to Needed and still takes a corrected entry
    s=execute(s,'reception',{type:'CHECKOUT',id,paper:paper(s)});s=execute(s,'manager',{type:'PAPER_INVOICE_REJECT',id,reason:'number misread from the carbon copy'});
    assert.equal(bk(s,id).paperInvoiceNeeded,s.date);
    s=execute(s,'manager',{type:'PAPER_OUTAGE_RESTORE',id:ppOpenOutage(s).id,restoredDate:s.date});
    const late=structuredClone(s);ppOpenOutage(late).status='Closed'; // even with the outage gone from the open state, the row marked inside it takes its number (it is the one door that skips the guard)
    assert.equal(bk(execute(late,'reception',{type:'PAPER_INVOICE_ENTER',id,paper:paper(late,{no:NO(14)})}),id).paperInvoice.no,NO(14));
    assert.equal(bk(execute(s,'reception',{type:'PAPER_INVOICE_ENTER',id,paper:paper(s,{no:NO(14)})}),id).paperInvoice.status,'Pending');
  });
  test(T+'S2: a payment-type correction on a paper receipt is refused PAPER_RECEIPT_CORRECT with a plain message',()=>{
    let s=open(withMan(seed()));const {s:t,id}=stay(s);s=t;s=rcpt(s,id,'R-0034',451000,'Cash');
    const rid=bk(s,id).receipts.find(r=>r.paperNo).id;
    const e=()=>execute(s,'manager',{type:'PAYMENT_TYPE_CORRECT',id,receiptId:rid,method:'UPI',reference:'UPI-REF-1',reason:'paid by UPI, written as cash'});
    assert.equal(reason(e),'PAPER_RECEIPT_CORRECT');assert.match(msgOf(e),/written on paper/);
  });
  test(T+'S3: a paper shift difference is booked like a live one (cash short on the paper date); the handover and paid-outs are NOT booked',()=>{
    let {s}=golden();const d=s.date;assert.equal(M.accCashDifference(s,d),0);
    let u=open(withMan(seed()));const {s:t,id}=stay(u);u=rcpt(t,id,'R-0034',451000,'Cash');
    u=execute(u,'cashier',{type:'PAPER_SHIFT_ENTER',date:u.date,shift:'Morning',opening:500000,receiptNos:['R-0034'],paidOuts:[{no:'PO-0005',purpose:'taxi fare',amount:20000}],handover:431000,counted:499000,differenceReason:'a Rs 10 note was missing at the count'});
    assert.equal(M.accCashDifference(u,u.date),-1000,'short by Rs 10: only the difference is booked, never the handover (431,000) or the paid-out (20,000)');
    assert.ok(M.accVouchers(u,u.date).some(v=>/Cash short/.test(v.narration)));
  });
  test(T+'S4: paper cash counts toward the Rs 2,00,000 day total; crossing it is warned and recorded, never refused',()=>{
    let s=open(withMan(seed()));const {s:t,id}=stay(s);s=t;
    const out=execute(s,'reception',{type:'PAPER_RECEIPT_ENTER',id,no:'R-0090',date:s.date,amount:21000000,method:'Cash',reference:''});
    assert.equal(bk(out,id).receipts.at(-1).paperNo,'R-0090','recorded');
    assert.match(out.audit[0].detail,/WARNING/,'the warning is in the audit line');
    const small=execute(s,'reception',{type:'PAPER_RECEIPT_ENTER',id,no:'R-0091',date:s.date,amount:100000,method:'Cash',reference:''});assert.doesNotMatch(small.audit[0].detail,/WARNING/);
  });
}
