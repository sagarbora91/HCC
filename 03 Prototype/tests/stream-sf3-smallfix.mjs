// SF3 lane A3 smallfix · prototype side. D26-1 lifetime spend format, D26-2 Notes cells in high contrast, D26-3 two different merge labels, "Not the same person" in the
// demo and in the production sync layer (idempotent, Owner reverses), and the Owner's switch meas.daily.blockClose read by Close day. Names prefixed [SF3-SMALLFIX].
// Server twins: tests/Hcc.Customers.Tests (SF3 smallfix), Hcc.Closing.Tests, Hcc.Platform.Tests.
import {readFileSync} from 'node:fs';
import {tillClear} from './_till.mjs';
import {loadSync,fakeServer,startRuntime} from './_sync-harness.mjs';

export async function register({test,M,assert}){
  const T='[SF3-SMALLFIX] ';
  const code=f=>{try{f();return 'ok';}catch(e){return e.code??e.message;}};
  const run=(s,uid,cmd)=>M.execute(s,uid,cmd);
  const member=(key,name,over={})=>({key,name,phone:'+91 98200 11111',email:'',stays:1,nights:2,tags:[],preferences:'',notes:'',...over});
  const pair=(a,b)=>({id:M.cmxPairId(a.key,b.key),reason:'name-without-phone',a,b,suggested:a.key});

  // ── D26-1 ──
  test(T+'D26-1: lifetime spend shows whole rupees or two decimals like money(), never one decimal',()=>{
    const row=l=>M.cmxRows(pair(member('a','A',{lifetime:l[0]}),member('b','B',{lifetime:l[1]})),true).find(r=>r.label==='Lifetime spend');
    const r=row([1234550,1234500]);
    assert.equal(r.a,M.money(1234550));assert.equal(r.b,M.money(1234500));
    assert.match(r.a,/12,345\.50$/,'two decimals, not 12,345.5');assert.doesNotMatch(r.a,/\.\d$/);assert.doesNotMatch(r.b,/\.\d/);
    for(const p of [1230,1250,125000,5])assert.doesNotMatch(M.cmxRows(pair(member('a','A',{lifetime:p}),member('b','B',{lifetime:0})),true).find(x=>x.label==='Lifetime spend').a,/\.\d$/,String(p));
  });

  // ── D26-2 ──
  test(T+'D26-2: the compare table separates its two columns in every theme and draws a full strong grid in high contrast, with tokens only',()=>{
    const css=readFileSync('src/styles/v22-fixes.css','utf8');
    const block=css.slice(css.indexOf('/* SF3-SMALLFIX (D26-2)'),css.indexOf('/* /SF3-SMALLFIX */'));
    assert.ok(block.length>50,'the block exists');
    assert.match(block,/\.cmx-table td\+td,\.cmx-table th\+th\{border-left:1px solid var\(--line\)\}/);
    assert.match(block,/\[data-theme="hc"\] \.cmx-table th,\[data-theme="hc"\] \.cmx-table td\{border:1px solid var\(--line-strong\)\}/);
    assert.doesNotMatch(block.replace(/\/\*[\s\S]*?\*\//g,''),/#[0-9a-fA-F]{3,8}\b/,'no hex colour');
    assert.match(readFileSync('src/styles/themes.css','utf8'),/\[data-theme="hc"\]\{[\s\S]*?--line-strong:/,'the token exists in the high-contrast theme');
  });

  // ── D26-3 ──
  test(T+'D26-3: the two merge buttons never carry the same label, also for two customers with the same name',()=>{
    const diff=M.cmxKeepLabels(pair(member('9820011111','Asha Rao'),member('9820022222','Meena Joshi')));
    assert.deepEqual(Object.values(diff),['Merge into Asha Rao','Merge into Meena Joshi']);
    const same=M.cmxKeepLabels(pair(member('9820011111','Asha Rao',{phone:'+91 98200 11111'}),member('n:asha rao','Asha Rao',{phone:'—',email:'asha@example.test'})));
    const v=Object.values(same);assert.notEqual(v[0],v[1]);assert.match(v[0],/^Merge into Asha Rao \(\+91 98200 11111\)$/);assert.match(v[1],/^Merge into Asha Rao \(asha@example\.test\)$/);
    const alike=Object.values(M.cmxKeepLabels(pair(member('x1','Asha Rao',{phone:'—',stays:2}),member('x2','Asha Rao',{phone:'—',stays:2}))));
    assert.notEqual(alike[0],alike[1],'even with nothing else to tell them apart');
    for(const f of ['src/features/customers/Merge.tsx','src/features/customers/MergeMobile.tsx'])assert.match(readFileSync(f,'utf8'),/cmxKeepLabels/,f+' uses the labels');
  });

  // ── Not the same person (demo handler) ──
  function dupes(){
    const s=M.seed(),b0=s.bookings[0];
    const mk=(id,guest,over)=>({...b0,id,guest,email:'',status:'Departed',registered:true,lines:[],receipts:[],people:1,notes:'',version:1,...over});
    s.bookings=[mk('SF3-1','Asha Rao',{phone:'+91 98200 11111',email:'asha@example.test',arrival:'2026-08-01',departure:'2026-08-03',guestId:undefined}),
      mk('SF3-2','Asha Rao',{phone:'',email:'',arrival:'2026-09-01',departure:'2026-09-02',guestId:undefined})];
    s.guests=[];return s;
  }
  const A='9820011111',N='n:asha rao',id=M.cmxPairId(A,N);
  test(T+'Not the same person: the pair is stored, never proposed again, dismissing again changes nothing, only the Owner reverses it and the pair is proposed again',()=>{
    let s=dupes();assert.ok(M.cmxView(s,'owner').pairs.some(p=>p.id===id),'proposed before');
    s=run(s,'manager',{type:'CUSTMERGE_DISMISS',a:A,b:N});
    assert.deepEqual(s.customerMergeX.dismissed,[id]);assert.ok(!M.cmxView(s,'manager').pairs.some(p=>p.id===id),'not proposed again');
    assert.equal(code(()=>{s=run(s,'manager',{type:'CUSTMERGE_DISMISS',a:N,b:A});}),'ok','idempotent (either order)');assert.deepEqual(s.customerMergeX.dismissed,[id]);
    assert.equal(M.cmxView(s,'manager').dismissed.length,0,'only the Owner sees the list to restore');
    const ov=M.cmxView(s,'owner').dismissed;assert.equal(ov.length,1);assert.equal(ov[0].id,id);assert.match(ov[0].nameA+ov[0].nameB,/Asha Rao/);
    assert.equal(code(()=>run(s,'manager',{type:'CUSTMERGE_UNDISMISS',id})),'FORBIDDEN','the Manager cannot reverse');
    for(const u of ['reception','cashier'])assert.equal(code(()=>run(s,u,{type:'CUSTMERGE_DISMISS',a:A,b:N})),'FORBIDDEN',u);
    s=run(s,'owner',{type:'CUSTMERGE_UNDISMISS',id});assert.deepEqual(s.customerMergeX.dismissed,[]);assert.ok(M.cmxView(s,'owner').pairs.some(p=>p.id===id),'proposed again after the Owner reverses it');
    assert.equal(code(()=>run(s,'owner',{type:'CUSTMERGE_UNDISMISS',id})),'ok','reversing twice changes nothing');
  });

  // ── Not the same person (production sync layer) ──
  const S=await loadSync();
  const sum=(key,name)=>({key,name,phone:'••••••2222',email:null,masked:true,stays:1,completedStays:1,nights:2,lifetimePaise:null,lastStay:'2026-07-02',inHouse:false,tags:[],legacyStays:0,firstStay:'2026-07-01'});
  const dismissed=[{dismissalId:5,keyA:'ck_aaa',keyB:'ck_bbb',nameA:'Asha Rao',nameB:'Asha R',dismissedBy:3,dismissedUtc:'2026-10-24T05:00:00.000Z',reversedBy:null,reversedUtc:null}];
  const srv=fakeServer({'GET /customers/duplicates':()=>({groups:[{reason:'email',customers:[sum('ck_ccc','A Rao'),sum('ck_ddd','Asha Roy')],suggestedSurvivor:'ck_ccc'}],dismissed}),
    'GET /customers/merges':()=>({merges:[]}),
    'POST /commands/DismissCustomerMergePair':()=>dismissed[0],'POST /commands/ReverseCustomerMergeDismissal':()=>({...dismissed[0],reversedBy:2,reversedUtc:'2026-10-25T05:00:00.000Z'})});
  const rt=await startRuntime(S,srv);
  const dis=await rt.run({type:'CUSTMERGE_DISMISS',a:'ck_ccc',b:'ck_ddd',key:'k-d1'});
  const same=await rt.run({type:'CUSTMERGE_DISMISS',a:'ck_ccc',b:'ck_ccc',key:'k-d2'});
  const back=await rt.run({type:'CUSTMERGE_UNDISMISS',id:'5',key:'k-d3'});
  const bad=await rt.run({type:'CUSTMERGE_UNDISMISS',id:'x',key:'k-d4'});
  test(T+'production: DismissCustomerMergePair and ReverseCustomerMergeDismissal are sent with the tokens / the dismissal id; the live dismissals come with the duplicates list',()=>{
    assert.equal(dis.ok,true);assert.deepEqual(srv.commands('DismissCustomerMergePair')[0].body,{keyA:'ck_ccc',keyB:'ck_ddd'});assert.equal(srv.commands('DismissCustomerMergePair')[0].key,'k-d1');
    assert.equal(same.ok,false);assert.equal(srv.commands('DismissCustomerMergePair').length,1,'the same customer twice is refused before any call');
    assert.equal(back.ok,true);assert.deepEqual(srv.commands('ReverseCustomerMergeDismissal')[0].body,{dismissalId:5});
    assert.equal(bad.ok,false);assert.equal(srv.commands('ReverseCustomerMergeDismissal').length,1);
    const x=rt.get().state.customerMergeX;assert.deepEqual(x.server.dismissed,[{id:'5',nameA:'Asha Rao',nameB:'Asha R'}]);
  });

  // ── Close day reads meas.daily.blockClose ──
  /** BASE with every older blocker resolved (as stream-close-override.mjs), then an in-house stay with a Rs 9,000 service line and no payment: a High balance exception. */
  function ready(withException){
    let x=M.seed();
    for(const b of x.bookings.filter(b=>b.status==='Confirmed')){x=M.execute(x,'owner',{type:'REGISTER',id:b.id});x=M.execute(x,'owner',{type:'CHECKIN',id:b.id});}
    x=M.execute(x,'owner',{type:'EXPENSE_APPROVE',id:'EXP-102',approve:true});x=M.execute(x,'owner',{type:'NIGHT_POST'});
    x=M.execute(x,'cashier',{type:'SHIFT_SUBMIT',counted:M.drawer(x)});x=tillClear(M,x);x=structuredClone(x);
    if(withException){const b=x.bookings.find(b=>b.status==='In house');b.company=undefined;b.receipts=[];b.lines=[...b.lines,{id:'SF3-L1',label:'Room',amount:900000,date:x.date,kind:'service',taxBps:0}];}
    return x;
  }
  const sw=(s,v)=>{const c=structuredClone(s);c.configX={...(c.configX??{}),values:{...(c.configX?.values??{}),'meas.daily.blockClose':v}};return c;};
  const ids=s=>M.closingPreflight(s).filter(p=>p.items.length).map(p=>p.id);
  test(T+'Close day: switch OFF never blocks (an open exception changes nothing), switch ON with an open exception refuses with CLOSE_MEAS_EXCEPTIONS and lists it in the preflight',()=>{
    const exc=ready(true);
    assert.ok(M.measBlockClose(sw(exc,true)).blocked,'the fixture has an open exception');
    assert.deepEqual(ids(exc),[],'off: the preflight has no measurement item');assert.ok(run(exc,'manager',{type:'DAY_CLOSE'}).closedDates.includes(exc.date),'off: the day closes');
    const on=sw(exc,true);assert.deepEqual(ids(on),['meas']);
    assert.throws(()=>run(on,'manager',{type:'DAY_CLOSE'}),e=>e.code==='CLOSE_MEAS_EXCEPTIONS'&&/measurement exceptions are open/.test(e.message)&&/High balance/.test(e.message));
  });
  test(T+'Close day: switch ON with nothing open closes; the Owner / Manager override never passes the measurement block',()=>{
    const clean=sw(ready(false),true);assert.deepEqual(ids(clean),[]);assert.ok(run(clean,'manager',{type:'DAY_CLOSE'}).closedDates.includes(clean.date));
    const on=sw(ready(true),true);
    for(const u of ['owner','manager'])assert.throws(()=>run(on,u,{type:'DAY_CLOSE',overrideReason:'Closing past everything now'}),e=>e.code==='CLOSE_MEAS_EXCEPTIONS',u);
    assert.ok(M.closingHardBlockers(on).some(p=>p.id==='meas'),'it is a hard blocker (not overridable)');
    // resolving the exception clears it
    const fixed=structuredClone(on);const b=fixed.bookings.find(b=>b.status==='In house');b.lines=b.lines.filter(l=>l.id!=='SF3-L1');
    assert.deepEqual(ids(fixed),[]);assert.ok(run(fixed,'manager',{type:'DAY_CLOSE'}).closedDates.includes(fixed.date));
  });
}
