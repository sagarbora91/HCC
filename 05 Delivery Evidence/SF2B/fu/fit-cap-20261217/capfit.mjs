import {createRequire} from 'node:module';
const require=createRequire(import.meta.url);
const {chromium}=require('E:/ClaudeDev/cache/npm/_npx/9833c18b2d85bc59/node_modules/playwright');
const OUT='C:/Users/Sagar/AppData/Local/Temp/claude/s/067478783396/scratchpad/capshots';
const BASE='http://127.0.0.1:4297/';
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
const VPS=[{id:'lap-1366',w:1366,h:657},{id:'tab-land',w:1138,h:640,touch:true},{id:'tab-port',w:711,h:1066,touch:true},{id:'phone',w:390,h:844,touch:true,phone:true}];
const only=process.argv[2]?process.argv[2].split(','):null, scales=(process.argv[3]||'1,1.3').split(',').map(Number);
const results=[];
const meas=(page,label)=>page.evaluate(()=>{
  const vis=e=>{const r=e.getBoundingClientRect(),cs=getComputedStyle(e);return r.width>0&&r.height>0&&cs.visibility!=='hidden'&&cs.display!=='none';};
  const de=document.documentElement;const modal=[...document.querySelectorAll('.modal')].find(vis);
  const out={docH:de.scrollHeight,docW:de.scrollWidth,vh:innerHeight,vw:innerWidth};
  if(modal){const r=modal.getBoundingClientRect();out.modalBox=[Math.round(r.top),Math.round(r.bottom)];out.modalClipped=r.top<-1||r.bottom>innerHeight+1||r.left<-1||r.right>innerWidth+1;
    out.modalScroll=modal.scrollHeight>modal.clientHeight+1?`${modal.scrollHeight}/${modal.clientHeight}`:'';out.modalSideways=modal.scrollWidth>modal.clientWidth+1;
    // inner scrolling elements other than the sanctioned [data-fit-scroll] / list areas
    out.innerScroll=[...modal.querySelectorAll('*')].filter(e=>vis(e)&&e.scrollHeight>e.clientHeight+1&&/auto|scroll/.test(getComputedStyle(e).overflowY)).map(e=>(e.className||e.tagName)+':'+e.scrollHeight+'/'+e.clientHeight+(e.hasAttribute('data-fit-scroll')?' [fit-scroll]':''));
    out.hidden=[...modal.querySelectorAll('.modal-actions button, .fit-form-actions button')].filter(vis).filter(e=>{const r=e.getBoundingClientRect();return r.top<-1||r.bottom>innerHeight+1||r.right>innerWidth+1}).map(e=>e.textContent.trim());
  }
  const root=modal||document.querySelector('.content')||document.body;
  out.small=[...root.querySelectorAll('button, input:not([type=checkbox]):not([type=radio]), select')].filter(vis).map(e=>({t:(e.getAttribute('aria-label')||e.textContent||e.tagName).trim().slice(0,28),h:Math.round(e.getBoundingClientRect().height),fs:getComputedStyle(e).fontSize,need:e.matches('.btn.primary, .modal-actions .btn')?48:44})).filter(x=>x.h<x.need);
  const cap=[...root.querySelectorAll('.capfld, .mf-cap')].filter(vis);out.capRows=cap.length;out.inputFonts=[...new Set([...root.querySelectorAll('input:not([type=checkbox]):not([type=radio]), select')].filter(vis).map(e=>getComputedStyle(e).fontSize))];
  out.capInputFont=cap.filter(c=>c.querySelector('input')).map(c=>getComputedStyle(c.querySelector('input')).fontSize);
  return out;});
async function snap(page,name,label,vp,sc,touch){const m=await meas(page,label);const f=[];
  if(m.docH>m.vh+1&&!vp.phone)f.push(`page-scroll ${m.docH}/${m.vh}`); if(m.docW>m.vw+1)f.push(`page-sideways ${m.docW}/${m.vw}`);
  if(m.modalClipped)f.push('modal-clipped'); if(m.modalSideways)f.push('modal-sideways');
  if(m.modalScroll&&!vp.phone)f.push('modal-scroll '+m.modalScroll+' '+JSON.stringify(m.innerScroll));
  if(m.hidden&&m.hidden.length)f.push('hidden-action '+m.hidden.join('|'));
  if(vp.touch&&m.small.length)f.push('touch-size '+m.small.map(s=>s.t+' '+s.h+'/'+s.need).join('|'));
  results.push({vp:vp.id,scale:sc,state:label,capRows:m.capRows,capFont:m.capInputFont,inputFonts:m.inputFonts,modalScroll:m.modalScroll,innerScroll:m.innerScroll,fails:f});
  await page.screenshot({path:`${OUT}/${vp.id}-${label}-text${sc}.png`});}
const browser=await chromium.launch({channel:'chrome'});
for(const sc of scales)for(const vp of VPS.filter(v=>!only||only.includes(v.id))){
  const ctx=await browser.newContext({viewport:{width:vp.w,height:vp.h},deviceScaleFactor:1,hasTouch:!!vp.touch,isMobile:false});
  await ctx.addInitScript(({sc,vp})=>{try{localStorage.setItem('hcc-session','owner');localStorage.setItem('hcc-display-mode','auto');localStorage.setItem('hcc-prefs-1',JSON.stringify({v:1,p:{textScale:sc,honourSystemFont:true,reduceMotion:'system',density:'comfortable',startPage:'',listPageSize:100,toastSeconds:6.5,theme:'light'}}));}catch{}
    if(vp.touch&&!vp.phone){Object.defineProperty(screen,'width',{get:()=>vp.screen?.[0]||vp.w});window.Capacitor={isNativePlatform:()=>true,registerPlugin:()=>({addListener:async()=>({remove(){}}),setOverlaysWebView:async()=>{},setBackgroundColor:async()=>{},setStyle:async()=>{}})};}},{sc,vp:{...vp,screen:vp.id==='tab-land'?[1138,711]:vp.id==='tab-port'?[711,1138]:undefined}});
  const page=await ctx.newPage();const errs=[];page.on('pageerror',e=>errs.push(e.message));
  await page.goto(BASE);await page.waitForSelector('.topbar, .m-bar, .mobile-shell, body',{timeout:30000});await sleep(1500);
  try{
    if(!vp.phone) await desktop(page,vp,sc); else await phone(page,vp,sc);
  }catch(e){results.push({vp:vp.id,scale:sc,state:'SCRIPT-ERROR',fails:[String(e.message).slice(0,300)]});await page.screenshot({path:`${OUT}/${vp.id}-error-text${sc}.png`}).catch(()=>{});}
  if(errs.length)results.push({vp:vp.id,scale:sc,state:'page-errors',fails:errs.slice(0,3)});
  await ctx.close();
}
await browser.close();
console.log(JSON.stringify(results,null,1));
async function desktop(page,vp,sc){
  const push=id=>page.evaluate(id=>{const st={hcc:'page',page:id,idx:(history.state&&history.state.idx||0)+1};history.pushState(st,'');window.dispatchEvent(new PopStateEvent('popstate',{state:st}));},id);
  await push('inhouse');await sleep(700);
  await page.locator('.content button').filter({hasText:/HCC-10\d\d/}).first().click();await sleep(500);
  await page.getByRole('button',{name:'Open folio',exact:true}).first().click();await sleep(700);
  let opened=false;
  const sb0=page.getByRole('button',{name:/^Split bill/}).first();
  if(await sb0.count()){await sb0.click();await sleep(500);opened=true;}
  if(!opened)throw new Error('no folio dialog with Split bill found among '+n);
  await snap(page,'','open-form',vp,sc);
  // choose a company so the form is complete, type a cap
  const sel=page.locator('.modal select').nth(1);
  const opts=await page.locator('.modal select').nth(1).locator('option').allTextContents();
  await sel.selectOption({index:1});await sleep(200);
  const cap=page.locator('input[aria-label="Company pays up to per night, new folio"]');
  if(!await cap.count())throw new Error('cap field not shown in open form; selects='+JSON.stringify(opts));
  await cap.fill('2,000');await sleep(150);await snap(page,'','open-form-cap-typed',vp,sc);
  await cap.fill('12.5');await sleep(150);await snap(page,'','open-form-cap-bad',vp,sc);
  await cap.fill('2000');
  await page.locator('.modal input').last().fill('fit check cap').catch(()=>{});
  await page.getByRole('button',{name:/Open folio/}).last().click();await sleep(900);
  const sb=page.getByRole('button',{name:/Split bill \/ routing|Change routing/}).first();await sb.click();await sleep(600);
  await snap(page,'','edit-row-with-cap',vp,sc);
  const capEdit=page.locator('input[aria-label^="Company pays up to per night, folio"]').first();
  await capEdit.fill('0');await sleep(150);await snap(page,'','edit-row-bad-input',vp,sc);
}
async function phone(page,vp,sc){
  const push=id=>page.evaluate(id=>{const st={hcc:'page',page:id,idx:(history.state&&history.state.idx||0)+1};history.pushState(st,'');window.dispatchEvent(new PopStateEvent('popstate',{state:st}));},id);
  await push('arrivals');await sleep(900);
  await page.getByText('Check in',{exact:true}).first().click();await sleep(1200);console.error('STEP1',(await page.evaluate(()=>document.querySelector('.modal')?.innerText.slice(0,900))).replace(/\n/g,' | '),await page.locator('.modal button').evaluateAll(e=>e.map(x=>x.textContent.trim().slice(0,30))));
  const m=page.locator('.modal');
  const fill=async(lab,v)=>{const l=m.getByLabel(lab).first();if(await l.count()&&!(await l.inputValue().catch(()=>'x')))await l.fill(v).catch(()=>{});};
  await fill(/^Phone/,'9876543210');await fill(/^Address/,'Fit check lane');
  const idt=m.getByLabel(/^ID type/).first();if(await idt.count())await idt.selectOption({index:3}).catch(()=>{});
  for(let i=0;i<8&&!await page.getByRole('button',{name:/Split the bill/}).count();i++){
    const prim=m.locator('button.primary, .btn.primary').last();console.error('STEP',i,(await m.innerText().then(t=>t.slice(150,400))).replace(/\n/g,' | '),await m.locator('button').evaluateAll(e=>e.map(x=>x.textContent.trim().slice(0,24))));
    for(const cb of await m.locator('input[type=checkbox]').all()){if(!await cb.isChecked().catch(()=>true))await cb.check().catch(()=>{});}
    if(!await prim.count())break;await prim.click().catch(()=>{});await sleep(700);}
  const sp=page.getByRole('button',{name:/Split the bill/}).first();
  if(!await sp.count())throw new Error('no Who-pays card: '+(await page.evaluate(()=>document.body.innerText.slice(0,500))));
  await sp.scrollIntoViewIfNeeded();await snap(page,'','who-pays-collapsed',vp,sc);
  await sp.click();await sleep(400);
  const room=page.locator('.mf-route-pick select').first();
  await room.selectOption({index:1});await sleep(300);
  const cap=page.locator('input[aria-label="Company pays up to, per night"]');
  if(!await cap.count())throw new Error('phone cap field not shown');
  await cap.scrollIntoViewIfNeeded();await snap(page,'','who-pays-company-no-cap',vp,sc);
  await cap.fill('2000');await sleep(200);await cap.scrollIntoViewIfNeeded();await snap(page,'','who-pays-cap-typed',vp,sc);
  await cap.fill('12.5');await sleep(200);await snap(page,'','who-pays-cap-bad',vp,sc);
  // audit-fix states: save a capped room on company X, then give it away
  await cap.fill('2000');await sleep(150);
  await page.getByRole('button',{name:/Save routing/}).click();await sleep(1200);
  await page.getByRole('button',{name:/Change who pays/}).first().click();await sleep(500);
  const room2=page.locator('.mf-route-pick select').first();
  const vals=await room2.locator('option').evaluateAll(o=>o.map(x=>x.value));
  const curv=await room2.inputValue();const other=vals.find(v=>v.startsWith('company:')&&v!==curv);
  if(!other)throw new Error('no second company: '+vals.join(','));
  await room2.selectOption(other);await sleep(300);
  const endsLine=page.getByText(/ends with this change/);
  if(!await endsLine.count())throw new Error('cap-ends line not shown (company)');
  await endsLine.first().scrollIntoViewIfNeeded();await snap(page,'','cap-ends-to-company',vp,sc);
  await page.locator('.mf-route-pick select').first().selectOption('guest');await sleep(300);
  if(!await page.getByText(/ends with this change/).count())throw new Error('cap-ends line not shown (guest)');
  if(await page.locator('input[aria-label="Company pays up to, per night"]').count())throw new Error('cap field shown for guest');
  await page.getByText(/ends with this change/).first().scrollIntoViewIfNeeded();await snap(page,'','cap-ends-to-guest',vp,sc);
}
