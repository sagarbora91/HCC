// Room keys — the Encoder tab (status for every key user; register / new token for Manager / Owner, PERM-KEY-004) and the dialog 'key-encoder'
// (id = encoder ID to give it a new token, no id to register one). The token is shown once: it lives only in the dialog's own component state,
// so closing the dialog drops it. It is never stored in the app state, the read cache or the audit text.
import React,{useState} from 'react';
import {Copy,Plus,RefreshCw,FlaskConical,Play,Clock} from 'lucide-react';
import {useHcc} from '../../app/context';
import type {ModalProps} from '../../app/registry';
import {keyCanRead,keyCanConfigure,keySlice,keyEncoderOnline,keyEncoders,KEY_ENCODER_ID,KEY_RESULT_HINT} from '../../services/mock';
import {Empty,Pill} from '../../components/ui';
import {ModalFrame,ScrollPanel} from '../../components/fit';
import {getSyncRuntime} from '../../clients/sync/instance'; // production build only: the token is the server's command result
import {keyRegisterNext} from '../../clients/sync/keys';

const when=(at:string)=>at.slice(0,10)+' '+at.slice(11,16);
/** Demo only: a token of the server's shape (48 hex), made here because the prototype has no server. */
const demoToken=()=>Array.from(crypto.getRandomValues(new Uint8Array(24)),b=>b.toString(16).padStart(2,'0')).join('');

export function EncoderTab(){
  const {s,uid,open}=useHcc();
  const cfg=keyCanConfigure(s,uid),list=keyEncoders(s);
  const queued=keySlice(s).jobs.filter(j=>j.state==='queued'||j.state==='picked'||j.state==='waiting_card').length;
  return <ScrollPanel label="Encoder" title="Front-desk encoder"
    actions={cfg?<button className="btn primary" onClick={()=>open({type:'key-encoder'})}><Plus size={14}/>Register encoder</button>:undefined}>
    <div className="key-enc-card"><div className="padded key-enc">
      <p>{queued} job{queued===1?'':'s'} waiting.{keyEncoderOnline(s)?' The agent is polling the server.':' '+KEY_RESULT_HINT.EncoderOffline}</p>
      {list.length?<div className="table-wrap"><table><thead><tr><th>Encoder ID</th><th>PC name</th><th>Status</th><th>Last contact</th><th>Adapter</th><th>Detail</th>{cfg&&<th/>}</tr></thead>
        <tbody>{list.map(e=><tr key={e.id}><td><strong>{e.id}</strong></td><td>{e.pcName}</td><td><Pill tone={e.online?'green':'orange'}>{e.online?'Online':'Offline'}</Pill></td>
          <td>{e.lastSeen?when(e.lastSeen):'never'}</td><td>{e.adapter??'—'}</td><td>{e.detail??'—'}</td>
          {cfg&&<td><button className="btn" onClick={()=>open({type:'key-encoder',id:e.id})}><RefreshCw size={14}/>New token</button></td>}</tr>)}</tbody></table></div>
        :<Empty title="No encoder registered" body={cfg?'Register the front-desk PC to get its token.':'Ask a Manager or the Owner to register the front-desk PC.'}/>}
      {process.env.HCC_BUILD!=='production'&&cfg&&<DemoEncoder/>}
    </div></div></ScrollPanel>;}

function DemoEncoder(){
  const {s,run,busy}=useHcc();const x=keySlice(s),on=keyEncoderOnline(s);
  return <>
    <h3><FlaskConical size={15}/> Simulated encoder (demo only, the keyagent mock)</h3>
    <div className="key-actions">
      <button className="btn" disabled={busy} onClick={()=>run({type:'KEY_ENCODER',online:!on},on?'Agent offline':'Agent online',{})}>{on?'Take agent offline':'Bring agent online'}</button>
      <button className="btn" disabled={busy} onClick={()=>run({type:'KEY_AGENT_STEP',stage:'pick'},'Picked',{})}><Play size={14}/>Pick up job</button>
      <button className="btn" disabled={busy} onClick={()=>run({type:'KEY_AGENT_STEP',stage:'wait'},'Waiting for card',{})}>Wait for card</button>
      <button className="btn primary" disabled={busy} onClick={()=>run({type:'KEY_AGENT_STEP'},'Encoder ran the job',{})}>Finish job</button>
      <button className="btn" disabled={busy} onClick={()=>run({type:'KEY_CLOCK',minutes:3},'Clock +3 min',{})}><Clock size={14}/>+3 min</button>
    </div>
    <div className="key-actions">
      <label className="key-check"><input type="checkbox" checked={x.sim.cardPresent} onChange={e=>run({type:'KEY_SIM',cardPresent:e.target.checked},'Saved',{})}/>Card on the encoder</label>
      <label className="key-check"><input type="checkbox" checked={!!x.sim.occupiedNext} onChange={e=>run({type:'KEY_SIM',occupiedNext:e.target.checked},'Saved',{})}/>BIS says room occupied</label>
      <label className="key-check"><input type="checkbox" checked={x.sim.failNext} onChange={e=>run({type:'KEY_SIM',failNext:e.target.checked},'Saved',{})}/>Fail the next write</label>
      <label className="key-check"><input type="checkbox" checked={x.sim.supportsExtend} onChange={e=>run({type:'KEY_SIM',supportsExtend:e.target.checked},'Saved',{})}/>Extend is mapped in BIS</label>
    </div>
    <small>Real adapter: extend / reactivate through the BIS screen is not mapped yet and returns NotSupported until it is mapped at the front desk. Everything else works against this simulated encoder.</small>
  </>;}

export function KeyEncoderModal({id}:ModalProps){
  const {s,uid,run,busy,closeModal,setDirty}=useHcc();
  const current=id?keyEncoders(s).find(e=>e.id===id):undefined;
  const [encoderId,setEncoderId]=useState(id??'FRONTDESK-1');
  const [pcName,setPcName]=useState(current?.pcName??'');
  const [shown,setShown]=useState<{encoderId:string;token:string}|null>(null);
  const [error,setError]=useState('');const [copied,setCopied]=useState('');const [sending,setSending]=useState(false);
  const [nonce]=useState(()=>Date.now().toString(36));const [attempt,setAttempt]=useState(0);
  const [forced,setForced]=useState(false);const [lostId,setLostId]=useState(''); // the encoder ID of a try that got no answer
  if(!keyCanRead(s,uid)||!keyCanConfigure(s,uid))return <Empty title="No access" body="Only a Manager or the Owner can register an encoder."/>;
  const replace=!!id||forced;
  const reveal=(encoder:string,token:string)=>{setShown({encoderId:encoder,token});setDirty(true);}; // closing now asks first: the token cannot be shown again
  async function save(e:React.FormEvent){
    e.preventDefault();if(sending||busy)return;
    const eid=encoderId.trim(),pc=pcName.trim();
    if(!KEY_ENCODER_ID.test(eid)){setError('Encoder ID is 3-40 letters, digits or dashes (e.g. FRONTDESK-1).');return;}
    if(!pc){setError('Enter the PC name.');return;}
    setError('');setSending(true);
    const cmd={type:'KEY_ENCODER_REGISTER',encoderId:eid,pcName:pc,replace,key:`key-encoder:${eid}:${nonce}:${attempt}`};
    try{
      if(process.env.HCC_BUILD==='production'){
        const next=keyRegisterNext(await getSyncRuntime().run(cmd),!!lostId&&lostId.toLowerCase()===eid.toLowerCase());
        if('token' in next){reveal(eid,next.token);return;}
        // A definite answer makes the next try a new request; a lost one keeps the key, so the server does not do it twice.
        setError(next.error);if(next.lost)setLostId(eid);if(next.replace)setForced(true);if(next.fresh)setAttempt(attempt+1);
      }else if(await run(cmd,replace?'Token replaced':'Encoder registered',{}))reveal(eid,demoToken());
    }finally{setSending(false);}
  }
  const copy=async()=>{try{await navigator.clipboard.writeText(shown!.token);setCopied('Copied.');}catch{setCopied('Copy failed: select the token and copy it.');}};
  const done=()=>{setDirty(false);setShown(null);closeModal();};

  if(shown)return <div className="form key-encoder">
    <ModalFrame heading={<><h2>Token for {shown.encoderId}</h2><p>Shown only this once.</p></>}
      actions={<button type="button" className="btn primary" onClick={done}>Done</button>}>
      <div className="key-token"><input readOnly aria-label="Encoder token" value={shown.token} onFocus={e=>e.target.select()}/>
        <button type="button" className="btn" onClick={()=>{void copy();}}><Copy size={14}/>Copy</button></div>
      <p role="status">{copied}</p>
      <p>On the front-desk PC, type the hotel server address and the encoder ID <strong>{shown.encoderId}</strong> in the Key Agent setup.</p>
      <p>Then, signed in as the front-desk Windows user, open <strong>Start › HCC Key Agent › “1 Enter token”</strong> and paste the token. After that, open <strong>“2 Check status”</strong>.</p>
      <p className="muted">If you lose the token, make a new one here.</p>
      {process.env.HCC_BUILD!=='production'&&<p className="muted">Demo token: no real server accepts it.</p>}
    </ModalFrame></div>;

  return <form className="form key-encoder" onSubmit={save}>
    <ModalFrame heading={<h2>{replace?`New token for ${id??encoderId.trim()}`:'Register encoder'}</h2>}
      actions={<><button type="button" className="btn" onClick={closeModal}>Cancel</button>
        <button type="submit" className={'btn '+(replace?'danger':'primary')} disabled={busy||sending}>{replace?'Replace token':'Register encoder'}</button></>}>
      {replace&&<p className="key-note key-warn" role="alert">The old token stops working at once. Key cards cannot be made until the new token is entered on the front-desk PC.</p>}
      {!replace&&<label>Encoder ID<input value={encoderId} maxLength={40} onChange={e=>setEncoderId(e.target.value)}/></label>}
      <label>PC name<input value={pcName} maxLength={80} placeholder="e.g. FRONT-PC" onChange={e=>setPcName(e.target.value)}/></label>
      {error&&<p className="key-fail" role="alert">{error}</p>}
    </ModalFrame></form>;}
