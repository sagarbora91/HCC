// FIX9 (D31-7 / D31-4): the ONE place that words a move of a charge to another folio, for the Approvals page, the folio's own request list and the Move dialog.
// A free (complimentary) night moved to a company folio carries a choice: "Keep the night free" (the amount shown is the VALUE NOT CHARGED) or "Charge the company" (what each folio gets, GST at the slab of the
// full night; with a per-night cap the company gets the cap and folio A the rest). The figures come from the functions that post them (sfCapOn / sfCapShare, gstForRoomNight / gstLineTax): no new arithmetic.
import type {Approval,Booking,Line,State} from '../types';
import {money} from '../money';
import {gstForRoomNight,gstLineTax} from '../gst';
import {isCompNight} from './comp-stay';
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
/** The request of a charge move in plain words (undefined for any other approval kind). Works on an approval of the mock and one that comes from the server (target = the line, meta.toFolio / meta.compChoice). */
export function sfMoveRequestText(s:State,a:Pick<Approval,'booking'|'target'|'amount'|'meta'|'kind'>):SfMoveRequestText|undefined{
  if(a.kind!=='line-move')return undefined;
  const meta=(a.meta??{}) as Record<string,unknown>,to=meta.toFolio?String(meta.toFolio):'',from=meta.folio?String(meta.folio):'';
  const b=s.bookings.find(x=>x.id===a.booking),l=b?.lines.find(x=>x.id===a.target);
  const name=to?`Move a charge to folio ${to}`:'Move a charge to another folio';
  if(!b||!l)return {name,where:from?`from folio ${from}`:'',amount:money(a.amount)};
  const where=`${l.label}${from?` · from folio ${from}`:''}${to?` to folio ${to}`:''}`;
  if(isCompNight(b,l)){
    const memo=l.memo??a.amount,choice=String(meta.compChoice??'');
    if(choice==='charge'&&to){const p=sfCompChargeSplit(s,b,l,to);return {name,where,choice:`Charge the company · ${sfCompChargeWords(p,to)}`,amount:`charged ${money(p.company.net)} + GST to folio ${to}`};}
    if(choice==='free')return {name,where,choice:`Keep the night free · ${sfKeepFreeWords(memo)}`,amount:sfKeepFreeWords(memo)};
    return {name,where,choice:`The night stays free · ${sfKeepFreeWords(memo)}`,amount:sfKeepFreeWords(memo)};
  }
  return {name,where,amount:money(a.amount)};
}
