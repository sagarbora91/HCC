// F8 SF-UI · pure helpers behind the split-folio screens (SF-CONTRACT §2.1, §4, §5). UI only: nothing here computes money of its own —
// every figure is totals(sfView(b,folio)) and every action is a command sf-domain defines (SF_FOLIO_OPEN / SF_ROUTE_SET / SF_FOLIO_REMOVE and the
// folio-aware PAYMENT / CHARGE / DISCOUNT / COMPANY_CREDIT_REQUEST / GUEST_CREDIT_REQUEST / CREDIT_NOTE / CHECKOUT). A single-folio stay returns
// exactly today's answers (no switcher, no `folio` on a command, the checkout sheet is not used).
import type {Booking,Command,Permission,State} from '../../domain/types';
import {totals} from '../../domain/selectors';
import {money} from '../../domain/money';
import {sfIsSplit,sfFolios,sfFolio,sfView,sfInvoiceDocs,SF_PRIMARY,SF_ROUTE_CATEGORIES,type SFFolio,type SFPayerKind,type SFRouteCategory} from '../../domain/streams/folio-split';
import {grpCompany,grpCredit,sfFolioExposure} from '../../domain/streams/groups'; // SF2B-TWOCO
import {folioApprovalExpired,folioCheckoutBlockers,folioKind} from '../../domain/streams/folio';
import {SF_CAP_AMOUNT_TEXT,sfCapAmountOk} from '../../domain/streams/folio-cap'; // SF2B-FU

export const SF_ROUTE_LABEL:Record<SFRouteCategory,string>={room:'Room nights, meal plans and discounts',extras:'Extras (laundry, food, services)'};
export const SF_PAYER_LABEL:Record<SFPayerKind,string>={guest:'Another guest in the party',company:'Company account',udhaar:'Udhaar (credit guest)',group:'Group'};

/** Short label of a folio: "A · Guest", "B · Deccan Agro Ltd (company)". */
export function sfFolioLabel(f:SFFolio,guest:string):string{
  const who=f.id===SF_PRIMARY?guest:f.payer.name;
  return `${f.id} · ${who}${f.payer.kind==='company'?' (company)':f.payer.kind==='udhaar'?' (Udhaar)':''}`;
}
/** SF2B-TWOCO (SFQ-14): the limit / exposure line of a company folio — its company's limit, what this folio counts toward it and what the company uses in all
 *  (every stay, receivable included); '' for any other folio. Each company folio of a stay shows its own company's figures. */
export function sfCompanyLimitLine(s:State,b:Booking,f:SFFolio):string{
  if(f.payer.kind!=='company')return '';
  const c=grpCompany(s,f.payer.ref);if(!c)return '';
  const k=grpCredit(s,c);
  return ` · limit ${money(c.creditLimit)} · this folio ${money(sfFolioExposure(s,b,f.id))} · company uses ${money(k.exposure)} in all`;
}
/** The switcher strip: empty for a single-folio stay (the stay looks exactly as today), else one tab per live folio with its balance. */
export function sfSwitcher(b:Booking):{id:string;label:string;balance:number;text:string}[]{
  if(!sfIsSplit(b))return [];
  return sfFolios(b).map(f=>{const balance=totals(sfView(b,f.id)).balance;return {id:f.id,label:sfFolioLabel(f,b.guest),balance,text:`${sfFolioLabel(f,b.guest)} · ${money(balance)}`};});
}
/** The folio a screen should show: the chosen letter when it is a live folio of a split stay, else A. */
export const sfCurrent=(b:Booking,chosen:string|undefined):string=>sfIsSplit(b)&&chosen&&sfFolio(b,chosen)?chosen:SF_PRIMARY;
/** Folio letter carried by a dialog opened for a folio (`open({type,id,room:<letter>})`): only a live folio letter of a split stay counts. */
export const sfFolioOfModal=(b:Booking|undefined,room:string|undefined):string|undefined=>b&&sfIsSplit(b)&&room&&/^[A-D]$/.test(room)&&sfFolio(b,room)?room:undefined;
/** `open()` argument for a folio action: on a split stay the folio letter rides in `room`; otherwise exactly today's. */
export const sfOpen=(b:Booking,type:string,folio:string):{type:string;id:string;room?:string}=>sfIsSplit(b)?{type,id:b.id,room:folio}:{type,id:b.id};
/** Adds `folio` to a folio command, only on a split stay (every payment, discount, charge, company credit and credit note passes its folio). */
export function sfWithFolio<C extends Command>(b:Booking,folio:string|undefined,cmd:C):C{
  return sfIsSplit(b)&&folio?{...cmd,folio}:cmd;
}

export type SfSettleRow={id:string;label:string;kind:SFPayerKind;total:number;paid:number;balance:number;status:'settled'|'covered'|'company-credit'|'guest-credit'|'pay'|'refund';note:string};
const metaFolio=(a:{meta?:Record<string,unknown>}):string=>String(a.meta?.folio??SF_PRIMARY);
/** The approved company-credit / guest-credit request that exactly covers folio `id`'s balance (what CHECKOUT applies), if any. */
function coveringApproval(s:State,b:Booking,f:SFFolio,balance:number){
  const kind=f.payer.kind==='company'?'company-credit':f.payer.kind==='udhaar'?'guest-credit':'';
  if(!kind)return undefined;
  return s.approvals.find(a=>a.booking===b.id&&folioKind(a)===kind&&a.status==='Approved'&&!folioApprovalExpired(s,a)&&a.amount===balance&&a.version===b.version&&metaFolio(a as {meta?:Record<string,unknown>})===f.id);
}
/** One row per folio for the single check-out sheet. `sum` of balances = the figure the sheet shows as the stay's outstanding. */
export function sfSettleSheet(s:State,b:Booking):{rows:SfSettleRow[];balance:number;total:number;paid:number;deposit:number;blockers:string[];clear:boolean;invoices:string[]}{
  const rows:SfSettleRow[]=sfFolios(b).map(f=>{
    const t=totals(sfView(b,f.id)),cover=t.balance>0?coveringApproval(s,b,f,t.balance):undefined;
    const status:SfSettleRow['status']=t.balance===0?'settled':t.balance<0?'refund':cover?(f.payer.kind==='company'?'company-credit':'guest-credit'):'pay';
    const note=status==='settled'?'Settled':status==='refund'?'Credit balance — refund the excess receipt first'
      :status==='company-credit'?`Approved company credit (${cover!.id}) covers ${money(t.balance)} — applied when you confirm`
      :status==='guest-credit'?`Approved guest credit (${cover!.id}) covers ${money(t.balance)} — applied when you confirm`
      :f.payer.kind==='company'?'Balance due — request company credit for exactly this balance, or take a bank / UPI / card payment'
      :f.payer.kind==='udhaar'?'Balance due — place it on the credit guest’s account, or take a payment':'Balance due — record a payment';
    return {id:f.id,label:sfFolioLabel(f,b.guest),kind:f.payer.kind,total:t.total,paid:t.paid,balance:t.balance,status,note};
  });
  const sum=(k:'total'|'paid'|'balance')=>rows.reduce((a,r)=>a+r[k],0);
  const deposit=totals(b).deposit;
  // Nights, deposit and pending approvals come from today's blocker list (given zero balance); each folio's balance is judged on its own.
  const base=folioCheckoutBlockers(s,b,{balance:0,deposit});
  const blockers=[...base,...rows.filter(r=>r.status==='pay').map(r=>`Folio ${r.id}: ${money(r.balance)} is due — ${r.kind==='company'?'request company credit or take a payment':'settle it'}.`),
    ...rows.filter(r=>r.status==='refund').map(r=>`Folio ${r.id}: credit balance ${money(-r.balance)} — refund the excess receipt first.`)];
  return {rows,balance:sum('balance'),total:sum('total'),paid:sum('paid'),deposit,blockers,clear:b.status==='In house'&&!blockers.length,invoices:sfInvoiceDocs(b).map(d=>d.no)};
}
/** Invoice numbers per folio of a departed (or part-invoiced) stay. A departed folio with no number and no posted line shows "No invoice (no charges)" (SFQ-8: a Rs 0 folio with lines is invoiced). */
export function sfInvoiceRows(b:Booking):{folio:string;label:string;no:string;total:number}[]{
  const split=sfIsSplit(b);
  return sfFolios(b).map(f=>{const v=split?sfView(b,f.id):b,t=totals(v);
    return {folio:f.id,label:sfFolioLabel(f,b.guest),no:f.invoiceNo??(!split?b.invoiceNo:undefined)??(b.status==='Departed'&&split&&!v.lines.length?'No invoice (no charges)':'Not yet issued'),total:t.total};});
}

/** Routes still free for a new folio (categories no other live folio holds, folio A not counted: A takes what is left). */
export function sfFreeRoutes(b:Booking):SFRouteCategory[]{
  const held=new Set(sfFolios(b).filter(f=>f.id!==SF_PRIMARY).flatMap(f=>f.routes));
  return SF_ROUTE_CATEGORIES.filter(c=>!held.has(c));
}
/** SF_FOLIO_OPEN from the Split bill form. The command validates; this only shapes the payload. */
export function sfOpenCommand(b:Booking,f:{kind:SFPayerKind;ref?:string;name?:string;gstin?:string;routes:SFRouteCategory[];reason?:string;cap?:number},key:string):Command{
  const payer=f.kind==='guest'?{kind:'guest' as const,name:f.name??'',...(f.gstin?{gstin:f.gstin}:{})}:{kind:f.kind,ref:f.ref??''};
  return {type:'SF_FOLIO_OPEN',id:b.id,payer,routes:f.routes,...(f.reason?{reason:f.reason}:{}),...(typeof f.cap==='number'?{capPerNight:f.cap}:{}),key}; // SF2B-FU: capPerNight only when a cap was typed
}
/** SF_ROUTE_SET. `cap` (SF2B-FU): a number of paise sets the per-night cap, `null` clears it, undefined leaves it alone (the key is then absent). */
export const sfRouteCommand=(b:Booking,folio:string,routes:SFRouteCategory[],reason:string,key:string,cap?:number|null):Command=>({type:'SF_ROUTE_SET',id:b.id,folio,routes,reason,...(cap!==undefined?{capPerNight:cap}:{}),key});
export const sfRemoveCommand=(b:Booking,folio:string,key:string):Command=>({type:'SF_FOLIO_REMOVE',id:b.id,folio,key});

/** Who the shown folio's document is addressed to (folio A = the guest). */
export const sfFolioPayer=(b:Booking,folio:string):string=>sfFolio(b,folio)?.payer.name&&folio!==SF_PRIMARY?sfFolio(b,folio)!.payer.name:b.guest;
/** `booking` parameter of doc.folio / doc.invoice for one folio: "<id>#<letter>" on a split stay (folioDocument reads the suffix), else the id. */
export const sfDocBooking=(b:Booking,folio:string):string=>sfIsSplit(b)?`${b.id}#${folio}`:b.id;
// SF2B-MOVE · deposits per folio (owner 2 Dec 2026, SFQ-12): a deposit sits on the folio of whoever paid it.
/** The folios of a stay that hold a refundable deposit, with the amount (letter order). Single-folio stay: folio A when it holds one. */
export const sfDepositFolios=(b:Booking):{id:string;label:string;deposit:number}[]=>sfFolios(b).map(f=>({id:f.id,label:sfFolioLabel(f,b.guest),deposit:totals(sfIsSplit(b)?sfView(b,f.id):b).deposit})).filter(r=>r.deposit>0);
/** The folio the check-out sheet's "Return deposit" opens: the first folio that holds a deposit, else A. */
export const sfDepositFolio=(b:Booking):string=>sfDepositFolios(b)[0]?.id??SF_PRIMARY;
// /SF2B-MOVE
// SF2B-FU (owner 13 Dec 2026: anyone with billing permission sets, changes or clears the cap, no approval; DEC-303) · the cap screen's pure helpers.
/** Who may use the cap field: whoever may open the Split bill dialog (billing). One line, so a stricter owner answer is a one-line change (plus a server check). */
export const sfCanSetCap=(permission:(p:Permission)=>boolean):boolean=>permission('billing');
/** The cap row is offered on a live company folio (never A, never guest / Udhaar) that holds `room` (in the edit state `routes`) or still carries a cap, and has no invoice. */
export const sfCapRowShown=(f:SFFolio,routes:readonly SFRouteCategory[]=f.routes):boolean=>f.id!==SF_PRIMARY&&!f.removedAt&&f.payer.kind==='company'&&!f.invoiceNo&&(routes.includes('room')||f.capPerNight!==undefined);
export type SfCapInput={kind:'none'}|{kind:'set';paise:number}|{kind:'bad';text:string};
/** The field's text: whole rupees (Indian commas and spaces ignored); empty = no cap; zero, decimals, signs and words are `bad` with the command's own refusal text. The command stays the authority. */
export function sfCapInput(text:string|undefined):SfCapInput{
  const t=(text??'').replace(/[,\s]/g,'');
  if(t==='')return {kind:'none'};
  if(!/^\d+$/.test(t))return {kind:'bad',text:SF_CAP_AMOUNT_TEXT};
  const paise=Number(t)*100;
  return sfCapAmountOk(paise)?{kind:'set',paise}:{kind:'bad',text:SF_CAP_AMOUNT_TEXT};
}
/** Rupee text of a cap for the field (no symbol, no commas): 200000 paise -> "2000". */
export const sfCapText=(cap:number|undefined):string=>cap===undefined?'':String(cap/100);
/** What "Save routing" sends for the cap: `undefined` = leave alone (field untouched, or typed the same / nothing on a folio with no cap), a number = set, `null` = clear ("No cap"). */
export function sfCapPayload(current:number|undefined,text:string|undefined):{send:number|null|undefined;problem:string}{
  if(text===undefined)return {send:undefined,problem:''};
  const c=sfCapInput(text);
  if(c.kind==='bad')return {send:undefined,problem:c.text};
  if(c.kind==='none')return {send:current===undefined?undefined:null,problem:''};
  return {send:c.paise===current?undefined:c.paise,problem:''};
}
/** The cap value AND error only while the cap field is shown: a bad entry left in a field that then hides (Room unticked / room payer no longer a company) must not block Save (re-check R1). */
export const sfCapPayloadIf=(shown:boolean,current:number|undefined,text:string|undefined):{send:number|null|undefined;problem:string}=>shown?sfCapPayload(current,text):{send:undefined,problem:''};
/** The cap a Save sends: only what the user can see. A hidden row (Room unticked on an uncapped folio) sends nothing, whatever was typed before (audit finding 2). */
export const sfCapToSend=(shown:boolean,send:number|null|undefined):number|null|undefined=>shown?send:undefined;
/** One-line summary part of a folio with a cap: " · cap ₹2,000 a night" (empty without one). */
export const sfCapLine=(f:SFFolio):string=>f.capPerNight?` · cap ${money(f.capPerNight)} a night`:'';
// /SF2B-FU
