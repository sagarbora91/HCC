// File name: sorts near the end of the list like the other sync-zz-* files (shard 1 of npm test is near the heap limit).
// FIX10 (24 Dec 2026): Part A screens and wording (APK v32 D32-2 … D32-8). Names prefixed [FIX10]. Source checks: the sizes themselves are measured in the browser (report).
import {readFile} from 'node:fs/promises';
import {build} from 'esbuild';
export async function register({test,M,assert}){
  const read=async p=>(await readFile(p,'utf8')).replace(/\r\n/g,'\n');
  const css=await read('src/styles/y-scrfix.css'),hub=await read('src/styles/rpt-hub.css'),pm=await read('src/features/maintenance/PmCalendar.tsx');
  test('[FIX10] D32-2 phone sheet tabs are 48 px',()=>{assert.match(css,/\.modal\.m-sheet \.tabs button,\.m-shell \.tabs button\{min-height:48px/);});
  test('[FIX10] D32-3 PM calendar occurrences and month arrows are 48 px',()=>{
    assert.match(pm,/minHeight:phone\?48:0/);assert.equal((pm.match(/pmc-arrow/g)||[]).length,2);assert.match(css,/\.pmc-arrow\{min-width:48px;min-height:48px/);});
  test('[FIX10] D32-4 wake-up banner buttons are 48 px',()=>{assert.match(css,/\.dk-alerts \.dk-act \.btn[^{]*\{min-width:48px;min-height:48px/);});
  test('[FIX10] D32-6 the toast dismiss button is 48 px on touch and narrow screens',()=>{assert.match(css,/\.toast button\{min-width:48px;min-height:48px/);});
  test('[FIX10] D32-7 the favourite stars are 48 px wide',()=>{assert.match(hub,/\.rpt-fav\{[^}]*min-width:48px;min-height:48px/);});
  test('[FIX10] paper form: room for the focus ring under the label',()=>{assert.match(css,/\.paper-f\{gap:8px\}/);});
  // audit F3: the phone rules of y-paper.css are more specific than y-scrfix.css, so the room for the ring (3 px wide, 3 px out) is set there, upright and sideways
  const paper=await read('src/styles/y-paper.css');
  test('[FIX10] F3: the phone paper form leaves 6 px for the focus ring, upright and sideways',()=>{
    assert.deepEqual([...paper.matchAll(/\.m-shell \.paper-page \.paper-f\{gap:([^}]*)\}/g)].map(m=>m[1]),['6px','6px']);});
  test('[FIX10] D32-8 the paper rounding basis describes the slab rule the code enforces, the same words on both sides',async()=>{
    const app=(await read('src/domain/reports/tax/paper-reports.ts')),srv=(await read('../08 Production/src/Hcc.Reporting/Reports/Tax/PaperReports.cs'));
    const words='differs from HCC\'s by more than 5 paise needs a written reason and is confirmed by the Owner only.';
    assert.ok(app.replace(/\\'/g,"'").includes(words));assert.ok(srv.includes(words));
    assert.ok(!app.includes('5-paise band')&&!srv.includes('5-paise band'));});

  await build({stdin:{contents:"export {sfMoveRequestText} from './src/domain/streams/folio-move-text';export {approvalFromServer} from './src/clients/sync/money/wire';",resolveDir:'.',loader:'ts'},
    bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/fix10.mjs',logLevel:'error'});
  const W=await import('./.generated/fix10.mjs');
  const {seed,execute}=M;
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  test('[FIX10] point 9: a move with a discount shows the approver the NET amount and names the discount',()=>{
    let s=seed();
    s=execute(s,'owner',{type:'BOOK',guest:'Net Amount Guest (fictional)',room:'105',arrival:s.date,departure:addDays(s.date,3),people:1});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'guest',name:'Brother (fictional)'},routes:[]});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'DISCOUNT',id,amount:20000,reason:'Loyalty'});
    const night=bk(s,id).lines.find(l=>l.kind==='room'),disc=bk(s,id).lines.find(l=>l.kind==='discount');
    s=execute(s,'reception',{type:'SF_LINE_MOVE',id,lineId:night.id,alsoMove:[disc.id],toFolio:'B',reason:'Brother pays tonight with its discount'});
    const a=s.approvals.at(-1),net=night.amount+disc.amount;
    assert.equal(a.status,'Pending');assert.equal(a.amount,net,'stored net');
    const mv=W.sfMoveRequestText(s,a),inr=p=>(p/100).toLocaleString('en-IN');
    assert.ok(mv.amount.includes(inr(net)),'amount is net: '+mv.amount);assert.ok(!mv.amount.includes(inr(night.amount-disc.amount)),'not the sum of the absolute amounts');
    assert.ok(mv.where.includes('less '+disc.label)&&mv.where.includes(inr(-disc.amount)),'the discount is named: '+mv.where);
    // an approval stored before this fix carries the sum of the absolute amounts: the words still say the net
    assert.ok(W.sfMoveRequestText(s,{...a,amount:night.amount-disc.amount}).amount.includes(inr(net)));
    s=execute(s,'manager',{type:'APPROVAL',id:a.id,approve:true});
    assert.ok(W.sfMoveRequestText(s,s.approvals.find(x=>x.id===a.id)).amount.includes(inr(net)),'after the move too');
  });
  test('[FIX10] point 9: the server approval carries the discount lines, so the words name them in production',()=>{
    const row={approvalId:8,action:'line-move',targetKind:'charge',targetId:9102,amountPaise:90000,status:'Pending',reason:'Brother pays',requestedBy:3,decidedBy:null,expiresUtc:'2026-10-25T05:00:00Z',resultId:null,version:'v',toFolioLetter:'B'};
    const got=W.approvalFromServer({...row,alsoChargeIds:[9103]},'1201').meta.alsoMove;
    assert.equal(got.length,1);assert.ok(String(got[0]).includes('9103'));assert.equal(W.approvalFromServer(row,'1201').meta.alsoMove,undefined);
  });

  // ── point 11: in-house RATE INCREASE, company limit ─────────────────────────
  const msg=fn=>{try{fn();}catch(e){return e.message;}return 'none';};
  const setLimit=(s,co,limit)=>execute(s,'owner',{type:'GRP_LIMIT_SET',company:co,limit});
  /** 3 nights at Rs 3,000 billed to a company (split: a company folio B takes room + extras), checked in, nothing posted: exposure Rs 9,450; at Rs 4,000 it is Rs 12,600. */
  function coStay({split=false}={}){
    let s=execute(seed(),'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro (fictional)',gstin:'27AAPFU0939F1ZV',city:'Latur',creditLimit:50000000});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Rise Guest (fictional)',room:'106',arrival:s.date,departure:addDays(s.date,3),people:1,...(split?{}:{company:{account:co}})});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=300000;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    if(split)s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes:['room','extras'],reason:'Company pays'});
    return {s,id,co};
  }
  const RISE=(id,rate=400000)=>({type:'STAY_RATE_CHANGE',booking:id,rate,scope:'today-next',reason:'Rate corrected'});
  for(const split of [false,true]){
    const kind=split?'split stay (company folio)':'unsplit company stay';
    test('[FIX10] point 11: '+kind+': over the limit is refused and nothing saved; exactly at it and within it pass',()=>{
      const {s,id,co}=coStay({split});
      const over=setLimit(s,co,1259999);
      assert.match(msg(()=>execute(over,'owner',RISE(id))),/Credit limit exceeded for Deccan Agro/);
      assert.equal(bk(over,id).rate,300000);
      for(const limit of [1260000,2000000])assert.equal(bk(execute(setLimit(s,co,limit),'owner',RISE(id)),id).rate,400000,'limit '+limit);
    });
    test('[FIX10] point 11: '+kind+': through an approval it is refused and the approval stays pending',()=>{
      const {s,id,co}=coStay({split});
      const t=execute(setLimit(s,co,1259999),'reception',RISE(id));const a=t.approvals.at(-1);assert.equal(a.status,'Pending');
      assert.match(msg(()=>execute(t,'manager',{type:'APPROVAL',id:a.id,approve:true})),/Credit limit exceeded/);
      assert.equal(t.approvals.at(-1).status,'Pending');
      const ok=execute(setLimit(t,co,1260000),'manager',{type:'APPROVAL',id:a.id,approve:true});assert.equal(bk(ok,id).rate,400000);
    });
  }
  test('[FIX10] point 11: a LOWER rate passes although the company is already over its limit',()=>{
    const {s,id,co}=coStay();
    assert.equal(bk(execute(setLimit(s,co,100),'owner',RISE(id,250000)),id).rate,250000);
  });
  test('[FIX10] point 11: a higher rate set with a room move is judged too (the move is refused whole)',()=>{
    const {s,id,co}=coStay();const room=s.rooms.find(r=>r.id!=='106'&&r.hk==='Ready'&&!s.bookings.some(b=>b.room===r.id&&['In house','Confirmed','Held'].includes(b.status))).id;
    const MOVE={type:'MOVE',id,room,departure:bk(s,id).departure,rate:400000,reason:'Better room'};
    assert.match(msg(()=>execute(setLimit(s,co,1259999),'owner',MOVE)),/Credit limit exceeded/);
    assert.equal(bk(execute(setLimit(s,co,1260000),'owner',MOVE),id).room,room);
  });

  // ── point 12: capped company folio B on a member of a bill-to-company block ─────────
  test('[FIX10] point 12: the uncapped rest of an unposted night counts for the block company (same figure before and after the night posts)',()=>{
    let s=execute(seed(),'owner',{type:'GRP_COMPANY_SAVE',name:'Second Co (fictional)',gstin:'27AABCM4521K1ZI',city:'Latur',creditLimit:50000000});
    const co2=s.groupsX.companies.at(-1).id,rate=bk(s,'HCC-1044').rate,cap=Math.floor(rate/200)*100;
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id:'HCC-1044',payer:{kind:'company',ref:co2},routes:['room'],capPerNight:cap,reason:'Second company pays up to the cap'});
    const block=x=>M.grpExposure(x,M.grpCompany(x,'CO-1')),second=x=>M.grpExposure(x,M.grpCompany(x,co2));
    const before=block(s),before2=second(s),t=execute(s,'owner',{type:'POST_NIGHTS',id:'HCC-1044'});
    assert.ok(bk(t,'HCC-1044').lines.some(l=>l.nightRestOf),'the night posted as a cap line and a rest line on folio A');
    assert.equal(block(t),before,'block company: '+before+' → '+block(t));
    assert.equal(second(t),before2,'second company: '+before2+' → '+second(t));
  });

  // ── fix round 10, audit corrections (25 Dec 2026) ──
  const used=(s,co)=>M.grpExposure(s,M.grpCompany(s,co));
  /** Run `cmd` with the company's limit one paisa under, then exactly at, the figure the change leads to (read with a very high limit). */
  function judged(s,co,cmd,user='owner'){
    const high=setLimit(s,co,900000000),after=used(execute(high,user,cmd),co);
    assert.ok(after>used(s,co),'the change raises the figure: '+used(s,co)+' → '+after);
    assert.match(msg(()=>execute(setLimit(s,co,after-1),user,cmd)),/Credit limit exceeded/);
    assert.equal(used(execute(setLimit(s,co,after),user,cmd),co),after);
    return after;
  }
  for(const plan of [false,true])test('[FIX10] F1: a rise from the next night does not count tonight on folio A when the room is on folio B'+(plan?' (with a meal plan)':''),()=>{
    let s=seed();
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id:'HCC-1044',payer:{kind:'guest',name:'Brother (fictional)'},routes:plan?['room','extras']:['room']});
    s=structuredClone(s);bk(s,'HCC-1044').rate=200000;
    if(plan)s=execute(s,'owner',{type:'CAT_PLAN_SET',id:'HCC-1044',plan:'MAP'});
    const before=used(s,'CO-1'),t=execute(setLimit(s,'CO-1',before),'owner',{type:'STAY_RATE_CHANGE',booking:'HCC-1044',rate:250000,scope:'next',reason:'Rate corrected'});
    assert.equal(used(t,'CO-1'),before);
  });
  test('[FIX10] F2: a higher rate with one child added is judged with the new guest count (meal plan)',()=>{
    let {s,id,co}=coStay();s=execute(s,'owner',{type:'CAT_PLAN_SET',id,plan:'MAP'});
    judged(s,co,{...RISE(id,350000),children:1});
  });
  test('[FIX10] F5: a rate below the current one but above the posted night is judged',()=>{
    let s=execute(seed(),'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro (fictional)',gstin:'27AAPFU0939F1ZV',city:'Latur',creditLimit:50000000});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Fall Guest (fictional)',room:'106',arrival:s.date,departure:addDays(s.date,2),people:1,company:{account:co}});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=300000;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{...RISE(id,350000),scope:'next'});
    assert.equal(used(s,co),682500);
    judged(s,co,RISE(id,340000));
  });
  test('[FIX10] F6: on a company folio the refusal is the split-folio one, also with nothing new posted',()=>{
    const {s,id,co}=coStay({split:true});
    assert.match(msg(()=>execute(setLimit(s,co,1259999),'owner',RISE(id))),/this split folio needs/);
    const posted=execute(s,'owner',{type:'POST_NIGHTS',id});
    assert.match(msg(()=>execute(setLimit(posted,co,used(posted,co)),'owner',RISE(id))),/this split folio needs/);
  });
  for(const split of [false,true])test('[FIX10] rate rise with a night already posted, '+(split?'company folio':'unsplit company stay'),()=>{
    let {s,id,co}=coStay({split});s=execute(s,'owner',{type:'POST_NIGHTS',id});
    judged(s,co,RISE(id));
  });
}
