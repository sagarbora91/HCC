// SF3 lane A2 `measlegacy` tests (contract section 7, A2). Names prefixed [SF3-A2]. Synthetic, fictional rows only: no legacy data is read.
// Halls are their own billed line and their own bad-debt line; legacy bad debt is filed under the year on the bill number (legacy_fy);
// the loader's "rate changed from A to B" events feed the zero-rate study; rooms figures, occupancy, ADR never move.
import {build} from 'esbuild';
import {existsSync,readFileSync} from 'node:fs';
await build({stdin:{contents:`export * from '../src/domain/analytics/legacy-core';
export {revenueMonthly,yearComparison} from '../src/domain/analytics/legacy-revenue';
export {occupancyHistory,roomsAndRates} from '../src/domain/analytics/legacy-occupancy';
export {zeroRateComplimentary,receivablesBadDebt} from '../src/domain/analytics/legacy-zero';`,resolveDir:process.cwd()+'/tests',loader:'ts'},
  bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/sf3-measlegacy.mjs',logLevel:'error'});
const M=await import('./.generated/sf3-measlegacy.mjs');
export function register({test,assert}){
  const T='[SF3-A2] ';
  const sec=(r,k)=>r.sections.find(x=>x.key===k);
  const rows=(r,k)=>sec(r,k).rows;
  const byFy=(r,k,fy)=>rows(r,k).find(x=>x.cells.fy==='FY '+fy)?.cells;
  const mini=(extra={})=>({rooms:[{id:'101',type:'Deluxe',inServiceFrom:'2000-01-01'},{id:'102',type:'Deluxe',inServiceFrom:'2000-01-01'}],stays:[],bills:[],receipts:[],asOf:'2026-10-24',legacyUntil:'2026-10-30',covidWindow:{from:'2020-03-01',to:'2021-03-31'},...extra});
  const stay=(id,from,to,extra={})=>({id,guestKey:'g'+id,room:'101',from,to,nights:Math.round((Date.parse(to)-Date.parse(from))/86400000),ratePaise:200000,source:'Walk-in',status:'Departed',legacy:true,...extra});
  const bill=(id,stayId,date,room,total,paid,extra={})=>({id,stay:stayId,date,roomChargePaise:room,fnbPaise:0,otherPaise:0,discountPaise:0,gstPaise:total-room,totalPaise:total,chargedNights:1,paidPaise:paid,legacy:true,...extra});
  // A rooms-only history: one paid bill in 2025-26 and the worked example's unpaid bill (number year 2024-25, dated 3 Apr 2025, Rs 40,000.00).
  const roomsOnly=()=>mini({stays:[stay('S1','2025-05-01','2025-05-02'),stay('S2','2025-04-01','2025-04-03')],
    bills:[bill('LB1','S1','2025-05-02',200000,210000,210000,{legacyFy:'2025-26'}),bill('LB2','S2','2025-04-03',3800000,4000000,0,{legacyFy:'2024-25'})]});
  const hall={id:'LH1',date:'2025-06-10',netPaise:10000000,gstPaise:1800000,totalPaise:11800000,paidPaise:10000000,legacyFy:'2025-26',legacy:true}; // Rs 1,18,000.00 billed, Rs 18,000.00 unpaid
  const withHall=()=>({...roomsOnly(),halls:[hall]});

  test(T+'1 hall bills are their own billed line and their own bad-debt line; the rooms lines do not move',()=>{
    const a=roomsOnly(),b=withHall();
    const ra=M.revenueMonthly(a,{fy:'2025-26'}),rb=M.revenueMonthly(b,{fy:'2025-26'});
    const fa=byFy(ra,'fy-summary','2025-26'),fb=byFy(rb,'fy-summary','2025-26');
    for(const k of ['bills','netBilled','gst','billed','chargedNights','adr','received'])assert.equal(fb[k],fa[k],'rooms column '+k+' unchanged');
    assert.equal(fa.hallsBilled,0);assert.equal(fb.hallsBilled,11800000,'halls line +1,18,000.00');assert.equal(fb.hallBills,1);
    assert.equal(fb.billedAll,fb.billed+11800000,'total incl. halls = rooms + halls');
    assert.equal(byFy(M.yearComparison(b,{}),'summary','2025-26').hallsBilled,11800000,'year comparison carries the halls line too');
    const da=M.receivablesBadDebt(a,{}),db=M.receivablesBadDebt(b,{});
    const sa=byFy(da,'bad-debt-schedule','2025-26'),sb=byFy(db,'bad-debt-schedule','2025-26');
    assert.equal(sb.due,sa?.due??0,'rooms bad debt unchanged');assert.equal(sb.hallsDue,1800000,'halls bad-debt line Rs 18,000.00');assert.equal(sb.hallBills,1);
    assert.equal(sb.totalDue,sb.due+1800000);
    const tot=rows(db,'bad-debt-schedule').at(-1).cells;assert.equal(tot.hallsDue,1800000);
    assert.ok(rows(db,'summary').some(r=>r.cells.kind==='Bad debt (legacy halls)'&&r.cells.due===1800000),'summary names the halls line');
    // fix round: the Summary by FY lists the halls after the rooms Total, with their own subtotal and a Total incl. halls (as the Bad Debt Schedule)
    const sm=rows(db,'summary'),iTot=sm.findIndex(r=>r.cells.fy==='Total'),iHall=sm.findIndex(r=>r.cells.kind==='Bad debt (legacy halls)');
    assert.ok(iTot>=0&&iHall>iTot,'halls rows sit after the rooms Total');assert.equal(sm[iTot].cells.due,4000000,'rooms Total unchanged');
    assert.equal(sm[iHall].cells.share,100,'halls share is computed, not null');
    assert.equal(sm.find(r=>r.cells.fy==='Halls total').cells.due,1800000);assert.equal(sm.at(-1).cells.fy,'Total incl. halls');assert.equal(sm.at(-1).cells.due,5800000,'rooms + halls');
    assert.equal(rows(da,'summary').some(r=>/halls/i.test(r.cells.fy+r.cells.kind)),false,'no halls rows when no halls are loaded');
  });

  test(T+'1b room-nights, occupancy and ADR are identical with and without halls and rate-change events',()=>{
    const a=roomsOnly(),b={...withHall(),rateChanges:[{stay:'S1',date:'2025-05-02',room:'101',fromPaise:200000,toPaise:0}]};
    const strip=r=>JSON.stringify(r.sections.map(x=>[x.key,x.rows.map(y=>Object.fromEntries(Object.entries(y.cells).filter(([k])=>!/hall|billedAll/.test(k))))]));
    for(const fn of [M.occupancyHistory,M.roomsAndRates,M.revenueMonthly])assert.equal(strip(fn(b,{fy:'2025-26'})),strip(fn(a,{fy:'2025-26'})),fn.name+' identical');
  });

  test(T+'2 bad debt of an old unpaid bill is filed under the bill-number year (legacy_fy), not the bill date',()=>{
    const r=M.receivablesBadDebt(roomsOnly(),{});
    const s=rows(r,'bad-debt-schedule');
    assert.equal(byFy(r,'bad-debt-schedule','2024-25')?.due,4000000,'Rs 40,000.00 in 2024-25');
    assert.equal(byFy(r,'bad-debt-schedule','2025-26'),undefined,'nothing left under the bill-date year 2025-26 (the bill is dated 3 Apr 2025)');
    assert.equal(s.at(-1).cells.due,4000000,'total unchanged');
    // without a legacy_fy the bill date decides (rows from older loaders, live rows)
    const nofy=roomsOnly();nofy.bills=nofy.bills.map(b=>({...b,legacyFy:undefined}));
    assert.equal(byFy(M.receivablesBadDebt(nofy,{}),'bad-debt-schedule','2025-26').due,4000000,'old rule kept where legacy_fy is absent');
    // ageing follows the same year
    assert.equal(byFy(r,'ageing-by-fy','2024-25').total,4000000);
  });

  test(T+'2b halls bad debt follows legacy_fy too',()=>{
    const h={...hall,id:'LH2',date:'2025-04-20',legacyFy:'2024-25',paidPaise:11000000}; // Rs 8,000.00 unpaid, number year 2024-25
    const r=M.receivablesBadDebt({...roomsOnly(),halls:[h]},{});
    assert.equal(byFy(r,'bad-debt-schedule','2024-25').hallsDue,800000);
    assert.equal(byFy(r,'bad-debt-schedule','2024-25').totalDue,4000000+800000);
  });

  test(T+'3 rate changed from A to B: events listed with A and B in paise; set-to-zero feeds the zero-rate count',()=>{
    const i=mini({stays:[stay('S1','2025-05-01','2025-05-03'),stay('S2','2025-06-01','2025-06-02',{ratePaise:0}),stay('S3','2025-07-01','2025-07-02')],
      bills:[bill('LB1','S1','2025-05-03',400000,420000,420000),bill('LB2','S2','2025-06-02',100000,105000,105000),bill('LB3','S3','2025-07-02',150000,157500,157500)],
      rateChanges:[{stay:'S1',date:'2025-05-03',room:'101',fromPaise:200000,toPaise:150000,reason:'negotiated'},{stay:'S3',date:'2025-07-02',room:'101',fromPaise:150000,toPaise:0}]});
    const r=M.zeroRateComplimentary(i,{fy:'2025-26'});
    const ev=rows(r,'rate-change-events');assert.equal(ev.length,2);
    assert.equal(ev[0].cells.from,200000);assert.equal(ev[0].cells.to,150000);assert.equal(ev[0].cells.reason,'negotiated');
    const y=byFy(r,'rate-changes-by-fy','2025-26');assert.equal(y.events,2);assert.equal(y.toZero,1);assert.equal(y.down,1);assert.equal(y.up,0);
    const c=byFy(r,'zero-by-fy-category','2025-26');
    assert.equal(c['c_Zero rate'],1,'only the "-> 0" edit counts; stay S2 (stay rate 0, legacy) is not counted by the old proxy once events are loaded');
    // a legacy history with no events loaded (rateChanges absent) keeps the old proxy
    const old={...i};delete old.rateChanges;assert.equal(byFy(M.zeroRateComplimentary(old,{fy:'2025-26'}),'zero-by-fy-category','2025-26')['c_Zero rate'],1);
    const none=M.zeroRateComplimentary({...i,rateChanges:[]},{fy:'2025-26'});assert.equal(byFy(none,'zero-by-fy-category','2025-26')['c_Zero rate'],0,'loaded but empty: no zero-rate events');
  });

  test(T+'3b one stay with a zero bill and a "-> 0" note: one stay row and one expected charge, the Zero rate count still counts the note',()=>{
    const i=mini({stays:[stay('S1','2025-05-01','2025-05-03')],bills:[bill('LB1','S1','2025-05-03',0,0,0)],rateChanges:[{stay:'S1',date:'2025-05-03',room:'101',fromPaise:200000,toPaise:0}]});
    const r=M.zeroRateComplimentary(i,{fy:'2025-26'});
    assert.equal(rows(r,'zero-events').length,1,'one stay row');
    const c=byFy(r,'zero-by-fy-category','2025-26');assert.equal(c['c_Zero room charge'],1);assert.equal(c['c_Zero rate'],1,'the note still counts in the Zero rate count');
    const g=rows(r,'revenue-given-up').map(x=>x.cells.amount);assert.equal(g[0],400000,'A: Rs 4,000.00, not Rs 8,000.00');assert.equal(g[2],400000,'C: Rs 4,000.00');
    assert.equal(rows(r,'zero-by-month').reduce((a,x)=>a+x.cells.expected,0),400000);assert.equal(rows(r,'zero-vs-receipts')[0].cells.stays,1);
    assert.equal(sec(r,'series.events-by-fy').rows.find(x=>x.cells.label==='2025-26').cells.value,1,'chart counts the stay once');
  });

  test(T+'3d a stay whose own rate is 0 after the change: the kept row takes the first non-zero A of its "-> 0" notes (expected charge Rs 4,000.00, not Rs 0)',()=>{
    const i=mini({stays:[stay('S1','2025-05-01','2025-05-03',{ratePaise:0})],bills:[bill('LB1','S1','2025-05-03',0,0,0)],rateChanges:[{stay:'S1',date:'2025-05-03',room:'101',fromPaise:200000,toPaise:0}]});
    const r=M.zeroRateComplimentary(i,{fy:'2025-26'});
    assert.equal(rows(r,'zero-events').length,1);assert.equal(rows(r,'zero-events')[0].cells.expected,400000);
    const g=rows(r,'revenue-given-up').map(x=>x.cells.amount);assert.equal(g[0],400000,'A');assert.equal(g[1],400000,'B: shortfall against the zero bill');assert.equal(g[2],400000,'C');
  });

  test(T+'3e a note row whose stay has a bill: estimate B is the expected charge minus the billed room charge, never below 0',()=>{
    const i=mini({stays:[stay('S1','2025-05-01','2025-05-03'),stay('S2','2025-06-01','2025-06-03')],bills:[bill('LB1','S1','2025-05-03',100000,105000,105000),bill('LB2','S2','2025-06-03',900000,945000,945000)],
      rateChanges:[{stay:'S1',date:'2025-05-03',room:'101',fromPaise:200000,toPaise:0},{stay:'S2',date:'2025-06-03',room:'101',fromPaise:200000,toPaise:0}]});
    const g=rows(M.zeroRateComplimentary(i,{fy:'2025-26'}),'revenue-given-up').map(x=>x.cells.amount);
    assert.equal(g[0],800000,'A');assert.equal(g[1],300000,'B: 4,000.00 - 1,000.00 for S1; S2 billed above its expected charge, floor 0');assert.equal(g[2],0,'C: no zero bill');
  });

  test(T+'3c one stay with two "-> 0" notes: Zero rate count 2, expected charge once',()=>{
    const i=mini({stays:[stay('S1','2025-05-01','2025-05-03')],bills:[bill('LB1','S1','2025-05-03',400000,420000,420000)],
      rateChanges:[{stay:'S1',date:'2025-05-03',room:'101',fromPaise:200000,toPaise:0},{stay:'S1',date:'2025-05-03',room:'101',fromPaise:150000,toPaise:0}]});
    const r=M.zeroRateComplimentary(i,{fy:'2025-26'});
    assert.equal(byFy(r,'zero-by-fy-category','2025-26')['c_Zero rate'],2);assert.equal(byFy(r,'rate-changes-by-fy','2025-26').toZero,2);
    assert.equal(rows(r,'zero-events').length,1);assert.equal(rows(r,'revenue-given-up')[0].cells.amount,400000,'expected charge once');
  });

  test(T+'4 golden map follows the built reports and the golden diff lists exactly the expected moves',()=>{
    const map=JSON.parse(readFileSync('../tools/legacy/meas_golden_map.json','utf8'));
    const col=(id)=>map.metrics.find(m=>m.metric===id).hcc.column;
    const billedCols=sec(M.revenueMonthly(withHall(),{fy:'2025-26'}),'fy-summary').columns.map(c=>c.label);
    assert.ok(billedCols.some(l=>new RegExp(col('billed'),'i').test(l)),'billed metric reads the total incl. halls');
    const bad=sec(M.receivablesBadDebt(withHall(),{}),'bad-debt-schedule').columns.map(c=>c.label);
    assert.ok(bad.some(l=>new RegExp(col('badDebt'),'i').test(l)),'bad-debt metric reads the total incl. halls');
    for(const m of ['roomNights','occupancy','adr','repeatPct'])assert.ok(map.metrics.some(x=>x.metric===m),m+' still compared');
    const doc='../05 Delivery Evidence/SF3/sf3-measlegacy-golden-diff.md';
    if(!existsSync(doc))return assert.fail('golden diff file missing');
    const t=readFileSync(doc,'utf8');
    for(const fy of ['2017-18','2018-19','2019-20','2020-21','2021-22','2022-23','2023-24','2024-25','2025-26','2026-27'])assert.ok(t.includes(fy),'diff lists '+fy);
    assert.ok(/room-nights[^\n]*identical/i.test(t)&&/occupancy[^\n]*identical/i.test(t)&&/ADR[^\n]*identical/i.test(t)&&/repeat[^\n]*identical/i.test(t),'diff states the four unchanged metrics');
  });
}
