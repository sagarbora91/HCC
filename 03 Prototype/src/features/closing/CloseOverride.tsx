// SF2A-CLOSEBLOCK (owner answer QWQ-1, 2 Dec 2026) · "Override and close": the Owner or a Manager closes the day past the three overridable blockers
// (open POS checks, key cards of departed rooms not cancelled, backup not OK) with a written reason of at least 10 characters. Shown inside the night-audit
// panel (desktop) and the phone preflight step; it passes those three ONLY (the other checks must be resolved first). DAY_CLOSE does the work and the audit.
import React,{useState} from 'react';
import {ShieldAlert} from 'lucide-react';
import {closingOverridable,closingHardBlockers,closingCanOverride,closingOverrideReason,isDayClosed,CLOSE_OVERRIDE_MIN} from '../../services/mock';
import {isProductionBuild} from '../../domain/build';
import {useHcc} from '../../app/context';
import {Pill} from '../../components/ui';

export function CloseOverride({phone=false}:{phone?:boolean}){
  const {s,uid,run,busy}=useHcc();
  const [reason,setReason]=useState('');
  const soft=closingOverridable(s),hard=closingHardBlockers(s),canOver=closingCanOverride(s,uid);
  if(isDayClosed(s))return null;
  // Server mode: this client may not see the backup (System health is Owner / Tech admin), so the server decides; the form stays for the Owner or Manager.
  const serverDecides=isProductionBuild()&&canOver&&!soft.length&&!hard.length;
  if(!soft.length&&!serverDecides)return null;
  const check=closingOverrideReason(reason);
  const why=!canOver?'Only an Owner or a Manager can close past these checks.'
    :hard.length?`Resolve the other checks first (${hard.map(h=>h.title.toLowerCase()).join(', ')}): the override passes only open POS checks, key cards and the backup.`
    :!check.ok?`Write the reason: at least ${CLOSE_OVERRIDE_MIN} characters.`:undefined;
  const go=async()=>{if(!check.ok)return;if(await run({type:'DAY_CLOSE',key:'dayclose-override:'+s.date,overrideReason:check.reason},'Business day closed with an override. Closing record saved.'))setReason('');};
  return <section className={'f-close-override'+(phone?' f-close-override-m':'')} aria-label="Override and close">
    <h4><ShieldAlert size={16} aria-hidden/> Close past these checks</h4>
    {serverDecides?<p className="muted">If the server refuses the close because of open POS checks, key cards or the backup, close with a written reason here.</p>
      :<ul className="f-checks">{soft.map(p=><li key={p.id} className="bad"><div><strong>✗ {p.title}</strong><small>{p.items.length} to resolve · {p.items.map(i=>i.label).join(' · ')}</small></div><Pill tone="orange">Blocks the close</Pill></li>)}</ul>}
    {canOver&&<label className="f-override-reason"><span>Reason (written in the audit log and on the Owner’s digest)</span>
      <textarea value={reason} rows={phone?3:2} maxLength={300} onChange={e=>setReason(e.target.value)} placeholder="Why close the day with these checks open?"/></label>}
    <div className="f-override-actions">
      {canOver&&<button className="btn primary" disabled={busy||!!why} onClick={go}>Override and close</button>}
      {why&&<span className="f-why">{why}</span>}
    </div>
  </section>;
}
