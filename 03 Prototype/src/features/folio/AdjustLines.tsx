// SF2B-MEALS20 · line pickers of the discount and credit-note dialogs (owner 2 Dec 2026, SFQ-20). Shown only when the folio needs them: a folio with no room night whose lines carry
// several GST rates (gstAdjustmentMixed). Each line takes its own GST rate; the dialogs are shared by desktop and phone (the phone opens the same modals).
import React from 'react';
import {money} from '../../domain/money';
import {gstAdjustableLine,gstLineRemaining,gstPct} from '../../domain/gst';
import type {Booking,Line} from '../../domain/types';

/** The charges of folio view `v` a discount or credit note may name, each with what is left of it (net) — lines with nothing left are not offered. */
export function adjustLineOptions(v:Booking):{line:Line;left:number}[]{
  return v.lines.filter(l=>!!gstAdjustableLine(v,l.id)).map(line=>({line,left:gstLineRemaining(v,line).net})).filter(o=>o.left>0);
}
const optionText=(o:{line:Line;left:number})=>`${o.line.label} · ${gstPct(o.line.taxBps)} · ${money(o.left)} left`;
/** Discount dialog: one required choice of the charge the discount reduces (field name `line`). */
export function DiscountLinePicker({v,value,onChange}:{v:Booking;value?:string;onChange?:(id:string)=>void}){
  const opts=adjustLineOptions(v);
  return <label>Line to reduce<select name="line" required {...(onChange?{value:value??'',onChange:(e:React.ChangeEvent<HTMLSelectElement>)=>onChange(e.target.value)}:{defaultValue:''})}><option value="" disabled>Choose the charge</option>{opts.map(o=><option key={o.line.id} value={o.line.id}>{optionText(o)}</option>)}</select>
    <small className="footnote">This folio has no room night and its lines carry different GST rates: the discount takes the GST rate of the line you pick.</small></label>;
}
/** Credit-note dialog: an amount before GST for each charge to credit (fields `cl:<line id>`); the credit note posts one line per charge, at that charge's own rate. */
export function CreditLinePicker({v}:{v:Booking}){
  const opts=adjustLineOptions(v);
  return <fieldset className="folio-cn-lines"><legend>Lines to credit (amount before GST)</legend>
    {opts.map(o=><label key={o.line.id}>{optionText(o)}<input name={'cl:'+o.line.id} type="number" min="0" step="0.01" placeholder="0.00" aria-label={'Credit for '+o.line.label}/></label>)}
    <small className="footnote">Each credited line takes its own GST rate (CGST + SGST, half away from zero per line).</small></fieldset>;
}
/** The named lines of a credit-note form: [{lineId, amount in paise}] for every line with an amount above zero. */
export function creditLinesOf(f:FormData,v:Booking):{lineId:string;amount:number}[]{
  return adjustLineOptions(v).map(o=>({lineId:o.line.id,amount:Math.round(Number(f.get('cl:'+o.line.id)||0)*100)})).filter(x=>x.amount>0);
}
