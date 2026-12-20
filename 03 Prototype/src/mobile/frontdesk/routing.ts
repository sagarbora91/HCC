// F8C phone · bill routing at check-in (SF-CONTRACT §2.2, §3, §4). Pure: turns "who pays the room / who pays the extras" into the existing
// SF commands (SF_FOLIO_OPEN / SF_ROUTE_SET / SF_FOLIO_REMOVE). Nothing here computes money; the commands validate every rule (limit, one company
// folio, group member, routes exclusive). Same wording as the desk dialog (features/folio/Split.tsx). A group master payer is not offered (SFQ-10).
import type {Booking,Command,State} from '../../domain/types';
import {sfFolios,sfIsSplit,sfRouteTarget,SF_PRIMARY,SF_ROUTE_CATEGORIES,type SFFolio,type SFRouteCategory} from '../../domain/streams/folio-split';
import {grpSlice} from '../../domain/streams/groups';

/** 'guest' | 'company:<account id>' | 'udhaar:<guest id>' (the value of a payer select). */
export type MfPayerKey=string;
export type MfRouting=Record<SFRouteCategory,MfPayerKey>;
export const MF_CATEGORY_LABEL:Record<SFRouteCategory,string>={room:'Room (nights, meal plan, room discounts)',extras:'Extras (laundry, food to room, services)'};
/** SF2B-GRPSPLIT (owner 2 Dec 2026, SFQ-10): a group member may be split; this is the note shown above the editor, not a refusal. */
export const MF_GROUP_MESSAGE='This stay is a member of a group block. Folio A follows the group’s billing; anything you route to another payer here is paid by that payer and never goes to the group master. The block’s own company cannot also pay a folio.';

/** 'person:<gstin>|<name>' = another guest in the party who pays a folio directly (the desk dialog's guest payer on folios B-D; GSTIN optional). */
export const mfPersonKey=(name:string,gstin=''):MfPayerKey=>`person:${gstin.trim().toUpperCase()}|${name.trim()}`;
export const mfPersonOf=(k:MfPayerKey):{name:string;gstin:string}|null=>{if(!k.startsWith('person:'))return null;const r=k.slice(7),i=r.indexOf('|');return {gstin:r.slice(0,i),name:r.slice(i+1)};};
export const mfPayerKey=(f:Pick<SFFolio,'payer'|'id'>):MfPayerKey=>f.payer.kind==='company'||f.payer.kind==='udhaar'?`${f.payer.kind}:${f.payer.ref??''}`:f.id!==SF_PRIMARY?mfPersonKey(f.payer.name,f.payer.gstin):'guest';
/** True for a member of a group block (informational: a member may be split, SFQ-10). */
export const mfIsGroupMember=(s:State,b:Booking):boolean=>grpSlice(s).blocks.some(blk=>blk.members.some(m=>m.booking===b.id));
/** The payer now routed for each category (guest when the stay is not split). */
export function mfCurrentRouting(b:Booking):MfRouting{
  const out={room:'guest',extras:'guest'} as MfRouting;
  if(!sfIsSplit(b))return out;
  for(const c of SF_ROUTE_CATEGORIES){const id=sfRouteTarget(b,c),f=sfFolios(b).find(x=>x.id===id);out[c]=f?mfPayerKey(f):'guest';}
  return out;
}
const kindRef=(k:MfPayerKey)=>{const i=k.indexOf(':');return i<0?{kind:k,ref:''}:{kind:k.slice(0,i),ref:k.slice(i+1)};};
const payerOf=(k:MfPayerKey)=>{const p=mfPersonOf(k);if(p)return {kind:'guest',name:p.name,...(p.gstin?{gstin:p.gstin}:{})};const {kind,ref}=kindRef(k);return {kind,ref};};
/** Why a choice cannot be applied (desk wording of SF_COMPANY_FOLIO), or ''. */
export function mfWantProblem(want:MfRouting):string{
  // Another guest in the party: desk rules (Split.tsx / SF_FOLIO_OPEN): a name of 2-120 characters, GSTIN blank or 15 characters.
  for(const c of SF_ROUTE_CATEGORIES){const p=mfPersonOf(want[c]);if(!p)continue;
    if(p.name.length<2||p.name.length>120)return 'Enter the name of the person who pays this folio (2 to 120 characters).';
    if(p.gstin&&!/^[0-9]{2}[A-Z0-9]{13}$/.test(p.gstin))return 'Enter a 15-character GSTIN or leave it blank.';}
  // SF2B-TWOCO (owner 2 Dec 2026, SFQ-14): room and extras may be paid by two different companies (one folio per company); nothing to refuse here.
  return '';
}
export function mfRoutingProblem(b:Booking,want:MfRouting):string{
  void b; // SF2B-TWOCO (SFQ-14): a second company folio is allowed, so the stay's existing company folios no longer limit the choice
  return mfWantProblem(want);
}
/**
 * The commands that turn the current routing into `want`, in a safe order: give categories back (a category is held by one folio only), remove
 * folios left empty, then add. Posted lines never move (SFQ-5): the routing applies to later postings only. `key` prefixes the idempotency keys.
 * SF2B-FU `cap` (the room company's per-night cap, paise): a number sets it, `null` clears it, undefined = untouched. It rides on the SF_FOLIO_OPEN / SF_ROUTE_SET the plan already emits for the
 * room company; a cap-only change emits ONE SF_ROUTE_SET of that folio with its routes unchanged; giving the room back from a capped folio ALWAYS carries `capPerNight:null` on that give-back (the cap of the old folio ends with it, audit finding 1); `cap` is only ever the cap of the folio that holds the room afterwards.
 */
export function mfRoutingPlan(b:Booking,want:MfRouting,key:string,reason='Set at phone check-in',cap?:number|null):Command[]{
  const have=mfCurrentRouting(b);const cmds:Command[]=[];
  const folios=sfFolios(b).map(f=>({id:f.id as string,key:mfPayerKey(f),cap:f.capPerNight,routes:[...f.routes] as SFRouteCategory[],empty:!b.lines.some(l=>l.folio===f.id)&&!b.receipts.some(r=>r.folio===f.id),existing:true}));
  const take=(f:typeof folios[number],c:SFRouteCategory)=>{f.routes=f.routes.filter(x=>x!==c);};
  const changed=SF_ROUTE_CATEGORIES.filter(c=>have[c]!==want[c]);
  // 1. give back
  for(const c of changed){const f=folios.find(x=>x.id!==SF_PRIMARY&&x.routes.includes(c));
    if(f){take(f,c);cmds.push({type:'SF_ROUTE_SET',id:b.id,folio:f.id,routes:[...f.routes],reason,...(c==='room'&&f.cap!==undefined?{capPerNight:null}:{}),key:`${key}:give:${f.id}:${c}`});}}
  // 2. folios that are now empty and unrouted are removed (SF2B-TWOCO: not one that a wanted payer still names — a swap between two companies reuses the folios, a removed letter is never reused).
  //    TN1 (R2): the removals are queued LAST (after the adds and the cap), so a save that fails halfway has not yet removed the old folio and `mfRoutingUndo` can give it its routes and cap back.
  const wanted=new Set(SF_ROUTE_CATEGORIES.map(c=>want[c]));
  const removals:Command[]=[];
  for(const f of folios)if(f.id!==SF_PRIMARY&&f.existing&&!f.routes.length&&f.empty&&!wanted.has(f.key)&&changed.length&&cmds.some(x=>x.folio===f.id))
    removals.push({type:'SF_FOLIO_REMOVE',id:b.id,folio:f.id,key:`${key}:rm:${f.id}`});
  const gone=new Set(removals.map(x=>x.folio as string));
  // 3. add: group the changed categories by wanted payer
  const byPayer=new Map<MfPayerKey,SFRouteCategory[]>();
  for(const c of changed)if(want[c]!=='guest')byPayer.set(want[c],[...(byPayer.get(want[c])??[]),c]);
  for(const [p,cats] of byPayer){
    const f=folios.find(x=>x.id!==SF_PRIMARY&&!gone.has(x.id)&&x.key===p);
    if(f){f.routes=[...f.routes,...cats];cmds.push({type:'SF_ROUTE_SET',id:b.id,folio:f.id,routes:[...f.routes],reason,key:`${key}:add:${f.id}`});}
    else{cmds.push({type:'SF_FOLIO_OPEN',id:b.id,payer:payerOf(p),routes:cats,reason,key:`${key}:open:${p}`});}
  }
  // SF2B-FU: the cap of the room company (undefined = untouched)
  if(cap!==undefined&&want.room.startsWith('company:')){
    const rf=folios.find(x=>x.id!==SF_PRIMARY&&!gone.has(x.id)&&x.key===want.room);
    const opening=cmds.find(x=>x.type==='SF_FOLIO_OPEN'&&x.key===`${key}:open:${want.room}`&&(x.routes as SFRouteCategory[]).includes('room'));
    if(opening){if(typeof cap==='number')opening.capPerNight=cap;}
    else if(rf&&rf.routes.includes('room')&&(cap===null?rf.cap!==undefined:cap!==rf.cap)){
      const set=cmds.find(x=>x.type==='SF_ROUTE_SET'&&x.folio===rf.id);
      if(set)set.capPerNight=cap;else cmds.push({type:'SF_ROUTE_SET',id:b.id,folio:rf.id,routes:[...rf.routes],reason,capPerNight:cap,key:`${key}:cap:${rf.id}`});
    }
  }
  return [...cmds,...removals];
}
/**
 * TN1 (note 12, R2): a save of the "who pays" card sends its steps one by one. When step `failedAt` fails, an earlier give-back that cleared the cap of the folio holding the room (it must: a folio without
 * the room cannot keep a cap) would leave that folio without its cap, to be typed again. This returns the commands that put such a folio back (its routes and its cap, one SF_ROUTE_SET each, latest first),
 * but only while nobody else holds the room (`now` = the booking as it stands after the failure); when a later step already gave the room to someone else the old cap legitimately ended.
 * A failed folio removal is never undone (the routing it follows already succeeded). `before` = the booking the plan was made from. The steps that opened or removed folios are not undone (nothing is lost by them; removals come last).
 */
export function mfRoutingUndo(before:Booking,cmds:Command[],failedAt:number,now:Booking|undefined):Command[]{
  const out:Command[]=[];
  if(!now||cmds[failedAt]?.type==='SF_FOLIO_REMOVE')return out; // TN1 A6: when only the last step (a folio removal) failed, the routing itself fully succeeded: nothing to put back
  const holder=(x:Booking)=>sfFolios(x).find(f=>f.id!==SF_PRIMARY&&!f.removedAt&&f.routes.includes('room'));
  for(let i=Math.min(failedAt,cmds.length)-1;i>=0;i--){
    const c=cmds[i];
    if(c.type!=='SF_ROUTE_SET'||c.capPerNight!==null||c.folio===SF_PRIMARY)continue;
    const f0=sfFolios(before).find(f=>f.id===c.folio);
    if(!f0||f0.capPerNight===undefined||!f0.routes.includes('room'))continue;
    const h=holder(now);
    if(h&&h.id!==f0.id)continue;
    out.push({type:'SF_ROUTE_SET',id:before.id,folio:f0.id,routes:[...f0.routes],reason:'Restored: a later step of the same save failed',capPerNight:f0.capPerNight,key:`${c.key}:undo`});
  }
  return out;
}
