// PAP fix round 4 · D29-1: the check-out dialogs (desktop CheckoutModal, phone MmCheckout) let the desk check a stay out "on paper" while an outage (CC-01) is open: the guest was handed a
// hand-written bill, HCC issues no invoice number, and the stay waits under Paper re-entry > Invoices for the number written on it. It sends the existing CHECKOUT {paperNeeded:true};
// no new rule: a split stay takes no paper number (PAPER_SPLIT_V1) and a role that cannot check out sees nothing.
import React,{useState} from 'react';
import {useHcc} from '../../app/context';
import {ppOpenOutage} from '../../domain/streams/paper-invoice';
import type {Booking} from '../../domain/types';

export function usePaperCheckout(b:Booking|undefined,split:boolean,mobile?:boolean):{on:boolean;node:React.ReactNode}{
  const {s,permission}=useHcc();const [on,setOn]=useState(false);
  const ok=!!b&&!split&&!!ppOpenOutage(s)&&permission('checkout');
  const node=ok?<label className={'info-note co-paper'+(mobile?' mm-cc':'')}><input type="checkbox" checked={on} onChange={e=>setOn(e.target.checked)}/>
    <span><strong>The guest was given a paper bill</strong> (HCC was down). HCC issues no invoice number: type the number from the paper copy next, on Paper re-entry.</span></label>:null;
  return {on:ok&&on,node};
}
