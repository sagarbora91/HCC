// FIX11B (DEC-332): the study reports keep the paper bill's round-off apart from "Other". Fictional data, money in integer paise.
// Also writes the parity input and expected tables read by the server test (Hcc.Reporting.Tests/MeasStudyA/fix11b-parity.json).
// The four stays below are the same as AnalyticsInputSqlTests' FIX11B property, so app and server loaders are pinned to the same figures.
import {build} from 'esbuild';
import {writeFileSync} from 'node:fs';
await build({stdin:{contents:`export * from '../src/services/mock/index';export {buildAnInput} from '../src/domain/analytics/legacy-input';export {anInputFromState} from '../src/domain/analytics/beyond-lib';
export {revenueMonthly,fyDeepDive} from '../src/domain/analytics/legacy-revenue';export {financeCost,corporateAccounts} from '../src/domain/analytics/beyond-finance';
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

  test(T+'the price-volume bridge has a Round-off step and adds up; writes the parity file for the server twin',()=>{
    const inp=parityInput(),params={fy:'2026-27'};
    const pv=sec(M.fyDeepDive(inp,params),'a-price-volume').rows.map(r=>r.cells);
    assert.equal(pv.find(c=>c.item==='Round-off change').amount,(50-30)-(-45+10));
    assert.equal(pv.slice(0,-1).reduce((a,c)=>a+c.amount,0),pv.at(-1).amount);
    const fn={'rpt.study.revenue-monthly':M.revenueMonthly,'rpt.study.fy-deep-dive':M.fyDeepDive,'rpt.study.finance-cost':M.financeCost};
    const expected=Object.fromEntries(Object.entries(fn).map(([id,f])=>[id,f(inp,params).sections.map(s=>({key:s.key,columns:s.columns.map(c=>c.key),rows:s.rows.map(x=>({kind:x.kind,cells:x.cells}))}))]));
    writeFileSync(new URL('../../08 Production/tests/Hcc.Reporting.Tests/MeasStudyA/fix11b-parity.json',import.meta.url),JSON.stringify({params,input:inp,expected})+'\n');
  });
}
