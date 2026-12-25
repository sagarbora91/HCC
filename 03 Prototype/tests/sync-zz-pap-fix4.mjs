// File name: sorts LAST of tests/stream-*.mjs + sync-*.mjs on purpose: npm test cuts the sorted list into four shards by position, and a new file in the middle moves every later file to another shard (shard 1 then ended silently at the 8 GB heap limit, 21 Dec 2026).
// PAP fix round 4 (APK v29 emulator report): D29-1 check-out on paper from the check-out dialog, D29-2 GST % field and refusals that name the field, D29-4 rupees in the close blockers,
// D29-6 / D29-7 / D29-8 / D29-9 and the phone sub-screens (DEC-213). Static renders over the mock state; fictional data; money is integer paise. Names prefixed [PAP-FIX4].
import {build} from 'esbuild';
import {writeFile,readFile} from 'node:fs/promises';
export async function register({test,M,assert}){
  await writeFile('tests/.generated/pap-fix4-entry.tsx',`
import '../../src/app/nav'; // the app's own import order (nav -> registry -> features -> modals is circular; nav must be first)
import React from 'react';import {renderToStaticMarkup} from 'react-dom/server';
import {HccContext} from '../../src/app/context';
import {can,metrics} from '../../src/services/mock';
import {PaperPage,PaperFirstNumbers,gstPercentToBps} from '../../src/features/paper/PaperPage';
import {CheckoutModal} from '../../src/features/folio/modals';
import {MmCheckout} from '../../src/mobile/money/Checkout';
export {gstPercentToBps};
function ctxOf(s:any,uid:string,mobile:boolean,id?:string){
  const noop=()=>{};const user=s.users.find((u:any)=>u.id===uid);
  return {s,uid,user,m:metrics(s),page:'paper',go:noop,modal:{type:'checkout',id,key:'k1'},open:noop,closeModal:noop,booking:noop,error:'',busy:false,run:async()=>false,toast:noop,
    permission:(p:any)=>can(s,uid,p),display:{isMobile:mobile,mode:mobile?'mobile':'desktop',setMode:noop},setDirty:noop};
}
export function renderNumbers(s:any){
  const f={startDate:s.date,startTime:'',cause:'',firstInvoiceNo:'',firstReceiptNo:'',firstGrcNo:''};
  return renderToStaticMarkup(<HccContext.Provider value={ctxOf(s,'manager',false) as any}><PaperFirstNumbers f={f} setF={()=>{}}/></HccContext.Provider>);}
export function renderPage(s:any,uid:string,mobile=false){return renderToStaticMarkup(<HccContext.Provider value={ctxOf(s,uid,mobile) as any}>{React.createElement(PaperPage)}</HccContext.Provider>);}
export function renderCheckout(s:any,uid:string,id:string,mobile=false){return renderToStaticMarkup(<HccContext.Provider value={ctxOf(s,uid,mobile,id) as any}>{React.createElement(mobile?MmCheckout:CheckoutModal,{id})}</HccContext.Provider>);}`);
  await build({entryPoints:['tests/.generated/pap-fix4-entry.tsx'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/pap-fix4.mjs',logLevel:'error',jsx:'automatic',
    define:{'process.env.NODE_ENV':'"production"','process.env.HCC_BUILD':'"demo"'},loader:{'.css':'empty'},
    banner:{js:"import {createRequire as __papReq} from 'node:module';const require=__papReq(import.meta.url);"}});
  const X=await import('./.generated/pap-fix4.mjs');
  const {seed,execute,ppOpenOutage,ppOutageBlockers,ppStayState}=M;
  const T='[PAP-FIX4] ';
  const text=html=>html.replace(/<[^>]+>/g,' ').replace(/&#x27;|&#39;/g,"'").replace(/&amp;/g,'&').replace(/\s+/g,' ');
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const reason=fn=>{try{fn();}catch(e){return e.details?.reason??e.code;}return 'none';};
  const msgOf=fn=>{try{fn();}catch(e){return e.message;}return 'none';};
  const withMan=(s,prefix='HPE')=>execute(s,'owner',{type:'MST_MASTER_SAVE',master:'numberSeries',row:{code:'MAN',name:'Manual bill book',document:'MAN',prefix,start:1,padding:4,reset:'FY',activeFrom:s.date,active:true,sortOrder:80}});
  const open=s=>execute(s,'manager',{type:'PAPER_OUTAGE_OPEN',startDate:s.date,startTime:'22:10',cause:'Server stopped, screen frozen'});
  /** An in-house single-folio stay, nights posted. */
  function stay(s,room='105'){
    s=execute(s,'owner',{type:'BOOK',guest:'Meera Joshi (fictional)',room,arrival:s.date,departure:addDays(s.date,1),people:1});
    const id=s.bookings.at(-1).id;s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});s=execute(s,'owner',{type:'POST_NIGHTS',id});
    return {s,id};
  }

  test(T+'D29-1: the check-out dialog offers "paper bill" only while an outage is open, to a user who checks out, never on a split stay; the command it sends puts the stay on the list',()=>{
    const {s:a,id}=stay(withMan(seed()));
    assert.ok(!text(X.renderCheckout(a,'manager',id)).includes('The guest was given a paper bill'),'no outage: no box');
    const s=open(a);
    for(const mobile of [false,true]){
      const t=text(X.renderCheckout(s,'manager',id,mobile));assert.ok(t.includes('The guest was given a paper bill'),'outage open: the box is there, mobile='+mobile);
      assert.ok(text(X.renderCheckout(s,'reception',id,mobile)).includes('The guest was given a paper bill'),'Reception checks out too');
      assert.ok(!text(X.renderCheckout(s,'housekeeper',id,mobile)).includes('The guest was given a paper bill'),'a role that cannot check out sees no box');
    }
    const src=readFileSync('src/features/folio/modals.tsx','utf8');
    assert.ok(/checkoutCommand\(b\.id,\{ota:ota\.on,paper,split\}\)/.test(src),'the box sends the existing CHECKOUT {paperNeeded:true} through the one checkoutCommand (FIX6 F4-7: state-to-command is tested in sync-zz-pap-fix6.mjs)');
    assert.ok(/checkoutCommand\(b\.id,\{ota:ota\.on,paper:paperBox\.on,split\}\)/.test(readFileSync('src/mobile/money/Checkout.tsx','utf8')),'the phone check-out sends it too');
    // the command the box sends: the stay leaves, no system number, and it appears on the "Waiting for a paper number" list
    const t=execute(structuredClone(s),'owner',{type:'PAYMENT',id,amount:M.totals(s.bookings.find(b=>b.id===id)).balance,method:'Cash'});
    const out=execute(t,'reception',{type:'CHECKOUT',id,paperNeeded:true});const b=out.bookings.find(x=>x.id===id);
    assert.equal(b.status,'Departed');assert.ok(!b.invoiceNo,'no system invoice number');assert.equal(ppStayState(out,b),'Needed');
    assert.ok(text(X.renderPage(out,'reception')).length>0);
    // a split stay takes no paper number (PAPER_SPLIT_V1): the box is not offered
    const sp=execute(structuredClone(s),'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'guest',name:'Aunt Pays (fictional)'},routes:['extras'],reason:'aunt pays the extras'});
    assert.ok(sp.bookings.find(x=>x.id===id).folios.length>1,'the stay is split');
    assert.ok(!text(X.renderCheckout(sp,'manager',id)).includes('The guest was given a paper bill'),'split stay: no box');
  });

  test(T+'D29-2: the GST field is a plain percent ("GST %", starts at 5), converted in the code; every refusal on the lines names line and field',async()=>{
    assert.equal(X.gstPercentToBps('5'),500);assert.equal(X.gstPercentToBps('18'),1800);assert.equal(X.gstPercentToBps('2.5'),250);assert.equal(X.gstPercentToBps('2,5'),250);assert.ok(Number.isNaN(X.gstPercentToBps('')),'FIX6 F4-4: a blank is not 0 %');
    const src=await readFile('src/features/paper/PaperPage.tsx','utf8');
    assert.ok(src.includes('label="GST %"')&&!src.includes('basis points'),'label says GST %, never basis points');assert.ok(/pct:'5'/.test(src),'the field starts at 5');
    const {s:a,id}=stay(withMan(seed()));let s=open(a);
    s=execute(s,'owner',{type:'PAYMENT',id,amount:M.totals(s.bookings.find(b=>b.id===id)).balance,method:'Cash'});s=execute(s,'reception',{type:'CHECKOUT',id,paperNeeded:true});
    const line=(over={})=>({desc:'Room accommodation',sac:'996311',qty:1,bps:500,gross:100000,taxable:95238,cgst:2381,sgst:2381,...over});
    const enter=lines=>()=>execute(s,'manager',{type:'PAPER_INVOICE_ENTER',id,paper:{no:'HPE/2627/M0012',date:s.date,time:'10:00',recipient:{type:'B2C',name:'Meera Joshi (fictional)'},lines,roundOff:0,total:100000}});
    // 500 typed as a percent = 50,000 bp: refused, and the message names line 1 and "GST %"
    const m1=msgOf(enter([line({bps:gst(500)})]));assert.match(m1,/Line 1, GST %/,m1);assert.match(m1,/one of the GST rates: 0, 5, 12, 18 or 28/);
    assert.match(msgOf(enter([line(),line({desc:''})])),/Line 2, Description/);
    assert.match(msgOf(enter([line({qty:0})])),/Line 1, Qty/);
    assert.match(msgOf(enter([line({gross:1.5})])),/Line 1, Amount incl\. GST/);
    assert.match(msgOf(enter([line({taxable:-1})])),/Line 1, Taxable/);
    assert.match(msgOf(enter([line({cgst:NaN})])),/Line 1, CGST/);
    assert.match(msgOf(enter([line({sgst:NaN})])),/Line 1, SGST/);
    assert.equal(reason(enter([line({bps:gst(500)})])),'PAPER_LINES');
    assert.match(msgOf(()=>execute(s,'manager',{type:'PAPER_INVOICE_ENTER',id,paper:{no:'HPE/2627/M0012',date:s.date,lines:[line()],roundOff:0,total:NaN}})),/Total on the paper/);
    assert.match(msgOf(()=>execute(s,'manager',{type:'PAPER_INVOICE_ENTER',id,paper:{no:'HPE/2627/M0012',date:s.date,lines:[line()],roundOff:NaN,total:100000}})),/Round-off on the paper/);
    function gst(pct){return gstTimes100(pct);}
    function gstTimes100(p){return X.gstPercentToBps(String(p));} // what the old field sent for a typed 500: 50,000 basis points
  });

  test(T+'D29-4: the close blockers show rupees in the app\'s money format, never paise',()=>{
    let s=open(withMan(seed()));
    s=execute(s,'manager',{type:'PAPER_OUTAGE_RESTORE',id:ppOpenOutage(s).id,restoredDate:s.date,restoredTime:'23:00'});
    s=execute(s,'manager',{type:'PAPER_OUTAGE_DAY',id:ppOpenOutage(s).id,date:s.date,invoiceCount:1,invoiceTotal:630000,collections:730000});
    const b=ppOutageBlockers(s,ppOpenOutage(s)).totals.join(' | ');
    assert.match(b,/paper invoices 1 for .*6,300.*HCC 0 for .*0/,b);assert.match(b,/paper collections .*7,300.*HCC .*0/,b);assert.ok(!/paise/.test(b),'no word paise in the blockers');
    assert.ok(!/730000|630000/.test(b),'no raw paise figure');
    const t=text(X.renderPage(s,'manager'));assert.ok(t.includes('7,300')&&!/paise/.test(t.replace(/Money = integer paise/g,'')),'the page shows the rupee figure');
    // the other paper messages: none of the words a user reads says paise except the round-off band note, which names the unit of a limit (5 paise)
    const src=readFileSync('src/features/paper/PaperPage.tsx','utf8');assert.ok(!/ paise/.test(src.replace(/const paise=/g,'')),'no user text of the page says paise');
  });

  test(T+'D29-9: the series shown and the examples are the hotel\'s own (DEMO in the demo hotel)',()=>{
    const s=withMan(seed(),'DEMO'),t=text(X.renderPage(s,'manager')),p=text(X.renderPage(s,'manager',true));
    for(const x of [t,p]){assert.ok(x.includes('Series DEMO/2627/M'),x.slice(0,300));assert.ok(!x.includes('HPE/2627/M'));}
    const h=withMan(seed(),'HPE');assert.ok(text(X.renderPage(h,'manager')).includes('Series HPE/2627/M'));
    // FIX11c: the example number sits on the second declaration sub-screen (the screen scrolled at 360 px); the first one names the series, the example is still built from it.
    assert.ok(t.includes('DEMO/2627/M…'));assert.ok(X.renderNumbers(s).includes('placeholder="DEMO/2627/M0012"'));assert.ok(X.renderNumbers(h).includes('placeholder="HPE/2627/M0012"'));
  });

  test(T+'phone and tablet rules: sub-screens, 48 px controls, field names on log cards, short tab labels, the entry takes the whole screen',async()=>{
    const css=await readFile('src/styles/y-paper.css','utf8'),src=await readFile('src/features/paper/PaperPage.tsx','utf8');
    assert.ok(!/#[0-9a-fA-F]{3,6}\b/.test(css),'no hex colour');
    assert.ok(/\.m-shell \.paper-page\{[^}]*height:calc\(100dvh/.test(css)&&/\.m-shell \.paper-page \.fit-panel-body\{[^}]*overflow:auto/.test(css),'the phone page is one screen and only a list scrolls');
    assert.ok(/\.paper-seg button\{[^}]*min-height:48px/.test(css)&&/\.m-shell \.paper-page \.fit-tabs-bar \[role=tab\][^{]*\{[^}]*min-height:48px;min-width:48px/.test(css),'tabs and sub-screen buttons are 48 px');
    assert.ok(/td\[data-label\]:before\{content:attr\(data-label\)/.test(css)&&src.includes('data-label="Amount"'),'log cards name their fields (D29-8)');
    assert.ok(src.includes('<FormSections')&&src.includes('Line {at+1} of {lines.length}')&&src.includes('Paid-outs ('),'the invoice and shift forms are sub-screens (D29-3)');
    assert.ok(src.includes('if(sel)return <EnterInvoice'),'the entry replaces the lists while it is open (D29-5)');
    assert.ok(!src.includes('Log (CC-03)</')||src.includes("label:'Log'"),'short tab labels');assert.ok(src.includes("label:'Log'")&&src.includes("label:'Receipts'"));
    const shell=await readFile('src/app/mobile/MobileShell.tsx','utf8');assert.ok(shell.includes('useTightTabs')&&shell.includes('measureText'),'tab labels measured: short ones when they do not fit (D29-6)');
    const pc=await readFile('src/features/folio/PaperCheckout.tsx','utf8');assert.ok(pc.includes('co-paper'));assert.ok(/\.co-paper\{[^}]*min-height:48px/.test(css));
  });

  test(T+'tablet round (D29-T3 / T4 / T5, landscape entry): the log lists the paper shift sheet, the bill-book fields say digits, the log prints alone with labels, the lists are one at a time',async()=>{
    let s=open(withMan(seed()));
    s=execute(s,'manager',{type:'PAPER_SHIFT_ENTER',date:s.date,shift:'Morning',from:'06:00',to:'14:00',cashier:'Desk cashier (fictional)',opening:0,receiptNos:[],paidOuts:[],handover:0,counted:0,key:'sh1'});
    const o=ppOpenOutage(s),log=M.ppOutageLog(s,o),sh=log.rows.filter(r=>r.type==='shift');
    assert.equal(sh.length,1,'the shift sheet is a row of the log');assert.match(sh[0].who,/Desk cashier \(fictional\) · Morning 06:00-14:00/);assert.equal(sh[0].status,'Entered');
    assert.match(text(X.renderPage(s,'manager')),/Paper re-entry/);
    // FIX6 F4-6: the CC-03 report lists the shift sheets too, as the server's log now does (no filter)
    const rp=readFileSync('src/domain/reports/tax/paper-reports.ts','utf8');assert.ok(!rp.includes("x.type!=='shift'"));
    const src=readFileSync('src/features/paper/PaperPage.tsx','utf8'),css=readFileSync('src/styles/y-paper.css','utf8');
    assert.ok(src.includes('First number (digits, e.g. 101)')&&src.includes('placeholder="101"')&&src.includes('Digits only:'),'T4 hint');
    assert.ok(/@media print\{[^}]*\.m-appbar[^}]*\.crumbs[^}]*display:none!important/.test(css)&&/@media\(max-width:899\.98px\),print\{\s*\.paper-log-table table/.test(css),'T5 print: chrome hidden, rows labelled');
    assert.ok(!src.includes('useWideSplit')&&src.includes("{id:'amounts'")&&src.includes("{id:'slips'")&&src.includes("{id:'pay'"),'T1: one list at a time at every width; the forms are cut so that each screen fits 360 px at text 1.3');
  });
}
import {readFileSync} from 'node:fs';
