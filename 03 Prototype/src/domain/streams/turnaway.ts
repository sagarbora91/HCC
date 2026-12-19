// F12 MEAS · cap-desk rules (MEAS-CONTRACT §2): turn-away log, walked guests, allowance reasons, booking extras (upgrade, late check-out),
// customer preferences + blacklist. Pure helpers; the commands are in services/mock/handlers/meas-desk.ts. Money = integer paise.
// Every command first checks the switch (measOn, plus a direct read of the stored switch value so the rule holds before meas-settings lands).
import type {State,Booking} from '../types';
import type {MeasState,MeasTurnaway,MeasWalked,MeasAllowanceReason,MeasBookingExtra,MeasPreference,TurnawayReason} from './measure-types';
import {measOn} from './measure';
import {customerIndex} from './customers';
import {MEAS_ALLOWANCE_DEFAULTS} from '../../fixtures/ext/meas-desk';
import {nights,addDays} from '../money';
import {gstForRoomNight} from '../gst';
import {catPlanNightLine} from './catalogue';
import {csNightOn} from './comp-stay'; // SF3-C1

/** Switch keys of the desk captures (contract §1.2). */
export const MD_KEY={turnaway:'meas.daily.regrets',walked:'meas.rev.overbooking',allowance:'meas.daily.adjustments',extra:'meas.guest.upsell',preference:'meas.guest.preferences'} as const;
export const MD_ERR_OFF='MEAS_OFF';

export const TURNAWAY_REASONS:{id:TurnawayReason;label:string}[]=[
  {id:'full',label:'No room free'},{id:'price',label:'Price too high'},{id:'dates',label:'Dates did not suit'},
  {id:'room-type',label:'Room type not available'},{id:'policy',label:'Policy (ID, payment, group)'},{id:'other',label:'Other'}];
export const TURNAWAY_CHANNELS=['Walk-in','Phone','WhatsApp','Email','OTA','Corporate'] as const;

/** Folio items for the upsell captures (M-1). SF3-B2: the items carry NO amount any more (the owner has not given the fees, MEAS answer 10, decision D-2): the user types the
 *  amount at posting, or the Master configuration default below prefills it. GST is the room slab of the stay's night (mdUpsellSlab), never the 18 % "other services" rate. */
export const MD_ITEMS={
  UPG:{code:'UPG',label:'Room upgrade'},
  LCO1:{code:'LCO1',label:'Late check-out (after 14:00)',afterHhmm:'14:00'},
  LCO2:{code:'LCO2',label:'Late check-out (after 18:00)',afterHhmm:'18:00'},
} as const;
export type MdItemCode=keyof typeof MD_ITEMS;

// ───────────────────────────── SF3-B2 · paid upgrade and late check-out at the room's GST slab ─────────────────────────────
/** Master configuration › Front desk (Owner only, DEC-058): the default fee of a paid upgrade / a late check-out, in paise BEFORE GST. EMPTY in every seed (owner has not decided; D-2). Server twin: MeasUpsellRules. */
export const MD_FEE_KEY={UPG:'upg.fee.default',LCO:'lco.fee.default'} as const;
export const mdFeeKeyOf=(item:MdItemCode)=>item==='UPG'?MD_FEE_KEY.UPG:MD_FEE_KEY.LCO;
/** The stored default fee of an item, or undefined while the master is empty (never 0). */
export function mdFeeDefault(s:State,item:MdItemCode):number|undefined{
  const v=s.configX?.values?.[mdFeeKeyOf(item)];
  return typeof v==='number'&&Number.isSafeInteger(v)&&v>0?v:undefined;
}
export const MD_NO_FEE_UPG='Enter the upgrade charge in paise. No default fee is set in Master configuration › Front desk, so the amount must be typed.';
export const MD_NO_FEE_LCO='Enter the late check-out charge in paise. No default fee is set in Master configuration › Front desk, so the amount must be typed.';
export const MD_LCO_PAID_MSG='This stay already has a paid late check-out charge. A half-day charge would bill the same lateness twice.';
export const MD_LCO_HALF_DAY_MSG='This stay already has the late check-out half-day charge. A second late check-out charge would bill the same lateness twice.';
export const mdSettingDefs=[
  {key:MD_FEE_KEY.UPG,label:'Paid upgrade fee (default)',type:'money' as const,money:true,min:1,max:10000000,unit:'₹ before GST',effective:'immediate' as const,
    help:'Leave empty until the owner decides. When empty the desk types the amount at posting; when set it is offered as the amount. The GST is the room slab of the stay (5 % up to ₹7,500 a night, 18 % above), never 18 %.',
    affects:'The amount offered on the Upgrade / late check-out form; lines already posted are unchanged.'},
  {key:MD_FEE_KEY.LCO,label:'Late check-out fee (default)',type:'money' as const,money:true,min:1,max:10000000,unit:'₹ before GST',effective:'immediate' as const,
    help:'Leave empty until the owner decides. When empty the desk types the amount at posting; when set it is offered as the amount. The GST is the room slab of the stay, never 18 %.',
    affects:'The amount offered on the Upgrade / late check-out form; lines already posted are unchanged.'},
];
/** The night a paid charge belongs to. Late check-out: the last night of the stay as it stands (departure − 1, never before arrival). The early-departure command already moves the departure to the business date, so after it that IS the night departed;
 *  the desk may also agree a late check-out days ahead, so the business date must not pick the night.
 *  Upgrade: the current business night, clamped into the stay (a booking not yet arrived: its first night). Server twin: MeasUpsellRules.Night. */
export function mdUpsellNight(s:State,b:Pick<Booking,'arrival'|'departure'>,item:MdItemCode):string{
  const last=addDays(b.departure,-1),lastNight=last<b.arrival?b.arrival:last;
  if(item!=='UPG')return lastNight;
  const d=s.date<b.arrival?b.arrival:s.date;return d>lastNight?lastNight:d;
}
/** The slab the NIGHT ITSELF was taxed at: its live room line(s) (a capped pair carries the full-night slab on both lines, a bundled meal plan the composite slab, a re-posted night its new slab); the tariff is their sum.
 *  A night not posted yet is priced as posting would: the stay's rate plus the bundled plan add-on, through the dated room rule. Server twin: MeasUpsellRules.NightSlab + BillingService.PostUpsellChargeAsync. */
export function mdNightSlab(s:State,b:Booking,night:string):{tariff:number;bps:number}{
  const live=b.lines.filter(l=>l.kind==='room'&&l.date===night&&!l.reversalOf&&!l.planCode&&!b.lines.some(r=>r.reversalOf===l.id));
  // SF3-C1 (DEC-266, owner default 3): a complimentary night (Rs 0, 0 %, a memo) is charged on at the slab of the night's AGREED rate (its memo), never at the free line's 0 %. Server twin: ComplimentaryNightPosting.MemoOfNightAsync.
  if(live.length&&live.every(l=>l.amount===0&&l.memo!==undefined)){const tariff=live.reduce((a,l)=>a+(l.memo??0),0);return {tariff,bps:gstForRoomNight(s,night,tariff).bps};}
  if(live.length)return {tariff:live.reduce((a,l)=>a+l.amount,0),bps:[...live].sort((x,y)=>y.amount-x.amount)[0].taxBps};
  const plan=catPlanNightLine(s,b,night),tariff=b.rate+(plan?.planBundled&&!csNightOn(b,night)?plan.amount:0); // SF3-C1: a free night's plan is a stand-alone food line, no bundled add-on
  return {tariff,bps:gstForRoomNight(s,night,tariff).bps};
}
/** GST slab of the charge: the night's own slab (mdNightSlab, DEC-069). */
export function mdUpsellSlab(s:State,b:Booking,item:MdItemCode):{night:string;tariff:number;bps:number}{
  const night=mdUpsellNight(s,b,item);return {night,...mdNightSlab(s,b,night)};
}

export const mdSlice=(s:State):MeasState=>s.measX??{};
/** True when the capture may run: measOn AND the stored switch value (if any) is not false. */
export function mdOn(s:State,key:string):boolean{
  if(!measOn(s,key))return false;
  const v=s.configX?.values?.[key];
  return v!==false;
}
export const mdAllowanceReasons=(s:State):MeasAllowanceReason[]=>mdSlice(s).allowanceReasons??MEAS_ALLOWANCE_DEFAULTS;
export const mdTurnaways=(s:State):MeasTurnaway[]=>mdSlice(s).turnaway??[];
export const mdWalked=(s:State):MeasWalked[]=>mdSlice(s).walked??[];
export const mdExtra=(s:State,bookingId:string):MeasBookingExtra|undefined=>mdSlice(s).bookingExtra?.[bookingId];
export const mdPreference=(s:State,customerKey:string):MeasPreference|undefined=>mdSlice(s).preference?.[customerKey];
/** Lead time of a turn-away in days (arrival minus the business date, never negative). */
export const mdLeadDays=(date:string,arrival:string)=>Math.max(0,nights(date,arrival));
/** The booked room type of a booking (kept when the assigned type differs), else the assigned room's current type. */
export function mdBookedType(s:State,b:Booking):string|undefined{return mdExtra(s,b.id)?.bookedType??s.rooms.find(r=>r.id===b.room)?.type;}
/** Assigned type differs from the booked one: an upgrade (paid or free) or a downgrade the report must see. */
export function mdTypeDiffers(s:State,b:Booking):boolean{
  const booked=mdExtra(s,b.id)?.bookedType,now=s.rooms.find(r=>r.id===b.room)?.type;return !!booked&&!!now&&booked!==now;
}
/** Late check-out item for a clock time ("HH:mm"): LCO2 at or after 18:00, LCO1 at or after 14:00, otherwise none. */
export function mdLateCheckoutItem(hhmm:string):'LCO1'|'LCO2'|undefined{
  if(!/^\d{2}:\d{2}$/.test(hhmm))return undefined;
  return hhmm>=MD_ITEMS.LCO2.afterHhmm?'LCO2':hhmm>=MD_ITEMS.LCO1.afterHhmm?'LCO1':undefined;
}
/** Known-guest badge for the arrivals list: completed stays and the last visit (before today), from Customer 360; blacklist flag. */
export function mdKnownGuest(s:State,b:Booking):{stays:number;lastVisit?:string;blacklisted:boolean;key:string}|undefined{
  const c=customerIndex(s).find(c=>c.stays.some(x=>x.id===b.id));if(!c)return undefined;
  const past=c.completed.filter(x=>x.id!==b.id);
  const last=[...past.map(x=>x.arrival),...c.legacyStays.map(l=>l.arrival)].sort().pop();
  const stays=past.length+c.legacyCount;
  const bl=!!mdPreference(s,c.key)?.blacklist;
  return stays>0||bl?{stays,lastVisit:last,blacklisted:bl,key:c.key}:undefined;
}
