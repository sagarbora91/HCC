// SF3-B1 · 'pay-correct' dialog: correct the payment type of a receipt (owner 2 Dec 2026, RPQ-3). UI only: the command is PAYMENT_TYPE_CORRECT; the receipt is never edited,
// a Manager or the Owner approves in the same step, anyone else files a request. DEC-213: the form fits (a method, a reference, a reason); phone: 48 px targets via .form.
import React,{useState} from 'react';
import {ArrowRight,Info,ShieldCheck} from 'lucide-react';
import {money,mnyNames,mnyMethod,pcMethodOf,PC_MIN_REASON,PC_MAX_REASON} from '../../services/mock';
import {useHcc} from '../../app/context';
import {Empty,shortDate} from '../../components/ui';

export function PaymentCorrectModal({id,room}:{id?:string;room?:string}){
  const {s,run,busy,booking,modal,user}=useHcc();
  const b=s.bookings.find(x=>x.id===id),r=b?.receipts.find(x=>x.id===room);
  const [to,setTo]=useState(''),[ref,setRef]=useState(''),[reason,setReason]=useState('');
  if(!b||!r)return <Empty title="This record is unavailable"/>;
  const now=pcMethodOf(b,r),choices=mnyNames(s,'frontdesk').filter(n=>n!==now);
  const needsRef=!!to&&!!mnyMethod(s,to)?.needsReference;
  const approves=user.role==='Owner'||user.role==='Manager';
  const bad=!to?'Choose the correct payment type.':reason.trim().length<PC_MIN_REASON?`Give a reason of at least ${PC_MIN_REASON} characters.`:needsRef&&!ref.trim()?'Enter the transaction reference.':'';
  return <><div className="modal-heading"><div className="eyebrow">{b.id} · {b.guest}</div><h2>Correct payment type</h2>
      <p>Receipt {r.id} · {shortDate(r.date)} · {money(r.amount)} · now recorded as <strong>{now}</strong>.</p></div>
    <form className="form" onSubmit={e=>{e.preventDefault();if(bad)return;void run({type:'PAYMENT_TYPE_CORRECT',id:b.id,receiptId:r.id,method:to,reference:ref.trim(),reason:reason.trim(),key:`${modal?.key??'pay-correct'}:${r.id}:${to}`},
        approves?'Payment type corrected':'Requested — a Manager or the Owner approves it',{after:()=>booking(b.id)});}}>
      <label>Correct payment type<select value={to} onChange={e=>setTo(e.target.value)} required><option value="">Choose a payment type…</option>{choices.map(n=><option key={n} value={n}>{n}</option>)}</select></label>
      {needsRef&&<label>Transaction reference<input value={ref} maxLength={60} onChange={e=>setRef(e.target.value)} required/></label>}
      <label>Reason ({PC_MIN_REASON} to {PC_MAX_REASON} characters)<input value={reason} maxLength={PC_MAX_REASON} onChange={e=>setReason(e.target.value)} required/></label>
      <div className="info-note"><Info size={16}/>The amount, the folio and the stay total do not change. The receipt stays as entered; the change is kept with the reason, who asked and who approved, and the books follow today.</div>
      <div className="info-note"><ShieldCheck size={16}/>{approves?'You are a Manager or the Owner: the correction is approved in this step and logged with your name.':'Requested — a Manager or the Owner approves it. Reception alone cannot complete it.'}</div>
      {bad&&<small className="muted" role="status">{bad}</small>}
      <div className="modal-actions"><button type="button" className="btn" onClick={()=>booking(b.id)}>Back to folio</button><button className="btn primary" disabled={busy||!!bad}>{approves?'Correct payment type':'Request correction'} <ArrowRight size={16}/></button></div></form></>;
}
