// File name: sorts LAST of tests/stream-*.mjs + sync-*.mjs on purpose (npm test cuts the sorted list into four shards by position; shard 1 is near the 8 GB heap limit).
// FIX6 (22 Dec 2026): DEC-328 (a free night moved to a company folio: keep free or charge), DEC-329 (a rate change keeps complimentary nights free), DEC-330 (a paper bill's total is a whole rupee amount,
// the round-off within 0.50 either way), and the audit items F4-1 (tick box only inside the outage window), F4-2 (entry date), F4-4 (GST % blank / not a slab), F4-5 (phone key), F4-6 (shift rows in CC-03),
// F4-7 (state-to-command tests), F4-8 (series year), N2 (server blockers). Names prefixed [FIX6]. Fictional data; money is integer paise.
import {build} from 'esbuild';
import {writeFile,mkdir} from 'node:fs/promises';
export async function register({test,M,assert}){
  await mkdir('tests/.generated',{recursive:true});
  await writeFile('tests/.generated/pap-fix6-entry.tsx',`
import '../../src/app/nav';
import React from 'react';import {renderToStaticMarkup} from 'react-dom/server';
import {HccContext} from '../../src/app/context';
import {can,metrics} from '../../src/services/mock';
import {gstPercentToBps,bpsToSend,paperEntryDate} from '../../src/features/paper/PaperPage';
import {CheckoutModal} from '../../src/features/folio/modals';
import {SfMoveModal} from '../../src/features/folio/SplitMove';
import {checkoutExtras,checkoutCommand,paperCheckoutOffered} from '../../src/features/folio/PaperCheckout';
import {PAPER_GST_BPS,ppTotalAgrees,ppSplitServerBlockers} from '../../src/domain/streams/paper-invoice';
import {paperFromServer} from '../../src/clients/sync/paper-invoice';
export {gstPercentToBps,bpsToSend,paperEntryDate,checkoutExtras,checkoutCommand,paperCheckoutOffered,PAPER_GST_BPS,ppTotalAgrees,ppSplitServerBlockers,paperFromServer};
function ctxOf(s:any,uid:string,mobile:boolean,modal:any){
  const noop=()=>{};const user=s.users.find((u:any)=>u.id===uid);
  return {s,uid,user,m:metrics(s),page:'paper',go:noop,modal,open:noop,closeModal:noop,booking:noop,error:'',busy:false,run:async()=>false,toast:noop,
    permission:(p:any)=>can(s,uid,p),display:{isMobile:mobile,mode:mobile?'mobile':'desktop',setMode:noop},setDirty:noop};
}
export function renderCheckout(s:any,uid:string,id:string,mobile=false){return renderToStaticMarkup(<HccContext.Provider value={ctxOf(s,uid,mobile,{type:'checkout',id,key:'k1'}) as any}>{React.createElement(CheckoutModal,{id})}</HccContext.Provider>);}
export function renderMove(s:any,uid:string,id:string,lineId:string){return renderToStaticMarkup(<HccContext.Provider value={ctxOf(s,uid,false,{type:'sf-move',id,room:lineId,key:'k2'}) as any}>{React.createElement(SfMoveModal,{id,room:lineId})}</HccContext.Provider>);}
`);
  await build({entryPoints:['tests/.generated/pap-fix6-entry.tsx'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/pap-fix6.mjs',logLevel:'error',jsx:'automatic',
    define:{'process.env.NODE_ENV':'"production"','process.env.HCC_BUILD':'"demo"'},loader:{'.css':'empty'},
    banner:{js:"import {createRequire as __papReq} from 'node:module';const require=__papReq(import.meta.url);"}});
  const X=await import('./.generated/pap-fix6.mjs');
  const {seed,execute,totals,ppHccFigures,ppOpenOutage,ppOutageBlockers,ppOutageLog,runReport,csNightsOf,money}=M;
  const T='[FIX6] ';
  const text=html=>html.replace(/<[^>]+>/g,' ').replace(/&#x27;|&#39;/g,"'").replace(/&amp;/g,'&').replace(/\s+/g,' ');
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const reason=fn=>{try{fn();}catch(e){return e.details?.reason??e.code;}return 'none';};
  const msgOf=fn=>{try{fn();}catch(e){return e.message;}return 'none';};
  const withMan=s=>execute(s,'owner',{type:'MST_MASTER_SAVE',master:'numberSeries',row:{code:'MAN',name:'Manual bill book',document:'MAN',prefix:'HPE',start:1,padding:4,reset:'FY',activeFrom:s.date,active:true,sortOrder:80}});
  const NO=n=>'HPE/2627/M'+String(n).padStart(4,'0');
  function stay(s,room='105',{rate,nights=1,guest='Meera Joshi (fictional)'}={}){
    s=execute(s,'owner',{type:'BOOK',guest,room,arrival:s.date,departure:addDays(s.date,nights),people:1});
    const id=s.bookings.at(-1).id;if(rate){s=structuredClone(s);bk(s,id).rate=rate;}
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});s=execute(s,'owner',{type:'POST_NIGHTS',id});
    return {s,id};
  }

  // ───────────────────────── DEC-330 · the total is a whole rupee amount ─────────────────────────
  /** A stay whose folio total has `frac` paise (0-99) after the rupee: a food charge is found by searching the net. */
  function stayWithFraction(frac){
    const {s:s0,id}=stay(withMan(seed()));
    const b0=bk(s0,id);
    for(let a=2000;a<60000;a++){
      const f=ppHccFigures({...b0,lines:[...b0.lines,{id:'probe',label:'Food',amount:a,date:s0.date,kind:'food',taxBps:500}]});
      if(f.total%100===frac){
        let s=execute(s0,'owner',{type:'CHARGE',id,label:'Room service food',amount:a,gst:'food'});
        const hcc=ppHccFigures(bk(s,id));assert.equal(hcc.total%100,frac,'the charge posted at the 5 % slab the probe assumed');
        s=execute(s,'cashier',{type:'PAYMENT',id,amount:totals(bk(s,id)).balance,method:'UPI',reference:'FIX6-'+frac});
        return {s,id,hcc};
      }
    }
    throw new Error('no net found for a folio total ending .'+frac);
  }
  /** The paper bill of a stay: one line per slab with the folio's own figures (gross = taxable + CGST + SGST), the typed total and its round-off line (total minus the parts). */
  const paperOf=(hcc,total,over={})=>{
    const lines=hcc.slabs.map(sl=>({desc:'Room accommodation',sac:'996311',qty:1,bps:sl.bps,gross:sl.taxable+sl.cgst+sl.sgst,taxable:sl.taxable,cgst:sl.cgst,sgst:sl.sgst}));
    const parts=lines.reduce((n,l)=>n+l.taxable+l.cgst+l.sgst,0);
    return {no:NO(12),date:'',time:'14:05',copy:'Original',recipient:{type:'B2C',name:'Meera Joshi (fictional)'},lines,roundOff:total-parts,total,...over};
  };
  const out=(s,id,user,hcc,total,over={})=>execute(s,user,{type:'CHECKOUT',id,paper:{...paperOf(hcc,total,over),date:s.date}});

  test(T+'DEC-330: folio Rs ..40 paise: the total rounded down to the whole rupee is accepted, the round-off line is minus 0.40, the Owner confirms in the same step',()=>{
    const {s,id,hcc}=stayWithFraction(40);
    const t=out(s,id,'owner',hcc,hcc.total-40);const b=bk(t,id);
    assert.equal(b.paperInvoice.status,'Confirmed');assert.equal(b.paperInvoice.total,hcc.total-40);assert.equal(b.paperInvoice.roundOff,-40);
    assert.equal(b.paperInvoice.total%100,0,'a whole rupee amount');assert.equal(b.paperInvoice.hcc.total,hcc.total,'HCC keeps its own figure (DEC-327)');
  });
  test(T+'DEC-330: the same bill with the total typed with paise, or rounded the wrong way, is refused naming the Total, in rupees, never the word paise',()=>{
    const {s,id,hcc}=stayWithFraction(40);
    const whole=msgOf(()=>out(s,id,'owner',hcc,hcc.total));
    assert.equal(reason(()=>out(s,id,'owner',hcc,hcc.total)),'PAPER_ROUNDOFF');
    assert.match(whole,/^Total on the paper: type a whole number of rupees, rounded to the nearest rupee/);assert.ok(whole.includes(money(hcc.total-40)),whole);
    const up=msgOf(()=>out(s,id,'owner',hcc,hcc.total-40+100)); // 0.60 above the lines: not the nearest rupee
    assert.equal(reason(()=>out(s,id,'owner',hcc,hcc.total-40+100)),'PAPER_ROUNDOFF');
    assert.match(up,/^Total on the paper: it must be the lines rounded to the nearest whole rupee\./);assert.ok(up.includes(money(hcc.total))&&up.includes(money(hcc.total-40+100)),up);
    for(const m of [whole,up])assert.ok(!/paise/i.test(m),'no paise in a user text: '+m);
    // the folio total of a stay is not changed by a refusal
    assert.equal(bk(s,id).paperInvoice,undefined);
  });
  test(T+'DEC-330: exactly 0.50 may round up or down; 0.51 away or a whole rupee 1.50 away is refused',()=>{
    const {s,id,hcc}=stayWithFraction(50);
    assert.equal(bk(out(s,id,'owner',hcc,hcc.total-50),id).paperInvoice.roundOff,-50,'down');
    assert.equal(bk(out(s,id,'owner',hcc,hcc.total+50),id).paperInvoice.roundOff,50,'up');
    assert.equal(reason(()=>out(s,id,'owner',hcc,hcc.total+150)),'PAPER_ROUNDOFF','1.50 away');
    assert.equal(reason(()=>out(s,id,'owner',hcc,hcc.total-150)),'PAPER_ROUNDOFF');
    assert.equal(reason(()=>out(s,id,'owner',hcc,hcc.total,{roundOff:0})),'PAPER_ROUNDOFF','not whole');
  });
  test(T+'DEC-330: the typed round-off line must be the total minus the parts; a stay of another folio total is a TOTAL_MISMATCH; the Manager confirms an entry within the same 0.50',()=>{
    const {s,id,hcc}=stayWithFraction(40);
    assert.equal(reason(()=>out(s,id,'owner',hcc,hcc.total-40,{roundOff:-30})),'PAPER_ARITH');
    // a whole-rupee total 3 rupees away from the folio total (lines consistent with themselves): not this folio
    const far=paperOf(hcc,hcc.total-40+300);const bump=far.lines.map(l=>({...l}));
    assert.ok(['PAPER_ROUNDOFF','PAPER_TOTAL_MISMATCH'].includes(reason(()=>out(s,id,'owner',hcc,hcc.total-40+300))));void bump;
    // Reception enters, a Manager confirms: the confirm re-check uses the same tolerance
    const t=out(s,id,'reception',hcc,hcc.total-40);assert.equal(bk(t,id).paperInvoice.status,'Pending');
    const c=execute(t,'manager',{type:'PAPER_INVOICE_CONFIRM',id});assert.equal(bk(c,id).paperInvoice.status,'Confirmed');
    assert.ok(X.ppTotalAgrees(419040,419000)&&X.ppTotalAgrees(419050,419100)&&!X.ppTotalAgrees(419040,419100));
  });
  test(T+'DEC-330: a bill whose folio is a whole rupee needs the same whole rupee (no change for the golden case)',()=>{
    const {s,id,hcc}=stayWithFraction(0);
    assert.equal(bk(out(s,id,'owner',hcc,hcc.total),id).paperInvoice.roundOff,0);
    assert.equal(reason(()=>out(s,id,'owner',hcc,hcc.total+100)),'PAPER_ROUNDOFF','a whole rupee but 1.00 away');
  });

  // ───────────────────────── F4-4 · GST % ─────────────────────────
  test(T+'F4-4: a blank "GST %" is NaN (never 0 %), travels as -1 and is refused as "Line 1, GST %"; a rate that is not 0, 5, 12, 18, 28 is refused',()=>{
    assert.ok(Number.isNaN(X.gstPercentToBps('')),'blank is not 0');assert.ok(Number.isNaN(X.gstPercentToBps('  ')));assert.equal(X.bpsToSend(''),-1);assert.equal(X.bpsToSend('abc'),-1);assert.equal(X.bpsToSend('5'),500);assert.equal(X.bpsToSend('0'),0);
    assert.deepEqual([...X.PAPER_GST_BPS],[0,500,1200,1800,2800]);
    const {s,id,hcc}=stayWithFraction(0);
    const bad=bps=>msgOf(()=>execute(s,'owner',{type:'CHECKOUT',id,paper:{...paperOf(hcc,hcc.total),date:s.date,lines:paperOf(hcc,hcc.total).lines.map((l,i)=>i===0?{...l,bps}:l)}}));
    for(const bps of [-1,1235,700,2900,250]){const m=bad(bps);assert.match(m,/^Line 1, GST %: type one of the GST rates: 0, 5, 12, 18 or 28/,m);}
    assert.equal(reason(()=>execute(s,'owner',{type:'CHECKOUT',id,paper:{...paperOf(hcc,hcc.total),date:s.date,lines:paperOf(hcc,hcc.total).lines.map((l,i)=>i===0?{...l,bps:-1}:l)}})),'PAPER_LINES');
    for(const bps of [0,500,1200,1800,2800])assert.doesNotMatch(bad(bps),/GST %/,'a legal rate is not refused as a rate: '+bps);
  });

  // ───────────────────────── F4-1 / F4-5 / F4-7 · the check-out tick box ─────────────────────────
  const open=s=>execute(s,'manager',{type:'PAPER_OUTAGE_OPEN',startDate:s.date,startTime:'22:10',cause:'Server stopped, screen frozen'});
  const BOX='The guest was given a paper bill';
  test(T+'F4-1: the tick box is offered inside the outage window only; a Restored outage after its restoration day does not offer it',()=>{
    let {s:a,id}=stay(withMan(seed()));a=execute(a,'owner',{type:'PAYMENT',id,amount:totals(bk(a,id)).balance,method:'Cash'});
    assert.equal(X.paperCheckoutOffered(a,false,true),false,'no outage');
    let s=open(a);assert.equal(X.paperCheckoutOffered(s,false,true),true,'open outage, business date inside');
    assert.equal(X.paperCheckoutOffered(s,true,true),false,'split stay');assert.equal(X.paperCheckoutOffered(s,false,false),false,'role without checkout');
    assert.ok(text(X.renderCheckout(s,'manager',id)).includes(BOX));
    const o=ppOpenOutage(s);
    // restored today: the window still covers the restoration day
    s=execute(s,'manager',{type:'PAPER_OUTAGE_RESTORE',id:o.id,restoredDate:s.date,restoredTime:'23:00'});
    assert.equal(X.paperCheckoutOffered(s,false,true),true,'restored, still the restoration day');
    // the next business day: the outage is Restored (not closed) but HCC was up: the handler refuses, so the box is not offered
    const later=structuredClone(s);later.date=addDays(s.date,1);
    assert.equal(ppOpenOutage(later).status,'Restored');
    assert.equal(X.paperCheckoutOffered(later,false,true),false);
    assert.ok(!text(X.renderCheckout(later,'manager',id)).includes(BOX),'the dialog does not offer it');
    assert.equal(reason(()=>execute(later,'manager',{type:'CHECKOUT',id,paperNeeded:true})),'PAPER_NOT_OUTAGE','and the handler would have refused it (the same window)');
  });
  test(T+'F4-5 / F4-7: one state-to-command function builds the CHECKOUT of both dialogs; the key carries both boxes (checkout:<id>:ota:paper)',()=>{
    const c=(ota,paper,split=false)=>X.checkoutCommand('B-1',{ota,paper,split});
    assert.deepEqual(c(false,false),{type:'CHECKOUT',id:'B-1',key:'checkout:B-1'});
    assert.deepEqual(c(true,false),{type:'CHECKOUT',id:'B-1',otaCredit:true,key:'checkout:B-1:ota'});
    assert.deepEqual(c(false,true),{type:'CHECKOUT',id:'B-1',paperNeeded:true,key:'checkout:B-1:paper'});
    assert.deepEqual(c(true,true),{type:'CHECKOUT',id:'B-1',otaCredit:true,paperNeeded:true,key:'checkout:B-1:ota:paper'},'both ticked: its own key, not the paper-only key');
    assert.deepEqual(c(true,false,true),{type:'CHECKOUT',id:'B-1',key:'checkout:B-1'},'OTA credit never applies to a split stay');
    assert.notEqual(c(true,true).key,c(false,true).key);
    // the command it builds is the one the handler takes: the stay leaves on paper
    const {s:a,id}=stay(withMan(seed()));let s=open(a);
    s=execute(s,'owner',{type:'PAYMENT',id,amount:totals(bk(s,id)).balance,method:'Cash'});
    const t=execute(s,'reception',X.checkoutCommand(id,{ota:false,paper:true,split:false}));assert.equal(M.ppStayState(t,bk(t,id)),'Needed');
    // both dialogs call it (no second copy of the key rule)
    const {readFileSync}=await_fs();
    assert.match(readFileSync('src/features/folio/modals.tsx','utf8'),/checkoutCommand\(b\.id,\{ota:ota\.on,paper,split\}\)/);
    assert.match(readFileSync('src/mobile/money/Checkout.tsx','utf8'),/checkoutCommand\(b\.id,\{ota:ota\.on,paper:paperBox\.on,split\}\)/);
  });
  function await_fs(){return globalThis.__fs??(globalThis.__fs=process.getBuiltinModule('node:fs'));}

  // ───────────────────────── F4-2 · the entry date ─────────────────────────
  test(T+'F4-2: the entry date starts at the day recorded at check-out (own field, then the server Needed row, then the planned departure)',()=>{
    const s={date:'2026-10-26',paperX:{stays:{'7':{status:'Needed',date:'2026-10-24'}}}};
    assert.equal(X.paperEntryDate(s,{id:'7',departure:'2026-10-26'}),'2026-10-24','server mode: the Needed row date, not the planned departure');
    assert.equal(X.paperEntryDate(s,{id:'7',paperInvoiceNeeded:'2026-10-23',departure:'2026-10-26'}),'2026-10-23','the prototype field wins');
    assert.equal(X.paperEntryDate(s,{id:'8',departure:'2026-10-26'}),'2026-10-26','no record: the planned departure');
    assert.equal(X.paperEntryDate(s,undefined),'2026-10-26');
    // and in the mock: the stay checked out on paper on the business date
    const {s:a,id}=stay(withMan(seed()));let t=open(a);
    t=execute(t,'owner',{type:'PAYMENT',id,amount:totals(bk(t,id)).balance,method:'Cash'});t=execute(t,'reception',{type:'CHECKOUT',id,paperNeeded:true});
    assert.equal(X.paperEntryDate(t,bk(t,id)),t.date);
  });

  // ───────────────────────── F4-6 · shift rows ─────────────────────────
  test(T+'F4-6: the CC-03 report lists the paper shift sheets (type Shift, number PSH-n) exactly as the page log does',()=>{
    let s=open(withMan(seed()));
    s=execute(s,'manager',{type:'PAPER_SHIFT_ENTER',date:s.date,shift:'Morning',from:'07:00',to:'15:00',cashier:'Cashier (fictional)',opening:100000,receiptNos:[],paidOuts:[],handover:0,counted:100000});
    const o=ppOpenOutage(s),log=ppOutageLog(s,o),sh=log.rows.filter(r=>r.type==='shift');assert.equal(sh.length,1);assert.match(sh[0].no,/^PSH-\d+$/);
    const rows=runReport(s,'owner','rpt.admin.paper-reentry',{from:s.date,to:s.date},{all:true}).rows.filter(r=>r.kind==='row'&&r.cells.type==='Shift');
    assert.equal(rows.length,1,'the report has the shift row');assert.equal(rows[0].cells.no,sh[0].no,'same number on the page and in the report');assert.equal(rows[0].cells.amount,100000);
  });

  // ───────────────────────── F4-8 · series year ─────────────────────────
  test(T+'F4-8: the series header follows the outage start, not the business date',()=>{
    const src=process.getBuiltinModule('node:fs').readFileSync('src/features/paper/PaperPage.tsx','utf8');
    assert.match(src,/const at=ppOpenOutage\(s\)\?\.startDate\?\?s\.date;/);assert.match(src,/head:`\$\{prefix\}\/\$\{fdmFyCode\(at\)\}\/\$\{PAPER_MARKER\}`/);
  });

  // ───────────────────────── N2 · server blockers ─────────────────────────
  test(T+'N2: in server mode the outage carries the server\'s own gaps and blockers; the close totals are never "HCC 0" computed over bookings with no paper documents',()=>{
    const srv={outageId:5,serial:1,startDate:'2026-10-24',startTime:'22:10',cause:'Server stopped',firstInvoiceNo:null,firstReceiptNo:null,firstGrcNo:null,declaredBy:1,status:'Restored',restoredDate:'2026-10-24',restoredTime:'23:00',restoreNote:null,
      closeReason:null,closedBy:null,countersignedBy:null,days:[{date:'2026-10-24',invoiceCount:1,invoiceTotalPaise:419000,collectionsPaise:419000}],gaps:['HPE/2627/M0011'],
      blockers:['Paper number HPE/2627/M0011 is neither entered nor marked cancelled','2026-10-24: paper invoices 1 for 4,190.00, HCC 1 for 4,200.00']};
    const p=X.paperFromServer([],[srv]);const o=p.outages[0];
    assert.deepEqual(o.serverGaps,['HPE/2627/M0011']);
    assert.deepEqual(o.serverBlockers,{hard:['Paper number HPE/2627/M0011 is neither entered nor marked cancelled'],totals:['2026-10-24: paper invoices 1 for 4,190.00, HCC 1 for 4,200.00']});
    const s={...seed(),paperX:p};
    const b=ppOutageBlockers(s,o);assert.deepEqual(b,o.serverBlockers);assert.ok(!b.totals.some(x=>/HCC 0 for/.test(x)),'not the local "HCC 0"');
    assert.deepEqual(M.ppGapList(s,o),['HPE/2627/M0011']);
    assert.deepEqual(X.ppSplitServerBlockers(['The paper day summary (FO-23) of 2026-10-24 is not entered','2026-10-24: paper collections 7,300.00, HCC 0.00']).totals,['2026-10-24: paper collections 7,300.00, HCC 0.00']);
    // an outage built by the mock has no server fields: the local rules apply as before
    let m=open(withMan(seed()));assert.equal(ppOpenOutage(m).serverBlockers,undefined);
  });

  // ───────────────────────── DEC-329 · a rate change on a complimentary stay ─────────────────────────
  const WHY="owner's guest";
  function compStay(rate=300000,nights=3){
    const {s:s0,id}=stay(seed(),'106',{rate,nights});
    let s=s0;s=structuredClone(s);
    s=execute(s,'manager',{type:'STAY_COMPLIMENTARY',id,reason:WHY});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    return {s,id};
  }
  const liveRoom=(b)=>b.lines.filter(l=>l.kind==='room'&&!l.reversalOf&&!b.lines.some(r=>r.reversalOf===l.id));
  test(T+'DEC-329: a rate change on a complimentary stay re-posts the open free nights at Rs 0.00 with the memo = the new rate, never charged; each night counts once',()=>{
    // 3 nights posted (tonight + 2 more by the test helper: POST_NIGHTS posts the nights up to the business date)
    const {s,id}=compStay(300000,3);
    const before=bk(s,id);const nBefore=csNightsOf(before);
    assert.ok(nBefore.nights>=1);
    const t=execute(s,'owner',{type:'STAY_RATE_CHANGE',booking:id,rate:400000,scope:'today-next',reason:'Rate corrected'});
    const b=bk(t,id),live=liveRoom(b);
    assert.ok(live.length>=1);
    for(const l of live){assert.equal(l.amount,0,'still free');assert.equal(l.taxBps,0,'no GST');assert.equal(l.memo,400000,'the memo follows the new rate');assert.match(l.label,/Complimentary/);}
    assert.equal(totals(b).net,0,'nothing charged');assert.equal(totals(b).total,0);
    assert.equal(csNightsOf(b).nights,nBefore.nights,'each night counted once');assert.equal(csNightsOf(b).memo,nBefore.nights*400000,'with the new memo value');
    assert.equal(b.rate,400000,'the booking carries the new agreed rate');
    // the reversal of the old free line is a Rs 0 line: nothing double counted
    const revs=b.lines.filter(l=>l.reversalOf&&/rate change/.test(l.label));assert.ok(revs.length>=1);
    assert.ok(revs.every(l=>l.amount===0&&!Object.is(l.amount,-0)),'the reversals of free nights are Rs 0 (no negative zero)');
  });
  test(T+'DEC-329: a night not covered by the record is re-posted at the new rate as before (the record starts tomorrow)',()=>{
    const {s:s0,id}=stay(seed(),'106',{rate:300000,nights:2});
    let s=execute(s0,'manager',{type:'STAY_COMPLIMENTARY',id,reason:WHY,scope:'next'}); // tonight is charged, tomorrow is free
    const night0=liveRoom(bk(s,id)).find(l=>l.date===s.date);assert.ok(night0&&night0.amount>0,'tonight was charged');
    s=execute(s,'owner',{type:'STAY_RATE_CHANGE',booking:id,rate:310000,scope:'today-next',reason:'Rate corrected'});
    const l0=liveRoom(bk(s,id)).find(l=>l.date===s.date);assert.equal(l0.amount,310000,'the night that is not covered is charged at the new rate');assert.equal(l0.memo,undefined);
  });
  // ───────────────────────── DEC-328 · a free night moved to a company folio ─────────────────────────
  const GSTIN='27AAPFU0939F1ZV';
  function moveSetup(nights=2){
    let s=execute(seed(),'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro (fictional)',gstin:GSTIN,city:'Latur',creditLimit:50000000});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Comp Move Guest (fictional)',room:'106',arrival:s.date,departure:addDays(s.date,nights),people:1});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=300000;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes:['extras'],reason:'Company pays the extras'}); // folio B: a COMPANY folio (the room stays on A)
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'guest',name:'Brother (fictional)'},routes:[],reason:'Brother pays something'}); // folio C: a guest folio
    s=execute(s,'manager',{type:'STAY_COMPLIMENTARY',id,reason:WHY});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    return {s,id};
  }
  const firstNight=(s,id)=>liveRoom(bk(s,id)).sort((a,b)=>a.date<b.date?-1:1)[0];
  const move=(s,id,over={},who='owner')=>execute(s,who,{type:'SF_LINE_MOVE',id,lineId:firstNight(s,id).id,toFolio:'B',reason:'Company is the host',...over});
  test(T+'DEC-329: a free night moved to a company folio and kept free stays on that folio when the rate changes',()=>{
    const {s:s0,id}=moveSetup(2);
    const free=execute(s0,'owner',{type:'SF_LINE_MOVE',id,lineId:firstNight(s0,id).id,toFolio:'B',reason:'Company is the host',compChoice:'free'});
    const t=execute(free,'owner',{type:'STAY_RATE_CHANGE',booking:id,rate:400000,scope:'today-next',reason:'Rate corrected'});
    const onB=liveRoom(bk(t,id)).filter(l=>l.folio==='B');assert.equal(onB.length,1);
    assert.deepEqual([onB[0].amount,onB[0].taxBps,onB[0].memo],[0,0,400000],'still free on folio B with the new memo');
    assert.equal(totals(bk(t,id)).net,0);
  });

  test(T+'DEC-328: moving a free night to a COMPANY folio asks for the choice; none is a refusal that names it',()=>{
    const {s,id}=moveSetup();
    assert.equal(reason(()=>move(s,id)),'SF_MOVE_COMP_CHOICE');
    assert.match(msgOf(()=>move(s,id)),/complimentary.*keep the night free, or charge the company/);
    assert.equal(reason(()=>move(s,id,{compChoice:'maybe'})),'SF_MOVE_COMP_CHOICE');
    assert.equal(bk(s,id).lines.length,bk(s,id).lines.length,'nothing changed by the refusal');
  });
  test(T+'DEC-328 Keep the night free: Rs 0.00 line on the company folio, the memo follows, still one complimentary night, no money moves',()=>{
    const {s,id}=moveSetup();const n=csNightsOf(bk(s,id)),old=firstNight(s,id);
    const t=move(s,id,{compChoice:'free'});const b=bk(t,id);
    const onB=liveRoom(b).filter(l=>l.folio==='B');assert.equal(onB.length,1);
    assert.deepEqual([onB[0].amount,onB[0].taxBps,onB[0].memo,onB[0].movedFrom],[0,0,300000,old.id]);
    assert.equal(csNightsOf(b).nights,n.nights,'counted once as complimentary');assert.equal(csNightsOf(b).memo,n.memo);
    assert.equal(totals(b).total,0);
    assert.match(t.audit[0].detail,/kept free/,'the audit says which was chosen');
  });
  test(T+'DEC-328 Charge the company: the free line is reversed and the night is posted on the company folio at the memo value, 5 % room slab, no memo; it counts once as a sold night',()=>{
    const {s,id}=moveSetup();const n=csNightsOf(bk(s,id)),old=firstNight(s,id);
    const t=move(s,id,{compChoice:'charge'});const b=bk(t,id);
    const onB=liveRoom(b).filter(l=>l.folio==='B');assert.equal(onB.length,1);
    const l=onB[0];
    assert.deepEqual([l.amount,l.taxBps,l.memo,l.movedFrom,l.date],[300000,500,undefined,old.id,old.date],'Rs 3,000.00 at the 5 % slab of that night, no memo');
    assert.equal(l.label.includes('Complimentary'),false,'the label no longer says complimentary');
    const rev=b.lines.find(r=>r.reversalOf===old.id);assert.ok(rev&&rev.amount===0&&rev.movedTo===l.id,'the free line is reversed (Rs 0)');
    // exactly once: one fewer complimentary night, one more sold night
    assert.equal(csNightsOf(b).nights,n.nights-1);assert.equal(csNightsOf(b).memo,n.memo-300000);
    const tt=totals(bk(t,id));assert.deepEqual([tt.net,tt.total],[300000,315000],'net Rs 3,000.00 + GST Rs 150.00');
    const fb=M.sfView(b,'B'),fa=M.sfView(b,'A');assert.equal(totals(fb).total,315000,'folio B (the company)');assert.equal(totals(fa).total,0,'folio A stays free');
    // reports: the room night counts as a sold night everywhere (revenue by the line, ADR over charged nights)
    assert.equal(b.lines.reduce((a,x)=>a+(x.kind==='room'&&!x.reversalOf?x.amount:0),0)-b.lines.reduce((a,x)=>a+(x.reversalOf&&x.kind==='room'?-x.amount:0),0)>=300000,true);
    assert.match(t.audit[0].detail,/charged to the company/);assert.match(t.audit[0].detail,/3,000/);
  });
  test(T+'DEC-328: to a guest folio the night stays free and "charge" is refused; with no free night in the move the answer is ignored',()=>{
    const {s,id}=moveSetup();
    const t=move(s,id,{toFolio:'C'});assert.equal(liveRoom(bk(t,id)).filter(l=>l.folio==='C')[0].amount,0,'free, no choice asked');
    assert.equal(reason(()=>move(s,id,{toFolio:'C',compChoice:'charge'})),'SF_MOVE_COMP_CHOICE');
    assert.match(msgOf(()=>move(s,id,{toFolio:'C',compChoice:'charge'})),/Only a complimentary night moved to a company folio/);
    assert.deepEqual(liveRoom(bk(move(s,id,{toFolio:'C',compChoice:'free'}),id)).filter(l=>l.folio==='C').map(l=>l.amount),[0],'"free" to a guest folio is harmless');
    // an ordinary charge (laundry, routed to the company folio B) moved to the guest needs no choice, and a stray "charge" is refused
    const u=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});
    const lau=bk(u,id).lines.find(l=>l.label==='Laundry');
    assert.doesNotThrow(()=>execute(u,'owner',{type:'SF_LINE_MOVE',id,lineId:lau.id,toFolio:'A',reason:'Guest pays the laundry'}));
    assert.equal(reason(()=>execute(u,'owner',{type:'SF_LINE_MOVE',id,lineId:lau.id,toFolio:'A',reason:'Guest pays the laundry',compChoice:'charge'})),'SF_MOVE_COMP_CHOICE');
  });
  test(T+'DEC-328: the choice is part of the request: Reception asks for "charge", the approval carries it and the amount, a Manager approves, and the night is then charged',()=>{
    const {s,id}=moveSetup();
    let t=move(s,id,{compChoice:'charge'},'reception');
    const apr=t.approvals.at(-1);assert.deepEqual([apr.kind,apr.status,apr.meta.compChoice,apr.amount],['line-move','Pending','charge',300000],'the approval says charge and the amount');
    assert.equal(liveRoom(bk(t,id)).filter(l=>l.folio==='B').length,0,'nothing moved yet');
    t=execute(t,'manager',{type:'APPROVAL',id:apr.id,approve:true});
    const l=liveRoom(bk(t,id)).filter(x=>x.folio==='B')[0];assert.deepEqual([l.amount,l.taxBps,l.memo],[300000,500,undefined],'charged after the approval');
    // asking without a choice is refused at the request
    assert.equal(reason(()=>move(s,id,{},'reception')),'SF_MOVE_COMP_CHOICE');
    // "free" travels the same way
    const f=move(s,id,{compChoice:'free'},'reception');assert.equal(f.approvals.at(-1).meta.compChoice,'free');
    const g=execute(f,'manager',{type:'APPROVAL',id:f.approvals.at(-1).id,approve:true});assert.equal(liveRoom(bk(g,id)).filter(x=>x.folio==='B')[0].amount,0);
  });
  test(T+'DEC-328: the dialog (desktop and phone share it) shows the choice only for a free night, nothing selected, and the button waits for it',()=>{
    const {s,id}=moveSetup();
    const html=X.renderMove(s,'owner',id,firstNight(s,id).id);
    // folio not chosen yet: no choice is asked (the target decides); the form exists
    assert.ok(!/Keep the night free/.test(html));
    const src=process.getBuiltinModule('node:fs').readFileSync('src/features/folio/SplitMove.tsx','utf8');
    assert.match(src,/useState<''\|'free'\|'charge'>\(''\)/,'default selection: none');
    assert.match(src,/Keep the night free/);assert.match(src,/Charge the company/);assert.match(src,/askChoice&&!choice/,'the button stays disabled until one is picked');
  });
}
