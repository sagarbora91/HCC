// Room keys — the key panel of a booking (modal 'key-panel', id = booking ID): encoder badge, counts, active cards, Issue key / Re-issue / Extend / Reactivate /
// Lost card / Cancel / Read, the card-expiry warning, the manual-key fallback and the booking's key jobs.
import React,{useState} from 'react';
import {KeyRound,RefreshCw,CalendarPlus,Power,AlertTriangle,XCircle,ScanLine,HandHelping,Cpu} from 'lucide-react';
import {useHcc} from '../../app/context';
import type {ModalProps} from '../../app/registry';
import type {Booking,State} from '../../services/mock';
import {keyCanRead,keyCanIssue,keyCanCancel,keyCounts,keyCountLine,keyActiveCards,keyJobsOf,keyJobState,keyJobOpen,keyEncoderOnline,keyLockOf,keyCardExpiry,keyFolioCheckout,keyMismatchWarning,
  KEY_EVENT_LABEL,KEY_REASON_LABEL,KEY_STATE_LABEL,KEY_WRITTEN_LATE,KEY_PART_WRITTEN,KEY_WRONG_CARD,keyWrongCards,KEY_LOST_NOTE,keyEventText,keyCardsText,keyExtraBase,keyCountMore,KEY_MAX_CARDS,KEY_REASONS,KEY_RESULT_HINT,
  keyLiveRooms,keyPanelNotice,keyRowNote,KEY_MANUAL_NOTE_MAX} from '../../services/mock';
import type {KEYReason,KEYJob} from '../../services/mock';
import {Empty,Pill} from '../../components/ui';
import {useKeyRefresh} from './useKeyRefresh';

export const keyUserName=(s:State,id?:string)=>s.users.find(u=>u.id===id)?.name.split(' · ')[0]??id??'—';
const when=(at:string)=>at.slice(0,10)+' '+at.slice(11,16);

export function EncoderBadge(){
  const {s}=useHcc();const on=keyEncoderOnline(s);
  return <span className={'pill key-badge '+(on?'key-on':'key-off')} role="status" title="Chabi encoder / Key encoder"><Cpu size={13}/>{on?'Encoder online':'Encoder offline'}</span>;}

export function KeyStatePill({j}:{j:KEYJob}){
  const {s}=useHcc();const st=keyJobState(s,j);
  if(j.wrong)return <span className="pill key-st key-st-failed">{KEY_WRONG_CARD}</span>;
  if(j.writtenLate||j.partWritten)return <span className="pill key-st key-st-waiting_card">{j.partWritten?KEY_PART_WRITTEN:KEY_WRITTEN_LATE}</span>;
  return <span className={'pill key-st key-st-'+st}>{st==='failed'&&j.code?j.code:KEY_STATE_LABEL[st].split(' (')[0]}</span>;}

/** Button in the booking / folio dialog action row (registered as bookingActions). */
export function KeyBookingAction({b}:{b:Booking}){
  const {s,uid,open}=useHcc();
  // Also after check-out or a room change while a card is still recorded, so it can be cancelled (it blocks Close day).
  if((b.status!=='In house'&&!keyActiveCards(s,b.id).length&&!keyWrongCards(s,b.id).length)||!keyCanRead(s,uid))return null;
  return <button className="btn subtle" onClick={()=>open({type:'key-panel',id:b.id})}><KeyRound size={15}/>Room key</button>;}

export function KeyPanelModal({id}:ModalProps){
  const {s,uid,run,busy,closeModal}=useHcc();
  const b=s.bookings.find(b=>b.id===id);
  const [reason,setReason]=useState<KEYReason|''>('');const [validTo,setValidTo]=useState('');const [note,setNote]=useState('');const [extraCards,setExtraCards]=useState(1);
  useKeyRefresh(!!b&&keyCanRead(s,uid));
  if(!b||!keyCanRead(s,uid))return <Empty title="Room key unavailable" body="Keys are for front-desk staff and managers."/>;
  const issue=keyCanIssue(s,uid)&&b.status==='In house',base=keyExtraBase(s,b.id),cancel=keyCanCancel(s,uid),online=keyEncoderOnline(s),lock=keyLockOf(s,b.room);
  const bc=keyCounts(s,{booking:b.id}),rc=keyCounts(s,{room:b.room}),cards=keyActiveCards(s,b.id),wrong=keyWrongCards(s,b.id),jobs=keyJobsOf(s,b.id),rooms=keyLiveRooms(s,b.id);
  const lastDay=validTo||b.departure;
  const warn=keyMismatchWarning(lastDay,keyFolioCheckout(s));
  const open1=jobs.find(j=>keyJobOpen(s,j));
  const notice=keyPanelNotice(s,b.id);
  // No command names its own idempotency key: the app makes one per press, and keeps it only for a retry after a lost answer.
  const send=(event:string,r?:KEYReason)=>run({type:'KEY_REQUEST',booking:b.id,event,reason:r??(reason||undefined),validTo:validTo||undefined},'Key request sent',{});
  const extra=()=>run({type:'KEY_REQUEST',booking:b.id,event:'issued',extraCard:true,cards:extraCards,validTo:validTo||undefined},'Extra card request sent',{});
  // A lost or damaged card replaced by hand keeps the reason of the re-issue that has just failed.
  const failedReason=jobs[0]?.event==='reissued'&&keyJobState(s,jobs[0])==='failed'?jobs[0].reason:undefined;
  const manual=()=>{const replace=cards.length>0;return run({type:'KEY_MANUAL',booking:b.id,event:replace?'reissued':'issued',reason:replace?(reason||failedReason||'other'):undefined,note},'Recorded: key issued manually',{});};
  const manualExtra=()=>run({type:'KEY_MANUAL',booking:b.id,event:'issued',extraCard:true,cards:extraCards,note},'Recorded: extra card issued manually',{});
  const returned=(room?:string)=>run({type:'KEY_MANUAL',booking:b.id,event:'cancelled',roomNo:room,note},'Recorded: key returned / cancelled by hand',{});
  const cancelKey=(room:string)=>run({type:'KEY_CANCEL',booking:b.id,roomNo:room},'Cancel request sent');
  const blocked=!lock.hasLock;
  const noReason=!reason;
  const several=rooms.length>1,cancelRooms=rooms.length?rooms:[b.room];
  const extraEnds=base?.to.replace('T',' ');
  return <div className="form key-panel">
    <div className="modal-heading"><h2>Room key · room {b.room}</h2><p>{b.guest} · {b.id} · stay {b.arrival} to {b.departure}</p></div>
    <div className="key-top"><EncoderBadge/><span className="key-counts" aria-label="Key counts for this booking">{keyCountLine(bc)}{keyCountMore(bc)}</span>
      <small>Room {b.room} so far: {keyCountLine(rc)}{keyCountMore(rc)}{bc.cancelled||bc.read?` · Cancelled ${bc.cancelled}, Read ${bc.read}`:''}</small></div>
    <div className="key-notes">
      {blocked&&<div className="key-note" role="status"><AlertTriangle size={16}/><span>{KEY_RESULT_HINT.NoLockRoom} {lock.note?`(${lock.note})`:''}</span></div>}
      {!online&&!blocked&&<div className="key-note" role="status"><AlertTriangle size={16}/><span>{KEY_RESULT_HINT.EncoderOffline}</span></div>}
      {warn&&<div className="key-note key-warn" role="alert"><AlertTriangle size={16}/><span>{warn}</span></div>}
    </div>
    <div className="key-grid">
      <section className="key-box key-have"><h3>Active cards</h3>
        {cards.length?<ul className="key-cards" tabIndex={0} aria-label="Active card list">{cards.map(c=><li key={c.id}><strong>{c.cardNo??'manual'}</strong> · room {c.room} · valid until {c.to.replace('T',' ')} {c.extraCard&&<Pill tone="neutral">extra card</Pill>} <Pill tone={c.status==='manual'||c.writtenLate||c.partWritten?'orange':'green'}>{c.partWritten?KEY_PART_WRITTEN:c.writtenLate?KEY_WRITTEN_LATE:c.status==='manual'?'issued manually':'active'}</Pill></li>)}</ul>:<p className="muted">No active card yet.</p>}
        {wrong.map(c=><p key={c.id} className="key-fail" role="alert"><strong>{c.cardNo??'card'}</strong> · room {c.room} · {KEY_WRONG_CARD}</p>)}
        {open1&&<p className="key-live" role="status"><strong>{KEY_STATE_LABEL[keyJobState(s,open1)]}</strong> · {keyEventText(open1)}</p>}
        {notice&&<p className="key-fail" role="status">{notice.hint&&<strong>{notice.hint}</strong>}{notice.detail&&<span className="key-detail">{notice.detail}</span>}</p>}
      </section>
      <section className="key-box key-act"><h3>Action</h3>
        <div className="key-fields">
          <label>Valid until<input type="date" value={validTo} min={s.date} onChange={e=>setValidTo(e.target.value)}/><small>Default: stay departure {b.departure} (card ends {keyCardExpiry(lastDay).replace('T',' ')})</small></label>
          <label>Reason (re-issue, extend, reactivate)<select value={reason} onChange={e=>setReason(e.target.value as KEYReason|'')}><option value="">Choose…</option>{KEY_REASONS.map(r=><option key={r} value={r}>{KEY_REASON_LABEL[r]}</option>)}</select></label>
        </div>
        <div className="key-actions">
          <button className="btn primary" disabled={busy||!issue||blocked||!!open1||!online} title="Chabi do · Issue key" onClick={()=>send('issued')}><KeyRound size={15}/>Issue key</button>
          <button className="btn" disabled={busy||!issue||blocked||!!open1||!online||noReason} title="Naya card · Re-issue" onClick={()=>send('reissued')}><RefreshCw size={15}/>Re-issue</button>
          <span className="key-extra"><button className="btn" disabled={busy||!issue||blocked||!!open1||!online||!base} title="Ek aur card · Extra card for the same guest" onClick={extra}><KeyRound size={15}/>Extra card (same guest)</button>
            <select aria-label="Number of extra cards" value={extraCards} onChange={e=>setExtraCards(Number(e.target.value))}>{Array.from({length:KEY_MAX_CARDS},(_,i)=><option key={i} value={i+1}>{i+1} card{i?'s':''}</option>)}</select></span>
          <button className="btn" disabled={busy||!issue||blocked||!!open1||!online||noReason} title="Stay badhi · Extend validity" onClick={()=>send('extended')}><CalendarPlus size={15}/>Extend</button>
          <button className="btn" disabled={busy||!issue||blocked||!!open1||!online||noReason} title="Card dobara chalu · Reactivate" onClick={()=>send('reactivated')}><Power size={15}/>Reactivate</button>
          <button className="btn" disabled={busy||!issue||blocked||!!open1||!online} title="Card kho gaya · Lost card" onClick={()=>send('reissued','lost')}><AlertTriangle size={15}/>Lost card</button>
          {cancelRooms.map(room=><button key={room} className="btn" disabled={busy||!cancel||!keyLockOf(s,room).hasLock||!!open1||!online||!rooms.length} title="Chabi band · Cancel key" onClick={()=>cancelKey(room)}><XCircle size={15}/>{several?`Cancel key · room ${room}`:'Cancel key'}</button>)}
          <button className="btn" disabled={busy||!online||!!open1} title="Card padho · Read" onClick={()=>run({type:'KEY_READ'},'Read request sent')}><ScanLine size={15}/>Read card</button>
        </div>
        {base&&<p className="key-small">Extra card ends {extraEnds}, like the current card{base.to.slice(0,10)<b.departure?' (before the departure: re-issue first for a longer stay)':''}.</p>}
        {(reason==='lost'||cards.length>0)&&<p className="key-lost" role="note">{KEY_LOST_NOTE}</p>}
      </section>
      <section className="key-box key-manual"><h3>Done by hand</h3>
        <input aria-label="Note for the manual record" value={note} maxLength={KEY_MANUAL_NOTE_MAX} onChange={e=>setNote(e.target.value)} placeholder="Note, e.g. made in BIS by hand"/>
        <div className="key-actions">
          <button className="btn" disabled={busy||!issue} title="Haath se banaya · Key issued manually" onClick={manual}><HandHelping size={15}/>Key issued manually</button>
          <button className="btn" disabled={busy||!issue||!base} title="Haath se ek aur card · Extra card issued manually (number of cards as chosen beside Extra card)" onClick={manualExtra}><HandHelping size={15}/>Extra card issued manually</button>
          <button className="btn" disabled={busy||!cancel||!rooms.length} title="Chabi wapas · Key returned / cancelled by hand" onClick={()=>returned()}><XCircle size={15}/>Key returned / cancelled by hand</button>
          {several&&rooms.map(room=><button key={room} className="btn" disabled={busy||!cancel} onClick={()=>returned(room)}><XCircle size={15}/>Returned / cancelled by hand · room {room}</button>)}
        </div>
        <small>For keys made or taken back by hand (key service offline, or no electronic lock). Do not record a card that is already listed.</small>
      </section>
    </div>
    <section className="key-box key-jobs"><h3>Key log for this booking</h3>
      {jobs.length?<div className="table-wrap" tabIndex={0} role="region" aria-label="Key log for this booking, list"><table><thead><tr><th>When</th><th>Event</th><th>Reason</th><th>State</th><th>Cards</th><th>By</th></tr></thead>
        <tbody>{jobs.map(j=><tr key={j.id}><td>{when(j.at)}</td><td>{keyEventText(j)}</td><td>{j.reason?KEY_REASON_LABEL[j.reason]:'—'}</td><td><KeyStatePill j={j}/>{keyRowNote(s,j)&&<small className="key-row-note">{keyRowNote(s,j)}</small>}</td><td>{keyCardsText(j)}</td><td>{keyUserName(s,j.by)}</td></tr>)}</tbody></table></div>:<p className="muted">No key events yet.</p>}
    </section>
    <div className="modal-actions"><button type="button" className="btn" onClick={closeModal}>Close</button></div>
  </div>;}
