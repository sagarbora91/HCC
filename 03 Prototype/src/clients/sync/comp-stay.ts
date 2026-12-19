// SF3-C1 · the complimentary stay in the production sync layer (DEC-266; owner 19 Dec 2026).
//   STAY_COMPLIMENTARY        → server MarkStayComplimentary   {reservationId, reason, scope}
//   STAY_COMPLIMENTARY_REVOKE → server RevokeStayComplimentary {reservationId, reason, scope}
// A Manager / Owner (PERM-APR-001) approves in the same step; anyone else files a 'stay-complimentary' approval that the generic APPROVAL decision executes
// (PART-2: the server route and the prototype's pending branch land with lane B2's files). The precheck mirrors the server's first refusals, with the same words.
import {HccClientError} from '../errors';
import type {SyncArea,CommandCtx} from './types';
import {CS_MIN_REASON,CS_MAX_REASON,CS_TEXT} from '../../domain/streams/comp-stay';
import {serverId} from './map';
import {STR_SCOPES} from '../../domain/streams/stay-rate';

const text=(v:unknown)=>String(v??'').trim();
const resOf=(id:string)=>{if(!id)throw new HccClientError('VALIDATION','This stay is not on the server. Refresh and try again.');return serverId(id,'Booking');}; // the server keys the request by reservation
const precheck=(cmd:Record<string,unknown>)=>{
  const reason=text(cmd.reason);
  if(reason.length<CS_MIN_REASON||reason.length>CS_MAX_REASON)return CS_TEXT.COMP_REASON;
  if(cmd.scope!==undefined&&cmd.scope!==null&&cmd.scope!==''&&!STR_SCOPES.includes(cmd.scope as never))return 'Choose when the change applies: next day, tonight and later, or every open night.';
  return undefined;
};
const send=(op:'MarkStayComplimentary'|'RevokeStayComplimentary')=>async(c:CommandCtx)=>{
  const k=c.cmd;
  return {result:await c.api.command(op,{reservationId:resOf(text(k.id??k.booking)),reason:text(k.reason),scope:text(k.scope)||'today-next'})};
};
export const compStay:SyncArea={
  id:'comp-stay',
  loaders:[],
  commands:[
    {type:'STAY_COMPLIMENTARY',reload:['bookings','approvals'],precheck,send:send('MarkStayComplimentary')},
    {type:'STAY_COMPLIMENTARY_REVOKE',reload:['bookings','approvals'],precheck,send:send('RevokeStayComplimentary')},
  ],
};
