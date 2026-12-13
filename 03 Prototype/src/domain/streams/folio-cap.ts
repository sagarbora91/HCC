// SF2B-CAP (owner 2 Dec 2026, SFQ-2) · a company folio may pay up to a fixed amount per night; the rest of the night goes to folio A (the guest).
// Pure helpers. A capped night is TWO `room` lines in one posting: the cap line (company folio, amount = cap) and the rest line (folio A, amount = rate - cap, `nightRestOf` = the cap line's id).
// Both carry the GST slab of the FULL nightly rate; tax is per line, half away from zero, and the pair's tax equals the whole night's tax to the paisa (the cap is whole rupees and slabs are whole percents).
// A rest line adds money, never a night: night counters skip it (sfIsRest), sums keep it. Server twin: BillingService.PostRoomNightAsync.
import type {Booking,Line,State} from '../types';
import {gstLineTax} from '../gst';
import {HccError} from '../errors';
import {sfIsSplit,sfRouteTarget,sfFolios,SF_PRIMARY} from './folio-split';

export const SF_CAP_NEEDS_ROOM_TEXT='A per-night cap belongs on a company folio that holds the room route. Route the room to this company folio first (or clear the cap before taking the room away).';
export const SF_CAP_AMOUNT_TEXT='The cap per night is a whole number of rupees, at least Rs 1 (before GST).';
export const SF_MOVE_CAP_PAIR_TEXT='A room night split by the company\'s per-night cap (company share + guest share) cannot be moved to another folio. Clear the cap, or use a credit note.';
export const SF_CAP_BILL_CORRECTION_TEXT='A room rate cannot be corrected on a bill whose room night is split by a per-night cap. Use a credit note.';
export const SF_CAP_TAX_MISMATCH_TEXT='The two shares of this capped night do not add up to the tax of the whole night. Nothing was posted.';
/** Whole rupees, at least Rs 1 (integer paise, a multiple of 100). */
export const sfCapAmountOk=(v:unknown):v is number=>typeof v==='number'&&Number.isSafeInteger(v)&&v>=100&&v%100===0;
/** The live company folio holding `room` that carries a cap, with the cap; undefined when the stay has none. */
export function sfNightCapFolio(b:Booking):{folio:string;cap:number}|undefined{
  if(!sfIsSplit(b))return undefined;
  const id=sfRouteTarget(b,'room'),f=sfFolios(b).find(x=>x.id===id);
  return f&&f.payer.kind==='company'&&f.capPerNight?{folio:f.id,cap:f.capPerNight}:undefined;
}
/** The cap in force on a given folio (a re-post of a night keeps the folio of the night's cap line). */
export const sfCapOn=(b:Booking,folio:string):number|undefined=>{const f=sfIsSplit(b)?sfFolios(b).find(x=>x.id===folio):undefined;return f&&f.payer.kind==='company'&&f.capPerNight?f.capPerNight:undefined;};
/** A rest line (the guest's share of a capped night): adds money but is not a night. */
export const sfIsRest=(l:Pick<Line,'nightRestOf'>):boolean=>!!l.nightRestOf;
/** A line of a capped pair: the cap line (some line names it) or the rest line. */
export const sfIsPairLine=(b:Booking,l:Line):boolean=>!!l.nightRestOf||b.lines.some(x=>x.nightRestOf===l.id);
/** The other line of a pair, or undefined (a plain night). */
export function sfPairPartner(b:Booking,l:Line):Line|undefined{
  if(l.nightRestOf)return b.lines.find(x=>x.id===l.nightRestOf);
  return b.lines.find(x=>x.nightRestOf===l.id);
}
/** The exposure a night of rate `rate` puts on the company folio holding the cap: min(rate, cap). */
export const sfCapShare=(cap:number|undefined,rate:number):number=>cap!==undefined&&rate>cap?cap:rate;
/**
 * The line(s) of one room night at `rate` on date `date`. `folio` = the folio that takes the night (the one holding `room`), `cap` its cap (undefined = none).
 * No cap or rate <= cap: exactly today's single line (without `folio`: the routing hook stamps it). Otherwise [cap line on `folio`, rest line on folio A]
 * at the same slab `bps`; throws a VALIDATION error (reason SF_CAP_TAX_MISMATCH) if the two taxes ever differ from the whole night's tax.
 */
export function sfNightLines(_s:State,args:{capId:string;restId:string;label:string;date:string;rate:number;bps:number;folio?:string;cap?:number}):Line[]{
  const {capId,restId,label,date,rate,bps,folio,cap}=args;
  if(cap===undefined||rate<=cap||!folio)return [{id:capId,label,amount:rate,date,kind:'room',taxBps:bps}];
  const rest=rate-cap;
  if(gstLineTax(cap,bps)+gstLineTax(rest,bps)!==gstLineTax(rate,bps))throw Object.assign(new HccError('VALIDATION',SF_CAP_TAX_MISMATCH_TEXT),{details:{reason:'SF_CAP_TAX_MISMATCH'}});
  return [
    {id:capId,label:`${label} · company share`,amount:cap,date,kind:'room',taxBps:bps,folio},
    {id:restId,label:`${label} · guest share`,amount:rest,date,kind:'room',taxBps:bps,folio:SF_PRIMARY,nightRestOf:capId}];
}
