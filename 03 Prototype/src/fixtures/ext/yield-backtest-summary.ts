// SF3-YIELDTEST · demonstration back-test of the FICTIONAL FY26 fixture, written by `node tools/yield-backtest.mjs --write-fixture`. It holds no figure of the real hotel:
// the old-years back-test is a separate document under 05 Delivery Evidence/SF3 (a test fails if a legacy figure is ever found in the source or the built page).
import type {YldBtSummary} from '../../domain/streams/yield-backtest';
export type YldBtMeta={generated:string;source:string;rules:string;baseRule:string;notes:string[]};
export const YLDBT_META:YldBtMeta|null={
 "generated": "2026-12-19",
 "source": "prototype FY26 fixture (fictional demonstration data, not this hotel)",
 "rules": "occupancy rules >= 80 % → +10%, >= 90 % → +15%, < 40 % → −10%; weekday ±0% ±0% ±0% ±0% ±0% +5% +10%; guard −20% … +40%; rounded to ₹50.00",
 "baseRule": "base rate per room type = the fixture's base rate",
 "notes": [
  "Each night is judged 7 days before it. BEFORE = today's yldOcc (rooms on the books, or the simulated forecast, over rooms in service); AFTER = the real demand curve (last two years by weekday, pickup, events; yldOccReal) over rooms in service. Both are priced by the same rules.",
  "The old software has no booking date, so a legacy stay is on the books only from the day the guest arrived: no hindsight, but also no advance bookings, which makes BEFORE low for the legacy years. The FY26 fixture has booking dates.",
  "The first years have no history to learn from: nights whose curve fell back to \"trailing\" or \"none\" are counted in the CSV (curve_trailing, curve_none); there AFTER is close to the on-the-books figure.",
  "No manual override is applied (an override wins in both modes and cannot change a difference). No taxes: rates are the yield module's own base. No simulated forecast exists for past nights (BEFORE = on the books)."
 ]
};
/** Same-night view first (lead 0), then the 7-days-ahead view. */
export const YLDBT_DEMO:{lead:number;rows:YldBtSummary[]}[]=[{"lead":0,"rows":[{"fy":"2026-27","from":"2026-04-01","to":"2026-10-23","nights":206,"pairs":618,"meanBeforePct10":543,"meanAfterPct10":571,"meanAbsChangePaise":1691,"meanAbsChangeBps":54,"rise":33,"fall":0,"same":585,"clampedBefore":0,"clampedAfter":0,"soldNights":2663,"revBeforePaise":711445000,"revAfterPaise":713940000,"revDiffPaise":2495000,"curveLastYears":0,"curveTrailing":199,"curveNone":7}]},{"lead":7,"rows":[{"fy":"2026-27","from":"2026-04-01","to":"2026-10-23","nights":206,"pairs":618,"meanBeforePct10":377,"meanAfterPct10":523,"meanAbsChangePaise":16448,"meanAbsChangeBps":555,"rise":321,"fall":0,"same":297,"clampedBefore":0,"clampedAfter":0,"soldNights":2663,"revBeforePaise":676250000,"revAfterPaise":709590000,"revDiffPaise":33340000,"curveLastYears":0,"curveTrailing":192,"curveNone":14}]}];
