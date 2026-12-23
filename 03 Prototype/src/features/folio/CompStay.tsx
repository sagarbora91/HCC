// SF3-C1 · the complimentary stay on screen (DEC-266; owner 19 Dec 2026): the 'comp-stay' dialog (Make complimentary / Stop complimentary) and the note under the stay header
// ("Complimentary" pill, memo value, room changes). UI only: the commands are STAY_COMPLIMENTARY / STAY_COMPLIMENTARY_REVOKE (handlers/comp-stay.ts; server Mark/RevokeStayComplimentary).
// Part 2: the button (in the note) opens the dialog for anyone with the billing permission; a Manager / Owner approves in the same step, others file a pending request.
import React,{useState} from 'react';
import {Info,ShieldCheck} from 'lucide-react';
import type {STRScope} from '../../domain/streams/stay-rate';
import {money,STR_SCOPES,STR_SCOPE_LABEL,csMemoText,csNightsOf,csCoveredNights,csSetPlanOf,csRevokePlanOf,stayRoomChanges,roomChangeLabel,CS_MIN_REASON,CS_MAX_REASON,CS_TEXT,csToastText} from '../../services/mock';
import type {Booking} from '../../domain/types';
import {useHcc} from '../../app/context';
import {folioApprovalExpired} from '../../services/mock';
import {Empty,Pill} from '../../components/ui';

export function CompStayModal({id}:{id?:string}){
  const {s,run,busy,booking,modal,user}=useHcc();
  const b=s.bookings.find(x=>x.id===id);
  const [reason,setReason]=useState(''),[scope,setScope]=useState<string>('today-next');
  if(!b)return <Empty title="This record is unavailable"/>;
  const revoke=!!b.complimentary,approves=user.role==='Owner'||user.role==='Manager';
  const bad=reason.trim().length<CS_MIN_REASON?CS_TEXT.COMP_REASON:'';
  // D32-1: the nights and the value come from the same functions the command uses (domain/streams/comp-window.ts), scope and arrival included
  const sc=scope as STRScope,setPlan=csSetPlanOf(s,b,sc),stopPlan=csRevokePlanOf(s,b,sc);
  return <><div className="modal-heading"><div className="eyebrow">{b.id} · {b.guest}</div><h2>{revoke?'Stop complimentary stay':'Make complimentary'}</h2>
      <p>{revoke?'The nights from the date below are charged at the agreed rate again.':`The room nights from the date below post at ₹0 with no GST; the value not charged (${money(b.rate)} a night) is kept as a memo.`} Meals and extras are charged as usual.</p></div>
    <form className="form" onSubmit={e=>{e.preventDefault();if(bad)return;void run({type:revoke?'STAY_COMPLIMENTARY_REVOKE':'STAY_COMPLIMENTARY',id:b.id,reason:reason.trim(),scope,key:`${modal?.key??'comp-stay'}:${b.id}:${b.version}`},csToastText(approves,revoke),{close:true});}}>
      <label>Reason ({CS_MIN_REASON} to {CS_MAX_REASON} characters)<input value={reason} maxLength={CS_MAX_REASON} onChange={e=>setReason(e.target.value)} required/></label>
      <label>Applies from<select value={scope} onChange={e=>setScope(e.target.value)}>{STR_SCOPES.map(v=><option key={v} value={v}>{STR_SCOPE_LABEL[v]}</option>)}</select></label>
      <div className="info-note"><Info size={16}/>{revoke?`Nights charged again: ${stopPlan.nights.length} · ${money(stopPlan.value)} plus GST at the agreed rate`:csMemoText(setPlan.nights.length,setPlan.memo)}. Nights on a closed day keep what was charged.</div>
      <div className="info-note"><ShieldCheck size={16}/>{approves?'You are a Manager or the Owner: this is approved in this step and logged with your name.':'This is sent as a request: a Manager or the Owner approves a complimentary stay.'}</div>
      {bad&&<small className="muted" role="status">{bad}</small>}
      <div className="modal-actions"><button type="button" className="btn" onClick={()=>booking(b.id)}>Back to folio</button><button className="btn primary" disabled={busy||!!bad}>{revoke?'Stop complimentary':'Make complimentary'}</button></div>
    </form></>;
}
/** The note under the stay header: the pill with the approver's record and the memo value, and the room-change lines ("Room 201 → 205 on 2 Dec"). Nothing renders for an ordinary stay. */
export function CompStayNote({b}:{b:Booking}){
  const {s,open,busy,permission}=useHcc();
  const c=b.complimentary,changes=stayRoomChanges(b),n=csCoveredNights(b);
  const live=b.status==='In house'||b.status==='Confirmed';
  const waiting=s.approvals.some(a=>a.booking===b.id&&a.kind==='stay-complimentary'&&a.status==='Pending'&&!folioApprovalExpired(s,a));
  const canAsk=live&&permission('billing')&&!waiting;
  if(!c&&!changes.length&&!n.nights&&!canAsk&&!waiting)return null;
  const who=(u:string)=>s.users.find(x=>x.id===u)?.name.split(' · ')[0]??u;
  return <div className="cs-note">
    {(c||n.nights>0)&&<p><Pill tone="orange">Complimentary</Pill> {c?`approved by ${who(c.approvedBy)} · ${c.reason}`:'stopped'} · {csMemoText(n.nights,n.memo)}{!n.posted&&n.nights>0?' · posted by the night audit':''}</p>}
    {waiting&&<p className="muted">A complimentary request is waiting for a Manager or the Owner.</p>}
    {canAsk&&<p><button type="button" className="btn small-btn" disabled={busy} onClick={()=>open({type:'comp-stay',id:b.id})}>{c?'Stop complimentary stay':'Make complimentary'}</button></p>}
    {changes.map(ch=><p key={ch.date+ch.to}>{roomChangeLabel(ch)}{ch.by?` · by ${who(ch.by)}`:''}</p>)}
  </div>;
}
