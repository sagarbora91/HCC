// SF3 lane B3 `yieldtest` · back-test of the real demand curve against today's yield occupancy (MEAS owner answer 4).
// THIS PC ONLY for the legacy part: it reads the legacy extract IN PLACE (never copied, never committed) and writes AGGREGATE figures only:
// no guest, booking, room-night row, name or mobile number reaches the output files. The prototype FY26 fixture (fictional) runs without the extract.
//
// Usage (heavy job: run through tools\Invoke-Serialized.ps1, once, when no other project is testing):
//   node tools/yield-backtest.mjs --extract "E:\Projects\HCC\Existing Software\LG-EXTRACT\20261101-0531" --date 2026-12-19 [--out "05 Delivery Evidence/SF3"] [--lead 7] [--write-fixture]
//   node tools/yield-backtest.mjs --date 2026-12-19            (fixture only: FY26 scenario, fictional)
// Rules used: the yield rules of the prototype FY26 fixture (occupancy rules, weekday, seasons, guard, rounding): illustrative, the hotel's own rules live in
// its database. Base rate per room type: the median booked rate of that type in that financial year (legacy), or the fixture's base (FY26).
// Each night is judged `--lead` days (default 7) before it; legacy stays count as "on the books" only once they have arrived (no booking date exists).
import {createRequire} from 'node:module';import {readFileSync,writeFileSync,mkdirSync,existsSync} from 'node:fs';import {dirname,resolve,join} from 'node:path';import {fileURLToPath,pathToFileURL} from 'node:url';
const here=dirname(fileURLToPath(import.meta.url));const repo=resolve(here,'..');const proto=resolve(repo,'03 Prototype');
const arg=k=>{const i=process.argv.indexOf('--'+k);return i>0?process.argv[i+1]:undefined;};const flag=k=>process.argv.includes('--'+k);
const extract=arg('extract'),date=arg('date')??'0000-00-00',lead=Number(arg('lead')??7),outDir=resolve(repo,arg('out')??'05 Delivery Evidence/SF3');
const {build}=createRequire(resolve(proto,'package.json'))('esbuild');
const bundle=resolve(proto,'tests/.generated/yield-backtest-mock.mjs');
await build({entryPoints:[resolve(proto,'src/services/mock/index.ts')],bundle:true,platform:'node',format:'esm',outfile:bundle,logLevel:'error'});
const M=await import(pathToFileURL(bundle).href);
const log=(...a)=>console.log(...a);
const {addDays}=M;

// ── FY26 fixture (fictional) ──
const s=M.loadScenario('FY26');const y=M.yldSlice(s);
const rules={dow:y.dow,occ:y.occ,guard:y.guard,seasons:y.seasons};
const rulesText=`occupancy rules ${y.occ.map(r=>`${r.op} ${r.occ} % → ${M.yldPct(r.adjBps)}`).join(', ')}; weekday ${y.dow.map(M.yldPct).join(' ')}; guard ${M.yldPct(y.guard.floorBps)} … ${M.yldPct(y.guard.ceilBps)}; rounded to ${M.yldBtRs(y.guard.roundTo)}`;
const fyRanges=(first,last)=>{const out=[];for(let a=+M.yldBtFy(first).slice(0,4);;a++){const fy=`${a}-${String((a+1)%100).padStart(2,'0')}`,r=M.yldBtFyRange(fy);
  if(r.from>last)break;out.push({fy,from:r.from<first?first:r.from,to:r.to>last?last:r.to});}return out;};
const fixture={rooms:s.rooms.filter(r=>!/hall/i.test(r.type)).map(r=>({room:r.id,type:r.type,from:'0000-01-01'}))};
const fxStays=M.fcStaysFromState(s);
const fxFirst=fxStays.reduce((m,x)=>x.from<m?x.from:m,s.date);
const fxCtx=M.yldBtContext({stays:fxStays,rooms:fixture.rooms,rules,baseOf:(t,d)=>M.yldBase(s,t,d).rate,leadDays:lead,simulated:y.forecast});
log(`FY26 fixture: ${fxStays.length} bookings, ${fixture.rooms.length} rooms, first arrival ${fxFirst}, business date ${s.date}`);
const fxRows=fyRanges(fxFirst,addDays(s.date,-1)).map(r=>{const x=M.yldBtRun(fxCtx,r.fy,r.from,r.to);log('fixture',x.fy,x.nights,'nights');return x;});
const fxNext=M.yldBtNext(fxCtx,s.date,30);

// ── legacy extract (real data; aggregates out) ──
let lgRows=[],lgNext=[],lgMeta=null;
if(extract){
  const dir=extract;if(!existsSync(join(dir,'lgc_stay.csv'))){console.error('legacy extract not readable: '+dir);process.exit(3);}
  const csv=file=>{const text=readFileSync(join(dir,file),'utf8').replace(/^﻿/,'');const rows=[];let row=[],f='',q=false;
    for(let i=0;i<text.length;i++){const c=text[i];
      if(q){if(c==='"'){if(text[i+1]==='"'){f+='"';i++;}else q=false;}else f+=c;continue;}
      if(c==='"')q=true;else if(c===','){row.push(f);f='';}else if(c==='\n'){row.push(f.replace(/\r$/,''));rows.push(row);row=[];f='';}else f+=c;}
    if(f.length||row.length){row.push(f.replace(/\r$/,''));rows.push(row);}
    const [h,...body]=rows;return body.filter(r=>r.length>1).map(r=>Object.fromEntries(h.map((k,i)=>[k,r[i]??''])));};
  const N=v=>{const n=Number(v);return Number.isFinite(n)?Math.trunc(n):0;};
  const HALLS=new Set(['CON','CONAC']);
  const isHall=(room,type)=>HALLS.has(String(room).trim().toUpperCase())||(!!type&&(/^conf$/i.test(String(type).trim())||/hall|conference/i.test(String(type))));
  const LEGACY_UNTIL='2026-10-30'; // as the legacy golden: open stays are cut here
  const liveType=new Map(csv('rooms.csv').map(r=>[String(r.roomNo).trim(),String(r.roomType).trim()]));
  const segs=new Map();const rateBy=new Map(); // fy -> type -> rates
  for(const g of csv('lgc_room_segment.csv')){if(g.kind!=='booked'||!String(g.room_no).trim())continue;
    const l=segs.get(g.stay_ref)??[];l.push({room:String(g.room_no).trim(),type:String(g.room_type_code).trim(),rate:N(g.rate_paise)});segs.set(g.stay_ref,l);}
  const segType=new Map();for(const l of segs.values())for(const x of l)if(x.type&&!segType.has(x.room))segType.set(x.room,x.type);
  const typeOf=room=>liveType.get(room)??segType.get(room);
  const stays=[],firstSale=new Map();
  const lst=csv('lgc_stay.csv').filter(r=>r.status!=='Duplicate');
  for(const r of lst){
    const ref=`${r.legacy_fy}|${r.legacy_booking_id}`,arrival=r.arrival_date;let to=r.departure_date||addDays(arrival,Math.max(1,N(r.nights)));
    if(r.status!=='CheckedOut'&&to>addDays(LEGACY_UNTIL,1))to=arrival>LEGACY_UNTIL?arrival:addDays(LEGACY_UNTIL,1);
    if(!(arrival<to))continue;
    const booked=segs.get(ref)??[];let rooms=[...new Set(booked.map(b=>b.room).filter(Boolean))];
    if(!rooms.length)rooms=String(r.room_no).split(',').map(x=>x.trim()).filter(Boolean);
    for(const room of rooms){if(isHall(room,typeOf(room)))continue;const type=typeOf(room);if(!type)continue;
      stays.push({room,from:arrival,to,bookedOn:arrival}); // no booking date in the old software: known from the day the guest arrived
      if(!firstSale.has(room)||arrival<firstSale.get(room))firstSale.set(room,arrival.slice(0,7)+'-01');
      const rate=booked.find(b=>b.room===room)?.rate??0;
      if(rate>0){const fy=M.yldBtFy(arrival);const t=rateBy.get(fy)??new Map();const l=t.get(type)??[];l.push(rate);t.set(type,l);rateBy.set(fy,t);}}
  }
  const allRooms=new Set([...stays.map(x=>x.room)]);
  const rooms=[...allRooms].filter(room=>!isHall(room,typeOf(room))).map(room=>({room,type:typeOf(room),from:firstSale.get(room)}));
  const median=l=>{const a=[...l].sort((p,q)=>p-q);const m=a.length>>1;return a.length%2?a[m]:Math.round((a[m-1]+a[m])/2);};
  const baseMap=new Map(); // fy -> type -> paise (rounded to whole rupees); a type without a rate that year uses the nearest earlier year
  const fyList=[...rateBy.keys()].sort();const lastKnown=new Map();
  for(const fy of fyList){const t=new Map();for(const [type,l] of rateBy.get(fy)){const m=Math.round(median(l)/100)*100;t.set(type,m);lastKnown.set(type,m);}
    for(const [type,m] of lastKnown)if(!t.has(type))t.set(type,m);baseMap.set(fy,t);}
  const baseOf=(type,d)=>{const fy=M.yldBtFy(d);const t=baseMap.get(fy)??baseMap.get(fyList.at(-1));return t.get(type)??lastKnown.get(type)??0;};
  const ctx=M.yldBtContext({stays,rooms,rules,baseOf,leadDays:lead});
  const first=stays.reduce((m,x)=>x.from<m?x.from:m,'9999-12-31');
  log(`legacy: ${stays.length} room-stays, ${rooms.length} rooms, first arrival ${first}`);
  lgRows=fyRanges(first,LEGACY_UNTIL).map(r=>{
    const x=M.yldBtRun(ctx,r.fy,r.from,r.to);
    // context only: what the legacy sold nights actually billed at their booked rate (the rate of the room's booked segment)
    log('legacy',x.fy,x.nights,'nights');return x;});
  lgNext=M.yldBtNext(ctx,LEGACY_UNTIL,30);
  lgMeta={rooms:rooms.length,stays:stays.length,first,until:LEGACY_UNTIL,types:[...new Set(rooms.map(r=>r.type))].sort(),
    base:fyList.map(fy=>`${fy}: ${[...baseMap.get(fy)].map(([t,v])=>`${t} ${M.yldBtRs(v)}`).join(', ')}`)};
}

// ── write ──
mkdirSync(outDir,{recursive:true});
const stem=join(outDir,`yield-backtest-${date}${lead===7?'':'-lead'+lead}`); // the named deliverable is the default lead of 7 days
const notes=[
  'Each night is judged '+lead+' days before it. BEFORE = today\'s yldOcc (rooms on the books, or the simulated forecast, over rooms in service); AFTER = the real demand curve (last two years by weekday, pickup, events; yldOccReal) over rooms in service. Both are priced by the same rules.',
  'The old software has no booking date, so a legacy stay is on the books only from the day the guest arrived: no hindsight, but also no advance bookings, which makes BEFORE low for the legacy years. The FY26 fixture has booking dates.',
  'The first years have no history to learn from: nights whose curve fell back to "trailing" or "none" are counted in the CSV (curve_trailing, curve_none); there AFTER is close to the on-the-books figure.',
  'No manual override is applied (an override wins in both modes and cannot change a difference). No taxes: rates are the yield module\'s own base. No simulated forecast exists for past nights (BEFORE = on the books).',
];
const md=[];
md.push(`# Rate back-test: the real demand curve against today's occupancy (${date})`,'',
 'Lane B3 `yieldtest` of wave SF3 · MEAS owner answer 4. Produced by `node tools/yield-backtest.mjs`. **The price switch `yld.useRealCurve` is OFF everywhere; this report changes no rate. The owner decides after reading it.**','',
 '> '+M.YLDBT_NOTE,'','## How to read it','',...notes.map(n=>'- '+n),'',
 `Rules (illustrative, from the prototype fixture; the hotel's own rules live in its database): ${rulesText}.`,'');
if(lgMeta){md.push('## Legacy financial years (real data, aggregates only)','',`Rooms in service ${lgMeta.rooms} (types ${lgMeta.types.join(', ')}); ${lgMeta.stays} room-stays from ${lgMeta.first} to ${lgMeta.until} (open stays cut there). Base rate per room type and year = the median booked rate (whole rupees):`,'',...lgMeta.base.map(x=>'- '+x),'',M.yldBtMarkdownTable(lgRows),'');}
else md.push('## Legacy financial years','','**Not run: the legacy extract folder was not given or not readable on this PC.** Only the fixture below was run.','');
md.push('## FY26 fixture (fictional data of the prototype)','',M.yldBtMarkdownTable(fxRows),'');
if(lgNext.length)md.push(`## Next 30 nights after the legacy cut-over (${lgMeta.until}), legacy stays only`,'',M.yldBtNextTable(lgNext),'');
md.push(`## Next 30 nights of the FY26 fixture (business date ${s.date})`,'',M.yldBtNextTable(fxNext),'');
writeFileSync(stem+'.md',md.join('\n'));
const csvText=[M.YLDBT_CSV_HEAD.replace(/^fy,/,'source,fy,'),...[...lgRows.map(r=>'legacy,'+M.yldBtCsv([r]).split('\n')[1]),...fxRows.map(r=>'fixture,'+M.yldBtCsv([r]).split('\n')[1])]].join('\n')+'\n';
writeFileSync(stem+'.csv',csvText);
log('written',stem+'.md',stem+'.csv');
if(flag('write-fixture')&&lead===7){
  const all=[...lgRows];
  const meta={generated:date,source:lgMeta?`legacy extract, ${lgMeta.rooms} rooms, ${lgMeta.first} to ${lgMeta.until}`:'prototype FY26 fixture (fictional)',leadDays:lead,rules:rulesText,baseRule:'base rate per room type = median booked rate of the year',notes};
  writeFileSync(resolve(proto,'src/fixtures/ext/yield-backtest-summary.ts'),
`// SF3-YIELDTEST · aggregate figures of the real-curve back-test, written by \`node tools/yield-backtest.mjs --write-fixture\` (aggregates only: no guest, no
// booking, no mobile number). Shown on the Owner's page "Rate back-test" (features/yield/BacktestPage.tsx).
import type {YldBtSummary} from '../../domain/streams/yield-backtest';
export type YldBtMeta={generated:string;source:string;leadDays:number;rules:string;baseRule:string;notes:string[]};
export const YLDBT_META:YldBtMeta|null=${JSON.stringify(meta,null,1)};
export const YLDBT_SUMMARY:YldBtSummary[]=${JSON.stringify(all.length?all:fxRows)};
`);
  log('fixture written');
}
