// FX-MERGE-UI · Customers 360 "Possible duplicates" in the production sync layer.
//   server  GET /customers/duplicates · /customers/merges · /customers/profile?key=   POST /commands/ProposeCustomerMerge | DecideCustomerMerge
//           (Hcc.Api CustomersEndpoints, contracts Hcc.Contracts/Customers; right PERM-CRM-003 = Owner and Manager, both steps, maker-checker)
// Slice customerMergeX: `server.pairs` = the server's groups cut into pairs (suggested survivor against each other member), `merges` = the merge requests.
// Keys are the server's opaque ck_ tokens (never a phone number); phone and e-mail arrive masked for readers without contact rights and stay masked.
// SF3-SMALLFIX (D-6): "Not the same person" is a server command now: CUSTMERGE_DISMISS = DismissCustomerMergePair (the pair is not in /customers/duplicates again), CUSTMERGE_UNDISMISS =
// ReverseCustomerMergeDismissal (Owner). The live dismissals come with /customers/duplicates (`dismissed`), so the Owner can restore one.
// A role without PERM-CRM-003 sends no GET (the slice says canMerge:false and the screen shows no list and no action).
import {HccClientError} from '../errors';
import type {PairProfile} from '../../features/customers/profile-source';
import {protoUserId,utcToClock} from './map';
import type {SyncArea,LoaderCtx} from './types';
import type {CMXSlice,CMXMember,CMXPair,CMXMerge,CMXReason,CMXDismissal} from '../../domain/streams/customer-merge';
import {cmxPairId} from '../../domain/streams/customer-merge';

const text=(v:unknown)=>String(v??'').trim();

export type SrvSummary={key:string;name:string;phone:string;email:string|null;masked:boolean;stays:number;completedStays:number;nights:number;lifetimePaise:number|null;lastStay:string|null;
  inHouse:boolean;tags:string[];legacyStays?:number;firstStay?:string|null};
export type SrvGroup={reason:string;customers:SrvSummary[];suggestedSurvivor:string};
export type SrvDismissal={dismissalId:number;keyA:string;keyB:string;nameA:string;nameB:string};
export type SrvProfile={preferences:string|null;notes:{body:string}[];tags:string[]};
export type SrvMerge={mergeId:number;sourceKey:string;targetKey:string;sourceName:string;targetName:string;reason:string;status:string;proposedBy:number;proposedUtc:string;
  decidedBy:number|null;decidedUtc:string|null;decisionNote:string|null;version:string};

/** The pair compare's on-demand read (profile-source.ts): preferences, notes and tags of one customer. */
export const pairProfileFromServer=(p:SrvProfile):PairProfile=>({preferences:text(p.preferences),notes:(p.notes??[]).map(n=>text(n.body)).filter(Boolean).join(' | '),tags:p.tags??[]});
const memberOf=(c:SrvSummary,p?:SrvProfile):CMXMember=>({key:c.key,name:c.name,phone:c.phone||'—',email:c.email??'',stays:c.completedStays+(c.legacyStays??0),allStays:c.stays+(c.legacyStays??0),nights:c.nights,
  ...(c.firstStay?{firstStay:c.firstStay}:{}),...(c.lastStay?{lastStay:c.lastStay}:{}),...(c.lifetimePaise!==null&&c.lifetimePaise!==undefined?{lifetime:c.lifetimePaise}:{}),
  tags:[...new Set([...(c.tags??[]),...(p?.tags??[])])],...(p?{preferences:text(p.preferences),notes:(p.notes??[]).map(n=>text(n.body)).filter(Boolean).join(' | ')}:{}),inHouse:c.inHouse});
/** Server groups → pairs (suggested survivor against every other member). `profiles` by token. Pure; tested. */
export function cmxPairsFromServer(groups:SrvGroup[],profiles:Record<string,SrvProfile|undefined>={}):CMXPair[]{
  const out=new Map<string,CMXPair>();
  for(const g of groups){
    const reason:CMXReason=g.reason==='email'?'email':'name-without-phone';
    const best=g.customers.find(c=>c.key===g.suggestedSurvivor)??g.customers[0];
    for(const c of g.customers){
      if(!best||c.key===best.key)continue;
      const id=cmxPairId(best.key,c.key);if(out.has(id))continue;
      const [x,y]=best.key<c.key?[best,c]:[c,best];
      out.set(id,{id,reason,a:memberOf(x,profiles[x.key]),b:memberOf(y,profiles[y.key]),suggested:best.key});
    }
  }
  return [...out.values()];
}
export const cmxMergeFromServer=(m:SrvMerge):CMXMerge=>({id:String(m.mergeId),source:m.sourceKey,target:m.targetKey,sourceName:m.sourceName,targetName:m.targetName,reason:m.reason,
  status:m.status==='Approved'?'Approved':m.status==='Rejected'?'Rejected':'Pending',proposedBy:protoUserId(m.proposedBy),proposedAt:utcToClock(m.proposedUtc),
  ...(m.decidedBy!==null&&m.decidedBy!==undefined?{decidedBy:protoUserId(m.decidedBy)}:{}),...(m.decidedUtc?{decidedAt:utcToClock(m.decidedUtc)}:{}),...(m.decisionNote?{note:m.decisionNote}:{}),version:m.version});

async function loadMerge(c:LoaderCtx):Promise<CMXSlice>{
  const out:CMXSlice={aliases:{},merges:[],dismissed:[],seq:0,server:{canMerge:false,pairs:[]}};
  if(!c.mayRead('GET /customers/duplicates','GET /customers/merges'))return out;
  const dups=await c.api.get<{groups:SrvGroup[];dismissed?:SrvDismissal[]|null}>('/customers/duplicates');
  const merges=await c.api.get<{merges:SrvMerge[]}>('/customers/merges');
  const groups=dups.groups??[];
  // Preferences and notes are NOT read here (each profile read is a full customer scan on the server): the compare loads the two of an opened pair.
  out.merges=(merges.merges??[]).map(m=>{c.ids.setVersion('custMerge',String(m.mergeId),m.version);return cmxMergeFromServer(m);})
    .sort((a,b)=>(a.status==='Pending'?0:1)-(b.status==='Pending'?0:1)||b.proposedAt.localeCompare(a.proposedAt)).slice(0,60);
  const dismissed:CMXDismissal[]=(dups.dismissed??[]).map(d=>({id:String(d.dismissalId),nameA:text(d.nameA),nameB:text(d.nameB)}));
  out.server={canMerge:true,pairs:cmxPairsFromServer(groups),...(dismissed.length?{dismissed}:{})};
  return out;
}

export const customerMerge:SyncArea={
  id:'customer-merge',
  loaders:[{slice:'customerMergeX',async load(c){return loadMerge(c);}}],
  commands:[
    {type:'CUSTMERGE_PROPOSE',reload:['customerMergeX'],
      precheck:cmd=>text(cmd.source)&&text(cmd.target)?(text(cmd.source)===text(cmd.target)?'Choose two different customers.':undefined):'Choose two customers.',
      async send(c){await c.api.command('ProposeCustomerMerge',{sourceKey:text(c.cmd.source),targetKey:text(c.cmd.target),reason:text(c.cmd.reason)});}},
    {type:'CUSTMERGE_DECIDE',reload:['customerMergeX'],
      async send(c){
        const id=text(c.cmd.id),version=c.ids.version('custMerge',id);
        if(!version||!/^\d+$/.test(id))throw new HccClientError('VALIDATION','This merge request has not been loaded. Refresh and try again.');
        await c.api.command('DecideCustomerMerge',{mergeId:Number(id),approve:c.cmd.approve===true,note:text(c.cmd.note)||undefined},{expectedVersion:version});}},
    // SF3-SMALLFIX (D-6): "Not the same person" and its reversal by the Owner (both idempotent on the server).
    {type:'CUSTMERGE_DISMISS',reload:['customerMergeX'],
      precheck:cmd=>text(cmd.a)&&text(cmd.b)&&text(cmd.a)!==text(cmd.b)?undefined:'Choose two different customers.',
      async send(c){await c.api.command('DismissCustomerMergePair',{keyA:text(c.cmd.a),keyB:text(c.cmd.b)});}},
    {type:'CUSTMERGE_UNDISMISS',reload:['customerMergeX'],
      async send(c){
        const id=text(c.cmd.id);
        if(!/^\d+$/.test(id))throw new HccClientError('VALIDATION','This decision has not been loaded. Refresh and try again.');
        await c.api.command('ReverseCustomerMergeDismissal',{dismissalId:Number(id)});}},
  ],
};
