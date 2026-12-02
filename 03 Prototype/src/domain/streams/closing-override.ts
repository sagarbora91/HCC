// SF2A-CLOSEBLOCK (owner answer QWQ-1, 2 Dec 2026) · Day-close override. Three preflight checks block the close (open POS checks, key cards of departed rooms
// not cancelled, backup not OK) and an Owner or a Manager may close past them with a written reason (at least 10 characters after trimming). The override
// passes these three ONLY, never pending arrivals, overdue departures, expired holds, unposted nights, approvals, expenses, till transfers, the open shift or a
// reopened day. Pure helpers shared by DAY_CLOSE, the Day closing page (desktop + phone) and the digest. Server twin: Hcc.Domain.Closing.CloseOverrideRules.
import type {State} from '../types';
import type {ErrorCode} from '../errors';
import {closingPreflight,type PreflightIssue,type ClosingOverride} from './closing';

export const CLOSE_OVERRIDABLE=['pos','keys','backup'] as const;
export type CloseOverridable=typeof CLOSE_OVERRIDABLE[number];
export const CLOSE_OVERRIDE_MIN=10,CLOSE_OVERRIDE_MAX=300;
/** The typed error code of each overridable blocker. */
export const CLOSE_CODE:Record<CloseOverridable,ErrorCode>={pos:'CLOSE_POS_OPEN',keys:'CLOSE_KEYS_OPEN',backup:'CLOSE_BACKUP_NOT_OK'};
export const isOverridable=(id:string):id is CloseOverridable=>(CLOSE_OVERRIDABLE as readonly string[]).includes(id);
/** The sentence the UI and the refusals add: who may pass these three and how. */
export const CLOSE_OVERRIDE_HINT='An Owner or Manager can close with a written reason.';

/** Only the Owner and the Manager (enabled users) may override (QWQ-1); the role matrix's close permission alone is not enough. */
export function closingCanOverride(s:State,uid:string):boolean{
  const u=s.users.find(x=>x.id===uid);
  return !!u&&u.enabled&&(u.role==='Owner'||u.role==='Manager');
}
/** Open overridable blockers in preflight order. */
export const closingOverridable=(s:State):PreflightIssue[]=>closingPreflight(s).filter(p=>isOverridable(p.id)&&p.items.length>0);
/** Open blockers the override can NOT pass (everything else that blocks the close, including the open cash shift). */
export const closingHardBlockers=(s:State):PreflightIssue[]=>closingPreflight(s).filter(p=>!isOverridable(p.id)&&p.items.length>0);
/** Written reason after trimming, or the refusal text (short = fewer than 10 characters). */
export function closingOverrideReason(reason:unknown):{ok:true;reason:string}|{ok:false;message:string}{
  const r=typeof reason==='string'?reason.trim():'';
  if(r.length<CLOSE_OVERRIDE_MIN)return {ok:false,message:`Write the reason for closing past these checks: at least ${CLOSE_OVERRIDE_MIN} characters.`};
  if(r.length>CLOSE_OVERRIDE_MAX)return {ok:false,message:`Keep the reason to ${CLOSE_OVERRIDE_MAX} characters.`};
  return {ok:true,reason:r};
}
/** "POS checks (2), key cards (rooms 101, 102), backup not OK" — the plain list the audit log, the closing record and the digest print (server CloseOverrideRules.Describe). */
export function closingOverrideDescribe(open:PreflightIssue[]):string{
  return open.map(p=>p.id==='pos'?`POS checks (${p.items.length})`:p.id==='keys'?`key cards (rooms ${p.items.map(i=>i.label.replace(/^Room (\S+) .*$/,'$1')).join(', ')})`:p.id==='backup'?'backup not OK':p.id).join(', ');
}
/** The overrides recorded on a closed business date (the digest and the closing report read them). */
export const closingOverridesOf=(s:State,date:string):ClosingOverride[]=>s.closings?.[date]?.overrides??[];
