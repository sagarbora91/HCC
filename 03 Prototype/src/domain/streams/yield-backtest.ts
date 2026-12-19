// SF3 lane B3 `yieldtest` · back-test of the real demand curve against today's yield occupancy. Pure functions; exported names start with 'yldBt' / 'YLDBT'
// (shared mock namespace). No State is needed: the tool (tools/yield-backtest.mjs) feeds legacy stays, the fixture's yield rules and a base rate.
//
// What it answers (MEAS owner answer 4): for each night, which rate would the yield module have suggested
//   BEFORE = today's occupancy:  max(rooms on the books known at the as-of date, simulated forecast) ÷ rooms in service  (yldOcc)
//   AFTER  = the real demand curve: max(on the books, fcForecastNight rooms) ÷ rooms in service                            (yldOccCurve / yldOccReal)
// both priced by the SAME rules (season → weekday → occupancy rules → guard → rounding), parity-tested against yldNight.
// As-of rule: night N is judged `leadDays` (default 7) before it; only stays that had ARRIVED by then are "on the books" for legacy data (the old software
// has no booking date, so a future arrival is unknown: no hindsight). Prototype bookings carry a booking date and use it.
// No manual override is applied (an override wins in both modes, so it cannot change a before / after difference).
// Simulated revenue: the legacy SOLD room-nights of each room type priced at the BEFORE and at the AFTER suggested rate of that type and night:
//   "what the same sold nights would have earned at the suggested rates". Never a forecast of real revenue: no demand reaction is assumed.
// Money = integer paise; percentages are basis points or tenths of a percent as named; rounding follows yldRound (half up on positive paise, at least one unit).
import {addDays} from '../money';
import {fcForecastNight,fcNightCounts,type FCStay,type FCNight} from '../forecast';
import type {YLDGuard,YLDOccRule,YLDSeason} from './yield';

export type YldBtRules={dow:number[];occ:YLDOccRule[];guard:YLDGuard;seasons:YLDSeason[]};
export type YldBtRoom={room:string;type:string;/** First night the room is in service (inclusive). */from:string};
export type YldBtInput={stays:FCStay[];rooms:YldBtRoom[];rules:YldBtRules;
  /** Base rate (paise) of a room type on a night (the yield base: latest manual tariff else rack). */
  baseOf:(type:string,date:string)=>number;
  /** Judge each night this many days before it (default 7). */leadDays?:number;
  /** Simulated forecast rooms per night (fixture data); absent nights count 0 like yldOcc. */simulated?:Record<string,number>;
  /** First date the history covers (nights before it are unknown to the curve). Default: earliest stay arrival. */historyFrom?:string};

export type YldBtPrice={rawBps:number;appliedBps:number;clamped:'floor'|'ceiling'|null;computed:number;suggested:number};
const clampN=(v:number,lo:number,hi:number)=>Math.max(lo,Math.min(hi,v));
export const yldBtRound=(paise:number,unit:number)=>Math.max(unit,Math.round(paise/unit)*unit);
export const yldBtDow=(d:string)=>new Date(d+'T12:00:00Z').getUTCDay();

/** The yldNight rules for one night from an occupancy percentage (no State). Parity with yldNight is a test. */
export function yldBtPrice(rules:YldBtRules,type:string,date:string,basePaise:number,pct:number,overrideRate?:number):YldBtPrice{
  const season=rules.seasons.filter(x=>x.from<=date&&x.to>=date&&(!x.types.length||x.types.includes(type)))
    .reduce<YLDSeason|undefined>((best,x)=>!best||x.priority>=best.priority?x:best,undefined);
  const steps:number[]=[];
  if(season&&season.adjBps)steps.push(season.adjBps);
  const dowBps=rules.dow[yldBtDow(date)]??0;if(dowBps)steps.push(dowBps);
  const up=rules.occ.filter(r=>r.op==='>='&&pct>=r.occ).sort((a,b)=>b.occ-a.occ)[0];
  const down=rules.occ.filter(r=>r.op==='<'&&pct<r.occ).sort((a,b)=>a.occ-b.occ)[0];
  for(const r of [up,down])if(r&&r.adjBps)steps.push(r.adjBps);
  const rawBps=steps.reduce((a,x)=>a+x,0);
  const appliedBps=clampN(rawBps,rules.guard.floorBps,rules.guard.ceilBps);
  const clamped=appliedBps!==rawBps?(rawBps<appliedBps?'floor':'ceiling'):null;
  const computed=yldBtRound(Math.round(basePaise*(10000+appliedBps)/10000),rules.guard.roundTo);
  return {rawBps,appliedBps,clamped,computed,suggested:overrideRate??computed};
}

export type YldBtRow={date:string;type:string;base:number;sold:number;beforePct:number;afterPct:number;before:YldBtPrice;after:YldBtPrice;curve:FCNight['baselineSource']};
const fyOf=(d:string)=>{const y=+d.slice(0,4),m=+d.slice(5,7);const a=m>=4?y:y-1;return `${a}-${String((a+1)%100).padStart(2,'0')}`;};
export const yldBtFy=fyOf;
export const yldBtFyRange=(fy:string)=>({from:fy.slice(0,4)+'-04-01',to:(+fy.slice(0,4)+1)+'-03-31'});

/** Pre-computed lookups for many nights (distinct sold rooms per type and night, rooms in service). */
export function yldBtContext(inp:YldBtInput){
  const typeOf=new Map(inp.rooms.map(r=>[r.room,r.type]));
  const types=[...new Set(inp.rooms.map(r=>r.type))].sort();
  const counts=fcNightCounts(inp.stays);
  const perType=new Map<string,Map<string,Set<string>>>(); // night -> type -> rooms
  for(const x of inp.stays){if(x.cancelledOn||x.noShow)continue;const t=typeOf.get(x.room);if(!t)continue;
    for(let d=x.from;d<x.to;d=addDays(d,1)){let m=perType.get(d);if(!m)perType.set(d,m=new Map());let set=m.get(t);if(!set)m.set(t,set=new Set());set.add(x.room);}}
  const historyFrom=inp.historyFrom??inp.stays.reduce((m,x)=>x.from<m?x.from:m,'9999-12-31');
  return {inp,typeOf,types,counts,perType,historyFrom,lead:inp.leadDays??7};
}
export type YldBtCtx=ReturnType<typeof yldBtContext>;
export const yldBtSellable=(c:YldBtCtx,date:string)=>c.inp.rooms.filter(r=>r.from<=date).length;
export const yldBtSoldOf=(c:YldBtCtx,date:string,type:string)=>c.perType.get(date)?.get(type)?.size??0;

/** One night judged as of `asOf`: one row per room type in service. Empty when no room is in service. */
export function yldBtNight(c:YldBtCtx,date:string,asOf:string):YldBtRow[]{
  const sellable=yldBtSellable(c,date);if(!sellable)return [];
  const f=fcForecastNight({stays:c.inp.stays,rooms:sellable,asOf,historyFrom:c.historyFrom},date,c.counts);
  const onBooks=f.onBooks,sim=c.inp.simulated?.[date]??0;
  const pctOf=(sold:number)=>Math.min(100,Math.round(sold/sellable*100));
  const beforePct=pctOf(Math.max(onBooks,sim)),afterPct=pctOf(Math.max(onBooks,f.rooms));
  const out:YldBtRow[]=[];
  for(const type of c.types){
    if(!c.inp.rooms.some(r=>r.type===type&&r.from<=date))continue;
    const base=c.inp.baseOf(type,date);
    out.push({date,type,base,sold:yldBtSoldOf(c,date,type),beforePct,afterPct,before:yldBtPrice(c.inp.rules,type,date,base,beforePct),after:yldBtPrice(c.inp.rules,type,date,base,afterPct),curve:f.baselineSource});
  }
  return out;
}

export type YldBtSummary={fy:string;from:string;to:string;nights:number;pairs:number;
  meanBeforePct10:number;meanAfterPct10:number;
  meanAbsChangePaise:number;/** mean |after − before| ÷ mean before, basis points. */meanAbsChangeBps:number;
  rise:number;fall:number;same:number;clampedBefore:number;clampedAfter:number;
  soldNights:number;revBeforePaise:number;revAfterPaise:number;revDiffPaise:number;
  curveLastYears:number;curveTrailing:number;curveNone:number;/** legacy booked rate × sold nights, context only. */actualPaise?:number};

/** Back-test one financial year (or any window): every night in [from, to] judged `lead` days before it. */
export function yldBtRun(c:YldBtCtx,fy:string,from:string,to:string):YldBtSummary{
  let nights=0,pairs=0,pB=0,pA=0,abs=0,sumBefore=0,rise=0,fall=0,same=0,cB=0,cA=0,sold=0,rB=0,rA=0,cl=0,ct=0,cn=0;
  for(let d=from;d<=to;d=addDays(d,1)){
    const rows=yldBtNight(c,d,addDays(d,-c.lead));if(!rows.length)continue;nights++;pB+=rows[0].beforePct;pA+=rows[0].afterPct;
    if(rows[0].curve==='last-years')cl++;else if(rows[0].curve==='trailing')ct++;else cn++;
    for(const r of rows){pairs++;const dl=r.after.suggested-r.before.suggested;abs+=Math.abs(dl);sumBefore+=r.before.suggested;
      if(dl>0)rise++;else if(dl<0)fall++;else same++;if(r.before.clamped)cB++;if(r.after.clamped)cA++;
      sold+=r.sold;rB+=r.sold*r.before.suggested;rA+=r.sold*r.after.suggested;}
  }
  return {fy,from,to,nights,pairs,meanBeforePct10:nights?Math.round(pB*10/nights):0,meanAfterPct10:nights?Math.round(pA*10/nights):0,
    meanAbsChangePaise:pairs?Math.round(abs/pairs):0,meanAbsChangeBps:sumBefore?Math.round(abs*10000/sumBefore):0,
    rise,fall,same,clampedBefore:cB,clampedAfter:cA,soldNights:sold,revBeforePaise:rB,revAfterPaise:rA,revDiffPaise:rA-rB,
    curveLastYears:cl,curveTrailing:ct,curveNone:cn};
}

/** Before / after table for the n nights after `asOf` (as of `asOf` itself, like the live yield calendar). */
export function yldBtNext(c:YldBtCtx,asOf:string,n=30):YldBtRow[]{
  const out:YldBtRow[]=[];for(let i=1;i<=n;i++)out.push(...yldBtNight(c,addDays(asOf,i),asOf));return out;
}

// ───────────── report text (markdown + CSV; shared by the tool and the page) ─────────────
const grp=(n:number)=>Math.abs(n).toLocaleString('en-IN');
export const yldBtRs=(p:number)=>(p<0?'−':'')+'₹'+grp(Math.floor(Math.abs(p)/100))+'.'+String(Math.abs(p)%100).padStart(2,'0');
export const yldBtPctBps=(bps:number)=>(bps<0?'−':'')+Math.floor(Math.abs(bps)/100)+'.'+String(Math.abs(bps)%100).padStart(2,'0')+' %';
const tenth=(v:number)=>Math.floor(v/10)+'.'+(v%10)+' %';
export const YLDBT_NOTE='"What the same sold nights would have earned at the suggested rates" prices the legacy SOLD room-nights at the rate each rule set would have suggested. It is NOT a forecast of real revenue: no guest is assumed to react to a price, and no night is assumed to sell or not sell because of it.';
export const YLDBT_CSV_HEAD='fy,from,to,nights,type_nights,mean_occupancy_before_pct,mean_occupancy_after_pct,mean_abs_change_paise,mean_abs_change_bps,nights_rise,nights_fall,nights_same,clamped_before,clamped_after,sold_room_nights,revenue_before_paise,revenue_after_paise,revenue_diff_paise,curve_last_years,curve_trailing,curve_none';
export function yldBtCsv(rows:YldBtSummary[]):string{
  return [YLDBT_CSV_HEAD,...rows.map(r=>[r.fy,r.from,r.to,r.nights,r.pairs,r.meanBeforePct10/10,r.meanAfterPct10/10,r.meanAbsChangePaise,r.meanAbsChangeBps,r.rise,r.fall,r.same,r.clampedBefore,r.clampedAfter,
    r.soldNights,r.revBeforePaise,r.revAfterPaise,r.revDiffPaise,r.curveLastYears,r.curveTrailing,r.curveNone].join(','))].join('\n')+'\n';
}
export function yldBtMarkdownTable(rows:YldBtSummary[]):string{
  const h='| FY | Nights | Occupancy before → after | Mean change per rate | Rise / fall / same | Guard clamps before → after | Sold nights | Same nights at today\'s rules | Same nights at the real curve | Difference |\n|---|---:|---|---:|---|---|---:|---:|---:|---:|';
  return [h,...rows.map(r=>`| ${r.fy} | ${r.nights} | ${tenth(r.meanBeforePct10)} → ${tenth(r.meanAfterPct10)} | ${yldBtRs(r.meanAbsChangePaise)} (${yldBtPctBps(r.meanAbsChangeBps)}) | ${r.rise} / ${r.fall} / ${r.same} | ${r.clampedBefore} → ${r.clampedAfter} | ${r.soldNights} | ${yldBtRs(r.revBeforePaise)} | ${yldBtRs(r.revAfterPaise)} | ${yldBtRs(r.revDiffPaise)} (${r.revBeforePaise?yldBtPctBps(Math.round(r.revDiffPaise*10000/r.revBeforePaise)):'n/a'}) |`)].join('\n');
}
export function yldBtNextTable(rows:YldBtRow[]):string{
  const h='| Night | Room type | Base | Occupancy before → after | Rate before | Rate after | Change |\n|---|---|---:|---|---:|---:|---:|';
  return [h,...rows.map(r=>`| ${r.date} | ${r.type} | ${yldBtRs(r.base)} | ${r.beforePct} % → ${r.afterPct} % | ${yldBtRs(r.before.suggested)} | ${yldBtRs(r.after.suggested)} | ${yldBtRs(r.after.suggested-r.before.suggested)} |`)].join('\n');
}
