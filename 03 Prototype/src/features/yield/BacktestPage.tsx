// SF3 lane B3 · Rate back-test (Owner only): what the real demand curve would have suggested compared with today's occupancy, year by year and for the next
// 30 nights. Read-only: the price switch `yld.useRealCurve` is flipped in Master configuration only (it is OFF until the Owner decides).
import React from 'react';
import {useHcc} from '../../app/context';
import {FitPage,ScrollPanel,FitNote} from '../../components/fit';
import {CfgHubLink} from '../admin/config/panels';
import {yldNightMode,yldRoomTypes,yldUseRealCurve} from '../../domain/streams/yield';
import {addDays} from '../../domain/money';
import {YLDBT_NOTE,yldBtRs,yldBtPctBps} from '../../domain/streams/yield-backtest';
import {YLDBT_SUMMARY,YLDBT_META} from '../../fixtures/ext/yield-backtest-summary';
import {useYldRole} from './modals';

const tenth=(v:number)=>Math.floor(v/10)+'.'+(v%10)+' %';
export function YieldBacktestPage(){
  const {s}=useHcc();const {owner}=useYldRole();const on=yldUseRealCurve(s);
  if(!owner)return <FitPage title="Rate back-test" sub="Owner only."><FitNote text="The rate back-test shows prices and is for the Owner."/></FitPage>;
  const types=yldRoomTypes(s);
  const next=Array.from({length:30},(_,i)=>addDays(s.date,i+1)).flatMap(d=>types.map(type=>({d,type,a:yldNightMode(s,type,d,false),b:yldNightMode(s,type,d,true)})));
  return <FitPage title="Rate back-test" sub={`The real demand curve against today's occupancy · the switch is ${on?'ON':'OFF'}; the Owner decides.`} layout="split">
    <ScrollPanel title="Year by year" label="Back-test per financial year">
      <FitNote lines={3} text={<>The switch is <strong>{on?'ON':'OFF'}</strong> ({on?'suggested rates already use the real curve':'suggested rates use today\'s occupancy, nothing changed'}). Flip it only in Master configuration, after reading this page. <CfgHubLink what="Rate switch" group="measure"/></>}/>
      {YLDBT_SUMMARY.length===0?<p>The back-test has not been run yet (<code>node tools/yield-backtest.mjs --write-fixture</code>).</p>:<>
        <div className="table-wrap"><table><thead><tr><th>FY</th><th className="number">Nights</th><th className="number">Occupancy before → after</th><th className="number">Mean change per rate</th><th className="number">Rise / fall / same</th><th className="number">Guard clamps</th><th className="number">Sold nights</th><th className="number">At today's rules</th><th className="number">At the real curve</th><th className="number">Difference</th></tr></thead><tbody>
          {YLDBT_SUMMARY.map(r=><tr key={r.fy}><th scope="row">{r.fy}</th><td className="number">{r.nights}</td><td className="number">{tenth(r.meanBeforePct10)} → {tenth(r.meanAfterPct10)}</td><td className="number">{yldBtRs(r.meanAbsChangePaise)} ({yldBtPctBps(r.meanAbsChangeBps)})</td><td className="number">{r.rise} / {r.fall} / {r.same}</td><td className="number">{r.clampedBefore} → {r.clampedAfter}</td><td className="number">{r.soldNights}</td><td className="number">{yldBtRs(r.revBeforePaise)}</td><td className="number">{yldBtRs(r.revAfterPaise)}</td><td className="number">{yldBtRs(r.revDiffPaise)}</td></tr>)}
        </tbody></table></div>
        <p className="muted">{YLDBT_NOTE}</p>
        {YLDBT_META&&<p className="muted">Run {YLDBT_META.generated} · {YLDBT_META.source} · each night judged {YLDBT_META.leadDays} days before it · {YLDBT_META.rules} · {YLDBT_META.baseRule}</p>}
        {YLDBT_META?.notes.map(n=><p key={n} className="muted">{n}</p>)}</>}
    </ScrollPanel>
    <ScrollPanel title="Next 30 nights" label="Before and after rates, next 30 nights">
      <div className="table-wrap"><table><thead><tr><th>Night</th><th>Room type</th><th className="number">Occupancy before → after</th><th className="number">Rate before</th><th className="number">Rate after</th><th className="number">Change</th></tr></thead><tbody>
        {next.map(x=><tr key={x.d+x.type}><td>{x.d}</td><td>{x.type}</td><td className="number">{x.a.occ.pct} % → {x.b.occ.pct} %</td><td className="number">{yldBtRs(x.a.suggested)}</td><td className="number">{yldBtRs(x.b.suggested)}</td><td className="number">{yldBtRs(x.b.suggested-x.a.suggested)}</td></tr>)}
      </tbody></table></div>
    </ScrollPanel>
  </FitPage>;
}
