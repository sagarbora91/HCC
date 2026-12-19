// SF3 lane B3 `yieldtest` · switch yld.useRealCurve (default OFF) + back-test of the real demand curve. Names prefixed [SF3-YT].
// Server twin: 08 Production/tests/Hcc.Yield.Tests/Domain/YieldRealCurveTests.cs pins the same literal figures (golden "base Rs 2,000, 35 % vs 72 %").
import {createHash} from 'node:crypto';
import {readFileSync,readdirSync,statSync,existsSync} from 'node:fs';
export function register({test,M,assert}){
  const {seed,loadScenario}=M;
  const T='[SF3-YT] ';
  const withCfg=(s,values)=>({...s,configX:{...(s.configX??{}),values:{...(s.configX?.values??{}),...values}}});
  const ON={'yld.useRealCurve':true};
  const hash=x=>createHash('sha256').update(JSON.stringify(x)).digest('hex').slice(0,16);

  // ── the switch ──
  test(T+'switch yld.useRealCurve is declared Owner-only, boolean, default OFF, in the measure group',()=>{
    const def=M.measSettingDefs(seed()).find(d=>d.key==='yld.useRealCurve');
    assert.ok(def,'declared');assert.equal(def.type,'boolean');assert.equal(def.default,false);
    assert.equal(M.yldUseRealCurve(seed()),false);assert.equal(M.yldUseRealCurve(withCfg(seed(),ON)),true);
    assert.equal(M.yldUseRealCurve(withCfg(seed(),{'yld.useRealCurve':'true'})),false,'only a real boolean true turns it on');
    assert.ok(M.MEAS_OTHER.includes('yld.useRealCurve'));
  });
  test(T+'OFF (default): every suggested rate is byte-identical to the code before this lane (pinned from HEAD 8e3e957b)',()=>{
    // hashes of JSON.stringify(yldCalendar(s, s.date, 30)) and yldSummary(s), computed by the unchanged yield.ts of 8e3e957b
    const pins={BASE:['9257573bad15a584','43befbca94e8a55c'],FY26:['c5cf9eec1df27649','43befbca94e8a55c']};
    for(const sc of ['BASE','FY26']){const s=loadScenario(sc);
      assert.equal(hash(M.yldCalendar(s,s.date,30)),pins[sc][0],sc+' calendar');assert.equal(hash(M.yldSummary(s)),pins[sc][1],sc+' summary');
      const off=withCfg(s,{'yld.useRealCurve':false});assert.equal(hash(M.yldCalendar(off,s.date,30)),pins[sc][0],sc+' explicit OFF');}
  });
  test(T+'positive control: the pinned hash really detects a change (ON moves the FY26 calendar)',()=>{
    const s=loadScenario('FY26');assert.notEqual(hash(M.yldCalendar(withCfg(s,ON),s.date,30)),'c5cf9eec1df27649');
  });

  // ── golden: base Rs 2,000.00, rules >=70 +1000, <40 -500, guard -2000 / +3000, round Rs 1 ──
  const TYPE='Classic',TARGET='2026-10-31'; // Saturday, 7 nights after the fixture business date
  function golden(extra={}){
    let s=structuredClone(seed());
    const y=M.yldSlice(s);
    s.yieldX={...y,seasons:[],dow:[0,0,0,0,0,0,0],occ:[{id:'G1',op:'>=',occ:70,adjBps:1000},{id:'G2',op:'<',occ:40,adjBps:-500}],
      guard:{floorBps:-2000,ceilBps:3000,roundTo:100},overrides:[],forecast:{...y.forecast,[TARGET]:8},...extra};
    s.tariffs=[];
    // history: the same weekday full on the eight Saturdays before (trailing baseline of the curve), 17 of 23 rooms
    const tpl=s.bookings[0];const rooms=s.rooms.slice(0,17).map(r=>r.id);let n=0;
    for(let w=1;w<=8;w++){const d=M.addDays(s.date,-7*w+0);for(const room of rooms)
      s.bookings.push({...structuredClone(tpl),id:'YT-'+(++n),room,arrival:d,departure:M.addDays(d,1),status:'Departed',receipts:[]});}
    // nothing else on the books on the target night: keep only history + the simulated 8 rooms (35 %)
    s.bookings=s.bookings.filter(b=>!(b.arrival<=TARGET&&b.departure>TARGET));
    return s;
  }
  test(T+'golden: simulated 35 % → Rs 1,900 today, the real curve (≥ 70 %) → Rs 2,200 (+Rs 300, +15.8 %); OFF suggests 1,900',()=>{
    const s=golden();
    const off=M.yldNight(s,TYPE,TARGET);assert.equal(off.base,200000);assert.equal(off.occ.pct,35);assert.equal(off.suggested,190000);assert.equal(off.steps[0].bps,-500);
    assert.doesNotMatch(off.explain,/real demand curve/);assert.match(off.steps[0].detail,/simulated forecast/);
    const on=M.yldNight(withCfg(s,ON),TYPE,TARGET);assert.ok(on.occ.pct>=70,'real curve pct '+on.occ.pct);assert.equal(on.occ.simulated,false);
    assert.equal(on.suggested,220000);assert.equal(on.steps[0].bps,1000);assert.equal(on.appliedBps,1000);assert.equal(on.clamped,null);
    assert.match(on.explain,/occupancy source: real demand curve/);assert.match(on.steps[0].detail,/real demand curve/);
    assert.equal(on.suggested-off.suggested,30000);assert.equal(Math.round((on.suggested-off.suggested)*1000/off.suggested),158);
    // the same switch-independent helper the report uses
    assert.equal(M.yldNightMode(s,TYPE,TARGET,true).suggested,220000);assert.equal(M.yldNightMode(withCfg(s,ON),TYPE,TARGET,false).suggested,190000);
  });
  test(T+'ON does not need the report switch meas.rev.forecast (one switch is enough)',()=>{
    const s=withCfg(golden(),{...ON,'meas.rev.forecast':false});assert.equal(M.yldNight(s,TYPE,TARGET).suggested,220000);
  });
  test(T+'manual override wins in both modes (Rs 2,500)',()=>{
    const ov={type:TYPE,date:TARGET,rate:250000,reason:'Trade fair',actor:'owner',at:'2026-10-24T10:00:00Z'};
    const s=golden({overrides:[ov]});
    assert.equal(M.yldNight(s,TYPE,TARGET).suggested,250000);assert.equal(M.yldNight(withCfg(s,ON),TYPE,TARGET).suggested,250000);
    assert.match(M.yldNight(withCfg(s,ON),TYPE,TARGET).explain,/manual override/);
  });
  test(T+'guard still clamps with the real curve: ceiling +1000, real +1500 → applied +1000, clamped ceiling, Rs 2,200',()=>{
    const s=golden({occ:[{id:'G1',op:'>=',occ:70,adjBps:1500},{id:'G2',op:'<',occ:40,adjBps:-500}],guard:{floorBps:-2000,ceilBps:1000,roundTo:100}});
    const on=M.yldNight(withCfg(s,ON),TYPE,TARGET);assert.equal(on.rawBps,1500);assert.equal(on.appliedBps,1000);assert.equal(on.clamped,'ceiling');assert.equal(on.suggested,220000);
    const off=M.yldNight(s,TYPE,TARGET);assert.equal(off.suggested,190000);
  });
  test(T+'floor clamp and rounding edge: Rs 1,050.00 at +4.76 % rounds half up to the unit',()=>{
    assert.equal(M.yldBtRound(105050,100),105100,'half up on the unit boundary');assert.equal(M.yldBtRound(105049,100),105000);assert.equal(M.yldBtRound(10,100),100,'at least one unit');
    const rules={dow:[0,0,0,0,0,0,0],occ:[{id:'a',op:'<',occ:40,adjBps:-5000}],seasons:[],guard:{floorBps:-2000,ceilBps:3000,roundTo:100}};
    const p=M.yldBtPrice(rules,'A','2026-10-31',200000,10);assert.equal(p.rawBps,-5000);assert.equal(p.appliedBps,-2000);assert.equal(p.clamped,'floor');assert.equal(p.suggested,160000);
  });
  test(T+'the pure pricing core equals yldNight on every night and type of the FY26 fixture (parity), with the switch ON and OFF',()=>{
    const s0=loadScenario('FY26');
    for(const on of [false,true]){const s=withCfg(s0,{'yld.useRealCurve':on});const y=M.yldSlice(s);let n=0;
      for(const row of M.yldCalendar(s,s.date,14))for(const nt of row.nights){
        const p=M.yldBtPrice({dow:y.dow,occ:y.occ,guard:y.guard,seasons:y.seasons},nt.type,nt.date,nt.base,nt.occ.pct);
        assert.equal(p.computed,nt.computed,`${nt.type} ${nt.date} ${on}`);assert.equal(p.rawBps,nt.rawBps);assert.equal(p.clamped,nt.clamped);n++;}
      assert.ok(n>20);}
  });
  test(T+'quotes and publish plans follow the switch (they read yldNight)',()=>{
    const s=golden();const q0=M.yldQuote(s,'BAR',TYPE,TARGET,1),q1=M.yldQuote(withCfg(s,ON),'BAR',TYPE,TARGET,1);
    assert.equal(q0.rows[0].rate,190000);assert.equal(q1.rows[0].rate,220000);
    assert.equal(M.yldPlanPublish(withCfg(s,ON),TARGET,TARGET,[TYPE]).rows.find(r=>!r.closing).after,220000);
  });

  // ── the back-test ──
  const A=['A1','A2','A3'],B=['B1'];
  const rooms=[...A.map(room=>({room,type:'A',from:'2020-01-01'})),...B.map(room=>({room,type:'B',from:'2020-01-01'}))];
  const rules={dow:[0,0,0,0,0,0,0],occ:[{id:'a',op:'>=',occ:70,adjBps:1000},{id:'b',op:'<',occ:40,adjBps:-500}],seasons:[],guard:{floorBps:-2000,ceilBps:3000,roundTo:100}};
  const baseOf=(t)=>t==='A'?200000:300000;
  const satStays=(last,rs)=>{const xs=[];for(let d='2020-01-04';d<=last;d=M.addDays(d,7))for(const room of rs)xs.push({room,from:d,to:M.addDays(d,1),bookedOn:d});return xs;};
  const N='2022-10-22'; // a Saturday
  test(T+'back-test on a hand-worked hotel: full Saturdays in the past two years, empty otherwise',()=>{
    assert.equal(M.yldBtDow(N),6);
    const stays=satStays(N,['A1','A2','A3','B1']);
    const c=M.yldBtContext({stays,rooms,rules,baseOf});
    const rows=M.yldBtNight(c,N,M.addDays(N,-7));assert.equal(rows.length,2);
    const a=rows.find(r=>r.type==='A'),b=rows.find(r=>r.type==='B');
    assert.equal(a.beforePct,0);assert.equal(a.afterPct,100);assert.equal(a.before.suggested,190000);assert.equal(a.after.suggested,220000);
    assert.equal(b.before.suggested,285000);assert.equal(b.after.suggested,330000);assert.equal(a.sold,3);assert.equal(b.sold,1);
    const r=M.yldBtRun(c,'2022-23',N,N);
    assert.deepEqual([r.nights,r.pairs,r.rise,r.fall,r.same,r.clampedBefore,r.clampedAfter,r.soldNights],[1,2,2,0,0,0,0,4]);
    assert.equal(r.revBeforePaise,3*190000+285000);assert.equal(r.revAfterPaise,3*220000+330000);assert.equal(r.revDiffPaise,3*30000+45000);
    assert.equal(r.meanAbsChangePaise,37500);assert.equal(r.meanAbsChangeBps,Math.round(75000*10000/475000));
    assert.equal(r.meanBeforePct10,0);assert.equal(r.meanAfterPct10,1000);assert.equal(r.curveLastYears,1);
  });
  test(T+'control: a Saturday that was empty last year gets no change; a night the simulated forecast over-rated falls',()=>{
    const stays=satStays('2020-06-27',['A1','A2','A3','B1']); // history ends in June 2020: the Saturdays one and two years before N were empty
    const c=M.yldBtContext({stays,rooms,rules,baseOf});
    const r=M.yldBtRun(c,'2022-23',N,N);assert.deepEqual([r.rise,r.fall,r.same],[0,0,2]);assert.equal(r.revDiffPaise,0);
    // simulated forecast of 4 rooms (100 %) against a real curve near 0 % → the real rate is lower
    const c2=M.yldBtContext({stays,rooms,rules,baseOf,simulated:{[N]:4}});
    const rows=M.yldBtNight(c2,N,M.addDays(N,-7));assert.equal(rows[0].beforePct,100);assert.equal(rows[0].before.suggested,220000);
    assert.ok(rows[0].after.suggested<rows[0].before.suggested);
    const r2=M.yldBtRun(c2,'2022-23',N,N);assert.equal(r2.fall,2);assert.equal(r2.rise,0);
  });
  test(T+'guard clamps are counted, a night with no rooms in service is skipped, only arrived stays are on the books',()=>{
    const tight={...rules,guard:{floorBps:-100,ceilBps:100,roundTo:100}};
    const c=M.yldBtContext({stays:satStays(N,['A1','A2','A3','B1']),rooms,rules:tight,baseOf});
    const r=M.yldBtRun(c,'2022-23',N,N);assert.equal(r.clampedBefore,2);assert.equal(r.clampedAfter,2);
    assert.equal(r.revBeforePaise,3*198000+297000,'−100 bps floor: 1,980 and 2,970');assert.equal(r.revAfterPaise,3*202000+303000);
    const late=M.yldBtContext({stays:[],rooms:rooms.map(x=>({...x,from:'2030-01-01'})),rules,baseOf});
    assert.equal(M.yldBtRun(late,'x','2022-10-01','2022-10-03').nights,0);
    // a stay that arrives AFTER the as-of date is not on the books (legacy rows have no booking date)
    const c3=M.yldBtContext({stays:[{room:'A1',from:N,to:M.addDays(N,2),bookedOn:N}],rooms,rules,baseOf});
    assert.equal(M.yldBtNight(c3,N,M.addDays(N,-7))[0].beforePct,0);assert.equal(M.yldBtNight(c3,N,N)[0].beforePct,25,'in house on the as-of date: counted (1 of 4 rooms)');
  });
  test(T+'next-30-nights table: 30 nights × room types, as of the given date, and the report text carries the not-a-forecast note',()=>{
    const c=M.yldBtContext({stays:satStays(N,['A1','A2','A3','B1']),rooms,rules,baseOf});
    const next=M.yldBtNext(c,N,30);assert.equal(next.length,60);assert.equal(next[0].date,M.addDays(N,1));
    const sat=next.filter(r=>M.yldBtDow(r.date)===6&&r.type==='A');assert.equal(sat.length,4);
    assert.ok(M.yldBtNextTable(next).includes('| Night | Room type |'));assert.match(M.YLDBT_NOTE,/NOT a forecast of real revenue/);
    const md=M.yldBtMarkdownTable([M.yldBtRun(c,'2022-23',N,N)]);assert.ok(md.includes('₹8,550.00')&&md.includes('₹9,900.00')&&md.includes('₹1,350.00 (15.79 %)'));
    assert.ok(M.yldBtCsv([M.yldBtRun(c,'2022-23',N,N)]).split('\n')[0]===M.YLDBT_CSV_HEAD);
  });
  test(T+'on the books still set the minimum: curve far below the rooms on the books (78 % booked, curve ~0) → 78 % and Rs 2,200, not the curve\'s tier',()=>{
    const s=golden();const tpl=s.bookings[0];
    s.bookings=s.bookings.filter(b=>!b.id.startsWith('YT-')); // no history: the curve sees nothing
    s.rooms.slice(0,18).forEach((r,i)=>s.bookings.push({...structuredClone(tpl),id:'YT-B'+i,room:r.id,arrival:TARGET,departure:M.addDays(TARGET,1),status:'Confirmed',receipts:[{date:'2026-10-30'}]})); // booked after the as-of date: only yldOcc's on-the-books count sees them
    const on=M.yldNight(withCfg(s,ON),TYPE,TARGET);
    assert.equal(on.occ.onBooks,18);assert.equal(on.occ.pct,78);assert.equal(on.suggested,220000);
    assert.ok(M.yldOccCurve(withCfg(s,ON),TARGET).real.rooms<18,'the curve alone is lower than the rooms on the books');
  });
  test(T+'speed: a 30-night calendar with the switch ON stays within budget (was 555 ms before the curve was built once per state)',()=>{
    const s=withCfg(loadScenario('FY26'),ON);
    const t0=performance.now();M.yldCalendar(s,s.date,30);const first=performance.now()-t0;
    const t1=performance.now();M.yldCalendar(s,s.date,30);const again=performance.now()-t1;
    assert.ok(first<300,'first calendar '+Math.round(first)+' ms');assert.ok(again<150,'second calendar '+Math.round(again)+' ms');
    assert.equal(hash(M.yldCalendar(s,s.date,30)),hash(M.yldCalendar(s,s.date,30)),'memo gives identical results');
  });
  test(T+'no figure of the legacy back-test is in the app: not in any source file, not in the built page',()=>{
    const csvDir=new URL('../../05 Delivery Evidence/SF3/',import.meta.url);
    const rows=readFileSync(new URL('yield-backtest-2026-12-19.csv',csvDir),'utf8').split('\n').filter(l=>l.startsWith('legacy,'));
    assert.equal(rows.length,10,'ten legacy years in the report');
    const secrets=rows.flatMap(l=>{const c=l.split(',');return [c[16],c[17]];}).filter(v=>v&&v.length>=8); // revenue before / after, paise: the hotel's real money
    assert.ok(secrets.length>=18);
    const files=[];const walk=d=>{for(const n of readdirSync(d)){const p=d+'/'+n;const st=statSync(p);if(st.isDirectory()){if(!/node_modules|\.generated|^dist$/.test(n))walk(p);}else if(/\.(ts|tsx|json|css|mjs)$/.test(n))files.push(p);}};
    walk(new URL('../src',import.meta.url).pathname.replace(/^\/([A-Za-z]:)/,'$1').replace(/%20/g,' '));
    const built=[new URL('../dist/index.html',import.meta.url),new URL('../Hotel Control Centre.html',import.meta.url)].filter(u=>existsSync(u));
    for(const f of files){const t=readFileSync(f,'utf8');for(const v of secrets)assert.ok(!t.includes(v),'legacy figure '+v+' found in '+f);}
    for(const u of built){const t=readFileSync(u,'utf8');for(const v of secrets)assert.ok(!t.includes(v),'legacy figure '+v+' found in the built page');}
    assert.ok(files.length>200);
  });
  const src=f=>readFileSync(new URL('../src/'+f,import.meta.url),'utf8');
  test(T+'screens fix: the phone shell gets cards (no table), desktop and tablet tables scroll in their own panel, the warning is a labelled body-size note',()=>{
    assert.match(src('features/yield/register.tsx'),/mobile:\{pages:\{[^}]*'yield-backtest':YieldBacktestMobile/);
    const mob=src('features/yield/BacktestMobile.tsx');assert.doesNotMatch(mob,/<table/);assert.match(mob,/bt-card/);
    const page=src('features/yield/BacktestPage.tsx');assert.equal((page.match(/<table>/g)||[]).length,(page.match(/table-wrap bt-scroll/g)||[]).length,'every table sits in a scrolling wrapper');
    assert.match(page,/info-note bt-warning/);assert.match(page,/Warning · example rules/);assert.doesNotMatch(page,/<FitNote[^>]*Example rules/);
    const css=src('styles/v22-fixes.css');assert.match(css,/\.fit-panel-body \.table-wrap\.bt-scroll\{overflow-x:auto/,'beats z-fit.css .fit-panel-body .table-wrap{overflow:visible}');assert.match(css,/\.info-note\.bt-warning[^{]*\{font-size:inherit/);
  });
  test(T+'screens fix: the payment-correction heading says what is true (a Manager or Owner request is approved in the same step) on desktop and phone',()=>{
    for(const f of ['features/folio/modals.tsx','mobile/money/Folio.tsx']){const t=src(f);assert.doesNotMatch(t,/No one approves their own request/);assert.match(t,/Someone else decides a request; a Manager's or the Owner's own request is approved in the same step/);}
  });
  test(T+'screens fix: two customers with one name are told apart in the duplicates list (last four digits of the mobile, last stay; never the whole number)',()=>{
    const a={key:'a',name:'Jay Wagh',phone:'+91 92957 69074',email:'',stays:1,nights:1,lastStay:'2026-10-02',tags:[]},c={key:'b',name:'Jay Wagh',phone:'',email:'',stays:0,nights:0,tags:[]};
    const d=M.cmxPairDetail({id:'a|b',a,b:c,reason:'email'});
    assert.match(d,/Same e-mail address/);assert.match(d,/mobile …9074, last stay 2026-10-02/);assert.match(d,/no mobile/);assert.doesNotMatch(d,/92957/);
    assert.notEqual(M.cmxWho(a),M.cmxWho({...a,phone:'+91 98557 20860'}));
    assert.match(src('features/customers/Merge.tsx'),/cmxPairDetail\(p\)/);assert.match(src('features/customers/MergeMobile.tsx'),/cmxPairDetail\(p\)/);
  });
  test(T+'the report page and its data are registered; the page offers no switch of its own',()=>{
    const page=readFileSync(new URL('../src/features/yield/BacktestPage.tsx',import.meta.url),'utf8');
    assert.match(page,/Master configuration/);assert.doesNotMatch(page,/type:\s*'(CFG|CONFIG)[A-Z_]*SET/);
    assert.match(page,/the switch is/i);
  });
}
