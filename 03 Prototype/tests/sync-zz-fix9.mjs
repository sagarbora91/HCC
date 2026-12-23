// File name: sorts LAST of tests/stream-*.mjs + sync-*.mjs on purpose (npm test cuts the sorted list into four shards by position; shard 1 is near the 8 GB heap limit).
// FIX9 (23 Dec 2026): the eight defects of the APK v31 test (D31-1 … D31-8). Names prefixed [FIX9]. Fictional data; money is integer paise.
import {build} from 'esbuild';
import {writeFile,mkdir} from 'node:fs/promises';
export async function register({test,M,assert}){
  await mkdir('tests/.generated',{recursive:true});
  await writeFile('tests/.generated/fix9-entry.tsx',`
import '../../src/app/nav';
import React from 'react';import {renderToStaticMarkup} from 'react-dom/server';
import {HccContext} from '../../src/app/context';
import {can,metrics} from '../../src/services/mock';
import {SfMoveModal} from '../../src/features/folio/SplitMove';
import {MaApprovals} from '../../src/mobile/admin/Approvals';
import {csSetPlanOf,csRevokePlanOf} from '../../src/domain/streams/comp-window';
import {csCoveredNights} from '../../src/domain/streams/comp-stay';
import {sfMoveRequestText,sfCompChargeSplit,sfCompChargeWords} from '../../src/domain/streams/folio-move-text';
import {shouldCentre,KEYBOARD_VISIBLE_LIMIT} from '../../src/app/keyboardFocus';
export {csSetPlanOf,csRevokePlanOf,csCoveredNights,sfMoveRequestText,sfCompChargeSplit,sfCompChargeWords,shouldCentre,KEYBOARD_VISIBLE_LIMIT};
function ctxOf(s:any,uid:string,mobile:boolean,modal:any){
  const noop=()=>{};const user=s.users.find((u:any)=>u.id===uid);
  return {s,uid,user,m:metrics(s),page:'folio',go:noop,modal,open:noop,closeModal:noop,booking:noop,error:'',busy:false,run:async()=>false,toast:noop,
    permission:(p:any)=>can(s,uid,p),display:{isMobile:mobile,mode:mobile?'mobile':'desktop',setMode:noop},setDirty:noop};
}
export function renderPhoneApprovals(s:any,uid:string){return renderToStaticMarkup(<HccContext.Provider value={ctxOf(s,uid,true,null) as any}>{React.createElement(MaApprovals)}</HccContext.Provider>);}
export function renderMove(s:any,uid:string,id:string,lineId:string){return renderToStaticMarkup(<HccContext.Provider value={ctxOf(s,uid,false,{type:'sf-move',id,room:lineId,key:'k2'}) as any}>{React.createElement(SfMoveModal,{id,room:lineId})}</HccContext.Provider>);}
`);
  await build({entryPoints:['tests/.generated/fix9-entry.tsx'],jsx:'automatic',bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/fix9.mjs',logLevel:'error',
    define:{'process.env.NODE_ENV':'"production"','process.env.HCC_BUILD':'"demo"'},loader:{'.css':'empty'},
    banner:{js:"import {createRequire as __papReq} from 'node:module';const require=__papReq(import.meta.url);"}});
  const X=await import('./.generated/fix9.mjs');
  const {seed,execute,totals}=M;
  const T='[FIX9] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const reason=fn=>{try{fn();}catch(e){return e.details?.reason??e.code;}return 'none';};
  const GSTIN='27AAPFU0939F1ZV',WHY="owner's guest";
  const TABLE=process.env.HCC_FIX9_TABLE==='1';
  const rows=[];

  // ───────────────────────── D31-3 · the exposure of a night that will post free ─────────────────────────
  /** A stay of `nights` nights at Rs 3,000 (room 106), `plan`, a company folio B (routes) with `cap`; complimentary from tonight (`scope` 'all') or from tomorrow ('next'); nothing posted yet. */
  function expo({plan,routes,cap,limit=50000000,comp='all',nights=3,split=true}={}){
    let s=execute(seed(),'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro (fictional)',gstin:GSTIN,city:'Latur',creditLimit:limit});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Exposure Guest (fictional)',room:'106',arrival:s.date,departure:addDays(s.date,nights),people:1,...(plan?{plan}:{}),...(split?{}:{company:{account:co}})});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=300000;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    if(comp)s=execute(s,'manager',{type:'STAY_COMPLIMENTARY',id,reason:WHY,...(comp==='next'?{scope:'next'}:{})});
    if(split)s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes:routes??['room','extras'],reason:'Company pays',...(cap?{capPerNight:cap}:{})});
    return {s,id,co};
  }
  const figure=(s,id,co,split)=>split?M.sfFolioExposure(s,bk(s,id),'B'):M.grpBookingExposure(s,bk(s,id));
  const same=(name,opts)=>{
    const {s,id,co}=expo(opts);const split=opts?.split!==false;
    const before=figure(s,id,co,split);
    const t=execute(s,'owner',{type:'POST_NIGHTS',id});
    const after=figure(t,id,co,split);
    rows.push([name,before,after]);
    assert.equal(before,after,name+': the exposure is the same before and after the nights post (before '+before+', after '+after+')');
    return {before,after,s,t,id};
  };
  test(T+'D31-3: a free stay adds no room money to the company folio before its nights post; the figure does not move when they post (no plan)',()=>{
    const r=same('free, no plan, folio B',{});assert.equal(r.before,0);
  });
  test(T+'D31-3: a SEPARATE plan (MAP) is still charged on a free night, counted as posted',()=>{
    const r=same('free, MAP (separate), folio B',{plan:'MAP'});
    assert.ok(r.before>0,'the meals are charged: '+r.before);
  });
  test(T+'D31-3: a BUNDLED plan (CP) on a free night becomes its own food line at the restaurant slab: counted as posted',()=>{
    const r=same('free, CP (bundled), folio B',{plan:'CP'});assert.ok(r.before>0);
  });
  test(T+'D31-3: a capped company folio: the free night adds nothing, before and after',()=>{
    const r=same('free, capped folio B',{cap:200000});assert.equal(r.before,0);
  });
  test(T+'D31-3: a stay that is free only from its second night: the first night is counted, the figure does not move when the nights post',()=>{
    const r=same('free from night 2, single folio',{comp:'next',split:false});
    // tonight is charged (Rs 3,000 + 5 % = Rs 3,150, posted at check-in): the figure is exactly that night, not three
    assert.equal(r.before,315000);
    const q=same('free from night 2, folio B',{comp:'next'});assert.equal(q.before,0,'tonight is on folio A; the later nights are free');
  });
  test(T+'D31-3: a single-folio company stay (account link, no split): same rule',()=>{
    const r=same('free, single folio (account)',{split:false});assert.equal(r.before,0);
    const p=same('free, single folio, MAP',{split:false,plan:'MAP'});assert.ok(p.before>0);
  });
  test(T+'D31-3: an ordinary stay keeps its figures to the paisa (not complimentary, with and without a plan)',()=>{
    const a=same('ordinary, folio B',{comp:null});assert.equal(a.before,3*315000);
    same('ordinary, MAP',{comp:null,plan:'MAP'});same('ordinary, CP',{comp:null,plan:'CP'});same('ordinary, capped',{comp:null,cap:200000});
  });
  test(T+'D31-3: a charge that fits the company limit is accepted on a free stay (it was refused because the free nights counted at the full rate)',()=>{
    const {s,id}=expo({limit:100000,routes:['room','extras']}); // limit Rs 1,000; the free stay owes nothing
    assert.equal(M.sfFolioExposure(s,bk(s,id),'B'),0);
    const t=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'}); // Rs 500 + 18 % = Rs 590, under the limit
    assert.equal(bk(t,id).lines.filter(l=>l.label==='Laundry').length,1);
    // a charge above the limit is still refused
    assert.notEqual(reason(()=>execute(s,'owner',{type:'CHARGE',id,label:'Laundry big',amount:200000,gst:'laundry'})),'none');
  });
  // ───────────────────────── D31-2 · a night charged to the company is not covered ─────────────────────────
  function compMove(rate,nights){
    let s=execute(seed(),'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro (fictional)',gstin:GSTIN,city:'Latur',creditLimit:50000000});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Cover Guest (fictional)',room:'106',arrival:s.date,departure:addDays(s.date,nights),people:1});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=rate;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'manager',{type:'STAY_COMPLIMENTARY',id,reason:WHY});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes:['extras'],reason:'Company pays the extras'});
    return {s,id};
  }
  const live=b=>b.lines.filter(l=>l.kind==='room'&&!l.reversalOf&&!b.lines.some(r=>r.reversalOf===l.id));
  const chargeFirst=(s,id)=>execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:live(bk(s,id)).sort((a,b)=>a.date<b.date?-1:1)[0].id,toFolio:'B',reason:'Company is the host',compChoice:'charge'});
  test(T+'D31-2: a one-night stay whose only night was charged to the company covers 0 nights (HCC-1046 Rs 4,500, HCC-1048 Rs 3,000), not 1',()=>{
    for(const rate of [450000,300000]){
      let {s,id}=compMove(rate,1);s=execute(s,'owner',{type:'POST_NIGHTS',id});
      const before=X.csCoveredNights(bk(s,id));assert.equal(before.nights,1,'posted free night: 1');
      s=chargeFirst(s,id);
      const c=X.csCoveredNights(bk(s,id));
      assert.deepEqual([c.nights,c.memo],[0,0],'rate '+rate+': the charged night is not covered');
    }
  });
  test(T+'D31-2: with another posted free night the count is the posted free nights (unchanged); a charged night never adds',()=>{
    let {s,id}=compMove(300000,3);
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const free=X.csCoveredNights(bk(s,id));assert.equal(free.posted,true);const n0=free.nights;assert.ok(n0>=2);
    s=chargeFirst(s,id);
    const c=X.csCoveredNights(bk(s,id));assert.equal(c.nights,n0-1);assert.equal(c.memo,(n0-1)*300000);
  });
  test(T+'audit C: one night charged to the company and the later nights not posted yet: covered = the later nights only (before the fix every night was counted)',()=>{
    let {s,id}=compMove(300000,3);s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const first=live(bk(s,id)).sort((a,b)=>a.date<b.date?-1:1)[0];
    s=chargeFirst(s,id);
    s=structuredClone(s);const b=bk(s,id);b.lines=b.lines.filter(l=>!(l.kind==='room'&&l.date>first.date)); // the later nights are not posted yet
    assert.ok(!b.lines.some(l=>l.kind==='room'&&l.date>first.date));
    const c=X.csCoveredNights(b);
    assert.deepEqual([c.posted,c.nights,c.memo],[false,2,600000],'2 later nights at the agreed rate; the charged night is not covered');
  });
  test(T+'D31-2: before any night posts, a record that covers the whole stay still counts every night at the agreed rate',()=>{
    const {s,id}=compMove(300000,3);const b=structuredClone(bk(s,id));b.lines=b.lines.filter(l=>l.kind!=='room');
    const c=X.csCoveredNights(b);assert.deepEqual([c.nights,c.memo,c.posted],[3,900000,false]);
  });

  // ───────────────────────── D31-7 / D31-4 · the one wording of a charge move ─────────────────────────
  const text=html=>html.replace(/<[^>]+>/g,' ').replace(/&#x27;|&#39;/g,"'").replace(/&amp;/g,'&').replace(/\s+/g,' ');
  function capSetup(rate=250000,cap=150000){
    let s=execute(seed(),'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro (fictional)',gstin:GSTIN,city:'Latur',creditLimit:50000000});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Cap Words Guest (fictional)',room:'106',arrival:s.date,departure:addDays(s.date,2),people:1});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=rate;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'manager',{type:'STAY_COMPLIMENTARY',id,reason:WHY});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes:['room','extras'],reason:'Company pays',...(cap?{capPerNight:cap}:{})});
    return {s,id};
  }
  const firstLive=(s,id)=>live(bk(s,id)).sort((a,b)=>a.date<b.date?-1:1)[0];
  test(T+'D31-4: the dialog says what each folio gets on a capped company folio (Rs 1,500 on B, Rs 1,000 on A, each + GST at the slab of the full night)',()=>{
    const {s,id}=capSetup();const l=firstLive(s,id);
    const p=X.sfCompChargeSplit(s,bk(s,id),l,'B');
    assert.deepEqual([p.company.net,p.company.tax,p.guest.net,p.guest.tax,p.bps],[150000,7500,100000,5000,500]);
    assert.equal(X.sfCompChargeWords(p,'B'),'₹1,500 + GST ₹75 on folio B, ₹1,000 + GST ₹50 on folio A (GST at the 5 % slab of the full night)');
    // the pair really posts what the words say (same functions): charge it and compare
    const t=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:l.id,toFolio:'B',reason:'Company is the host',compChoice:'charge'});
    const b=bk(t,id),cap=live(b).find(x=>x.folio==='B'&&x.date===l.date),rest=b.lines.find(x=>x.nightRestOf===cap.id);
    assert.deepEqual([cap.amount,rest.amount,rest.folio],[150000,100000,'A']);
    // the dialog (desktop and phone share it) builds its choice and its note from the same two functions (checked in the next-but-one test: the source names them)
  });
  test(T+'D31-7: the Approvals wording of a free-night move: the request name, the folio, and the choice with its meaning in money',()=>{
    const {s,id}=capSetup();const l=firstLive(s,id);
    const ask=choice=>execute(s,'reception',{type:'SF_LINE_MOVE',id,lineId:l.id,toFolio:'B',reason:'Company is the host',compChoice:choice});
    const free=ask('free').approvals.at(-1),chg=ask('charge').approvals.at(-1);
    const f=X.sfMoveRequestText(ask('free'),free),c=X.sfMoveRequestText(ask('charge'),chg);
    assert.equal(f.name,'Move a charge to folio B');assert.match(f.choice,/^Keep the night free · value not charged ₹2,500$/);assert.equal(f.amount,'value not charged ₹2,500','Rs 2,500 next to "Keep the night free" does not read as a charge');
    assert.match(c.choice,/^Charge the company · ₹1,500 \+ GST ₹75 on folio B, ₹1,000 \+ GST ₹50 on folio A/);assert.match(c.amount,/^charged ₹1,500 \+ GST to folio B$/);
    assert.match(f.where,/Room night/);assert.match(f.where,/to folio B/);
    // an approval that comes from the server (target = the line, meta.toFolio / meta.compChoice only): the same text
    const srv={booking:id,target:l.id,amount:250000,kind:'line-move',meta:{command:'APPROVAL',toFolio:'B',compChoice:'free'}};
    assert.equal(X.sfMoveRequestText(s,srv).choice,f.choice);
    // an ordinary line moves with its amount as before; another kind of approval is not worded here
    const u=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});const lau=bk(u,id).lines.find(x=>x.label==='Laundry');
    const o=execute(u,'reception',{type:'SF_LINE_MOVE',id,lineId:lau.id,toFolio:'A',reason:'Guest pays the laundry'}).approvals.at(-1);
    assert.equal(X.sfMoveRequestText(u,o).amount,'₹500');assert.equal(X.sfMoveRequestText(u,{...o,kind:'refund'}),undefined);
  });
  test(T+'D31-7: the Approvals page and the folio list use the shared helper (no second wording)',()=>{
    const fs=process.getBuiltinModule('node:fs');
    for(const f of ['src/features/admin/ApprovalsAudit.tsx','src/features/folio/modals.tsx','src/features/folio/SplitMove.tsx'])assert.match(fs.readFileSync(f,'utf8'),/folio-move-text/,f);
    assert.match(fs.readFileSync('src/features/folio/SplitMove.tsx','utf8'),/sfCompChargeWords\(split,to\)/,'the dialog words the choice and the note with the shared function');
    assert.doesNotMatch(fs.readFileSync('src/features/folio/modals.tsx','utf8'),/' · Charge the company':' · Keep the night free'/,'the old inline wording is gone');
  });

  // ───────────────────────── D31-1 / 5 / 6 / 8 · the phone and tablet screens ─────────────────────────
  test(T+'D31-1: tick boxes of the phone forms are 24 px inside a 48 px label; hall.css no longer stretches tick boxes',()=>{
    const fs=process.getBuiltinModule('node:fs');const css=fs.readFileSync('src/styles/y-scrfix.css','utf8'),hall=fs.readFileSync('src/styles/hall.css','utf8');
    assert.match(css,/m-sheet \.form label\.checkbox-line\{min-height:48px/);assert.match(css,/input\[type=checkbox\],:root \.modal\.m-sheet \.form label\.checkbox-line input\[type=radio\]\{[^}]*width:24px;height:24px;min-height:0/);
    assert.match(hall,/\.m-sheet \.inline input:not\(\[type=checkbox\]\):not\(\[type=radio\]\)/,'the hall rule leaves tick boxes alone');
    assert.doesNotMatch(css.slice(css.indexOf('FIX9')),/#[0-9a-fA-F]{3,8}\b/,'no hex colour in the new rules');
  });
  test(T+'D31-5: while the visible area is small (keyboard open) a focused field is centred; a normal screen is left alone',()=>{
    assert.equal(X.shouldCentre(127),true);assert.equal(X.shouldCentre(X.KEYBOARD_VISIBLE_LIMIT),true);assert.equal(X.shouldCentre(X.KEYBOARD_VISIBLE_LIMIT+1),false);assert.equal(X.shouldCentre(740),false);
    const fs=process.getBuiltinModule('node:fs');assert.match(fs.readFileSync('src/main.tsx','utf8'),/keepFocusVisible\(\)/);
  });
  test(T+'D31-6 / D31-8: the hub link wraps; touch screens get 48 px line buttons and a 48 px Comment box',()=>{
    const fs=process.getBuiltinModule('node:fs');const css=fs.readFileSync('src/styles/y-scrfix.css','utf8');
    assert.match(css,/\.cfg-hublink\{white-space:normal;text-align:left;max-width:100%;overflow-wrap:anywhere\}/);
    assert.match(css,/@media \(pointer:coarse\)\{[^]*\.modal table td \.text-btn\{min-width:48px;min-height:48px[^]*\.fbk-sheet textarea\{min-height:48px/);
  });

  // ───────────────────────── audit A · stopping a free stay is checked against the company limit ─────────────────────────
  const REV=(id,over={})=>({type:'STAY_COMPLIMENTARY_REVOKE',id,reason:'guest will pay from tonight',...over});
  test(T+'audit A: stopping a free stay that would take the company over its limit is refused (direct, no override); nothing is saved',()=>{
    const {s,id}=expo({limit:100000,routes:['room']});          // limit Rs 1,000, 3 free nights at Rs 3,000 not posted: exposure 0, the folio opened
    assert.equal(M.sfFolioExposure(s,bk(s,id),'B'),0);
    for(const who of ['manager','owner']){
      const m=(()=>{try{execute(s,who,REV(id));}catch(e){return e.message;}return 'none';})();
      assert.match(m,/Credit limit exceeded for Deccan Agro/,who+': '+m);assert.match(m,/this split folio needs ₹9,450/);
    }
    assert.equal(bk(s,id).complimentaryLog.length,1,'no record was added by the refusal');
  });
  test(T+'audit A: the same with one free night already posted; a revoke within the limit passes',()=>{
    const {s:s0,id}=expo({limit:100000,routes:['room']});const s=execute(s0,'owner',{type:'POST_NIGHTS',id});
    assert.ok(live(bk(s,id)).some(l=>l.amount===0&&l.memo),'a free night is posted');
    assert.match((()=>{try{execute(s,'manager',REV(id));}catch(e){return e.message;}return 'none';})(),/Credit limit exceeded/);
    const {s:big,id:bid}=expo({limit:50000000,routes:['room']});const t=execute(big,'manager',REV(bid));
    assert.equal(bk(t,bid).complimentaryLog.at(-1).kind,'revoke');
  });
  test(T+'audit A: a revoke through an approval is refused when the Manager approves it; the approval stays pending and nothing is saved',()=>{
    const {s,id}=expo({limit:100000,routes:['room']});
    const t=execute(s,'reception',REV(id));const apr=t.approvals.at(-1);assert.equal(apr.status,'Pending');
    assert.match((()=>{try{execute(t,'manager',{type:'APPROVAL',id:apr.id,approve:true});}catch(e){return e.message;}return 'none';})(),/Credit limit exceeded/);
    assert.equal(t.approvals.at(-1).status,'Pending','the state that was passed in is untouched');assert.equal(bk(t,id).complimentaryLog.length,1);
  });
  /** An unsplit stay: booked and checked in without a company, made complimentary (3 nights, none posted), THEN billed to the company (exposure 0 passes any limit): the gap D31-3 opened. */
  function linked({limit=100000,company=true}={}){
    let s=execute(seed(),'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro (fictional)',gstin:GSTIN,city:'Latur',creditLimit:limit});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Linked Guest (fictional)',room:'106',arrival:s.date,departure:addDays(s.date,3),people:1});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=300000;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'manager',{type:'STAY_COMPLIMENTARY',id,reason:WHY});
    if(company)s=execute(s,'owner',{type:'BOOKING_COMPANY',id,account:co});
    return {s,id,co};
  }
  const msgOf2=fn=>{try{fn();}catch(e){return e.message;}return 'none';};
  test(T+'unsplit company stay: stopping the free stay is refused when it takes the company over its limit (direct), nothing saved',()=>{
    const {s,id,co}=linked();
    assert.equal(M.grpExposure(s,M.grpCompany(s,co)),0,'linking a free stay passes: exposure 0');
    for(const who of ['manager','owner']){const m=msgOf2(()=>execute(s,who,REV(id)));assert.match(m,/Credit limit exceeded for Deccan Agro/,who+': '+m);assert.match(m,/booking needs ₹9,450/);}
    assert.equal(bk(s,id).complimentaryLog.length,1,'the input state is untouched');
  });
  test(T+'unsplit company stay: through an approval it is refused and the approval stays pending; within the limit it passes; a stay without a company is untouched',()=>{
    const {s,id}=linked();
    const t=execute(s,'reception',REV(id));const apr=t.approvals.at(-1);assert.equal(apr.status,'Pending');
    assert.match(msgOf2(()=>execute(t,'manager',{type:'APPROVAL',id:apr.id,approve:true})),/Credit limit exceeded/);
    assert.equal(t.approvals.at(-1).status,'Pending');
    const big=linked({limit:50000000});const ok=execute(big.s,'manager',REV(big.id));assert.equal(bk(ok,big.id).complimentaryLog.at(-1).kind,'revoke');
    const none=linked({company:false});const free=execute(none.s,'manager',REV(none.id));assert.equal(bk(free,none.id).complimentaryLog.at(-1).kind,'revoke','no company: no check');
  });
  test(T+'in-house RATE INCREASE on an unsplit company stay is not checked on either side (older; goes to the owner)',()=>{
    const {s0,id}=(()=>{const x=linked({limit:50000000});const s0=execute(x.s,'owner',{type:'GRP_LIMIT_SET',company:x.co,limit:100000});return {s0,id:x.id};})();
    assert.equal(reason(()=>execute(s0,'owner',{type:'STAY_RATE_CHANGE',booking:id,rate:900000,scope:'today-next',reason:'Rate corrected'})),'none');
  });

  // ───────────────────────── audit B · the choice survives the execution of the move ─────────────────────────
  test(T+'audit B: the wording of a free-night move while pending, after execution and after a rejection, both choices, with and without a cap',()=>{
    for(const cap of [150000,0]){
      for(const choice of ['free','charge']){
        const {s,id}=capSetup(250000,cap||null);const l=firstLive(s,id);
        const req=execute(s,'reception',{type:'SF_LINE_MOVE',id,lineId:l.id,toFolio:'B',reason:'Company is the host',compChoice:choice});
        const apr=req.approvals.at(-1);
        const wordsOf=(st,a)=>X.sfMoveRequestText(st,a);
        const pending=wordsOf(req,apr);
        const done=execute(req,'manager',{type:'APPROVAL',id:apr.id,approve:true}),exec=wordsOf(done,done.approvals.find(x=>x.id===apr.id));
        const rej=execute(req,'manager',{type:'APPROVAL',id:apr.id,approve:false}),rejected=wordsOf(rej,rej.approvals.find(x=>x.id===apr.id));
        const label=`${choice}/${cap?'cap':'no cap'}`;
        assert.ok(pending.choice&&exec.choice&&rejected.choice,label+': the choice shows in every state');
        assert.equal(exec.choice,pending.choice,label+': executed = pending words');assert.equal(rejected.choice,pending.choice,label+': rejected = pending words');
        assert.equal(exec.amount,pending.amount,label);
        if(choice==='free'){assert.match(exec.choice,/^Keep the night free · value not charged ₹2,500$/);assert.equal(exec.amount,'value not charged ₹2,500');}
        else{assert.match(exec.choice,cap?/^Charge the company · ₹1,500 \+ GST ₹75 on folio B, ₹1,000 \+ GST ₹50 on folio A/:/^Charge the company · ₹2,500 \+ GST ₹125 on folio B \(GST/);}
        // the executed move really posted what the words say
        if(choice==='charge'){const b=bk(done,id),cl=live(b).find(x=>x.folio==='B'&&x.movedFrom===l.id);assert.equal(cl.amount,cap?150000:250000);}
      }
    }
  });
  test(T+'audit B: an executed "charge" keeps the words of what was posted when the cap changes later; no booking loaded: the choice still shows',()=>{
    const {s,id}=capSetup(250000,150000);const l=firstLive(s,id);
    let t=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:l.id,toFolio:'B',reason:'Company is the host',compChoice:'charge'});
    const apr=t.approvals.at(-1);const before=X.sfMoveRequestText(t,apr).choice;
    t=execute(t,'owner',{type:'SF_ROUTE_SET',id,folio:'B',routes:['room','extras'],reason:'Cap lowered',capPerNight:100000});
    assert.equal(X.sfMoveRequestText(t,apr).choice,before,'the cap changed to Rs 1,000; the posted split is still Rs 1,500 / Rs 1,000');
    const bare=X.sfMoveRequestText(seed(),{booking:'none',target:'x',amount:250000,kind:'line-move',meta:{toFolio:'B',compChoice:'free'}});
    assert.equal(bare.choice,'Keep the night free · value not charged ₹2,500');
    const bareCharge=X.sfMoveRequestText(seed(),{booking:'none',target:'x',amount:250000,kind:'line-move',meta:{toFolio:'B',compChoice:'charge'}});
    assert.match(bareCharge.choice,/^Charge the company · ₹2,500 \+ GST on folio B$/);
  });

  // ───────────────────────── D32-1 · the box shows what the approval will do ─────────────────────────
  /** A 3-night stay (rate Rs 2,000) in house (tonight = night 2 of the stay, one night closed behind it) or not yet arrived; `postTonight` posts the night(s) up to tonight first. */
  function csStay({inHouse=true,postTonight=false,nights=3}={}){
    let s=seed();
    if(inHouse){ // the fixture stay HCC-1047 (Tara Iyer, in house 23 to 26 Oct, tonight = 24 Oct): its first night is posted and closed
      const id='HCC-1047';if(postTonight)s=execute(s,'owner',{type:'POST_NIGHTS',id});
      return {s,id};
    }
    const arrival=addDays(s.date,2);
    s=execute(s,'owner',{type:'BOOK',guest:'Box Guest (fictional)',room:'106',arrival,departure:addDays(arrival,nights),people:1});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=200000;
    return {s,id};
  }
  const SCOPES=['next','today-next','all'];
  for(const inHouse of [true,false])for(const postTonight of [false,true]){
    if(!inHouse&&postTonight)continue;
    test(T+`D32-1: "Make complimentary" box = the folio note after the approval, every "Applies from" (${inHouse?'in house':'not arrived'}, tonight ${postTonight?'posted':'not posted'})`,()=>{
      for(const scope of SCOPES){
        const {s,id}=csStay({inHouse,postTonight});
        const box=X.csSetPlanOf(s,bk(s,id),scope);
        const t=execute(s,'manager',{type:'STAY_COMPLIMENTARY',id,reason:WHY,scope});
        const note=X.csCoveredNights(bk(t,id));
        assert.deepEqual([box.nights.length,box.memo],[note.nights,note.memo],`${scope}: box ${box.nights.length} · ${box.memo}, note ${note.nights} · ${note.memo}`);
        assert.equal(box.memo,box.nights.length*bk(s,id).rate);
      }
    });
    test(T+`D32-1: "Stop complimentary" announces exactly the nights charged again, every "Applies from" (${inHouse?'in house':'not arrived'}, tonight ${postTonight?'posted':'not posted'})`,()=>{
      for(const scope of SCOPES){
        const {s,id}=csStay({inHouse,postTonight});
        const t0=execute(s,'manager',{type:'STAY_COMPLIMENTARY',id,reason:WHY,scope:'all'});
        const before=X.csCoveredNights(bk(t0,id)),stop=X.csRevokePlanOf(t0,bk(t0,id),scope);
        const t=execute(t0,'manager',{type:'STAY_COMPLIMENTARY_REVOKE',id,reason:'guest will pay',scope});
        const after=X.csCoveredNights(bk(t,id));
        assert.equal(before.nights-after.nights,stop.nights.length,`${scope}: announced ${stop.nights.length}, charged again ${before.nights-after.nights}`);
        assert.equal(stop.value,stop.nights.length*bk(s,id).rate);
      }
    });
  }
  test(T+'D32-1: HCC-1047 "Next day onward": the box says 1 night and its value, as the folio does after the approval (it counted every night from today)',()=>{
    const {s,id}=csStay({inHouse:true,postTonight:false});const rate=bk(s,id).rate;
    const box=X.csSetPlanOf(s,bk(s,id),'next');assert.deepEqual([box.nights.length,box.memo],[1,rate]);
    const t=execute(s,'manager',{type:'STAY_COMPLIMENTARY',id,reason:WHY,scope:'next'});
    assert.deepEqual([X.csCoveredNights(bk(t,id)).nights,X.csCoveredNights(bk(t,id)).memo],[1,rate]);
    const tonight=live(bk(t,id)).find(l=>l.date===t.date);assert.ok(tonight&&tonight.amount===rate,'tonight is charged at the agreed rate');
  });
  test(T+'D32-1 (value, two rates): tonight posted at the old rate, a new rate from tomorrow: the box value = the folio note after the approval (old + new), not nights x the new rate',()=>{
    const {s:s0,id}=csStay({inHouse:true,postTonight:false});const old=bk(s0,id).rate,fresh=old+50000;
    const s=execute(s0,'owner',{type:'STAY_RATE_CHANGE',booking:id,rate:fresh,scope:'next',reason:'Rate corrected'}); // tonight posts at the old rate, tomorrow on at the new
    assert.ok(live(bk(s,id)).some(l=>l.date===s.date&&l.amount===old),'tonight is posted at the old rate');
    const box=X.csSetPlanOf(s,bk(s,id),'today-next');
    assert.equal(box.nights.length,2);assert.equal(box.memo,old+fresh,'4,500-style: 2,000 posted + 2,500 not posted, never 2 x 2,500');
    const t=execute(s,'manager',{type:'STAY_COMPLIMENTARY',id,reason:WHY,scope:'today-next'});
    const note=X.csCoveredNights(bk(t,id));assert.deepEqual([note.nights,note.memo],[box.nights.length,box.memo]);
    // stopping charges what the app charges: the agreed rate (the new one) for every night
    const stop=X.csRevokePlanOf(t,bk(t,id),'today-next');assert.equal(stop.value,stop.nights.length*fresh);
  });
  test(T+'D32-1: one meaning of the covered count (2, then 2 after the first night audit, then 2 when all are posted)',()=>{
    const {s,id}=csStay({inHouse:true,postTonight:false});
    const t=execute(s,'manager',{type:'STAY_COMPLIMENTARY',id,reason:WHY,scope:'today-next'});   // tonight and tomorrow
    assert.equal(X.csCoveredNights(bk(t,id)).nights,2,'after the approval (nothing of the two posted)');
    const posted=execute(t,'owner',{type:'POST_NIGHTS',id});                                           // tonight posts (free), tomorrow not yet
    assert.equal(X.csCoveredNights(bk(posted,id)).nights,2,'after the first night audit: one posted + one to come');
    assert.equal(X.csCoveredNights(bk(posted,id)).memo,2*bk(posted,id).rate);
    // all posted (the last night's line added by hand as the night run would)
    const all=structuredClone(posted);const b=bk(all,id);const last=addDays(b.departure,-1);
    if(!b.lines.some(l=>l.kind==='room'&&l.date===last&&!l.reversalOf))b.lines.push({id:'night:'+id+':'+last,label:'Room night · '+last+' · Complimentary',amount:0,date:last,kind:'room',taxBps:0,memo:b.rate,folio:'A'});
    assert.equal(X.csCoveredNights(b).nights,2,'all posted');
  });
  test(T+'D32-1: the dialog reads the shared window helper (no second calculation in the box)',()=>{
    const fs=process.getBuiltinModule('node:fs');const src=fs.readFileSync('src/features/folio/CompStay.tsx','utf8'),h=fs.readFileSync('src/services/mock/handlers/comp-stay.ts','utf8');
    assert.match(src,/csSetPlanOf\(s,b,sc\)/);assert.match(src,/csRevokePlanOf\(s,b,sc\)/);assert.doesNotMatch(src,/rest\*b\.rate/);assert.match(h,/csWindow\(s,x,scope\)/);
    assert.match(src,/Nights charged again: \$\{stopPlan\.nights\.length\} · \$\{money\(stopPlan\.value\)\} plus GST at the agreed rate/);
  });

  // ───────────────────────── phone gaps of the v32 test ─────────────────────────
  test(T+'D31-7 (phone): the phone Approvals page words a charge move with the shared helper: name, folio, the choice with its meaning in money (never "line-move")',()=>{
    const {s,id}=capSetup(250000,150000);const l=firstLive(s,id);
    for(const [choice,want] of [['free',/Keep the night free · value not charged ₹2,500/],['charge',/Charge the company · ₹1,500 \+ GST ₹75 on folio B, ₹1,000 \+ GST ₹50 on folio A/]]){
      const t=execute(s,'reception',{type:'SF_LINE_MOVE',id,lineId:l.id,toFolio:'B',reason:'Company is the host',compChoice:choice});
      const html=text(X.renderPhoneApprovals(t,'owner'));
      assert.match(html,/Move a charge to folio B/,choice);assert.match(html,want,choice);assert.match(html,/Choice/);
      assert.doesNotMatch(html,/line-move/i,'the raw kind is gone: '+choice);
      if(choice==='free')assert.match(html,/value not charged ₹2,500/);else assert.match(html,/charged ₹1,500 \+ GST to folio B/);
    }
  });
  test(T+'D31-1 follow-up / D31-5 / D31-7: the CSS of the phone gaps (saved-folio rows 48 px, short-height frame, wrapping amount)',()=>{
    const fs=process.getBuiltinModule('node:fs');const css=fs.readFileSync('src/styles/y-scrfix.css','utf8'),paper=fs.readFileSync('src/styles/y-paper.css','utf8');
    assert.match(css,/\.m-sheet \.sf-folio-edit \.sf-routes label\.checkbox-line\{min-height:48px;display:flex;flex-direction:row;align-items:center/);
    assert.match(css,/\.sf-routes label\.checkbox-line input\[type=checkbox\]\{flex:none;width:24px;height:24px/);
    assert.match(css,/\.ma-card-top \.ma-amt\{white-space:normal/);
    assert.match(css,/@media \(max-height:200px\)\{\s*\.modal\.m-sheet \.modal-actions,\.m-sheet \.fit-form-actions\{position:static\}/);
    assert.match(paper,/@media \(orientation:landscape\) and \(max-height:200px\)\{[^]*\.m-appbar\{position:static[^]*\.fit-panel-body[^]*overflow:visible/);
  });

  // ───────────────────────── D32-10 · a member of a bill-to-company group block ─────────────────────────
  const CO=s=>M.grpCompany(s,'CO-1'),EXP=s=>M.grpExposure(s,CO(s));
  /** HCC-1044 (block GB-1, company CO-1, in house, not split) made complimentary from tonight, then CO-1's limit set to `limit` (paise). */
  function member(limit){
    let s=execute(seed(),'manager',{type:'STAY_COMPLIMENTARY',id:'HCC-1044',reason:WHY,scope:'today-next'});
    if(limit!==undefined)s=execute(s,'owner',{type:'GRP_LIMIT_SET',company:'CO-1',limit});
    return s;
  }
  const REV2=over=>({type:'STAY_COMPLIMENTARY_REVOKE',id:'HCC-1044',reason:'guest will pay from tonight',scope:'today-next',...over});
  test(T+'D32-10: stopping a free stay of a block member is refused when it takes the block company over its limit; refused text names the company; nothing saved',()=>{
    const free=member(),before=EXP(free);
    const stopped=execute(free,'manager',REV2()),after=EXP(stopped);
    assert.ok(after>before,'stopping the free stay raises the company\'s exposure ('+before+' → '+after+')');
    const s=execute(free,'owner',{type:'GRP_LIMIT_SET',company:'CO-1',limit:after-100});   // one rupee under what the stop would use
    for(const who of ['manager','owner']){const m=(()=>{try{execute(s,who,REV2());}catch(e){return e.message;}return 'none';})();assert.match(m,/Credit limit exceeded for /,who+': '+m);}
    assert.equal(bk(s,'HCC-1044').complimentaryLog.length,1,'nothing saved');assert.equal(EXP(s),before);
  });
  test(T+'D32-10: exactly at the limit passes; within the limit passes; a group not billed to a company is untouched',()=>{
    const free=member(),after=EXP(execute(free,'manager',REV2()));
    const atLimit=execute(free,'owner',{type:'GRP_LIMIT_SET',company:'CO-1',limit:after});
    assert.equal(bk(execute(atLimit,'manager',REV2()),'HCC-1044').complimentaryLog.at(-1).kind,'revoke','exposure = limit is not over it');
    const big=execute(free,'owner',{type:'GRP_LIMIT_SET',company:'CO-1',limit:after*3});assert.equal(bk(execute(big,'manager',REV2()),'HCC-1044').complimentaryLog.at(-1).kind,'revoke');
    // the block is billed to the guests, not to a company: no company is touched
    let g=structuredClone(free);for(const b of g.groupsX.blocks)b.billTo='guest';
    g=execute(g,'owner',{type:'GRP_LIMIT_SET',company:'CO-1',limit:100});
    assert.equal(bk(execute(g,'manager',REV2()),'HCC-1044').complimentaryLog.at(-1).kind,'revoke');
  });
  test(T+'D32-10: through an approval the stop is refused when the approver decides it, and the approval stays pending',()=>{
    const free=member(),after=EXP(execute(free,'manager',REV2()));
    const s=execute(free,'owner',{type:'GRP_LIMIT_SET',company:'CO-1',limit:after-100});
    const t=execute(s,'reception',REV2());const apr=t.approvals.at(-1);assert.equal(apr.status,'Pending');
    assert.match((()=>{try{execute(t,'manager',{type:'APPROVAL',id:apr.id,approve:true});}catch(e){return e.message;}return 'none';})(),/Credit limit exceeded/);
    assert.equal(t.approvals.at(-1).status,'Pending');assert.equal(bk(t,'HCC-1044').complimentaryLog.length,1);
  });
  test(T+'D32-10: a split member: folio A reaches the block company (checked once, here); a second company folio is checked by its own limit, once',()=>{
    let s=member();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Second Co (fictional)',gstin:'27AABCM4521K1ZI',city:'Latur',creditLimit:50000000});
    const co2=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id:'HCC-1044',payer:{kind:'company',ref:co2},routes:['extras'],reason:'Second company pays the extras'});
    const after=EXP(execute(s,'manager',REV2()));
    // block company too small: refused once, naming the block company
    const tight=execute(s,'owner',{type:'GRP_LIMIT_SET',company:'CO-1',limit:after-100});
    const m=(()=>{try{execute(tight,'manager',REV2());}catch(e){return e.message;}return 'none';})();
    assert.match(m,new RegExp('Credit limit exceeded for '+CO(tight).name.replace(/[()]/g,'.')),m);
    // block company fine, second company (company folio B holds the room) too small
    let r=execute(s,'owner',{type:'SF_ROUTE_SET',id:'HCC-1044',folio:'B',routes:['room','extras'],reason:'Second company pays the room'});
    r=execute(r,'owner',{type:'GRP_LIMIT_SET',company:co2,limit:100});
    const m2=(()=>{try{execute(r,'manager',REV2());}catch(e){return e.message;}return 'none';})();
    assert.notEqual(m2,'none','the second company\'s own limit refuses it');assert.match(m2,/Second Co/);
    // both fine: passes
    assert.equal(bk(execute(s,'manager',REV2()),'HCC-1044').complimentaryLog.at(-1).kind,'revoke');
  });

  test(T+'D32-10 follow-up: split block member, tonight\'s free night posted: room routed to the second company folio B = no false refusal for the block company; room left on folio A, really over the limit = refused',()=>{
    const base=()=>{let s=member();s=execute(s,'owner',{type:'POST_NIGHTS',id:'HCC-1044'});
      s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Second Co (fictional)',gstin:'27AABCM4521K1ZI',city:'Latur',creditLimit:50000000});return s;};
    const co2=s=>s.groupsX.companies.at(-1).id;
    // room on B (no cap): the re-posted night is the second company's, the block company's figure does not rise
    let r=base();r=execute(r,'owner',{type:'SF_FOLIO_OPEN',id:'HCC-1044',payer:{kind:'company',ref:co2(r)},routes:['room'],reason:'Second company pays the room'});
    const before=EXP(r);r=execute(r,'owner',{type:'GRP_LIMIT_SET',company:'CO-1',limit:before});
    const done=execute(r,'manager',REV2());assert.equal(bk(done,'HCC-1044').complimentaryLog.at(-1).kind,'revoke','not refused');
    assert.equal(EXP(done),before,'the true figure of the block company is unchanged');
    assert.ok(live(bk(done,'HCC-1044')).filter(l=>l.amount>0&&l.date>=done.date).every(l=>l.folio==='B'),'the re-posted nights are on folio B: '+JSON.stringify(live(bk(done,'HCC-1044')).map(l=>[l.date,l.amount,l.folio])));
    // room on folio A (extras on B): the block company really takes the nights: over the limit is refused
    let a=base();a=execute(a,'owner',{type:'SF_FOLIO_OPEN',id:'HCC-1044',payer:{kind:'company',ref:co2(a)},routes:['extras'],reason:'Second company pays the extras'});
    const b4=EXP(a);a=execute(a,'owner',{type:'GRP_LIMIT_SET',company:'CO-1',limit:b4});
    assert.match(msgOf2(()=>execute(a,'manager',REV2())),/Credit limit exceeded/);
  });

  test(T+'D31-3: print the before/after table',()=>{
    if(TABLE)for(const [n,b,a] of rows)console.log('TABLE|'+n+'|'+b+'|'+a);
  });
}
