// SF3 lane B3 · Rate back-test (Owner only): what the real demand curve would have suggested compared with today's occupancy, year by year and for the next
// 30 nights. Read-only: the price switch `yld.useRealCurve` is flipped in Master configuration only (it is OFF until the Owner decides).
import React from 'react';
import {ShieldAlert} from 'lucide-react';
import {useHcc} from '../../app/context';
import {FitPage,ScrollPanel,FitNote} from '../../components/fit';
import {CfgHubLink} from '../admin/config/panels';
import {yldNightMode,yldRoomTypes,yldUseRealCurve} from '../../domain/streams/yield';
import {addDays} from '../../domain/money';
import {YLDBT_NOTE,yldBtRs,yldBtPctBps} from '../../domain/streams/yield-backtest';
import {YLDBT_DEMO,YLDBT_META} from '../../fixtures/ext/yield-backtest-summary';
import type {YldBtSummary} from '../../domain/streams/yield-backtest';
import {useYldRole} from './modals';

export const tenth=(v:number)=>Math.floor(v/10)+'.'+(v%10)+' %';
/** SF3 screens fix (B3): the warning is body-size text with a text label (it was the smallest text on the page). Shared by the desktop page and the phone cards. */
export function BacktestWarning(){
  return <div className="info-note bt-warning" role="note"><ShieldAlert size={16} aria-hidden/><span><strong>Warning · example rules, not this hotel's own rules.</strong> The rupee differences are <strong>not money the hotel would have earned</strong>: the same sold nights are priced under two rule sets and no guest is assumed to react to a price. A fall in a rate cannot show up in a back-test on old data (no simulated forecast exists for past nights). Re-run with the hotel's own rules before turning the switch on.</span></div>;
}
export function YieldBacktestPage(){
  const {s}=useHcc();const {owner}=useYldRole();const on=yldUseRealCurve(s);
  if(!owner)return <FitPage title="Rate back-test" sub="Owner only."><FitNote text="The rate back-test shows prices and is for the Owner."/></FitPage>;
  const types=yldRoomTypes(s);
  const next=Array.from({length:30},(_,i)=>addDays(s.date,i+1)).flatMap(d=>types.map(type=>({d,type,a:yldNightMode(s,type,d,false),b:yldNightMode(s,type,d,true)})));
  return <FitPage title="Rate back-test" sub={`The real demand curve against today's occupancy · the switch is ${on?'ON':'OFF'}; the Owner decides.`} layout="split">
    <ScrollPanel title="Year by year" label="Back-test per financial year">
      <p>The switch is <strong>{on?'ON':'OFF'}</strong> ({on?'suggested rates already use the real curve':'suggested rates use today\'s occupancy, nothing changed'}). Flip it only in Master configuration, after reading this page. <CfgHubLink what="Rate settings" group="measure"/></p>
      <BacktestWarning/>
      <p>The back-test of the <strong>old years</strong> (ten financial years of the previous software) is a separate document, not part of the app: <code>05 Delivery Evidence/SF3/yield-backtest-&lt;date&gt;-lead0.md</code> (same-night view, read first) and <code>yield-backtest-&lt;date&gt;.md</code> (7 days ahead, overstates the effect: the old software kept no booking dates).</p>
      {YLDBT_DEMO.map(v=><React.Fragment key={v.lead}><h3>{v.lead===0?'Demonstration (fictional FY26 data) · same-night view':'Demonstration (fictional FY26 data) · judged 7 days ahead'}</h3>
        <div className="table-wrap bt-scroll" tabIndex={0} role="region" aria-label="Table, scrolls sideways"><table><thead><tr><th>FY</th><th className="number">Nights</th><th className="number">Occupancy before → after</th><th className="number">Mean change per rate</th><th className="number">Rise / fall / same</th><th className="number">Guard clamps</th><th className="number">Sold nights</th><th className="number">At today's rules</th><th className="number">At the real curve</th><th className="number">Difference</th></tr></thead><tbody>
          {v.rows.map((r:YldBtSummary)=><tr key={r.fy}><th scope="row">{r.fy}</th><td className="number">{r.nights}</td><td className="number">{tenth(r.meanBeforePct10)} → {tenth(r.meanAfterPct10)}</td><td className="number">{yldBtRs(r.meanAbsChangePaise)} ({yldBtPctBps(r.meanAbsChangeBps)})</td><td className="number">{r.rise} / {r.fall} / {r.same}</td><td className="number">{r.clampedBefore} → {r.clampedAfter}</td><td className="number">{r.soldNights}</td><td className="number">{yldBtRs(r.revBeforePaise)}</td><td className="number">{yldBtRs(r.revAfterPaise)}</td><td className="number">{yldBtRs(r.revDiffPaise)}</td></tr>)}
        </tbody></table></div></React.Fragment>)}
      <p className="muted">{YLDBT_NOTE}</p>
      {YLDBT_META&&<p className="muted">{YLDBT_META.source} · {YLDBT_META.generated} · {YLDBT_META.rules}</p>}
    </ScrollPanel>
    <ScrollPanel title="Next 30 nights" label="Before and after rates, next 30 nights">
      <div className="table-wrap bt-scroll" tabIndex={0} role="region" aria-label="Table, scrolls sideways"><table><thead><tr><th>Night</th><th>Room type</th><th className="number">Occupancy before → after</th><th className="number">Rate before</th><th className="number">Rate after</th><th className="number">Change</th></tr></thead><tbody>
        {next.map(x=><tr key={x.d+x.type}><td>{x.d}</td><td>{x.type}</td><td className="number">{x.a.occ.pct} % → {x.b.occ.pct} %</td><td className="number">{yldBtRs(x.a.suggested)}</td><td className="number">{yldBtRs(x.b.suggested)}</td><td className="number">{yldBtRs(x.b.suggested-x.a.suggested)}</td></tr>)}
      </tbody></table></div>
    </ScrollPanel>
  </FitPage>;
}
