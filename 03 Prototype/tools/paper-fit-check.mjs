// FIX11c · Paper re-entry on an upright phone: content height against box height of EVERY sub-screen (DEC-213: a task never scrolls). Playwright, by hand; not part of npm test.
// Needs `npm run build`. Usage: node tools/paper-fit-check.mjs [shots-folder]   (VPS=360x734x1.3,412x800x1.0 = width x height x text scale). Exit 1 = a screen scrolls.
// Lists may scroll in their panel; a task form must not.
// Text cut sideways (ellipsis or hidden overflow) fails too, except the guest's name in the invoice heading, where the room in front of it must still be whole.
import {createRequire} from 'node:module';
import {mkdirSync} from 'node:fs';
import {readFile,mkdir} from 'node:fs/promises';
import http from 'node:http';
import {build} from 'esbuild';
const require=createRequire(import.meta.url);
const {chromium}=require(process.env.PLAYWRIGHT_DIR||'E:/ClaudeDev/cache/npm/_npx/9833c18b2d85bc59/node_modules/playwright');
const [,,SHOTS]=process.argv;
await mkdir('tests/.generated',{recursive:true});
await build({entryPoints:['src/services/mock/index.ts'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/paper-fit-mock.mjs',logLevel:'error'});
const M=await import('../tests/.generated/paper-fit-mock.mjs');
const {execute,loadScenario}=M;
const html=await readFile('dist/index.html');
const web=http.createServer((q,r)=>{r.setHeader('Content-Type','text/html; charset=utf-8');r.end(html);});
await new Promise(res=>web.listen(0,'127.0.0.1',res));
if(SHOTS)mkdirSync(SHOTS,{recursive:true});

const base=loadScenario('BASE');
const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
let open=execute(base,'owner',{type:'PAPER_OUTAGE_OPEN',startDate:base.date,startTime:'09:00',cause:'Server stopped, screen frozen',firstInvoiceNo:'',firstReceiptNo:'',firstGrcNo:'',key:'m:open'});
// one stay waiting for a paper number (checked out on paper)
let waiting=open,who=null;
for(const b of open.bookings.filter(b=>b.status==='In house')){
  try{let s=waiting;
    try{s=execute(s,'owner',{type:'POST_NIGHTS',id:b.id});}catch{}
    const bal=M.totals(s.bookings.find(x=>x.id===b.id)).balance;
    if(bal>0)s=execute(s,'owner',{type:'PAYMENT',id:b.id,amount:bal,method:'UPI',kind:'payment',reference:'DEMO',key:'m:pay'+b.id});
    s=execute(s,'owner',{type:'CHECKOUT',id:b.id,paperNeeded:true,key:'m:co'+b.id});
    waiting=s;who=b.id;break;
  }catch(e){console.error('no checkout',b.id,e.message);}
}
if(!who){const b=open.bookings.find(b=>b.status==='In house');waiting=structuredClone(open);waiting.bookings.find(x=>x.id===b.id).paperInvoiceNeeded=open.date;who=b.id;console.error('marked in memory',b.id);}
const oid=open.paperX.outages.at(-1).id;
const restored=execute(open,'owner',{type:'PAPER_OUTAGE_RESTORE',id:oid,restoredDate:open.date,restoredTime:'18:00',note:'',key:'m:restore'});
const STATES={none:base,clerk:base,open:waiting,restored};
const can=(u,p)=>M.can(base,u.id,p),clerk=base.users.find(u=>can(u,'checkout')&&!can(u,'approve')).id; // sees the page, cannot declare

const browser=await chromium.launch({channel:process.env.PW_CHANNEL||'chrome'});
const server=`http://127.0.0.1:${web.address().port}/`;
const rows=[];
const VPS=(process.env.VPS||'360x734x1.3,412x800x1.0,412x800x1.3,360x800x1.3').split(',').map(v=>{const [w,h,t]=v.split('x').map(Number);return {w,h,t};});
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
for(const vp of VPS)for(const [sname,state] of Object.entries(STATES)){
  const ctx=await browser.newContext({viewport:{width:vp.w,height:vp.h},hasTouch:true});
  await ctx.addInitScript(({state,PREF,user})=>{
    if(!sessionStorage.getItem('seeded')){sessionStorage.setItem('seeded','1');
      localStorage.setItem('hcc-session',user);localStorage.setItem('hcc-display-mode','mobile');
      localStorage.setItem('hcc-prefs-1',JSON.stringify({v:1,p:PREF}));localStorage.setItem('hcc-prototype-v2',state);}
  },{user:sname==='clerk'?clerk:'owner',state:JSON.stringify(state),PREF:{textScale:vp.t,honourSystemFont:true,reduceMotion:'system',density:'comfortable',startPage:'',listPageSize:100,toastSeconds:6.5,theme:'light'}});
  const page=await ctx.newPage();const errs=[];page.on('pageerror',e=>errs.push(e.message));
  await page.goto(server);await page.waitForSelector('.m-shell',{timeout:30000});await sleep(900);
  await page.evaluate(()=>{const idx=(history.state&&history.state.idx||0)+1,st={hcc:'page',page:'paper',idx};history.pushState(st,'');dispatchEvent(new PopStateEvent('popstate',{state:st}));});
  await page.waitForSelector('.paper-page',{timeout:10000});await sleep(500);
  const click=async(sel,text)=>{const l=text?page.locator(sel).filter({hasText:text}).first():page.locator(sel).first();if(!await l.count())return false;await l.click({timeout:3000}).catch(async()=>l.evaluate(e=>e.click()));await sleep(250);return true;};
  const tab=async t=>{if(!await click('.paper-page .fit-tabs-bar [role=tab]',t)){await click('.paper-page .fit-tabs-more-btn');await click('.paper-page .fit-tabs-pop [role=menuitem]',t);}};
  const measure=async(name)=>{
    await sleep(200);
    const m=await page.evaluate(()=>{
      const boxes=[];const root=document.querySelector('.paper-page');
      for(const e of [root,...root.querySelectorAll('*')]){const cs=getComputedStyle(e);if(!/(auto|scroll|hidden)/.test(cs.overflowY))continue;
        if(e.matches('input,select,textarea,.fit-tabs-bar,.fit-tabs-bar *,.fit-note-text,.visually-hidden,.sr-only'))continue;
        if(e.clientHeight<2)continue;const over=e.scrollHeight>e.clientHeight+1;
        if(e.matches('.fit-form-body,.fit-panel-body,.paper-lines,.fit-page-body')||over)boxes.push({cls:(e.className||e.tagName).toString().split(' ')[0],content:e.scrollHeight,box:e.clientHeight,scroll:cs.overflowY,over});}
      const actions=[...root.querySelectorAll('.fit-form-actions button')].map(e=>{const r=e.getBoundingClientRect();return r.bottom<=innerHeight+1&&r.top>=0;});
      const small=[...root.querySelectorAll('button,input:not([type=checkbox]),select')].filter(e=>{const r=e.getBoundingClientRect();return r.width>0&&r.height>0&&(r.height<47.5||r.width<47.5);}).map(e=>(e.textContent||e.getAttribute('aria-label')||e.tagName).slice(0,20));
      // text cut sideways: any box that hides its own overflow and is narrower than its text (a list that scrolls sideways is the SIDE check)
      const cut=[];
      for(const e of root.querySelectorAll('h2,h3,p,span,strong,small,button,legend,label,div')){
        const cs=getComputedStyle(e);
        if(e.matches('.visually-hidden,.sr-only')||!e.clientWidth||!/(hidden|clip)/.test(cs.overflowX)||e.scrollWidth<=e.clientWidth+1)continue;
        if(e.matches('.fit-note-text')&&e.parentElement.querySelector('.fit-note-more'))continue; // a footnote with its own "More" button
        const t=e.textContent.trim();
        if(e.matches('.paper-entry-h')){const r=document.createRange(),n=e.firstChild;r.setStart(n,0);r.setEnd(n,n.textContent.indexOf(' ·'));
          if(r.getBoundingClientRect().right<=e.getBoundingClientRect().right-parseFloat(cs.fontSize))continue;} // the room is whole, only the name is shortened
        cut.push(t.slice(0,30));
      }
      return {cut,boxes,doc:document.documentElement.scrollHeight>innerHeight+1,sideways:document.documentElement.scrollWidth>innerWidth+1,actionsOff:actions.filter(x=>!x).length,small};
    });
    rows.push({vp:`${vp.w}x${vp.h}@${vp.t}`,state:sname,screen:name,...m,errs:errs.splice(0)});
    if(SHOTS)await page.screenshot({path:`${SHOTS}/${vp.w}-${sname}-${name.replace(/[^A-Za-z0-9]+/g,'_')}.png`});
  };
  const segs=async(prefix,group)=>{const n=await page.locator(`.paper-seg[aria-label="${group}"] button`).count();for(let i=0;i<n;i++){const b=page.locator(`.paper-seg[aria-label="${group}"] button`).nth(i);const t=(await b.textContent()).replace(/\s*\(.*\)/,'');await b.click();await sleep(200);await walk(`${prefix} > ${t}`);}};
  // every section button of a FormSections rail, then every nested stepper of the screen
  const walk=async(prefix)=>{
    const nav=page.locator('.paper-page .fit-form-nav button');const n=await nav.count();
    if(!n){const steps=page.locator('.paper-page .paper-seg.paper-sub-steps button');const k=await steps.count();
      if(k){for(let j=0;j<k;j++){await steps.nth(j).click();await sleep(150);await measure(`${prefix} > ${(await steps.nth(j).textContent())}`);}}else await measure(prefix);return;}
    for(let i=0;i<n;i++){const b=nav.nth(i);const t=(await b.textContent()).replace(/\s*\(.*\)/,'');await b.click();await sleep(150);
      const sub=page.locator('.paper-page .paper-sub-steps button');const k=await sub.count();
      if(k)for(let j=0;j<k;j++){await sub.nth(j).click();await sleep(150);await measure(`${prefix} > ${t} > ${await sub.nth(j).textContent()}`);}else await measure(`${prefix} > ${t}`);}
  };
  // Outage
  if(sname==='clerk'){await tab('Outage');await measure('Outage > cannot declare');}
  else if(sname==='none'){const g=page.locator('.paper-seg[aria-label="Declare steps"] button');const n=await g.count();if(!n)await walk('Outage > Declare');else for(let i=0;i<n;i++){await g.nth(i).click();await walk(`Outage > Declare > ${await g.nth(i).textContent()}`);}}
  else await (async()=>{const g=page.locator('.paper-seg[aria-label="Outage steps"] button');const n=await g.count();
    for(let i=0;i<n;i++){await g.nth(i).click();await sleep(200);const t=await g.nth(i).textContent();await walk(`Outage > ${t}${sname==='restored'?' (restored)':''}`);}})();
  if(sname==='open'){
    await tab('Invoices');await measure('Invoices > Waiting');
    await click('.paper-row button','Enter the paper invoice');await walk('Invoice entry');
    // one extra line makes the stepper buttons live
    await click('.fit-form-nav button','Line 1');await click('[aria-label="Add a line"]');await measure('Invoice entry > Line 2 of 2');
    await click('button','Cancel');
    await tab('Receipts');
    for(const [k,label] of [['receipt','Receipt'],['shift','Shift']]){await click('.paper-seg[aria-label="Receipts and shifts"] button',label);await walk(`Receipts and shifts > ${label}`);}
    await click('.fit-form-nav button','Paid-outs');await click('button','Add a paid-out');await walk('Receipts and shifts > Shift with a paid-out');
  }
  await ctx.close();
}
await browser.close();
console.log(rows.length,'screens');
for(const r of rows){const o=r.boxes.filter(b=>b.over);console.log(`${r.vp} | ${r.state} | ${r.screen} | ${(o.length?o:r.boxes.slice(-1)).map(b=>`${b.cls} ${b.content}/${b.box}${b.over?' OVER':''}`).join(', ')}${r.doc?' DOC':''}${r.sideways?' SIDE':''}${r.cut.length?' CUT:'+r.cut.join(';'):''}${r.actionsOff?' ACTIONS-OFF':''}${r.small.length?' SMALL:'+r.small.join(';'):''}${r.errs.length?' ERR:'+r.errs[0]:''}`);}
web.close();
const bad=rows.filter(r=>r.screen!=='Invoices > Waiting'&&(r.boxes.some(b=>b.over)||r.doc||r.sideways||r.cut.length||r.actionsOff||r.small.length||r.errs.length));
console.log(bad.length?`${bad.length} screen(s) FAIL`:'every task screen fits');process.exit(bad.length?1:0);
