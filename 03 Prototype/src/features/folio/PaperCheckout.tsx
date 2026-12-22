// PAP fix round 4 · D29-1: the check-out dialogs (desktop CheckoutModal, phone MmCheckout) let the desk check a stay out "on paper" while an outage (CC-01) is open: the guest was handed a
// hand-written bill, HCC issues no invoice number, and the stay waits under Paper re-entry > Invoices for the number written on it. It sends the existing CHECKOUT {paperNeeded:true};
// no new rule: a split stay takes no paper number (PAPER_SPLIT_V1) and a role that cannot check out sees nothing.
import React,{useState} from 'react';
import {useHcc} from '../../app/context';
import {ppOpenOutage,ppInOutage} from '../../domain/streams/paper-invoice';
import type {Booking} from '../../domain/types';

/** F4-5: the one place the CHECKOUT fields of the OTA and paper boxes are built (desktop dialog and phone sheet): the idempotency key carries both, `checkout:<id>:ota:paper`. */
export const checkoutExtras=(id:string,o:{ota?:boolean;paper?:boolean}):{otaCredit?:true;paperNeeded?:true;key:string}=>({...(o.ota?{otaCredit:true as const}:{}),...(o.paper?{paperNeeded:true as const}:{}),key:'checkout:'+id+(o.ota?':ota':'')+(o.paper?':paper':'')});
/** F4-7: the whole state-to-command step of the check-out dialogs (boxes ticked, split stay) in one pure function, called by the desktop dialog and the phone sheet: `ota` never applies to a split stay. */
export const checkoutCommand=(id:string,o:{ota:boolean;paper:boolean;split:boolean})=>({type:'CHECKOUT' as const,id,...checkoutExtras(id,{ota:o.ota&&!o.split,paper:o.paper})});
/** F4-1: the box is offered only when the handler's `needOutage` would take the check-out: an outage that is not closed AND the business date inside its window (start .. restoration day, today while it is not restored). */
export const paperCheckoutOffered=(s:Parameters<typeof ppOpenOutage>[0],split:boolean,canCheckout:boolean):boolean=>{const o=ppOpenOutage(s);return !split&&canCheckout&&!!o&&ppInOutage(s,o,s.date);};
export function usePaperCheckout(b:Booking|undefined,split:boolean,mobile?:boolean):{on:boolean;node:React.ReactNode}{
  const {s,permission}=useHcc();const [on,setOn]=useState(false);
  const ok=!!b&&paperCheckoutOffered(s,split,permission('checkout'));
  const node=ok?<label className={'info-note co-paper'+(mobile?' mm-cc':'')}><input type="checkbox" checked={on} onChange={e=>setOn(e.target.checked)}/>
    <span><strong>The guest was given a paper bill</strong> (HCC was down). HCC issues no invoice number: type the number from the paper copy next, on Paper re-entry.</span></label>:null;
  return {on:ok&&on,node};
}
