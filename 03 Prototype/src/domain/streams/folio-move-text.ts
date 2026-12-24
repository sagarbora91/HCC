// FIX9 (D31-7 / D31-4): the ONE place that words a move of a charge to another folio, for the Approvals page, the folio's own request list and the Move dialog.
// A free (complimentary) night moved to a company folio carries a choice: "Keep the night free" (the amount shown is the VALUE NOT CHARGED) or "Charge the company" (what each folio gets, GST at the slab of the
// full night; with a per-night cap the company gets the cap and folio A the rest). The figures come from the functions that post them (sfCapOn / sfCapShare, gstForRoomNight / gstLineTax): no new arithmetic.
import type {Approval,Booking,Line,State} from '../types';
import {money} from '../money';
import {gstForRoomNight,gstLineTax} from '../gst';
import {sfCapOn,sfCapShare} from './folio-cap';
import {SF_PRIMARY} from './folio-split';

export type SfChargeSplit={rate:number;bps:number;company:{net:number;tax:number};guest?:{net:number;tax:number}};
/** What "Charge the company" posts for the free night `l` moved to folio `toFolio`: the company folio's share (the cap, else the whole memo value) and, with a cap below it, the rest on folio A, both at the slab of the FULL night. */
export function sfCompChargeSplit(s:State,b:Booking,l:Pick<Line,'date'|'memo'>,toFolio:string):SfChargeSplit{
  const rate=l.memo??0,bps=gstForRoomNight(s,l.date,rate).bps;
  const part=sfCapShare(sfCapOn(b,toFolio),rate),rest=rate-part;
  return {rate,bps,company:{net:part,tax:gstLineTax(part,bps)},...(rest>0?{guest:{net:rest,tax:gstLineTax(rest,bps)}}:{})};
}
const slabText=(bps:number)=>`${bps/100} %`;
/** "₹1,500 + GST ₹75 on folio B, ₹1,000 + GST ₹50 on folio A (GST at the 5 % slab of the full night)". */
export function sfCompChargeWords(p:SfChargeSplit,toFolio:string):string{
  const one=(x:{net:number;tax:number},f:string)=>`${money(x.net)} + GST ${money(x.tax)} on folio ${f}`;
  return `${one(p.company,toFolio)}${p.guest?`, ${one(p.guest,SF_PRIMARY)}`:''} (GST at the ${slabText(p.bps)} slab of the full night)`;
}
/** The words of the free-night choice: what each choice means in money. `kept` = Keep the night free. */
export const sfKeepFreeWords=(memo:number)=>`value not charged ${money(memo)}`;

export type SfMoveRequestText={name:string;where:string;choice?:string;amount:string};
/** The request of a charge move in plain words (undefined for any other approval kind). Works on an approval of the mock and one that comes from the server (target = the line, meta.toFolio / meta.compChoice), also AFTER the
 *  move was executed (the free line is then reversed): the choice is decided by `meta.compChoice` and by the memo of the line (which a reversed line keeps), never by whether the line is still live. An executed
 *  "charge" is worded from what was really posted (the lines that name the original, so a cap that changed later does not change the words); a pending or rejected one from the cap in force now. With no booking or
 *  line loaded the choice is still shown, from the approval's own amount (a free night's approval carries its memo value). */
export function sfMoveRequestText(s:State,a:Pick<Approval,'booking'|'target'|'amount'|'meta'|'kind'>):SfMoveRequestText|undefined{
  if(a.kind!=='line-move')return undefined;
  const meta=(a.meta??{}) as Record<string,unknown>,to=meta.toFolio?String(meta.toFolio):'',from=meta.folio?String(meta.folio):'',choice=String(meta.compChoice??'');
  const b=s.bookings.find(x=>x.id===a.booking),l=b?.lines.find(x=>x.id===a.target);
  const name=to?`Move a charge to folio ${to}`:'Move a charge to another folio';
  // FIX10: the charge and the discount lines that move with it: the amount shown is the NET, and the discount is named. With a line not loaded the approval's own (net) amount is shown.
  const also=(Array.isArray(meta.alsoMove)?(meta.alsoMove as unknown[]).map(String):[]).map(id=>b?.lines.find(x=>x.id===id)),discounts=also.filter(x=>!!x&&x.kind==='discount'&&x.amount<0) as NonNullable<typeof l>[];
  const known=!!l&&also.every(x=>!!x),net=known?money(Math.abs(also.reduce((n,x)=>n+x!.amount,l!.amount))):money(a.amount);
  const less=discounts.length?` ${money(l?.amount??0)}, less ${discounts.map(d=>`${d.label} ${money(-d.amount)}`).join(', less ')}`:'';
  const where=l?`${l.label}${less}${from?` · from folio ${from}`:''}${to?` to folio ${to}`:''}`:from?`from folio ${from}`:'';
  const freeNight=!!choice||(!!l&&l.amount===0&&l.memo!==undefined&&!l.nightRestOf); // a Rs 0 line with a memo is a complimentary night, live or reversed
  if(!freeNight)return {name,where,amount:net};
  const memo=l?.memo??a.amount;
  if(choice==='charge'&&to){
    let p:SfChargeSplit|undefined;
    const posted=l&&b?b.lines.find(x=>x.movedFrom===l.id&&!x.reversalOf):undefined;
    if(posted&&b){ // executed: what was really posted (company line, and the guest's rest line when a cap cut the night)
      const rest=b.lines.find(x=>x.nightRestOf===posted.id&&!x.reversalOf);
      p={rate:posted.amount+(rest?.amount??0),bps:posted.taxBps,company:{net:posted.amount,tax:gstLineTax(posted.amount,posted.taxBps)},...(rest?{guest:{net:rest.amount,tax:gstLineTax(rest.amount,rest.taxBps)}}:{})};
    }else if(b&&l)p=sfCompChargeSplit(s,b,l,to);
    if(p)return {name,where,choice:`Charge the company · ${sfCompChargeWords(p,to)}`,amount:`charged ${money(p.company.net)} + GST to folio ${to}`};
    return {name,where,choice:`Charge the company · ${money(memo)} + GST on folio ${to}`,amount:`charged ${money(memo)} + GST to folio ${to}`};
  }
  if(choice==='free')return {name,where,choice:`Keep the night free · ${sfKeepFreeWords(memo)}`,amount:sfKeepFreeWords(memo)};
  return {name,where,choice:`The night stays free · ${sfKeepFreeWords(memo)}`,amount:sfKeepFreeWords(memo)};
}
