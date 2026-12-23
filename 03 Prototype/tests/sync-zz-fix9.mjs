// File name: sorts LAST of tests/stream-*.mjs + sync-*.mjs on purpose (npm test cuts the sorted list into four shards by position; shard 1 is near the 8 GB heap limit).
// FIX9 (23 Dec 2026): the eight defects of the APK v31 test (D31-1 … D31-8). Names prefixed [FIX9]. Fictional data; money is integer paise.
import {build} from 'esbuild';
import {writeFile,mkdir} from 'node:fs/promises';
export async function register({test,M,assert}){
  await mkdir('tests/.generated',{recursive:true});
  await writeFile('tests/.generated/fix9-entry.ts',`
import {csCoveredNights} from '../../src/domain/streams/comp-stay';
export {csCoveredNights};
`);
  await build({entryPoints:['tests/.generated/fix9-entry.ts'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/fix9.mjs',logLevel:'error',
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
  test(T+'D31-2: before any night posts, a record that covers the whole stay still counts every night at the agreed rate',()=>{
    const {s,id}=compMove(300000,3);const b=structuredClone(bk(s,id));b.lines=b.lines.filter(l=>l.kind!=='room');
    const c=X.csCoveredNights(b);assert.deepEqual([c.nights,c.memo,c.posted],[3,900000,false]);
  });

  test(T+'D31-3: print the before/after table',()=>{
    if(TABLE)for(const [n,b,a] of rows)console.log('TABLE|'+n+'|'+b+'|'+a);
  });
}
