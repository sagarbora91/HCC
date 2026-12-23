// SF2B-MOVE · 'sf-move' dialog: move a posted charge to another folio of the same stay (owner 2 Dec 2026, SFQ-5). UI only: the command is SF_LINE_MOVE
// (a reversal on the source folio + an identical line on the target, atomic); a Manager or the Owner approves in the same step, anyone else files a request.
import React,{useState} from 'react';
import {ArrowRight,Info,ShieldCheck} from 'lucide-react';
import {money,sfFolios,sfView,sfLineFolio,sfMoveRefusal} from '../../services/mock';
import {useHcc} from '../../app/context';
import {Empty,shortDate} from '../../components/ui';
import {sfFolioLabel} from './SplitLogic';
import {isCompNight} from '../../domain/streams/comp-stay';
import {sfCompChargeSplit,sfCompChargeWords,sfKeepFreeWords} from '../../domain/streams/folio-move-text'; // D31-4 / D31-7: one wording

export function SfMoveModal({id,room}:{id?:string;room?:string}){
  const {s,run,busy,booking,modal,user}=useHcc();
  const b=s.bookings.find(x=>x.id===id),l=b?.lines.find(x=>x.id===room);
  const [to,setTo]=useState(''),[reason,setReason]=useState(''),[also,setAlso]=useState<string[]>([]),[choice,setChoice]=useState<''|'free'|'charge'>('');
  if(!b||!l)return <Empty title="This record is unavailable"/>;
  const from=sfLineFolio(b,l),targets=sfFolios(b).filter(f=>f.id!==from);
  const discounts=b.lines.filter(d=>d.kind==='discount'&&sfLineFolio(b,d)===from&&!sfMoveRefusal(b,d,true));
  const approves=user.role==='Owner'||user.role==='Manager';
  // DEC-328: a complimentary night moved to a COMPANY folio asks "Keep the night free" or "Charge the company"; nothing is selected until the person picks
  const toCompany=targets.find(f=>f.id===to)?.payer.kind==='company',askChoice=!!b&&isCompNight(b,l)&&toCompany;
  const bad=reason.trim().length<10?'Give a reason of at least 10 characters.':!to?'Choose the folio to move the charge to.':askChoice&&!choice?'Choose whether the night stays free or the company is charged.':'';
  const split=sfCompChargeSplit(s,b,l,to);
  const total=[l,...discounts.filter(d=>also.includes(d.id))].reduce((a,x)=>a+x.amount,0);
  return <><div className="modal-heading"><div className="eyebrow">{b.id} · {b.guest}</div><h2>Move a charge to another folio</h2>
      <p>{l.label} · {shortDate(l.date)} · {money(l.amount)} on folio {from}. Folio {from} now holds {money(sfView(b,from).lines.reduce((a,x)=>a+x.amount,0))} net.</p></div>
    <form className="form" onSubmit={e=>{e.preventDefault();if(bad)return;void run({type:'SF_LINE_MOVE',id:b.id,lineId:l.id,toFolio:to,reason:reason.trim(),...(also.length?{alsoMove:also}:{}),...(askChoice?{compChoice:choice}:{}),key:`${modal?.key??'sf-move'}:${l.id}:${to}:${choice}:${b.version}`},approves?'Charge moved to folio '+to:'Move requested — a Manager or the Owner approves it',{after:()=>booking(b.id)});}}>
      <label>Move to folio<select value={to} onChange={e=>setTo(e.target.value)} required><option value="">Choose a folio…</option>{targets.map(f=><option key={f.id} value={f.id}>{sfFolioLabel(f,b.guest)}</option>)}</select></label>
      {askChoice&&<fieldset className="sf-comp-choice"><legend>This night is complimentary. What does the company folio get?</legend>
        <label className="checkbox-line"><input type="radio" name="sf-comp-choice" checked={choice==='free'} onChange={()=>setChoice('free')}/> <span><strong>Keep the night free</strong> · the company folio shows {money(0)} ({sfKeepFreeWords(l.memo??0)}); the night stays complimentary</span></label>
        <label className="checkbox-line"><input type="radio" name="sf-comp-choice" checked={choice==='charge'} onChange={()=>setChoice('charge')}/> <span><strong>Charge the company</strong> · {sfCompChargeWords(split,to)}; the night counts as one normal sold night</span></label></fieldset>}
      {discounts.length>0&&<fieldset><legend>Discounts that reduce this charge move with it</legend>{discounts.map(d=><label key={d.id} className="checkbox-line"><input type="checkbox" checked={also.includes(d.id)} onChange={()=>setAlso(also.includes(d.id)?also.filter(x=>x!==d.id):[...also,d.id])}/> {d.label} · {money(d.amount)}</label>)}</fieldset>}
      <label>Reason (at least 10 characters)<input value={reason} maxLength={200} onChange={e=>setReason(e.target.value)} required/></label>
      {askChoice&&choice==='charge'
        ?<div className="info-note"><Info size={16}/>The free night is reversed on folio {from} and posted as {sfCompChargeWords(split,to)} for {shortDate(l.date)}, with no complimentary mark. The stay total and the GST grow by that amount and the night counts as sold. Not possible after check-out or once a tax invoice exists.</div>
        :<div className="info-note"><Info size={16}/>The charge is reversed on folio {from} and posted again, identical (same date, amount and GST), {to?`on folio ${to}`:'on the folio you choose'}{also.length?` together with ${also.length} discount${also.length===1?'':'s'} (${money(total)} net in all)`:''}. The stay total, GST and revenue do not change; the move is not a correction or a void. Not possible after check-out or once a tax invoice exists.</div>}
      <div className="info-note"><ShieldCheck size={16}/>{approves?'You are a Manager or the Owner: your move is approved and posted in this step and logged with your name.':'A Manager or the Owner must approve this move. Reception alone cannot complete it.'}</div>
      {bad&&<small className="muted" role="status">{bad}</small>}
      <div className="modal-actions"><button type="button" className="btn" onClick={()=>booking(b.id)}>Back to folio</button><button className="btn primary" disabled={busy||!!bad}>{approves?'Move charge':'Request move'} <ArrowRight size={16}/></button></div></form></>;
}
