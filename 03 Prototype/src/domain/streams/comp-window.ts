// FIX9 D32-1: the ONE calculation of "from which night, which nights" of a complimentary change (Make complimentary / Stop complimentary). The command (handlers/comp-stay.ts csCheck), its approval and the dialog's
// note all call it, so the number the box shows before saving is the number the folio note shows after the approval. Kept apart from comp-stay.ts because it needs stay-rate.ts, which imports comp-stay.ts.
import type {Booking,State} from '../types';
import {addDays} from '../money';
import {strEffectiveFrom,strNightClosed,type STRScope} from './stay-rate';
import {csNightOn,isCompNight} from './comp-stay';

/** The nights a change applies to: a stay that has not arrived starts at its arrival whatever the scope says; an in-house stay starts at the scope's date; nights on a closed day never count. */
export function csWindow(s:State,b:Booking,scope:STRScope):{from:string;nights:string[]}{
  const inHouse=b.status==='In house';
  const from=inHouse?strEffectiveFrom(s,b,scope):b.arrival;
  const nights:string[]=[];
  for(let d=from>b.arrival?from:b.arrival;d<b.departure;d=addDays(d,1))if(!(inHouse&&strNightClosed(s,d)))nights.push(d);
  return {from:nights[0]??from,nights};
}
/** Making a stay complimentary: every night of the window turns free (posted ones are re-posted at Rs 0, the others post at Rs 0): its value not charged is the agreed rate a night. */
export function csSetPlanOf(s:State,b:Booking,scope:STRScope):{from:string;nights:string[];memo:number}{
  const w=csWindow(s,b,scope);return {...w,memo:b.rate*w.nights.length};
}
/** Stopping a complimentary stay: the nights of the window that are free now (a posted Rs 0 night, or a night the record still covers that has no charged line) are charged again at the agreed rate. */
export function csRevokePlanOf(s:State,b:Booking,scope:STRScope):{from:string;nights:string[];value:number}{
  const w=csWindow(s,b,scope);
  const nights=w.nights.filter(d=>{
    const live=b.lines.filter(l=>l.kind==='room'&&l.date===d&&!l.reversalOf&&!l.nightRestOf&&!b.lines.some(r=>r.reversalOf===l.id));
    if(live.some(l=>isCompNight(b,l)))return true;
    if(live.some(l=>l.amount>0))return false;
    return csNightOn(b,d);
  });
  return {from:w.from,nights,value:b.rate*nights.length};
}
