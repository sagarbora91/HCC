// PAP lane 5 · the three paper-bill reports (design note 4.2, DEC-326 / 327). Adapters over the paper records (Booking.paperInvoice, s.paperX): nothing is recomputed.
//  rpt.tax.paper-register  the manual bill book as entered (the AC-04 mirror): every paper invoice dated in the range, Pending ones too, with who entered and confirmed it.
//  rpt.tax.paper-rounding  per rate slab: the paper figures against HCC's own, and the round-off line, for every paper invoice where they differ (the CA's rounding report, design 2.6).
//  rpt.admin.paper-reentry the re-entry log of each outage that touches the range (print: CC-03) and the gap list of its numbers.
// Server twins: Hcc.Reporting/Reports/Tax/PaperRegisterReport.cs, PaperRoundingReport.cs, PaperReentryReport.cs. (The design's id `rpt.ops.paper-reentry` becomes `rpt.admin.…`: the id pattern has no `ops` area.)
import type {RptColumn,RptRow} from '../types';
import {registerReport} from '../catalogue';
import {HccError} from '../../errors';
import {nights} from '../../money';
import {col,rowOf,rangeParams,userName,sumCells} from '../money/common';
import {ppOutageLog,ppGapList} from '../../streams/paper-invoice';

const MAX_DAYS=366;
const range=(p:{from?:string;to?:string})=>{if(nights(p.from!,p.to!)+1>MAX_DAYS)throw new HccError('VALIDATION','The range is longer than 366 days. Narrow the range.');};
const STATUS_OPTIONS=['all','Pending','Confirmed'];

export const PAPER_REG_COLS:RptColumn[]=[col('no','Paper invoice no','text'),col('date','Paper date','date'),col('time','Time','text'),col('party','Guest or company','text',false,{mask:'guestName'}),col('gstin','Buyer GSTIN','text'),
  col('taxable','Taxable (paper)','money',true),col('cgst','CGST (paper)','money',true),col('sgst','SGST (paper)','money',true),col('roundOff','Round-off','money',true),col('total','Total (paper)','money',true),
  col('hccTotal','Total (HCC folio)','money',true),col('status','Status','text'),col('enteredBy','Entered by','text'),col('confirmedBy','Confirmed by','text')];
export const paperRegister=registerReport({
  id:'rpt.tax.paper-register',title:'Paper invoice register (manual bill book)',area:'tax',priority:'P1',status:'built',moneyFlag:true,moneyGate:'PERM-ACC-013',viewPerms:['PERM-ACC-013'],dateClass:'D-B',
  params:[...rangeParams('D-B'),{key:'status',label:'Status',type:'enum',options:STATUS_OPTIONS,default:'all'}],columns:PAPER_REG_COLS,
  dateBasis:'Paper invoices of the manual series (HPE/2627/M) by the date written on the paper, range up to 366 days. Figures are the paper\'s own as typed; the HCC folio total is shown beside them (the paper total is HCC\'s folio total rounded to the nearest rupee: at most 0.50 apart either way). Pending invoices are listed with their status and count in no register or return until a Manager or the Owner confirms them.',
  formats:['screen','xlsx','pdf','csv'],phone:'no',
  select:(s,_uid,p)=>{
    range(p);
    const list=s.bookings.filter(b=>b.paperInvoice&&b.paperInvoice.date>=p.from!&&b.paperInvoice.date<=p.to!&&(!p.status||p.status==='all'||b.paperInvoice.status===p.status))
      .sort((a,b)=>a.paperInvoice!.no<b.paperInvoice!.no?-1:1);
    const rows:RptRow[]=list.map(b=>{const x=b.paperInvoice!,taxable=x.lines.reduce((a,l)=>a+l.taxable,0),cgst=x.lines.reduce((a,l)=>a+l.cgst,0),sgst=x.lines.reduce((a,l)=>a+l.sgst,0);
      return rowOf('row',{no:x.no,date:x.date,time:x.time||null,party:x.recipient.name,gstin:x.recipient.gstin??'',taxable,cgst,sgst,roundOff:x.roundOff,total:x.total,hccTotal:x.hcc.total,status:x.status,enteredBy:userName(s,x.enteredBy),confirmedBy:userName(s,x.confirmedBy)});});
    rows.push(rowOf('total',{no:'Total',taxable:sumCells(rows,'taxable'),cgst:sumCells(rows,'cgst'),sgst:sumCells(rows,'sgst'),roundOff:sumCells(rows,'roundOff'),total:sumCells(rows,'total'),hccTotal:sumCells(rows,'hccTotal')}));
    return {params:p,columns:PAPER_REG_COLS,rows};
  },
});

export const PAPER_ROUND_COLS:RptColumn[]=[col('no','Paper invoice no','text'),col('date','Paper date','date'),col('rate','GST rate','pct'),col('paperTaxable','Taxable (paper)','money',true),col('hccTaxable','Taxable (HCC)','money',true),
  col('diffTaxable','Taxable difference','money',true),col('diffCgst','CGST difference','money',true),col('diffSgst','SGST difference','money',true),col('roundOff','Round-off line','money',true),col('reason','Reason written','text'),col('status','Status','text')];
export const paperRounding=registerReport({
  id:'rpt.tax.paper-rounding',title:'Paper invoice rounding report',area:'tax',priority:'P1',status:'built',moneyFlag:true,moneyGate:'PERM-ACC-013',viewPerms:['PERM-ACC-013'],dateClass:'D-B',
  params:[...rangeParams('D-B'),{key:'status',label:'Status',type:'enum',options:STATUS_OPTIONS,default:'all'}],columns:PAPER_ROUND_COLS,
  dateBasis:'One row per rate slab of each paper invoice dated in the range where the paper figures differ from HCC\'s own (per-line GST, half away from zero) or the paper carries a round-off line; difference = paper minus HCC. The paper total is HCC\'s folio total rounded to the nearest rupee (at most 0.50 apart either way); a rate slab whose taxable value, CGST or SGST differs from HCC\'s by more than 5 paise needs a written reason and is confirmed by the Owner only.',
  formats:['screen','xlsx','pdf','csv'],phone:'no',
  select:(s,_uid,p)=>{
    range(p);
    const rows:RptRow[]=[];
    for(const b of s.bookings.filter(b=>b.paperInvoice&&b.paperInvoice.date>=p.from!&&b.paperInvoice.date<=p.to!&&(!p.status||p.status==='all'||b.paperInvoice.status===p.status)).sort((a,b)=>a.paperInvoice!.no<b.paperInvoice!.no?-1:1)){
      const x=b.paperInvoice!,diff=x.variance.some(v=>v.taxable||v.cgst||v.sgst);
      if(!diff&&!x.roundOff)continue;
      const slabs=x.variance.length?x.variance:[{bps:0,taxable:0,cgst:0,sgst:0}];
      slabs.forEach((v,i)=>{const h=x.hcc.slabs.find(z=>z.bps===v.bps);
        rows.push(rowOf('row',{no:x.no,date:x.date,rate:v.bps/100,paperTaxable:(h?.taxable??0)+v.taxable,hccTaxable:h?.taxable??0,diffTaxable:v.taxable,diffCgst:v.cgst,diffSgst:v.sgst,roundOff:i===0?x.roundOff:0,reason:i===0?(x.varianceReason??null):null,status:x.status}));});
    }
    rows.push(rowOf('total',{no:'Total',diffTaxable:sumCells(rows,'diffTaxable'),diffCgst:sumCells(rows,'diffCgst'),diffSgst:sumCells(rows,'diffSgst'),roundOff:sumCells(rows,'roundOff')}));
    return {params:p,columns:PAPER_ROUND_COLS,rows};
  },
});

export const PAPER_REENTRY_COLS:RptColumn[]=[col('outage','Outage (CC-01)','text'),col('type','Document','text'),col('no','Number','text'),col('date','Paper date','date'),col('who','Guest / room / note','text',false,{mask:'guestName'}),col('amount','Amount','money',true),col('status','Status','text')];
export const paperReentry=registerReport({
  id:'rpt.admin.paper-reentry',title:'Paper re-entry log (CC-03) and number gaps',area:'admin',priority:'P1',status:'built',moneyFlag:true,moneyGate:'PERM-ACC-013',viewPerms:['PERM-ACC-013'],dateClass:'D-B',
  params:rangeParams('D-B'),columns:PAPER_REENTRY_COLS,
  dateBasis:'Every outage (CC-01) whose days touch the range, with the paper invoices, receipts and cancelled numbers it owns (a day two outages share belongs to the outage open when the paper was entered) and the numbers between its first and last that are neither entered nor cancelled (the gap list). This is the CC-03 re-entry log.',
  formats:['screen','xlsx','pdf'],phone:'no',
  select:(s,_uid,p)=>{
    range(p);
    const rows:RptRow[]=[];
    for(const o of [...(s.paperX?.outages??[])].sort((a,b)=>a.serial-b.serial)){
      if(o.startDate>p.to!||(o.restoredDate??o.startDate)<p.from!&&o.status!=='Open')continue;
      const label=`CC-01 Sr. ${o.serial} · ${o.status}`;
      const log=ppOutageLog(s,o);
      rows.push(rowOf('row',{outage:label,type:'Outage',no:o.firstInvoiceNo??null,date:o.startDate,who:o.cause,amount:null,status:o.status}));
      for(const r of log.rows)rows.push(rowOf('row',{outage:label,type:r.type==='invoice'?'Invoice':r.type==='receipt'?'Receipt':r.type==='shift'?'Shift':'Cancelled number', // F4-6: the paper shift sheets (FO-10) are listed as on the page and on the server (number PSH-n)
        no:r.no,date:r.date||null,who:r.who,amount:r.type==='cancelled'?null:r.amount,status:r.status}));
      for(const g of ppGapList(s,o))rows.push(rowOf('row',{outage:label,type:'Gap',no:g,date:null,who:'neither entered nor marked cancelled',amount:null,status:'Open item'}));
    }
    return {params:p,columns:PAPER_REENTRY_COLS,rows};
  },
});
