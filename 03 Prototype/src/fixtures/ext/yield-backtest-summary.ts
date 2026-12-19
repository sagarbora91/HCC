// SF3-YIELDTEST · aggregate figures of the real-curve back-test, written by `node tools/yield-backtest.mjs --write-fixture` (aggregates only: no guest, no
// booking, no mobile number). Empty until the tool has run once. Shown on the Owner's page "Rate back-test" (features/yield/BacktestPage.tsx).
import type {YldBtSummary} from '../../domain/streams/yield-backtest';
export type YldBtMeta={generated:string;source:string;leadDays:number;rules:string;baseRule:string;notes:string[]};
export const YLDBT_META:YldBtMeta|null=null;
export const YLDBT_SUMMARY:YldBtSummary[]=[];
