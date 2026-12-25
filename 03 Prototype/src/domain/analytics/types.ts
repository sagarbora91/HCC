// F12 MEAS · analytics selector contract (MEAS-CONTRACT §9, plan 7A). Declared by the setup commit; meas-study-a / -b / -pack import, never redeclare.
// One pure function per workbook family over ONE input, so the FY26 fixture and the real `lgc` history run through the same code.
// Money = integer paise. FY = April-March ('2025-26'). Definitions are those of the workbooks' Notes & Checks sheets (contract §9.2).
import type {RptResult} from '../reports/types';

export type AnRoom={id:string;type:string;inServiceFrom:string;inServiceTo?:string;suite?:boolean};
export type AnStay={id:string;guestKey:string;room:string;from:string;to:string;nights:number;ratePaise:number;source:string;channel?:string;company?:string;purpose?:string;status:string;complimentary?:boolean;/* SF3-C1: the explicit complimentary stay (live rows only) */compApprover?:string;compReason?:string;compMemoPaise?:number;legacy:boolean};
export type AnBill={id:string;stay:string;date:string;roomChargePaise:number;fnbPaise:number;otherPaise:number;discountPaise:number;gstPaise:number;totalPaise:number;chargedNights:number;paidPaise:number;legacy:boolean;/** DEC-332: the paper bill's round-off (and its reversal), no GST, in `totalPaise` but in no revenue part; absent = 0 (legacy history has none). */roundOffPaise?:number;/** SF3-A2: the year on the legacy bill number (`legacy_fy`, '2024-25'); bad debt is filed under it (MEAS answer 2). */legacyFy?:string};
/** SF3-A2 (MEAS answers 1, 3): a legacy hall bill, never mixed into the rooms bills; shown as its own halls line in billed and in bad debt. */
export type AnHall={id:string;date:string;netPaise:number;gstPaise:number;totalPaise:number;paidPaise:number;legacyFy?:string;legacy:boolean};
/** SF3-A2 (MEAS answer 6): one legacy "rate changed from A to B" entry of a stay note, A and B in paise per room per night. `date` = check-out date (arrival when none), as the workbook. */
export type AnRateChange={stay:string;date:string;room:string;fromPaise:number;toPaise:number;reason?:string};
export type AnReceipt={id:string;bill:string;date:string;method:string;amountPaise:number;legacy:boolean};
/** The single input of every selector. `asOf` = simulated business date; `legacyUntil` = last legacy date ('2026-10-30'); halls and duplicate stays are already excluded by the loader. */
export type AnInput={rooms:AnRoom[];stays:AnStay[];bills:AnBill[];receipts:AnReceipt[];asOf:string;legacyUntil:string;covidWindow:{from:string;to:string};/** SF3-A2: legacy hall bills (optional; absent = none loaded). */halls?:AnHall[];/** SF3-A2: legacy rate-change events (optional; absent = the old billed-rate proxy is used for legacy stays too). */rateChanges?:AnRateChange[]};
export type AnParams={fy?:string;from?:string;to?:string;baseFy?:string;topN?:number;[k:string]:unknown};
/** Every analytics selector has exactly this signature; the report registration wraps it as the report's `select`. */
export type AnalyticsSelector=(input:AnInput,params:AnParams)=>RptResult;
