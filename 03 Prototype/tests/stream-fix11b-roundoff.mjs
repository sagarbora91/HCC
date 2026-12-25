// FIX11B (DEC-332): the study reports keep the paper bill's round-off apart from "Other". Fictional data, money in integer paise.
// Also compares the parity input and expected tables with the committed file the server test reads (Hcc.Reporting.Tests/MeasStudyA/fix11b-parity.json); set FIX11B_WRITE=1 to regenerate it.
// The four stays below are the same as AnalyticsInputSqlTests' FIX11B property, so app and server loaders are pinned to the same figures.
import {build} from 'esbuild';
import {readFileSync,writeFileSync} from 'node:fs';
await build({stdin:{contents:`export * from '../src/services/mock/index';export {buildAnInput} from '../src/domain/analytics/legacy-input';export {anInputFromState} from '../src/domain/analytics/beyond-lib';
export {revenueMonthly,fyDeepDive,yearComparison} from '../src/domain/analytics/legacy-revenue';export {roomsAndRates} from '../src/domain/analytics/legacy-occupancy';export {pricingShape} from '../src/domain/analytics/beyond-revenue';export {financeCost,corporateAccounts,ownerDashboard} from '../src/domain/analytics/beyond-finance';
export {guestRepeatValue} from '../src/domain/analytics/beyond-guest';export {fnbHallsAncillary} from '../src/domain/analytics/beyond-ops';export {rptTables} from '../src/domain/reports/tables';`,
  resolveDir:process.cwd()+'/tests',loader:'ts'},bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/fix11b.mjs',logLevel:'error'});
const M=await import('./.generated/fix11b.mjs');

export function register({test,assert}){
  const T='[FIX11B-ROUNDOFF] ';
  const sec=(r,k)=>r.sections.find(x=>x.key===k);
  const sum=(rows,k)=>rows.reduce((a,x)=>a+x.cells[k],0);
  const WORDS='Round-off · paper invoice DEMO/2627/M0012';
  const room=id=>({id:id+'-room',label:'Room night',amount:100000,date:'2026-09-01',kind:'room',taxBps:500});
  const ro=(id,amount,extra={})=>({id,label:WORDS,amount,date:'2026-09-02',kind:'adjustment',taxBps:0,...extra});
  // UP: rounded up 40 p. DOWN: rounded down 30 p. REV: a round-off entered and rejected (the reversal here carries no mark of its own). TYPED: a charge typed by a person with the same words.
  const LINES={UP:[room('UP'),ro('u1',40,{roundOff:true})],DOWN:[room('DOWN'),ro('d1',-30,{roundOff:true})],
    REV:[room('REV'),ro('r1',20,{roundOff:true}),ro('r2',-20,{reversalOf:'r1'})],TYPED:[room('TYPED'),ro('t1',40,{kind:'service'})]};
  const state=()=>{
    const s=structuredClone(M.seed());const base=s.bookings.find(x=>x.status==='In house');
    s.bookings=Object.entries(LINES).map(([id,lines],i)=>({...structuredClone(base),id,guest:'Guest '+id,guestId:undefined,phone:'98000000'+(10+i),room:s.rooms[i].id,status:'Departed',arrival:'2026-09-01',departure:'2026-09-02',
      lines:structuredClone(lines),receipts:[],folios:undefined,hallEventId:undefined,company:{name:'Acme Fictional Ltd'},complimentaryLog:undefined}));
    return s;
  };
  const WANT={UP:{other:0,ro:40,total:105040},DOWN:{other:0,ro:-30,total:104970},REV:{other:0,ro:0,total:105000},TYPED:{other:40,ro:0,total:105040}};

  test(T+'both loaders: round-off has its own part, a reversal counts as round-off, a typed charge with the same words stays in Other, the billed total is unchanged',()=>{
    for(const load of [s=>M.buildAnInput(s,undefined),M.anInputFromState]){
      const i=load(state());
      for(const [id,w] of Object.entries(WANT)){const b=i.bills.find(x=>x.stay===id);
        assert.deepEqual({other:b.otherPaise,ro:b.roundOffPaise??0,total:b.totalPaise},w,id);
        assert.equal(b.totalPaise,b.roomChargePaise+b.fnbPaise+b.otherPaise-b.discountPaise+b.gstPaise+(b.roundOffPaise??0),id+' parts add to the total');}
    }
  });

  // audit: the app twins of AnalyticsInputSqlTests' MOVED and REDO stays, plus a credit-note line that names its charge (the server files it under that charge's kind)
  test(T+'both loaders: a moved discount counts once; a reversal counts under the kind of the line it reverses',()=>{
    const s=state(),base=s.bookings[0];
    const L=(id,amount,kind,extra={})=>({id,label:'Line',amount,date:'2026-09-02',kind,taxBps:500,...extra});
    const cases={
      MOVED:{lines:[room('MOVED'),L('m1',-1000,'discount'),L('m2',1000,'discount',{reversalOf:'m1',movedTo:'B'}),L('m3',-1000,'discount',{movedFrom:'A'})],want:{room:100000,fnb:0,other:0,disc:1000,total:103950,nights:1}},
      REDO:{lines:[room('REDO'),L('n1',-100000,'adjustment',{reversalOf:'REDO-room'}),L('n2',80000,'room')],want:{room:80000,fnb:0,other:0,disc:0,total:84000,nights:1}},
      FOOD:{lines:[room('FOOD'),L('f1',20000,'food'),L('f2',-20000,'adjustment',{reversalOf:'f1'})],want:{room:100000,fnb:0,other:0,disc:0,total:105000,nights:1}},
      CRN:{lines:[room('CRN'),L('c1',-10000,'adjustment',{adjusts:'CRN-room'})],want:{room:90000,fnb:0,other:0,disc:0,total:94500,nights:1}}};
    s.bookings=Object.entries(cases).map(([id,c],i)=>({...structuredClone(base),id,room:s.rooms[i].id,lines:structuredClone(c.lines)}));
    for(const load of [x=>M.buildAnInput(x,undefined),M.anInputFromState]){
      const i=load(s);
      for(const [id,{want}] of Object.entries(cases)){const b=i.bills.find(x=>x.stay===id);
        assert.deepEqual({room:b.roomChargePaise,fnb:b.fnbPaise,other:b.otherPaise,disc:b.discountPaise,total:b.totalPaise,nights:b.chargedNights},want,id);}
    }
  });

  test(T+'every table that splits revenue into parts has a Round-off column or row and still adds up to the paisa',()=>{
    const i=M.buildAnInput(state(),undefined);
    const rm=M.revenueMonthly(i,{fy:'2026-27'});
    for(const key of ['monthly','fy-summary']){const t=sec(rm,key);assert.ok(t.columns.some(c=>c.key==='roundOff'&&c.label==='Round-off'&&c.money),key);
      for(const r of t.rows){const c=r.cells;assert.equal(c.netBilled+c.gst+c.roundOff,c.billed,key);}}
    const m=sec(rm,'monthly').rows[0].cells;assert.equal(m.other,40);assert.equal(m.roundOff,10);assert.equal(m.billed,420050);assert.equal(m.netBilled,m.room+m.fnb+m.other-m.discount);
    const live=M.anInputFromState(state()),fc=M.financeCost(live,{fy:'2026-27'});
    const pl=Object.fromEntries(sec(fc,'pl').rows.map(r=>[r.cells.line,r.cells.amount]));
    assert.equal(pl['Other revenue'],40);assert.equal(pl['Round-off (not revenue)'],10);assert.equal(pl['Net revenue (before GST)'],400040,'no round-off in net revenue');
    const g=sec(fc,'gst').rows;for(const r of g){const c=r.cells;assert.equal(c.taxable+c.gst+c.roundOff,c.billed);}
    assert.equal(sum(g,'billed'),420050);assert.equal(sum(g,'taxable'),400040,'no GST taxable value from the round-off');
    assert.equal(sec(fc,'series:billed-by-month').rows.reduce((a,r)=>a+r.cells.value,0),420050,'the chart still plots total billed');
  });

  test(T+'revenue figures and ratios leave the round-off out',()=>{
    const live=M.anInputFromState(state());
    assert.equal(sec(M.corporateAccounts(live,{fy:'2026-27'}),'accounts').rows[0].cells.net,400040);
    const anc=sec(M.fnbHallsAncillary(live,{fy:'2026-27'}),'ancillary').rows.find(r=>r.cells.fy==='2026-27').cells;assert.equal(anc.other,40);
  });

  // parity file: two financial years with round-offs, so the price-volume bridge has a round-off step
  const bill=(id,date,room,other,roundOff,extra={})=>({id:'B'+id,stay:id,date,roomChargePaise:room,fnbPaise:0,otherPaise:other,discountPaise:0,gstPaise:room/20,totalPaise:room+other+room/20+roundOff,
    chargedNights:1,paidPaise:0,legacy:false,...(roundOff?{roundOffPaise:roundOff}:{}),...extra});
  const parityInput=()=>({rooms:[{id:'101',type:'Deluxe',inServiceFrom:'2000-01-01'},{id:'102',type:'Deluxe',inServiceFrom:'2000-01-01'}],
    stays:[['P1','2025-06-01'],['P2','2025-07-01'],['C1','2026-06-01'],['C2','2026-07-01'],['C3','2026-07-05']].map(([id,d])=>({id,guestKey:'g'+id,room:'101',from:d,to:d.slice(0,8)+String(+d.slice(8)+1).padStart(2,'0'),
      nights:1,ratePaise:100000,source:'Walk-in',status:'departed',legacy:false})),
    bills:[bill('P1','2025-06-02',100000,500,-45),bill('P2','2025-07-02',120000,0,10),bill('C1','2026-06-02',140000,40,50),bill('C2','2026-07-02',160000,0,-30),bill('C3','2026-07-06',180000,0,0)],
    receipts:[],asOf:'2026-10-24',legacyUntil:'2026-10-30',covidWindow:{from:'2020-03-01',to:'2021-03-31'}});

  // two financial years, a repeat guest and a discount on every bill; round-offs far larger than real ones, so any table that let one in would change
  const ratioInput=roundOff=>{const i=parityInput();
    i.stays.find(s=>s.id==='C1').guestKey='gP1';
    i.bills=i.bills.map(b=>({...b,discountPaise:1000,roundOffPaise:roundOff,totalPaise:b.roomChargePaise+b.otherPaise-1000+b.gstPaise+roundOff}));return i;};
  test(T+'year-comparison head mix, rooms and rates, pricing shape, repeat-guest value and the owner dashboard discount % do not move with the round-off',()=>{
    const RO=50000,a=ratioInput(RO),z=ratioInput(0),cells=(r,k)=>sec(r,k).rows.map(x=>x.cells),p={fy:'2026-27'};
    const same=(f,keys)=>{for(const k of keys){const w=cells(f(z,p),k);assert.ok(w.length,k+' has rows');assert.deepEqual(cells(f(a,p),k),w,k);}};
    same(M.yearComparison,['head-mix']);
    same(M.roomsAndRates,M.roomsAndRates(z,p).sections.map(s=>s.key).filter(k=>k!=='unpaid-ageing'&&sec(M.roomsAndRates(z,p),k).rows.length)); // money still due is billed money: it carries the round-off
    same(M.pricingShape,['los','segment','ladder']);
    same(M.guestRepeatValue,['repeat','frequency']);
    const mix=cells(M.yearComparison(a,p),'head-mix').find(c=>String(c.fy).includes('26-27'));assert.equal(mix.discount,0.6,'3 x 1,000 on 480,040 gross of 3 bills');
    const rep=cells(M.guestRepeatValue(a,p),'repeat').find(c=>String(c.fy).includes('26-27'));assert.equal(rep.repeatNet,139040,'net billed of the repeat guest has no round-off');
    const dash=x=>cells(M.ownerDashboard(x,{}),'dashboard');
    assert.deepEqual(dash(a).map(c=>[c.month,c.adr,c.revpar,c.roomRev,c.discPct,c.otaShare]),dash(z).map(c=>[c.month,c.adr,c.revpar,c.roomRev,c.discPct,c.otaShare]));
    const june=dash(a).find(c=>c.month==='2026-06');assert.equal(june.discPct,0.7);assert.equal(june.billed,dash(z).find(c=>c.month==='2026-06').billed+RO,'total billed does carry it');
  });

  test(T+'the price-volume bridge has a Round-off step and adds up; agrees with the committed parity file of the server twin',()=>{
    const inp=parityInput(),params={fy:'2026-27'};
    const pv=sec(M.fyDeepDive(inp,params),'a-price-volume').rows.map(r=>r.cells);
    assert.equal(pv.find(c=>c.item==='Round-off change').amount,(50-30)-(-45+10));
    assert.equal(pv.slice(0,-1).reduce((a,c)=>a+c.amount,0),pv.at(-1).amount);
    const fn={'rpt.study.revenue-monthly':M.revenueMonthly,'rpt.study.fy-deep-dive':M.fyDeepDive,'rpt.study.finance-cost':M.financeCost};
    const expected=Object.fromEntries(Object.entries(fn).map(([id,f])=>[id,f(inp,params).sections.map(s=>({key:s.key,columns:s.columns.map(c=>c.key),rows:s.rows.map(x=>({kind:x.kind,cells:x.cells}))}))]));
    const file=new URL('../../08 Production/tests/Hcc.Reporting.Tests/MeasStudyA/fix11b-parity.json',import.meta.url),now=JSON.stringify({params,input:inp,expected})+'\n';
    if(process.env.FIX11B_WRITE==='1')writeFileSync(file,now);
    assert.deepEqual(JSON.parse(now),JSON.parse(readFileSync(file,'utf8')),'regenerate with FIX11B_WRITE=1 only for an intended change');
  });
}
