// F8C phone · "Who pays" card of the check-in review step: payer for the room folio and for the extras folio (guest / company / Udhaar).
// Uses the existing SF commands through mfRoutingPlan (routing.ts). Needs the billing permission (DEC-061: company credit left is money).
import React,{useState,useRef} from 'react';
import {Split as SplitIcon,Info,AlertCircle,Check} from 'lucide-react';
import {useHcc} from '../../app/context';
import {money,grpActiveCompanies,grpCredit,sfFolios,sfIsSplit,SF_ROUTE_CATEGORIES} from '../../services/mock';
import type {Booking} from '../../services/mock';
import {mfCurrentRouting,mfIsGroupMember,mfPersonKey,mfPersonOf,mfRoutingPlan,mfRoutingProblem,mfRoutingUndo,MF_CATEGORY_LABEL,MF_GROUP_MESSAGE,type MfRouting} from './routing';
import {sfCanSetCap,sfCapPayloadIf,sfCapText} from '../../features/folio/SplitLogic'; // SF2B-FU: the cap field (same helpers and texts as the desk dialog)

const NEW_PERSON='person:new';
/**
 * The two payer selects (room, extras) shared by the check-in card and the walk-in step. Options: the guest, each active company (credit left as a hint),
 * each active Udhaar guest, an existing other-person folio, and "Another guest in the party" (name + optional GSTIN, desk rules of Split.tsx).
 */
export function MfPayerFields({guest,cur,setCur,b,roomExtra}:{guest:string;cur:MfRouting;setCur:(w:MfRouting)=>void;b?:Booking;roomExtra?:React.ReactNode}){ // SF2B-FU: roomExtra = the cap field, directly under the room payer
  const {s}=useHcc();
  const companies=grpActiveCompanies(s),udhaar=(s.guests??[]).filter(g=>g.creditAccount?.active);
  const people=(b?sfFolios(b):[]).filter(f=>f.id!=='A'&&f.payer.kind==='guest');
  const opts=[<option key="g" value="guest">{guest} (guest pays)</option>,
    ...companies.map(x=><option key={x.id} value={'company:'+x.id}>{x.name}</option>),
    ...udhaar.map(g=><option key={g.id} value={'udhaar:'+g.id}>{g.name} · Udhaar</option>),
    ...people.map(f=><option key={f.id} value={mfPersonKey(f.payer.name,f.payer.gstin)}>{f.payer.name} · pays directly</option>),
    <option key="p" value={NEW_PERSON}>Another guest in the party…</option>];
  const known=(k:string)=>k==='guest'||k.startsWith('company:')||k.startsWith('udhaar:')||people.some(f=>mfPersonKey(f.payer.name,f.payer.gstin)===k);
  return <>{SF_ROUTE_CATEGORIES.map(k=>{const v=cur[k],p=mfPersonOf(v),isNew=!!p&&!known(v);
    return <div key={k} className="mf-route-pick"><label>{MF_CATEGORY_LABEL[k]}<select value={isNew?NEW_PERSON:v} onChange={e=>setCur({...cur,[k]:e.target.value===NEW_PERSON?mfPersonKey(''):e.target.value})}>{opts}</select></label>
      {v.startsWith('company:')&&(()=>{const co=companies.find(x=>'company:'+x.id===v);if(!co)return null;const k=grpCredit(s,co);return <small className="mf-route-hint">Limit {money(k.limit)} · used {money(k.exposure)} · left {money(k.available)}</small>;})()}
      {isNew&&p&&<>
        <label>Payer name<input value={p.name} maxLength={120} autoComplete="off" onChange={e=>setCur({...cur,[k]:mfPersonKey(e.target.value,p.gstin)})}/></label>
        <label>GSTIN (optional)<input value={p.gstin} maxLength={15} autoCapitalize="characters" autoComplete="off" onChange={e=>setCur({...cur,[k]:mfPersonKey(p.name,e.target.value)})}/></label>
        <small className="mf-route-hint">Another person pays this folio directly, at check-out.</small></>}
      {k==='room'&&roomExtra}
    </div>;})}</>;
}

export function MfBillRouting({b}:{b:Booking}){
  const c=useHcc();const live=useRef(c);live.current=c;const {s,permission,busy,modal}=c;
  const [editing,setEditing]=useState(false);const [want,setWant]=useState<MfRouting|null>(null);
  const [msg,setMsg]=useState<{ok:boolean;text:string}|null>(null);const [saving,setSaving]=useState(false);
  const [capText,setCapText]=useState<string|undefined>(undefined); // SF2B-FU: undefined = the cap field was not touched
  if(!permission('billing')||!['Confirmed','In house'].includes(b.status))return null;
  const have=mfCurrentRouting(b),cur=want??have;
  const companies=grpActiveCompanies(s),udhaar=(s.guests??[]).filter(g=>g.creditAccount?.active);
  const label=(k:string)=>{
    if(k==='guest')return b.guest;
    const pp=mfPersonOf(k);if(pp)return pp.name||'Another guest';
    const [kind,...r]=k.split(':'),ref=r.join(':');
    if(kind==='company')return sfFolios(b).find(f=>f.payer.ref===ref)?.payer.name??companies.find(x=>x.id===ref)?.name??'Company';
    return sfFolios(b).find(f=>f.payer.ref===ref)?.payer.name??udhaar.find(g=>g.id===ref)?.name??'Udhaar guest';
  };
  const header=<div className="mf-route-head"><SplitIcon size={18}/><strong>Who pays</strong></div>;
  // SF2B-FU: the cap of the company folio that holds the room now; the field is offered when the room payer is a company (or a capped folio is about to lose the room, so the cap can be cleared in the same save)
  const roomFolio=sfFolios(b).find(f=>f.id!=='A'&&f.routes.includes('room')),curCap=roomFolio?.capPerNight,samePayer=cur.room===have.room;
  const showCap=sfCanSetCap(permission)&&cur.room.startsWith('company:'),capEnds=sfCanSetCap(permission)&&curCap!==undefined&&!samePayer; // the field belongs to the folio that holds the room afterwards; the cap of the folio that loses the room ends with the give-back (plan)
  const capP=sfCapPayloadIf(showCap,samePayer?curCap:undefined,capText);
  const capSend=showCap?capP.send:undefined;
  const problem=mfRoutingProblem(b,cur)||capP.problem,cmds=mfRoutingPlan(b,cur,`${modal?.key??'mf-route'}:${b.version}`,undefined,capSend),dirty=cmds.length>0;
  async function save(){
    setSaving(true);setMsg(null);setCapText(undefined);
    for(let i=0;i<cmds.length;i++){
      const ok=await c.run(cmds[i],'Bill routing saved');
      if(!ok){await new Promise(r=>setTimeout(r,40));const why=live.current.error||'The routing was not saved.';
        // TN1 (R2): a give-back that already cleared the old room folio's cap is undone (routes and cap back), so nothing typed before is lost
        let restored=false;
        for(const u of mfRoutingUndo(b,cmds,i,live.current.s.bookings.find(x=>x.id===b.id)))restored=(await c.run(u,'Previous routing restored'))||restored;
        setMsg({ok:false,text:why+(restored?' The company\u2019s previous cap and routing were put back.':'')+' Nothing after this step was changed; check the choices below and save again.'});setSaving(false);setWant(null);return;}
    }
    setSaving(false);setWant(null);setEditing(false);setMsg({ok:true,text:'Bill routing saved. Later postings follow it; nothing already posted moves.'});
  }
  return <div className="mf-route">{header}
    {mfIsGroupMember(s,b)&&<div className="info-note"><Info size={16}/>{MF_GROUP_MESSAGE}</div>}
    {!editing&&<>
      <div className="mf-route-rows">{SF_ROUTE_CATEGORIES.map(k=><div key={k} className="mf-route-row"><span>{k==='room'?'Room':'Extras'}</span><strong>{label(have[k])}</strong></div>)}</div>
      {!sfIsSplit(b)&&<p className="mf-note">One folio: the guest pays everything. Send the room or the extras to a company or an Udhaar account if someone else pays.</p>}
      <button type="button" className="btn mf-wide" onClick={()=>{setEditing(true);setMsg(null);}}>{sfIsSplit(b)?'Change who pays':'Split the bill…'}</button></>}
    {editing&&<div className="form mf-form">
      <MfPayerFields guest={b.guest} cur={cur} setCur={setWant} b={b} roomExtra={showCap||capEnds?<div className="mf-cap">{capEnds&&<small className="mf-route-hint" role="status">The cap of {money(curCap!)} a night on {label(have.room)} ends with this change.</small>}{showCap&&<><label>Company pays up to (Rs a night, before GST)<input inputMode="numeric" autoComplete="off" aria-label="Company pays up to, per night" value={capText??(samePayer?sfCapText(curCap):'')} onChange={e=>setCapText(e.target.value)}/></label>
        <button type="button" className="btn" aria-label="No cap" disabled={saving||((capText??(samePayer?sfCapText(curCap):''))==='')} onClick={()=>setCapText('')}>No cap</button>
        <small className="mf-route-hint">Applies to nights posted after you save; the guest pays the rest on folio A.</small></>}</div>:undefined}/>
      <div className="info-note"><Info size={16}/>A company folio is bound by the company’s credit limit and is not paid in cash; an Udhaar folio goes on that guest’s credit account, within its limit. Folio A stays with the guest. Later postings follow the routing; what is already posted stays where it is.</div>
      {problem&&<div className="mf-deny" role="alert"><AlertCircle size={18}/><div>{problem}</div></div>}
      <div className="mf-inline"><button type="button" className="btn" disabled={saving} onClick={()=>{setEditing(false);setWant(null);setCapText(undefined);}}>Cancel</button>
        <button type="button" className="btn primary" disabled={busy||saving||!dirty||!!problem} onClick={save}><Check size={16}/>Save routing</button></div></div>}
    {msg&&<div className={msg.ok?'mf-ok':'mf-deny'} role="status">{msg.ok?<Check size={18}/>:<AlertCircle size={18}/>}<div>{msg.text}</div></div>}
  </div>;
}
