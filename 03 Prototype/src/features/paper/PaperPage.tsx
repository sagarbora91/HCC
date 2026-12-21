// PAP lane 6 · page 'paper' "Paper re-entry" (design note 5, lane papscreens): the desk's one place for bills written by hand while HCC was down.
// Tabs: Outage (CC-01 record, restoration, FO-23 day totals, close and countersign) · Invoices (stays that wait for a paper number, the pending list, confirm / reject) · Receipts and shifts (FO-09, FO-10) ·
// Numbers (bill books, cancelled numbers, the gap list) · Log (CC-03, printable). One component for the desktop and the phone: forms stack, targets are 48 px, nothing scrolls sideways at 360 px,
// lists scroll inside their panel and a task never scrolls (DEC-213). Commands are the paper commands of lanes 1-4; every refusal comes back in plain words from the handler.
import React,{useState} from 'react';
import {Printer,FileText,AlertTriangle,Clock3} from 'lucide-react';
import {useHcc} from '../../app/context';
import {printDocument} from '../../app/native';
import {money,ppOpenOutage,ppOutageBlockers,ppOutageLog,ppGapList,ppOverdue,ppStayState,ppAll,ppReceipts,ppFolioLine} from '../../services/mock';
import {bookingRef} from '../../domain/bookingRef';
import {Empty,Pill} from '../../components/ui';
import {FitPage,FitTabs,ScrollPanel,useFitTab} from '../../components/fit';
import type {PaperOutage} from '../../domain/streams/paper-invoice';

type Tab='outage'|'invoices'|'money'|'numbers'|'log';
const TABS=['outage','invoices','money','numbers','log'] as const;
const nonce=()=>Math.random().toString(36).slice(2,10);
const paise=(v:string)=>Math.round(Number(v||0)*100);
const userName=(s:ReturnType<typeof useHcc>['s'],id?:string)=>s.users.find(u=>u.id===id)?.name.split(' · ')[0]??id??'—';

/** A labelled input that stays one column on the phone. */
function F({label,children,wide}:{label:string;children:React.ReactNode;wide?:boolean}){return <label className={'paper-f'+(wide?' wide':'')}><span>{label}</span>{children}</label>;}

function OutageTab(){
  const {s,run,busy,permission,user}=useHcc();
  const o=ppOpenOutage(s),can=permission('approve');
  const [f,setF]=useState({startDate:s.date,startTime:'',cause:'',firstInvoiceNo:'',firstReceiptNo:'',firstGrcNo:''});
  const [r,setR]=useState({restoredDate:s.clock.slice(0,10),restoredTime:'',note:''});
  const [d,setD]=useState({date:s.date,invoiceCount:'',invoiceTotal:'',collections:''});
  const [why,setWhy]=useState('');
  const outages=[...(s.paperX?.outages??[])].sort((a,b)=>b.serial-a.serial);
  return <><ScrollPanel label="Outage" title="Software downtime (CC-01)">
    {!o&&<><p className="muted padded">Declare manual mode when HCC stops. Bills written on paper from this moment carry the manual series; HCC never generates those numbers.</p>
      {can?<form className="paper-form" onSubmit={e=>{e.preventDefault();void run({type:'PAPER_OUTAGE_OPEN',...f,key:'paper:open:'+nonce()},'Manual mode declared');}}>
        <F label="Starts on"><input type="date" value={f.startDate} onChange={e=>setF({...f,startDate:e.target.value})}/></F>
        <F label="Start time"><input type="time" value={f.startTime} onChange={e=>setF({...f,startTime:e.target.value})}/></F>
        <F label="What failed" wide><input value={f.cause} maxLength={200} onChange={e=>setF({...f,cause:e.target.value})} placeholder="Server stopped, screen frozen"/></F>
        <F label="First invoice no"><input value={f.firstInvoiceNo} onChange={e=>setF({...f,firstInvoiceNo:e.target.value})} placeholder="HPE/2627/M0012"/></F>
        <F label="First receipt no"><input value={f.firstReceiptNo} onChange={e=>setF({...f,firstReceiptNo:e.target.value})} placeholder="R-0021"/></F>
        <F label="First GRC no"><input value={f.firstGrcNo} onChange={e=>setF({...f,firstGrcNo:e.target.value})}/></F>
        <button className="btn primary" disabled={busy||f.cause.trim().length<3}>Declare manual mode</button></form>
        :<p className="muted padded">A Manager or the Owner declares manual mode.</p>}</>}
    {o&&<div className="paper-outage">
      <p><strong>CC-01 Sr. {o.serial}</strong> <Pill tone={o.status==='Open'?'orange':'blue'}>{o.status}</Pill> · from {o.startDate} {o.startTime} · {o.cause}</p>
      {o.restoredDate&&<p className="muted"><Clock3 size={14}/> Restored {o.restoredDate} {o.restoredTime}. {ppOverdue(s,o)?<strong className="paper-late">The 24-hour re-entry time has passed: finish entering now (it never blocks an entry).</strong>:'Re-entry is due within 24 hours.'}</p>}
      {o.status==='Open'&&can&&<form className="paper-form" onSubmit={e=>{e.preventDefault();void run({type:'PAPER_OUTAGE_RESTORE',id:o.id,...r,key:'paper:restore:'+nonce()},'Restoration recorded');}}>
        <F label="HCC restored on"><input type="date" value={r.restoredDate} onChange={e=>setR({...r,restoredDate:e.target.value})}/></F>
        <F label="Restored at"><input type="time" value={r.restoredTime} onChange={e=>setR({...r,restoredTime:e.target.value})}/></F>
        <F label="Note" wide><input value={r.note} maxLength={200} onChange={e=>setR({...r,note:e.target.value})}/></F>
        <button className="btn primary" disabled={busy}>Record restoration</button></form>}
      {o.status!=='Closed'&&<form className="paper-form" onSubmit={e=>{e.preventDefault();void run({type:'PAPER_OUTAGE_DAY',id:o.id,date:d.date,invoiceCount:Number(d.invoiceCount||0),invoiceTotal:paise(d.invoiceTotal),collections:paise(d.collections),key:'paper:day:'+nonce()},'Day totals saved');}}>
        <h3 className="paper-h">Day summary (FO-23) as written on paper</h3>
        <F label="Day"><input type="date" value={d.date} onChange={e=>setD({...d,date:e.target.value})}/></F>
        <F label="Invoices (count)"><input inputMode="numeric" value={d.invoiceCount} onChange={e=>setD({...d,invoiceCount:e.target.value.replace(/\D/g,'')})}/></F>
        <F label="Invoice total (₹)"><input inputMode="decimal" value={d.invoiceTotal} onChange={e=>setD({...d,invoiceTotal:e.target.value})}/></F>
        <F label="Collections (₹)"><input inputMode="decimal" value={d.collections} onChange={e=>setD({...d,collections:e.target.value})}/></F>
        <button className="btn" disabled={busy||!d.invoiceCount}>Save day totals</button></form>}
      {o.status==='Restored'&&<Closing o={o} can={can} why={why} setWhy={setWhy}/>}
    </div>}
    {outages.filter(x=>x.status==='Closed').map(x=><p key={x.id} className="muted padded">CC-01 Sr. {x.serial} · closed{x.countersignedBy?` · countersigned by ${userName(s,x.countersignedBy)}`:''}
      {!x.countersignedBy&&user.role==='Owner'&&<button className="btn small-btn" disabled={busy} onClick={()=>void run({type:'PAPER_OUTAGE_COUNTERSIGN',id:x.id,key:'paper:cs:'+x.id},'Countersigned')}>Countersign (Owner)</button>}</p>)}
  </ScrollPanel></>;
}

function Closing({o,can,why,setWhy}:{o:PaperOutage;can:boolean;why:string;setWhy:(v:string)=>void}){
  const {s,run,busy}=useHcc();
  const b=ppOutageBlockers(s,o);
  return <div className="paper-close"><h3 className="paper-h">Close the outage</h3>
    {b.hard.length===0&&b.totals.length===0&&<p className="paper-ok">Everything is entered and the day totals agree.</p>}
    {b.hard.length>0&&<ul className="paper-block">{b.hard.map(x=><li key={x}><AlertTriangle size={14}/> {x}</li>)}</ul>}
    {b.totals.length>0&&<><ul className="paper-diff">{b.totals.map(x=><li key={x}>{x}</li>)}</ul><F label="Reason for the difference (Owner only)" wide><input value={why} maxLength={200} onChange={e=>setWhy(e.target.value)}/></F></>}
    <button className="btn primary" disabled={busy||!can||b.hard.length>0} onClick={()=>void run({type:'PAPER_OUTAGE_CLOSE',id:o.id,...(why?{reason:why}:{}),key:'paper:close:'+nonce()},'Outage closed')}>Close outage</button>
    {!can&&<small className="muted"> A Manager or the Owner closes; the Owner countersigns.</small>}</div>;
}

function InvoicesTab(){
  const {s,run,busy,permission}=useHcc();
  const needed=s.bookings.filter(b=>ppStayState(s,b)==='Needed'),pending=s.bookings.filter(b=>ppStayState(s,b)==='Pending'),done=ppAll(s).filter(b=>b.paperInvoice!.status==='Confirmed');
  const [sel,setSel]=useState('');
  const [why,setWhy]=useState('');
  return <><ScrollPanel label="Stays waiting for a paper number" title={`Waiting for a paper number (${needed.length})`}>
    {needed.length?needed.map(b=><div key={b.id} className="paper-row"><div><strong>{b.guest}</strong><small>{bookingRef(b)} · room {b.room} · left {b.departure}</small></div>
      <div className="inline"><button className="btn primary" onClick={()=>setSel(b.id)}>Enter the paper invoice</button>
        {permission('approve')&&<button className="text-btn" disabled={busy||why.trim().length<10} title="Write a reason below first" onClick={()=>void run({type:'PAPER_STAY_RELEASE',id:b.id,reason:why,key:'paper:rel:'+b.id},'Back to an ordinary invoice')}>Not a paper bill</button>}</div></div>)
      :<Empty title="Nothing waits for a paper number" body="A stay checked out on paper appears here until its invoice number is typed."/>}
    {needed.length>0&&permission('approve')&&<F label="Reason to release a stay to an ordinary invoice" wide><input value={why} maxLength={200} onChange={e=>setWhy(e.target.value)}/></F>}
  </ScrollPanel>
  {sel&&<EnterInvoice id={sel} onDone={()=>setSel('')}/>}
  <ScrollPanel label="Pending paper invoices" title={`Waiting for confirmation (${pending.length})`}>
    {pending.length?pending.map(b=>{const p=b.paperInvoice;return <div key={b.id} className="paper-row"><div><strong>{p?.no??b.id}</strong><small>{b.guest} · {p?money(p.total):''}{p?.overBand?' · slab difference: Owner decides':''}</small></div>
      <div className="inline">{permission('approve')?<><button className="btn primary" disabled={busy} onClick={()=>void run({type:'PAPER_INVOICE_CONFIRM',id:b.id,key:'paper:ok:'+b.id},'Paper invoice confirmed')}>Confirm</button>
        <button className="text-btn" disabled={busy||why.trim().length<10} onClick={()=>void run({type:'PAPER_INVOICE_REJECT',id:b.id,reason:why,key:'paper:no:'+b.id},'Rejected: the number is free again')}>Reject</button></>:<span className="muted">A Manager or the Owner confirms</span>}</div></div>;})
      :<Empty title="Nothing is waiting" body="A paper invoice entered by the desk waits here for a Manager or the Owner."/>}
  </ScrollPanel>
  <ScrollPanel label="Confirmed paper invoices" title={`Confirmed (${done.length})`}>
    {done.length?done.map(b=><div key={b.id} className="paper-row"><div><strong>{b.paperInvoice!.no}</strong><small>{ppFolioLine(b,id=>userName(s,id))}</small></div><Pill tone="green">Confirmed</Pill></div>):<Empty title="No confirmed paper invoices yet"/>}
  </ScrollPanel></>;
}

type L={desc:string;sac:string;qty:string;bps:string;gross:string;taxable:string;cgst:string;sgst:string};
const blankLine=():L=>({desc:'',sac:'996311',qty:'1',bps:'500',gross:'',taxable:'',cgst:'',sgst:''});
function EnterInvoice({id,onDone}:{id:string;onDone:()=>void}){
  const {s,run,busy}=useHcc();
  const b=s.bookings.find(x=>x.id===id);
  const [h,setH]=useState({no:'',date:b?.departure??s.date,time:'',copy:'Original',name:b?.guest??'',gstin:'',roundOff:'0',total:'',reason:''});
  const [lines,setLines]=useState<L[]>([blankLine()]);
  if(!b)return null;
  const set=(i:number,p:Partial<L>)=>setLines(lines.map((l,j)=>j===i?{...l,...p}:l));
  const sum=lines.reduce((a,l)=>a+paise(l.taxable)+paise(l.cgst)+paise(l.sgst),0)+paise(h.roundOff);
  return <ScrollPanel label="Enter the paper invoice" title={`Paper invoice for ${b.guest} · room ${b.room}`}>
    <form className="paper-form" onSubmit={e=>{e.preventDefault();void run({type:'PAPER_INVOICE_ENTER',id,key:'paper:enter:'+nonce(),paper:{no:h.no,date:h.date,time:h.time,copy:h.copy,recipient:{type:h.gstin?'B2B':'B2C',name:h.name,...(h.gstin?{gstin:h.gstin}:{})},
      lines:lines.map(l=>({desc:l.desc,sac:l.sac,qty:Number(l.qty||1),bps:Math.round(Number(l.bps||0)*100)/1,gross:paise(l.gross),taxable:paise(l.taxable),cgst:paise(l.cgst),sgst:paise(l.sgst)})),roundOff:paise(h.roundOff),total:paise(h.total),...(h.reason?{varianceReason:h.reason}:{})}},'Paper invoice entered').then(ok=>{if(ok)onDone();});}}>
      <F label="Number on the paper"><input value={h.no} onChange={e=>setH({...h,no:e.target.value})} placeholder="HPE/2627/M0012" autoCapitalize="characters"/></F>
      <F label="Date on the paper"><input type="date" value={h.date} onChange={e=>setH({...h,date:e.target.value})}/></F>
      <F label="Time"><input type="time" value={h.time} onChange={e=>setH({...h,time:e.target.value})}/></F>
      <F label="Bill to" wide><input value={h.name} maxLength={120} onChange={e=>setH({...h,name:e.target.value})}/></F>
      <F label="Buyer GSTIN (company bill)"><input value={h.gstin} maxLength={15} onChange={e=>setH({...h,gstin:e.target.value.toUpperCase()})}/></F>
      <div className="paper-lines" role="group" aria-label="Invoice lines" tabIndex={0}>{lines.map((l,i)=><fieldset key={i} className="paper-line"><legend>Line {i+1}</legend>
        <F label="Description" wide><input value={l.desc} maxLength={80} onChange={e=>set(i,{desc:e.target.value})}/></F>
        <F label="SAC"><input inputMode="numeric" value={l.sac} onChange={e=>set(i,{sac:e.target.value})}/></F>
        <F label="Qty"><input inputMode="numeric" value={l.qty} onChange={e=>set(i,{qty:e.target.value})}/></F>
        <F label="GST rate (basis points, 500 = 5 %)"><input inputMode="numeric" value={l.bps} onChange={e=>set(i,{bps:e.target.value})}/></F>
        <F label="Amount incl. GST (₹)"><input inputMode="decimal" value={l.gross} onChange={e=>set(i,{gross:e.target.value})}/></F>
        <F label="Taxable (₹)"><input inputMode="decimal" value={l.taxable} onChange={e=>set(i,{taxable:e.target.value})}/></F>
        <F label="CGST (₹)"><input inputMode="decimal" value={l.cgst} onChange={e=>set(i,{cgst:e.target.value})}/></F>
        <F label="SGST (₹)"><input inputMode="decimal" value={l.sgst} onChange={e=>set(i,{sgst:e.target.value})}/></F>
        {lines.length>1&&<button type="button" className="text-btn" onClick={()=>setLines(lines.filter((_,j)=>j!==i))}>Remove line</button>}</fieldset>)}</div>
      {lines.length<8&&<button type="button" className="btn" onClick={()=>setLines([...lines,blankLine()])}>Add a line</button>}
      <F label="Round-off on the paper (₹)"><input inputMode="decimal" value={h.roundOff} onChange={e=>setH({...h,roundOff:e.target.value})}/></F>
      <F label="Total on the paper (₹)"><input inputMode="decimal" value={h.total} onChange={e=>setH({...h,total:e.target.value})}/></F>
      <F label="Reason, if a rate slab differs from HCC (Owner decides)" wide><input value={h.reason} maxLength={200} onChange={e=>setH({...h,reason:e.target.value})}/></F>
      <p className="muted">Lines + round-off add up to {money(sum)} · the total must equal the folio total to the paisa (a mismatch is refused with the figures).</p>
      <div className="inline"><button className="btn primary" disabled={busy||!h.no||!h.total}>Enter</button><button type="button" className="text-btn" onClick={onDone}>Cancel</button></div>
    </form></ScrollPanel>;
}

function MoneyTab(){
  const {s,run,busy}=useHcc();
  const [r,setR]=useState({id:'',no:'',date:s.date,amount:'',method:'Cash',reference:'',kind:'payment'});
  const methods=(s.settings as {paymentMethods?:string[]}).paymentMethods??['Cash','UPI','Card','Bank transfer'];
  const [sh,setSh]=useState({date:s.date,shift:'Morning',from:'',to:'',cashier:'',opening:'',handover:'',counted:'',nos:'',reason:''});
  const [outs,setOuts]=useState<{no:string;purpose:string;amount:string}[]>([]); // FO-12 paid-out vouchers of the shift
  const entered=ppReceipts(s);
  return <><ScrollPanel label="Paper receipts" title="Paper receipt (FO-09)">
    <form className="paper-form" onSubmit={e=>{e.preventDefault();void run({type:'PAPER_RECEIPT_ENTER',id:r.id,no:r.no,date:r.date,amount:paise(r.amount),method:r.method,reference:r.reference,kind:r.kind,key:'paper:rc:'+nonce()},'Paper receipt entered').then(ok=>{if(ok)setR({...r,no:'',amount:'',reference:''});});}}>
      <F label="Stay" wide><select value={r.id} onChange={e=>setR({...r,id:e.target.value})}><option value="">Select the stay</option>{s.bookings.filter(b=>['In house','Confirmed'].includes(b.status)).map(b=><option key={b.id} value={b.id}>{b.guest} · room {b.room} · {bookingRef(b)}</option>)}</select></F>
      <F label="Receipt no"><input value={r.no} onChange={e=>setR({...r,no:e.target.value.toUpperCase()})} placeholder="R-0021"/></F>
      <F label="Date on the paper"><input type="date" value={r.date} onChange={e=>setR({...r,date:e.target.value})}/></F>
      <F label="Amount (₹)"><input inputMode="decimal" value={r.amount} onChange={e=>setR({...r,amount:e.target.value})}/></F>
      <F label="Paid by"><select value={r.method} onChange={e=>setR({...r,method:e.target.value})}>{methods.map(m=><option key={m}>{m}</option>)}</select></F>
      <F label="Reference (UPI, card)"><input value={r.reference} onChange={e=>setR({...r,reference:e.target.value})}/></F>
      <F label="Kind"><select value={r.kind} onChange={e=>setR({...r,kind:e.target.value})}><option value="payment">Payment</option><option value="deposit">Advance / deposit</option></select></F>
      <button className="btn primary" disabled={busy||!r.id||!r.no||!r.amount}>Enter receipt</button></form>
    <p className="muted padded">{entered.length} paper receipt{entered.length===1?'':'s'} entered. Paper cash never goes into a live till: it goes on a paper shift below.</p>
  </ScrollPanel>
  <ScrollPanel label="Paper shift" title="Cashier shift sheet (FO-10)">
    <form className="paper-form" onSubmit={e=>{e.preventDefault();void run({type:'PAPER_SHIFT_ENTER',date:sh.date,shift:sh.shift,from:sh.from,to:sh.to,cashier:sh.cashier,opening:paise(sh.opening),receiptNos:sh.nos.split(/[ ,]+/).filter(Boolean).map(x=>x.toUpperCase()),paidOuts:outs.filter(o=>o.amount).map(o=>({no:o.no,purpose:o.purpose,amount:paise(o.amount)})),handover:paise(sh.handover),counted:paise(sh.counted),...(sh.reason?{differenceReason:sh.reason}:{}),key:'paper:sh:'+nonce()},'Paper shift entered');}}>
      <F label="Date"><input type="date" value={sh.date} onChange={e=>setSh({...sh,date:e.target.value})}/></F>
      <F label="Shift"><select value={sh.shift} onChange={e=>setSh({...sh,shift:e.target.value})}><option>Morning</option><option>Evening</option><option>Night</option></select></F>
      <F label="From"><input type="time" value={sh.from} onChange={e=>setSh({...sh,from:e.target.value})}/></F>
      <F label="To"><input type="time" value={sh.to} onChange={e=>setSh({...sh,to:e.target.value})}/></F>
      <F label="Cashier" wide><input value={sh.cashier} maxLength={60} onChange={e=>setSh({...sh,cashier:e.target.value})}/></F>
      <F label="Opening cash (₹)"><input inputMode="decimal" value={sh.opening} onChange={e=>setSh({...sh,opening:e.target.value})}/></F>
      <F label="Handed over (₹)"><input inputMode="decimal" value={sh.handover} onChange={e=>setSh({...sh,handover:e.target.value})}/></F>
      <F label="Counted cash (₹)"><input inputMode="decimal" value={sh.counted} onChange={e=>setSh({...sh,counted:e.target.value})}/></F>
      <F label="Cash receipts on this shift (R-0034 R-0035 …)" wide><input value={sh.nos} onChange={e=>setSh({...sh,nos:e.target.value})}/></F>
      <F label="Reason, if the count differs" wide><input value={sh.reason} maxLength={200} onChange={e=>setSh({...sh,reason:e.target.value})}/></F>
      <h3 className="paper-h">Paid-out vouchers (FO-12) of this shift</h3>
      {outs.map((o,i)=><fieldset key={i} className="paper-line"><legend>Paid-out {i+1}</legend>
        <F label="Voucher no"><input value={o.no} maxLength={20} onChange={e=>setOuts(outs.map((x,j)=>j===i?{...x,no:e.target.value}:x))}/></F>
        <F label="Purpose" wide><input value={o.purpose} maxLength={80} onChange={e=>setOuts(outs.map((x,j)=>j===i?{...x,purpose:e.target.value}:x))}/></F>
        <F label="Amount (₹)"><input inputMode="decimal" value={o.amount} onChange={e=>setOuts(outs.map((x,j)=>j===i?{...x,amount:e.target.value}:x))}/></F>
        <button type="button" className="text-btn" onClick={()=>setOuts(outs.filter((_,j)=>j!==i))}>Remove paid-out</button></fieldset>)}
      <button type="button" className="btn" onClick={()=>setOuts([...outs,{no:'',purpose:'',amount:''}])}>Add a paid-out</button>
      <p className="paper-warn"><AlertTriangle size={14}/> Do not enter paid-out vouchers (FO-12) as ordinary till expenses: they would hit a live drawer. Type them here: expected cash is opening + cash receipts − paid-outs − handed over, so a paid-out left out shows as a false cash short.</p>
      <button className="btn primary" disabled={busy||!sh.cashier||!sh.counted}>Enter shift</button></form>
  </ScrollPanel></>;
}

function NumbersTab(){
  const {s,run,busy,permission}=useHcc();
  const [bk,setBk]=useState({from:'',to:'',issuedTo:''});
  const [c,setC]=useState({no:'',reason:''});
  const [back,setBack]=useState('');
  const o=ppOpenOutage(s)??(s.paperX?.outages??[]).at(-1);
  const gaps=o?ppGapList(s,o):[];
  const can=permission('approve');
  return <><ScrollPanel label="Bill books" title="Bill books (CC-02) and cancelled numbers">
    {can?<form className="paper-form" onSubmit={e=>{e.preventDefault();void run({type:'PAPER_BOOK_RECORD',from:Number(bk.from),to:Number(bk.to),issuedTo:bk.issuedTo,date:s.date,key:'paper:bk:'+nonce()},'Bill book recorded');}}>
      <F label="First number"><input inputMode="numeric" value={bk.from} onChange={e=>setBk({...bk,from:e.target.value.replace(/\D/g,'')})}/></F>
      <F label="Last number"><input inputMode="numeric" value={bk.to} onChange={e=>setBk({...bk,to:e.target.value.replace(/\D/g,'')})}/></F>
      <F label="Issued to"><input value={bk.issuedTo} maxLength={60} onChange={e=>setBk({...bk,issuedTo:e.target.value})}/></F>
      <button className="btn" disabled={busy||!bk.from||!bk.to}>Record book</button></form>:<p className="muted padded">A Manager or the Owner records the bill books.</p>}
    {(s.paperX?.books??[]).map(x=><p key={x.id} className="muted padded">FY {x.fy} · M{String(x.from).padStart(4,'0')} – M{String(x.to).padStart(4,'0')}{x.issuedTo?` · ${x.issuedTo}`:''}</p>)}
    {can&&<form className="paper-form" onSubmit={e=>{e.preventDefault();void run({type:'PAPER_NO_CANCEL',no:c.no,reason:c.reason,key:'paper:cx:'+nonce()},'Number marked cancelled').then(ok=>{if(ok)setC({no:'',reason:''});});}}>
      <h3 className="paper-h">Mark a spoilt or cancelled number</h3>
      <F label="Number"><input value={c.no} onChange={e=>setC({...c,no:e.target.value.toUpperCase()})} placeholder="HPE/2627/M0013"/></F>
      <F label="Reason" wide><input value={c.reason} maxLength={200} onChange={e=>setC({...c,reason:e.target.value})}/></F>
      <button className="btn" disabled={busy||!c.no||c.reason.trim().length<10}>Mark cancelled</button></form>}
    {(s.paperX?.cancelled??[]).map(x=><div key={x.no} className="paper-row"><div><strong>{x.no}</strong><small>{x.reason}</small></div>
      {can&&<button className="text-btn" disabled={busy||back.trim().length<10} title="Write the reason first" onClick={()=>void run({type:'PAPER_NO_UNCANCEL',no:x.no,reason:back.trim(),key:'paper:ux:'+x.no},'Number is no longer cancelled').then(ok=>{if(ok)setBack('');})}>Take back</button>}</div>)}
    {can&&(s.paperX?.cancelled??[]).length>0&&<F label="Reason to take a cancelled number back (10 to 200 characters)" wide><input value={back} maxLength={200} onChange={e=>setBack(e.target.value)}/></F>}
  </ScrollPanel>
  <ScrollPanel label="Number gaps" title={`Numbers neither entered nor cancelled (${gaps.length})`}>
    {gaps.length?<ul className="paper-block">{gaps.map(g=><li key={g}><AlertTriangle size={14}/> {g}</li>)}</ul>:<Empty title="No gaps" body="Every number between the first and the last used is entered or marked cancelled."/>}
  </ScrollPanel></>;
}

function LogTab(){
  const {s}=useHcc();
  const outages=[...(s.paperX?.outages??[])].sort((a,b)=>b.serial-a.serial);
  return <ScrollPanel label="Re-entry log" title="Re-entry log (CC-03)" actions={<button className="btn" onClick={()=>{void printDocument();}}><Printer size={15}/>Print</button>}>
    {outages.length?outages.map(o=>{const log=ppOutageLog(s,o);return <section key={o.id} className="paper-log"><h3 className="paper-h">CC-01 Sr. {o.serial} · {o.status} · from {o.startDate}{o.restoredDate?` to ${o.restoredDate}`:''}</h3>
      <div className="table-wrap paper-log-table"><table><thead><tr><th>Type</th><th>Number</th><th>Date</th><th>Who</th><th>Amount</th><th>Status</th></tr></thead>
        <tbody>{log.rows.map((r,i)=><tr key={i}><td>{r.type}</td><td>{r.no}</td><td>{r.date||'—'}</td><td>{r.who}</td><td>{r.type==='cancelled'?'—':money(r.amount)}</td><td>{r.status}</td></tr>)}</tbody></table></div>
      <p className="muted">Paper invoices {money(log.manualTotal)} (FO-23) · HCC {money(log.hccTotal)} · {log.gaps.length} gap{log.gaps.length===1?'':'s'}</p></section>;})
      :<Empty title="No outage recorded" body="The log of paper documents appears here once manual mode has been declared."/>}
  </ScrollPanel>;
}

export function PaperPage(){
  const {s,permission}=useHcc();
  const [tab,setTab]=useFitTab<Tab>('paper',TABS,'outage');
  if(!permission('checkout')&&!permission('approve'))return <FitPage title="Paper re-entry" sub="Bills written by hand while HCC was down"><Empty title="No access" body="Paper re-entry is for the front desk, Managers and the Owner."/></FitPage>;
  const o=ppOpenOutage(s);
  const tabs:{id:Tab;label:string;count?:number;badge?:'warn'|'danger'}[]=[{id:'outage',label:'Outage',badge:o&&ppOverdue(s,o)?'danger':undefined},
    {id:'invoices',label:'Invoices',count:s.bookings.filter(b=>ppStayState(s,b)==='Needed'||ppStayState(s,b)==='Pending').length||undefined},{id:'money',label:'Receipts and shifts'},{id:'numbers',label:'Numbers'},{id:'log',label:'Log (CC-03)'}];
  return <FitPage title="Paper re-entry" sub={o?`Manual mode since ${o.startDate} · CC-01 Sr. ${o.serial}`:'Bills written by hand while HCC was down'} actions={<span className="muted paper-sub"><FileText size={14}/> Series HPE/2627/M</span>}
    tabs={<FitTabs page="paper" tabs={tabs} value={tab} onChange={setTab}/>} layout="fill">
    {tab==='outage'&&<OutageTab/>}{tab==='invoices'&&<InvoicesTab/>}{tab==='money'&&<MoneyTab/>}{tab==='numbers'&&<NumbersTab/>}{tab==='log'&&<LogTab/>}
  </FitPage>;
}
