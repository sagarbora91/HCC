// SF3 screens fix (B3): the Rate back-test on the phone shell: cards, not tables (phone rules: 48 px targets, 16 px text, no sideways scroll at 360 px).
import React from 'react';
import {useHcc} from '../../app/context';
import {FitPage,FitNote} from '../../components/fit';
import {CfgHubLink} from '../admin/config/panels';
import {yldNightMode,yldRoomTypes,yldUseRealCurve} from '../../domain/streams/yield';
import {addDays} from '../../domain/money';
import {YLDBT_NOTE,yldBtRs,yldBtPctBps} from '../../domain/streams/yield-backtest';
import {YLDBT_DEMO,YLDBT_META} from '../../fixtures/ext/yield-backtest-summary';
import {useYldRole} from './modals';
import {BacktestWarning,tenth} from './BacktestPage';

export function YieldBacktestMobile(){
  const {s}=useHcc();const {owner}=useYldRole();const on=yldUseRealCurve(s);
  if(!owner)return <FitPage title="Rate back-test" sub="Owner only."><FitNote text="The rate back-test shows prices and is for the Owner."/></FitPage>;
  const types=yldRoomTypes(s);
  const next=Array.from({length:30},(_,i)=>addDays(s.date,i+1)).flatMap(d=>types.map(type=>({d,type,a:yldNightMode(s,type,d,false),b:yldNightMode(s,type,d,true)})));
  return <div className="bt-cards">
    <h1 className="bt-h">Rate back-test</h1>
    <p>The real demand curve against today's occupancy. The switch is <strong>{on?'ON':'OFF'}</strong>; the Owner decides. Flip it only in Master configuration, after reading this page. <CfgHubLink what="Rate settings" group="measure"/></p>
    <BacktestWarning/>
    <p>The back-test of the <strong>old years</strong> is a separate document, not part of the app: <code>yield-backtest-&lt;date&gt;-lead0.md</code> (same-night view, read first) and <code>yield-backtest-&lt;date&gt;.md</code> (7 days ahead, overstates the effect).</p>
    {YLDBT_DEMO.map(v=><section key={v.lead} aria-label={v.lead===0?'Same-night view':'Seven days ahead view'}>
      <h2 className="bt-h2">{v.lead===0?'Demonstration (fictional FY26) · same-night view':'Demonstration (fictional FY26) · judged 7 days ahead'}</h2>
      {v.rows.map(r=><div key={r.fy} className="card bt-card"><strong>{r.fy}</strong> · {r.nights} nights
        <dl>
          <div><dt>Occupancy before → after</dt><dd>{tenth(r.meanBeforePct10)} → {tenth(r.meanAfterPct10)}</dd></div>
          <div><dt>Mean change per rate</dt><dd>{yldBtRs(r.meanAbsChangePaise)} ({yldBtPctBps(r.meanAbsChangeBps)})</dd></div>
          <div><dt>Rise / fall / same</dt><dd>{r.rise} / {r.fall} / {r.same}</dd></div>
          <div><dt>Guard clamps</dt><dd>{r.clampedBefore} → {r.clampedAfter}</dd></div>
          <div><dt>Sold nights</dt><dd>{r.soldNights}</dd></div>
          <div><dt>Same nights at today's rules</dt><dd>{yldBtRs(r.revBeforePaise)}</dd></div>
          <div><dt>Same nights at the real curve</dt><dd>{yldBtRs(r.revAfterPaise)}</dd></div>
          <div><dt>Difference</dt><dd>{yldBtRs(r.revDiffPaise)}</dd></div>
        </dl></div>)}
    </section>)}
    <p className="muted">{YLDBT_NOTE}</p>
    {YLDBT_META&&<p className="muted">{YLDBT_META.source} · {YLDBT_META.generated} · {YLDBT_META.rules}</p>}
    <h2 className="bt-h2">Next 30 nights</h2>
    {next.map(x=><div key={x.d+x.type} className="card bt-card"><strong>{x.d} · {x.type}</strong>
      <dl><div><dt>Occupancy before → after</dt><dd>{x.a.occ.pct} % → {x.b.occ.pct} %</dd></div>
        <div><dt>Rate before</dt><dd>{yldBtRs(x.a.suggested)}</dd></div>
        <div><dt>Rate after</dt><dd>{yldBtRs(x.b.suggested)}</dd></div>
        <div><dt>Change</dt><dd>{yldBtRs(x.b.suggested-x.a.suggested)}</dd></div></dl></div>)}
  </div>;
}
