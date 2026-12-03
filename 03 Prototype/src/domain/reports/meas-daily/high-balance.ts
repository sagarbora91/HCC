// F12-RPT-DAILY · rpt.money.high-balance (catalogue 1.5, meas.daily.high-balance; core once credit is on). In-house stays with a balance.
// Exception: a company-account stay whose balance is above deposit + credit limit; a stay without a company account above the threshold
// (meas.target.highBalance, default Rs 5,000: exactly the threshold is not red); any balance on a stay older than 2 nights. Server twin: HighBalanceReport.cs.
import type {State,Booking} from '../../types';
import type {RptColumn,RptRow} from '../types';
import {registerReport} from '../catalogue';
import {registerMeasReport,measTarget} from '../../streams/measure';
import {totals} from '../../selectors';
import {grpSlice} from '../../streams/groups';
import {nights} from '../../money';
import {guestNameOf} from '../guests/shared';
import {T,I,M,EXC,rupeesText} from './shared';
import {sfCompanyFolios,sfFolios,sfView} from '../../streams/folio-split';

export const HIGH_BALANCE_COLS:RptColumn[]=[T('room','Room'),T('guest','Guest','guestName'),T('company','Company'),I('daysInHouse','Days in house'),M('balance','Balance'),M('deposit','Deposit'),M('limit','Limit'),M('overBy','Over by'),EXC()];
export const HIGH_BALANCE_KEY='meas.daily.high-balance';
export const HIGH_BALANCE_DAYS=2;
export const highBalanceThreshold=(s:State,rupees?:string)=>{
  const n=Number(String(rupees??'').replace(/[,\s]/g,''));
  return rupees!==undefined&&rupees!==''&&Number.isFinite(n)&&n>=0?Math.round(n*100):(measTarget(s,'meas.target.highBalance')??500000);
};
/** Credit limit of the stay's company account (0 when none). */
export const companyLimit=(s:State,b:Booking)=>b.company?.account?(grpSlice(s).companies.find(c=>c.id===b.company!.account)?.creditLimit??0):0;

export function highBalanceRows(s:State,threshold:number):RptRow[]{
  return s.bookings.filter(b=>b.status==='In house').map(b=>({b,t:totals(b)})).filter(x=>x.t.balance>0).sort((a,c)=>a.b.room.localeCompare(c.b.room)||a.b.id.localeCompare(c.b.id)).map(({b,t})=>{
    const days=Math.max(0,nights(b.arrival,s.date)),limit=companyLimit(s,b),hasCo=!!b.company?.account;
    // F8-INT · R6 (SF-CONTRACT §8): a split stay with a company folio tests that folio's balance against the company limit (plus that folio's own deposit, SF2B
    // SFQ-12) and the other folios' balance against the threshold; red if either is over. One row per stay, no column change.
    // SF2B-TWOCO (SFQ-14): each company folio is tested against its OWN company's limit plus its own deposit; the stay is still one row (company names joined, Limit blank with
    // two or more companies (their limits are never added; each over-limit folio's own figures are in the exception text), Over by = the largest overage), and its folio balances are never added to one another across payers.
    const cfs=sfCompanyFolios(b);
    if(cfs.length){
      const parts=cfs.map(cf=>{const co=grpSlice(s).companies.find(c=>c.id===cf.payer.ref),tt=totals(sfView(b,cf.id)),cl=co?.creditLimit??0;
        return {cf,name:co?.name??cf.payer.name,limit:cl,bal:tt.balance,allowed:cl+tt.deposit};}); // SF2B-MOVE (SFQ-12): a deposit sits on the folio of whoever paid it, so the company folio's own deposit is allowed on top of the limit (as on a single stay)
      const guestBal=sfFolios(b).filter(f=>f.payer.kind!=='company'&&!f.removedAt).reduce((a,f)=>a+totals(sfView(b,f.id)).balance,0);
      const why:string[]=[];
      for(const p of parts)if(p.bal>p.allowed)why.push(parts.length>1?`folio ${p.cf.id} ${p.name}: balance ${rupeesText(p.bal)}, limit ${rupeesText(p.limit)}, over by ${rupeesText(p.bal-p.allowed)}`:'Company folio above its credit limit');
      if(guestBal>threshold)why.push(`Guest folio balance above ${rupeesText(threshold)} rupees`);
      if(days>HIGH_BALANCE_DAYS)why.push('Balance older than 2 nights');
      return {kind:'row' as const,cells:{room:b.room,guest:guestNameOf(s,b),company:parts.map(p=>p.name).join(', '),daysInHouse:days,balance:t.balance,deposit:t.deposit,limit:parts.length>1?null:parts[0].limit,overBy:Math.max(0,guestBal-threshold,...parts.map(p=>p.bal-p.allowed)),exception:why.join('; ')}};
    }
    const allowed=hasCo?t.deposit+limit:threshold;
    const reasons:string[]=[];
    if(hasCo&&t.balance>t.deposit+limit)reasons.push('Balance above deposit plus credit limit');
    if(!hasCo&&t.balance>threshold)reasons.push(`Walk-in balance above ${rupeesText(threshold)} rupees`); // F12-MEAS2-A · L3: paise kept
    if(days>HIGH_BALANCE_DAYS)reasons.push('Balance older than 2 nights');
    return {kind:'row' as const,cells:{room:b.room,guest:guestNameOf(s,b),company:b.company?.name??'',daysInHouse:days,balance:t.balance,deposit:t.deposit,limit,overBy:Math.max(0,t.balance-allowed),exception:reasons.join('; ')}};
  });
}
registerMeasReport('rpt.money.high-balance',HIGH_BALANCE_KEY);
export const highBalance=registerReport({
  id:'rpt.money.high-balance',title:'High-balance and credit-limit',area:'money',priority:'P1',status:'MEAS',
  moneyFlag:true,moneyGate:'PERM-RPT-002',viewPerms:['PERM-RPT-002'],dateClass:'D-NOW',
  params:[{key:'threshold',label:'Threshold in rupees (default meas.target.highBalance)',type:'text'}],
  columns:HIGH_BALANCE_COLS,
  dateBasis:'In-house stays with an unpaid balance now (GST included). Days in house = nights since arrival. Over by = balance above deposit plus credit limit (company account) or above the threshold (no company). Exception: over the limit or threshold, or a balance older than 2 nights.',
  formats:['screen','xlsx','pdf'],phone:'yes',
  select:(s,_uid,p)=>({params:p,columns:HIGH_BALANCE_COLS,rows:highBalanceRows(s,highBalanceThreshold(s,p.threshold===undefined?undefined:String(p.threshold)))}),
});
