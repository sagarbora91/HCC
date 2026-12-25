// PAP lane 6 · the Paper re-entry page rendered server-side over the mock state (desktop and phone): registration (page, nav, category, keywords), access per role, the tabs, the outage form and the stay lists,
// the paid-out warning on the shift form, 48 px phone targets in the page sheet. Names prefixed [PAP-UI].
import {build} from 'esbuild';
import {writeFile,readFile} from 'node:fs/promises';
export async function register({test,M,assert}){
  await writeFile('tests/.generated/pap-ui-entry.tsx',`
import React from 'react';import {renderToStaticMarkup} from 'react-dom/server';
import {HccContext} from '../../src/app/context';
import {can,metrics} from '../../src/services/mock';
import {registration} from '../../src/features/paper/register';
import {PaperPage,PaperFirstNumbers} from '../../src/features/paper/PaperPage';
import {navRoleOk,PAGE_CATEGORY,PAGE_KEYWORDS} from '../../src/app/navmap';
export {registration,navRoleOk,PAGE_CATEGORY,PAGE_KEYWORDS};
export function renderNumbers(s:any){
  const f={startDate:s.date,startTime:'',cause:'',firstInvoiceNo:'',firstReceiptNo:'',firstGrcNo:''};
  return renderToStaticMarkup(<HccContext.Provider value={{s,uid:'manager'} as any}><PaperFirstNumbers f={f} setF={()=>{}}/></HccContext.Provider>);
}
export function render(s:any,uid:string,mobile=false){
  const noop=()=>{};const user=s.users.find((u:any)=>u.id===uid);
  const ctx:any={s,uid,user,m:metrics(s),page:'paper',go:noop,modal:{type:'x',key:'k1'},open:noop,closeModal:noop,booking:noop,error:'',busy:false,run:async()=>false,toast:noop,
    permission:(p:any)=>can(s,uid,p),display:{isMobile:mobile,mode:mobile?'mobile':'desktop',setMode:noop},setDirty:noop};
  return renderToStaticMarkup(<HccContext.Provider value={ctx}>{React.createElement(PaperPage)}</HccContext.Provider>);
}`);
  await build({entryPoints:['tests/.generated/pap-ui-entry.tsx'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/pap-ui.mjs',logLevel:'error',jsx:'automatic',
    define:{'process.env.NODE_ENV':'"production"','process.env.HCC_BUILD':'"demo"'},loader:{'.css':'empty'},
    banner:{js:"import {createRequire as __papReq} from 'node:module';const require=__papReq(import.meta.url);"}});
  const X=await import('./.generated/pap-ui.mjs');const {render}=X;
  const text=html=>html.replace(/<[^>]+>/g,' ').replace(/&#x27;|&#39;/g,"'").replace(/&amp;/g,'&').replace(/\s+/g,' ');
  const T='[PAP-UI] ';
  const withMan=s=>M.execute(s,'owner',{type:'MST_MASTER_SAVE',master:'numberSeries',row:{code:'MAN',name:'Manual bill book',document:'MAN',prefix:'HPE',start:1,padding:4,reset:'FY',activeFrom:s.date,active:true,sortOrder:80}});

  test(T+'the page is registered: nav under front desk for the roles that check guests out, category, keywords, phone version',()=>{
    const r=X.registration;assert.deepEqual(Object.keys(r.pages),['paper']);assert.deepEqual(Object.keys(r.mobile.pages),['paper']);
    const item=r.nav[0];assert.equal(item.group,'FRONT DESK');assert.equal(item.item.id,'paper');assert.equal(item.item.label,'Paper re-entry');
    assert.equal(X.PAGE_CATEGORY.paper,'front');assert.ok(X.PAGE_KEYWORDS.paper.includes('bill book'));
  });
  test(T+'a Manager sees the tabs and declares manual mode; a role with no front-desk rights sees no page',()=>{
    const s=withMan(M.seed()),t=text(render(s,'manager'));
    // FIX11c: the declaration is two sub-screens (DEC-213, it scrolled at 360 px): the first one is rendered, the numbers are on the second.
    for(const w of ['Paper re-entry','Outage','Invoices','Receipts','Numbers','Log','Declare manual mode','What failed','First paper numbers'])assert.ok(t.includes(w),w);
    const n=text(X.renderNumbers(s));for(const w of ['First invoice no','First receipt no','First GRC no'])assert.ok(n.includes(w),w);
    assert.ok(text(render(s,'housekeeper')).includes('No access'));
  });
  test(T+'with an outage open the page shows its record, the day-summary form and the 24-hour words; the phone renders the same page',()=>{
    let s=M.execute(withMan(M.seed()),'manager',{type:'PAPER_OUTAGE_OPEN',startDate:M.seed().date,startTime:'22:10',cause:'Server stopped, screen frozen',firstInvoiceNo:'HPE/2627/M0012'});
    const d=text(render(s,'manager')),p=text(render(s,'manager',true));
    for(const t of [d,p]){assert.ok(t.includes('CC-01 Sr. 1'));assert.ok(t.includes('Server stopped, screen frozen'));assert.ok(t.includes('Day totals'));assert.ok(t.includes('Record restoration'));}
    s=M.execute(s,'manager',{type:'PAPER_OUTAGE_RESTORE',id:M.ppOpenOutage(s).id,restoredDate:s.date,restoredTime:'09:00'});
    assert.ok(text(render(s,'manager')).includes('Close the outage'));
  });
  test(T+'sheet rules: forms stack on the phone, 48 px targets there, colours are tokens, the paid-out warning is on the shift form',async()=>{
    const css=await readFile('src/styles/y-paper.css','utf8');
    assert.ok(/\.m-shell \.paper-form \.btn[^}]*min-height:48px/.test(css));assert.ok(!/#[0-9a-fA-F]{3,6}\b/.test(css),'no hex colour');
    assert.ok(/auto-fit,minmax\(min\(100%,/.test(css),'columns collapse to one at phone width');
    const src=await readFile('src/features/paper/PaperPage.tsx','utf8');assert.ok(src.includes('Do not enter paid-out vouchers (FO-12) as ordinary till expenses'));
    // fix round 3 M2 / S5 / S8
    assert.ok(src.includes('Paid-out vouchers (FO-12) of this shift')&&src.includes('Add a paid-out')&&/paidOuts:outs/.test(src),'the shift form types and sends the paid-outs');
    assert.ok(src.includes('Reason to take a cancelled number back')&&!src.includes('cancelled by mistake, the form is fine'),'Take back asks for the reason');
    assert.ok(/\.m-shell \.paper-f input[^}]*min-height:48px/.test(css),'phone inputs are 48 px');assert.ok(/\.paper-lines\{[^}]*max-height[^}]*overflow:auto/.test(css),'the invoice lines scroll in their own panel');assert.ok(css.includes('.paper-log-table'),'the log is cards on the phone');
  });
}
