// SF3-B1 · rpt.money.payment-corrections (catalogue C7.WrongPaymentEntry): every approved correction of a receipt's payment type, newest first by the day it was
// corrected. Adapter over Booking.methodChanges (append-only): no figure of its own. Date corrected = the business date of the approval (the books date); Receipt date =
// the day the receipt was entered. Amount = the receipt's amount (a correction never changes an amount). Money report: PERM-RPT-002 (Owner, Manager, Accountant).
import type {RptColumn,RptRow} from '../types';
import {registerReport} from '../catalogue';
import {pcAll} from '../../streams/payment-correction';
import {bookingRef} from '../../bookingRef';
import {col,rowOf,rangeParams,userName} from '../money/common';
import {cap92,stamp} from './shared';

const G='PERM-RPT-002';
export const PC_COLS:RptColumn[]=[col('date','Date corrected','date'),col('receiptDate','Receipt date','date'),col('stay','Stay / folio','text'),col('guest','Guest','text',false,{mask:'guestName'}),
  col('from','Entered as','text'),col('to','Corrected to','text'),col('amount','Amount','money',true),col('reason','Reason','text'),col('by','Requested by','text'),col('approvedBy','Approved by','text'),
  col('approvedAt','Approved at','text')];
export const paymentCorrections=registerReport({
  id:'rpt.money.payment-corrections',title:'Payment type corrections',area:'money',priority:'P2',status:'built',moneyFlag:true,moneyGate:G,viewPerms:[G],dateClass:'D-B',
  params:rangeParams('D-B'),columns:PC_COLS,
  dateBasis:'Corrections by the business date they were approved (the books date); the original day’s closing record is never edited. Entered as = the payment type before this correction, Corrected to = after it. The receipt row itself is kept as entered.',
  formats:['screen','xlsx','pdf'],phone:'no',
  select:(s,_u,p)=>{
    cap92(p);
    const list=pcAll(s).filter(x=>x.c.date>=p.from!&&x.c.date<=p.to!).sort((a,b)=>a.c.date<b.c.date?1:a.c.date>b.c.date?-1:a.c.id<b.c.id?1:-1);
    const rows:RptRow[]=list.map(({b,c})=>rowOf('row',{date:c.date,receiptDate:c.receiptDate,stay:bookingRef(b)+(c.folio?' · folio '+c.folio:''),guest:b.guest,from:c.from,to:c.to,amount:c.amount,
      reason:c.reason,by:userName(s,c.requestedBy),approvedBy:userName(s,c.approvedBy),approvedAt:stamp(c.approvedAt)}));
    if(rows.length)rows.push(rowOf('total',{date:'Total',receiptDate:null,stay:null,guest:null,from:null,to:null,amount:list.reduce((a,x)=>a+x.c.amount,0),reason:null,by:null,approvedBy:null,approvedAt:null}));
    return {params:p,columns:PC_COLS,rows};
  },
});
