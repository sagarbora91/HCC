// SF3 lane C2 qrsurvey (owner decision D-4, 19 Dec 2026): the guest QR survey page and the Owner / Manager card sheet.
// The guest scans a room card (hotel URL + '#/survey/<token>'), answers the same questions as the desk form on their own phone, no sign-in, no name, no mobile, no ID:
//   * phone-first: 48 px targets, 16 px text, one column (no sideways scroll at 360 px), the optional comment is 300 characters at most;
//   * the page shows "The survey is closed." while the Owner's switch meas.survey.qrPublic is off (the default) or the survey item is off;
//   * it carries no hotel data: no room number, no stay, no money, no staff name; the token is read from the address and sent only with the answers.
// main.tsx shows this page instead of the app when the address is '#/survey/<token>' (surveyTokenFromHash). Production: anonymous POST /api/v1/public/survey
// (Hcc.Api QrSurveyEndpoints.cs). Demo build: the same page runs the demo command MEAS_SURVEY_PUBLIC on this device's saved demo state.
import React,{useEffect,useRef,useState} from 'react';
import {Hotel} from 'lucide-react';
import type {ModalProps} from '../../app/registry';
import {useHcc} from '../../app/context';
import {printDocument} from '../../app/native';
import {GSV_PUBLIC_COMMENT_MAX,GSV_PUBLIC_CLOSED,GSV_PUBLIC_THANKS,GSV_QR_PUBLIC_KEY,GSV_GUEST_ADDRESS_KEY,gsvTokenOk,gsvGuestAddressProblem,gsvGuestBase} from '../../domain/streams/services';
import {qrSvg,QR_MAX_BYTES} from '../../domain/qr';
import {Empty} from '../../components/ui';
import {SCORES,Scale} from './SurveyForm';

export type PublicAnswers={overall:number;cleanliness:number;staff:number;value:number;breakfast?:number;recommend:number;comment?:string;consent:true};
export type SurveyResult={ok:true}|{ok:false;closed?:boolean;message:string};
export type SurveyApi={status():Promise<boolean>;submit(token:string,a:PublicAnswers):Promise<SurveyResult>};
export type Phase='loading'|'closed'|'form'|'sending'|'thanks';

export const SURVEY_HASH_PREFIX='#/survey/';
/** The token of an address like '#/survey/AbC…' (the shape is checked: letters, digits, '-' and '_', 16 to 32 characters); undefined when the address is not a survey address. */
export function surveyTokenFromHash(hash:string):string|undefined{
  if(!hash.startsWith(SURVEY_HASH_PREFIX))return undefined;
  let t='';
  try{t=decodeURIComponent(hash.slice(SURVEY_HASH_PREFIX.length).split(/[/?&]/)[0]);}catch{return '';} // a malformed % escape is not a token: the page still opens (closed / thanks), never blank
  return gsvTokenOk(t)?t:'';
}
/** The address a room card's QR code opens: this page's own address (the hotel server) + the token. */
export const surveyCardUrl=(base:string,token:string)=>base.split('#')[0]+SURVEY_HASH_PREFIX+token;

/** Presentational page: every phase can be rendered on its own (tests, review). */
export function GuestSurveyView({phase,message,onSubmit}:{phase:Phase;message?:string;onSubmit:(a:PublicAnswers)=>void}){
  const [v,setV]=useState<Record<string,number|undefined>>({});
  const [comment,setComment]=useState('');
  const [consent,setConsent]=useState(false);
  const set=(k:string)=>(n:number)=>setV(p=>({...p,[k]:n}));
  const ready=[...SCORES.map(x=>x[0]),'recommend'].every(k=>v[k]!==undefined)&&consent;
  const head=<header className="qs-head"><Hotel size={28} aria-hidden="true"/><strong>How was your stay?</strong></header>;
  if(phase==='loading')return <main className="qs-page" role="status" aria-live="polite">{head}<p>Just a moment…</p></main>;
  if(phase==='closed')return <main className="qs-page" role="status">{head}<p className="qs-note">{GSV_PUBLIC_CLOSED}</p></main>;
  if(phase==='thanks')return <main className="qs-page" role="status">{head}<p className="qs-note">{GSV_PUBLIC_THANKS}</p></main>;
  return <main className="qs-page">{head}
    <p>Five quick questions. We do not ask for your name, phone number or any ID.</p>
    {message&&<p className="qs-error" role="alert">{message}</p>}
    <form className="form qs-form" onSubmit={e=>{e.preventDefault();if(!ready||phase==='sending')return;
      onSubmit({overall:v.overall!,cleanliness:v.cleanliness!,staff:v.staff!,value:v.value!,...(v.breakfast!==undefined?{breakfast:v.breakfast}:{}),recommend:v.recommend!,
        ...(comment.trim()?{comment:comment.trim()}:{}),consent:true});}}>
      {SCORES.map(([k,l])=><Scale key={k} name={k} label={`${l} (1 poor, 5 excellent)`} value={v[k]} onChange={set(k)}/>)}
      <Scale name="breakfast" label="Breakfast (optional)" value={v.breakfast} onChange={set('breakfast')}/>
      <Scale name="recommend" label="How likely are you to recommend us? (0 no, 10 certainly)" min={0} max={10} value={v.recommend} onChange={set('recommend')}/>
      <label>Anything else? (optional, at most {GSV_PUBLIC_COMMENT_MAX} characters)
        <textarea name="comment" rows={3} maxLength={GSV_PUBLIC_COMMENT_MAX} value={comment} onChange={e=>setComment(e.target.value)}/></label>
      <label className="check"><input type="checkbox" checked={consent} onChange={e=>setConsent(e.target.checked)}/> I agree that these answers are kept (no name or ID is stored).</label>
      <button className="btn primary qs-send" disabled={!ready||phase==='sending'}>{phase==='sending'?'Sending…':'Send my answers'}</button>
    </form></main>;
}

/** Stateful page over an API (production: fetch; demo: the demo command). */
export function GuestSurveyPage({token,api}:{token:string;api:SurveyApi}){
  const [phase,setPhase]=useState<Phase>('loading');const [message,setMessage]=useState<string|undefined>();
  const live=useRef(true);
  useEffect(()=>{live.current=true;api.status().then(o=>{if(live.current)setPhase(o?'form':'closed');},()=>{if(live.current){setPhase('form');setMessage('The hotel server could not be reached. Check that your phone is on the hotel Wi-Fi.');}});return()=>{live.current=false;};},[api]);
  const submit=(a:PublicAnswers)=>{setPhase('sending');setMessage(undefined);
    api.submit(token,a).then(r=>{if(!live.current)return;if(r.ok)setPhase('thanks');else if(r.closed)setPhase('closed');else{setPhase('form');setMessage(r.message);}},
      ()=>{if(live.current){setPhase('form');setMessage('The answers could not be sent. Please try again.');}});};
  return <GuestSurveyView phase={phase} message={message} onSubmit={submit}/>;
}

const newKey=()=>globalThis.crypto?.randomUUID?.()??'k'+Date.now().toString(36)+Math.random().toString(36).slice(2);
/** Production adapter: the anonymous routes of the hotel server, same origin as the page. */
export function serverSurveyApi(base=''):SurveyApi{
  return {
    async status(){const r=await fetch(base+'/api/v1/public/survey/status',{cache:'no-store'});if(r.status===404)return false;if(!r.ok)throw new Error('status');return (await r.json()).open===true;},
    async submit(token,a){
      const r=await fetch(base+'/api/v1/public/survey',{method:'POST',cache:'no-store',headers:{'Content-Type':'application/json','Idempotency-Key':newKey()},body:JSON.stringify({token,...a})});
      if(r.ok)return {ok:true};
      const body=await r.json().catch(()=>({})) as {message?:string};
      if(r.status===404)return {ok:false,closed:true,message:GSV_PUBLIC_CLOSED};
      return {ok:false,message:body.message||'The answers could not be sent. Please try again.'};
    },
  };
}

/** Demo-build adapter: runs MEAS_SURVEY_PUBLIC on this device's saved demo state (the guest has no session; the demo needs a user only to call execute()). */
export function demoSurveyApi(deps:{load:()=>Promise<{state:import('../../domain/types').State}>;save:(s:import('../../domain/types').State)=>unknown;
  execute:(s:import('../../domain/types').State,uid:string,cmd:Record<string,unknown>&{type:string})=>import('../../domain/types').State;uid:string}):SurveyApi{
  return {
    async status(){const {state}=await deps.load();return state.configX?.values?.[GSV_QR_PUBLIC_KEY]===true;},
    async submit(token,a){
      const {state}=await deps.load();
      try{deps.save(deps.execute(state,deps.uid,{type:'MEAS_SURVEY_PUBLIC',token,key:'qr:'+newKey(),...a}));return {ok:true};}
      catch(e){const err=e as {code?:string;message?:string};
        return err.code==='NOT_FOUND'?{ok:false,closed:true,message:GSV_PUBLIC_CLOSED}:{ok:false,message:err.message||'The answers could not be sent.'};}
    },
  };
}

// ───────────────────────── staff: the room cards (Owner / Manager) ─────────────────────────
/** The confirmation before a card is renewed: the printed card in the room stops working at once. */
export function RenewConfirm({room,busy,onYes,onNo}:{room:string;busy:boolean;onYes:()=>void;onNo:()=>void}){
  return <div className="qs-confirm" role="alertdialog" aria-label={`Renew the card of room ${room}`}>
    <p><strong>Renew the card of room {room}?</strong> The printed card now in room {room} stops working at once: guests who scan it see the thanks, but their answers are dropped. Print the new card and put it in the room.</p>
    <div className="modal-actions"><button type="button" className="btn primary" disabled={busy} onClick={onYes}>Yes, renew room {room}</button>
      <button type="button" className="btn" onClick={onNo}>No, keep it</button></div></div>;
}
const when=(t?:string)=>t?t.replace('T',' '):'never';
/** Modal 'meas-survey-cards': make the cards, renew one room (after a confirmation), print the sheet (one card per room: room number, QR code, address) and see how each card is used. */
export function MeasSurveyCards({}:ModalProps){
  const {s,run,busy,closeModal}=useHcc();
  const tokens=s.measX?.surveyTokens??{};const info=s.measX?.surveyInfo??{};
  const rooms=[...s.rooms].sort((a,b)=>a.id.localeCompare(b.id,undefined,{numeric:true}));
  const [renew,setRenew]=useState<string|undefined>();
  const configured=s.configX?.values?.[GSV_GUEST_ADDRESS_KEY];
  const problem=gsvGuestAddressProblem(configured); // the address comes from Master configuration, never from this browser's address bar
  const base=problem?'':gsvGuestBase(String(configured));
  const open=s.configX?.values?.[GSV_QR_PUBLIC_KEY]===true;
  const made=rooms.filter(r=>tokens[r.id]).length;
  const day=s.clock.slice(0,10);
  const issue=(rotate:string[])=>run({type:'MEAS_SURVEY_CARDS_ISSUE',rotate},rotate.length?`Card of room ${rotate.join(', ')} renewed.`:'Survey cards made.');
  return <><div className="modal-heading"><h2>Room survey cards</h2>
    <p>One card per room. The QR code opens the guest survey on the hotel network; it names the room only, never a guest. {open
      ?<>The guest page is <strong>open</strong>: guests can answer without signing in. The Owner can close it with “Guest QR survey page accepts answers without a sign-in” in Master configuration › Measurement reports.</>
      :<>The guest page is <strong>closed</strong> until the Owner switches “Guest QR survey page accepts answers without a sign-in” on in Master configuration › Measurement reports.</>}</p>
    {problem?<p className="qs-error" role="alert">{problem}</p>:<p className="qs-note">Guests will open <strong>{base}</strong> — check that this is the address a guest's phone reaches on the hotel Wi-Fi.</p>}</div>
    <div className="modal-actions"><button type="button" className="btn primary" disabled={busy||!!problem||made===rooms.length} onClick={()=>void issue([])}>Make the missing cards ({rooms.length-made})</button>
      <button type="button" className="btn" disabled={!made||!!problem} onClick={()=>void printDocument()}>Print the cards</button>
      <button type="button" className="btn" onClick={closeModal}>Close</button></div>
    {renew&&<RenewConfirm room={renew} busy={busy} onYes={()=>{const r=renew;setRenew(undefined);void issue([r]);}} onNo={()=>setRenew(undefined)}/>}
    {made===0?<Empty title="No cards yet" body="Make the cards first."/>:
      <div className="qs-cards" data-print-title="Room survey cards">{rooms.filter(r=>tokens[r.id]).map(r=>{
        const url=problem?'':surveyCardUrl(base,tokens[r.id]);const i=info[r.id];const today=i&&(i.day===undefined||i.day===day);
        return <section key={r.id} className="qs-card" aria-label={`Room ${r.id}`}>
          <h3>Room {r.id}</h3>
          {!problem&&url.length<=QR_MAX_BYTES?<div className="qs-qr" dangerouslySetInnerHTML={{__html:qrSvg(url,168)}}/>:<p className="qs-note">{problem?'No address yet.':'The address is too long for the QR code. Use a shorter server name.'}</p>}
          <p className="qs-ask">Scan to tell us how your stay was. No name or ID needed.</p>
          <p className="qs-url">{url}</p>
          <dl className="qs-stats">
            <dt>Made</dt><dd>{when(i?.made)}</dd><dt>Renewed</dt><dd>{when(i?.renewed)}</dd><dt>Last used</dt><dd>{when(i?.last)}</dd>
            <dt>Today (server day, new day at 05:30 hotel time)</dt><dd>{today?i!.accepted:0} accepted · {today?i!.refused:0} dropped over the daily cap</dd>
            <dt>Old card tried</dt><dd>{i?.retiredAttempts??0} times since the renewal</dd>
          </dl>
          <button type="button" className="btn qs-renew" disabled={busy} onClick={()=>setRenew(r.id)}>Renew this card</button>
        </section>;})}</div>}</>;
}
