// PAP lane 6 · page 'paper' "Paper re-entry" (design note 5, lane papscreens): the desk's one place for bills written by hand while HCC was down.
// Tabs: Outage (CC-01 record, restoration, FO-23 day totals, close and countersign) · Invoices (stays that wait for a paper number, the pending list, confirm / reject) · Receipts and shifts (FO-09, FO-10) ·
// Numbers (bill books, cancelled numbers, the gap list) · Log (CC-03, printable). One component for the desktop and the phone: forms stack, targets are 48 px, nothing scrolls sideways at 360 px,
// lists scroll inside their panel and a task never scrolls (DEC-213). Commands are the paper commands of lanes 1-4; every refusal comes back in plain words from the handler.
import React,{useEffect,useState} from 'react';
import {Printer,FileText,AlertTriangle,Clock3,ChevronLeft,ChevronRight,Plus,Trash2} from 'lucide-react';
import {useHcc} from '../../app/context';
import {printDocument} from '../../app/native';
import {money,ppOpenOutage,ppOutageBlockers,ppOutageLog,ppGapList,ppOverdue,ppStayState,ppAll,ppReceipts,ppFolioLine} from '../../services/mock';
import {bookingRef} from '../../domain/bookingRef';
import {Empty,Pill} from '../../components/ui';
import {FitPage,FitTabs,FitNote,FormSections,ScrollPanel,useFitTab} from '../../components/fit';
import {ppPrefix,ppFormat,PAPER_MARKER,PAPER_MAX_LINES} from '../../domain/streams/paper-invoice';
import {fdmFyCode} from '../../domain/streams/frontdesk-master';
import type {PaperOutage} from '../../domain/streams/paper-invoice';

type Tab='outage'|'invoices'|'money'|'numbers'|'log';
const TABS=['outage','invoices','money','numbers','log'] as const;
const nonce=()=>Math.random().toString(36).slice(2,10);
const paise=(v:string)=>Math.round(Number(v||0)*100);
const userName=(s:ReturnType<typeof useHcc>['s'],id?:string)=>s.users.find(u=>u.id===id)?.name.split(' · ')[0]??id??'—';

/** D29-9: the hotel's own manual series: its prefix, the financial year of the business date, "/M" (the demo hotel's is DEMO, the Hotel Parth's HPE). */
const useSeries=()=>{const {s}=useHcc();const at=ppOpenOutage(s)?.startDate??s.date; // F4-8: the financial year follows the outage start (an outage over 31 Mar -> 1 Apr keeps the year of the bills it started with)
  const prefix=ppPrefix(s,at);return {prefix,head:`${prefix}/${fdmFyCode(at)}/${PAPER_MARKER}`,eg:(n:number)=>ppFormat(prefix,at,n)};};
/** One sub-screen at a time on the phone and tablet: a task never scrolls (DEC-213), so a long form is cut into screens, each of which fits. */
function Seg<T extends string>({value,onChange,opts,label}:{value:T;onChange:(v:T)=>void;opts:{id:T;label:string}[];label:string}){
  return <div className="paper-seg" role="group" aria-label={label}>{opts.map(o=><button key={o.id} type="button" className={o.id===value?'on':''} aria-pressed={o.id===value} onClick={()=>onChange(o.id)}>{o.label}</button>)}</div>;
}
/** A labelled input that stays one column on the phone. */
function F({label,children,wide,span}:{label:string;children:React.ReactNode;wide?:boolean;span?:2|3|6}){return <label className={'paper-f'+(wide?' wide':'')+(span?' s'+span:'')}><span>{label}</span>{children}</label>;}

type Declare={startDate:string;startTime:string;cause:string;firstInvoiceNo:string;firstReceiptNo:string;firstGrcNo:string};
/** The second declaration sub-screen: the first numbers of the paper books, all optional. */
export function PaperFirstNumbers({f,setF}:{f:Declare;setF:(v:Declare)=>void}){
  const ser=useSeries();
  return <><F label="First invoice no"><input value={f.firstInvoiceNo} onChange={e=>setF({...f,firstInvoiceNo:e.target.value})} placeholder={ser.eg(12)}/></F>
    <F label="First receipt no"><input value={f.firstReceiptNo} onChange={e=>setF({...f,firstReceiptNo:e.target.value})} placeholder="R-0021"/></F>
    <F label="First GRC no"><input value={f.firstGrcNo} onChange={e=>setF({...f,firstGrcNo:e.target.value})}/></F></>;
}

function OutageTab(){
  const {s,run,busy,permission,user,error}=useHcc();
  const o=ppOpenOutage(s),can=permission('approve'),ser=useSeries();
  const [view,setView]=useState<'restore'|'days'|'close'>('restore');
  const [f,setF]=useState({startDate:s.date,startTime:'',cause:'',firstInvoiceNo:'',firstReceiptNo:'',firstGrcNo:''});
  const [r,setR]=useState({restoredDate:s.clock.slice(0,10),restoredTime:'',note:''});
  const [d,setD]=useState({date:s.date,invoiceCount:'',invoiceTotal:'',collections:''});
  const [why,setWhy]=useState('');
  const [decl,setDecl]=useState<'what'|'numbers'>('what'); // FIX11c: the declaration is two sub-screens so that neither scrolls (DEC-213)
  const [refused,setRefused]=useState(0); // the same refusal twice leaves the error text unchanged
  useEffect(()=>{if(error)setDecl(/number|series/i.test(error)?'numbers':'what');},[error,refused]); // a refusal takes the desk to the screen it is about
  const noCause=f.cause.trim().length<3;
  // audit S3: nothing is declared before the numbers screen has been seen (the numbers cannot be added later); on "What failed" Enter and the main button go there
  const declare=(e:React.FormEvent)=>{e.preventDefault();if(noCause)return;if(decl==='what'){setDecl('numbers');return;}
    void run({type:'PAPER_OUTAGE_OPEN',...f,key:'paper:open:'+nonce()},'Manual mode declared').then(ok=>{if(!ok)setRefused(n=>n+1);});};
  const outages=[...(s.paperX?.outages??[])].sort((a,b)=>b.serial-a.serial);
  const vopts:{id:'restore'|'days'|'close';label:string}[]=!o?[]:o.status==='Open'?[...(can?[{id:'restore' as const,label:'Restoration'}]:[]),{id:'days' as const,label:'Day totals'}]:[{id:'days' as const,label:'Day totals'},{id:'close' as const,label:'Close'}];
  const vw=vopts.find(x=>x.id===view)?.id??(o?.status==='Restored'?'close':vopts[0]?.id)??'days'; // the screen that exists for the outage's state
  return <><ScrollPanel label="Outage" title="Software downtime (CC-01)">
    {!o&&(can?<><Seg label="Declare steps" value={decl} onChange={setDecl} opts={[{id:'what',label:'What failed'},{id:'numbers',label:'First paper numbers'}]}/>
      <form className="paper-form" onSubmit={declare}>
        {decl==='what'?<><p className="muted paper-hint">Declare manual mode when HCC stops. Bills written on paper from then carry the manual series ({ser.head}…); HCC never generates those numbers.</p>
          <F label="Starts on"><input type="date" value={f.startDate} onChange={e=>setF({...f,startDate:e.target.value})}/></F>
          <F label="Start time"><input type="time" value={f.startTime} onChange={e=>setF({...f,startTime:e.target.value})}/></F>
          <F label="What failed" wide><input value={f.cause} maxLength={200} onChange={e=>setF({...f,cause:e.target.value})} placeholder="Server stopped, screen frozen"/></F></>
        :<><PaperFirstNumbers f={f} setF={setF}/>
          {noCause&&<p className="muted paper-hint">To declare, first write “What failed” on the first screen.</p>}</>}
        {decl==='what'?<button key="next" className="btn primary" disabled={busy||noCause}>Next: first paper numbers</button>
          :<button key="declare" className="btn primary" disabled={busy||noCause}>Declare manual mode</button>}</form></>
      :<><p className="muted padded">Declare manual mode when HCC stops. Bills written on paper from then carry the manual series ({ser.head}…); HCC never generates those numbers.</p>
        <p className="muted padded">A Manager or the Owner declares manual mode.</p></>)}
    {o&&<div className="paper-outage">
      <p><strong>CC-01 Sr. {o.serial}</strong> <span className="muted">{ser.head}…</span> <Pill tone={o.status==='Open'?'orange':'blue'}>{o.status}</Pill> · from {o.startDate} {o.startTime} · {o.cause}</p>
      {o.restoredDate&&<p className="muted"><Clock3 size={14}/> Restored {o.restoredDate} {o.restoredTime}. {ppOverdue(s,o)?<strong className="paper-late">The 24-hour re-entry time has passed: finish entering now (it never blocks an entry).</strong>:'Re-entry is due within 24 hours.'}</p>}
      <Seg label="Outage steps" value={vw} onChange={setView} opts={vopts}/>
      {vw==='restore'&&<form className="paper-form" onSubmit={e=>{e.preventDefault();void run({type:'PAPER_OUTAGE_RESTORE',id:o.id,...r,key:'paper:restore:'+nonce()},'Restoration recorded');}}>
        <F label="HCC restored on"><input type="date" value={r.restoredDate} onChange={e=>setR({...r,restoredDate:e.target.value})}/></F>
        <F label="Restored at"><input type="time" value={r.restoredTime} onChange={e=>setR({...r,restoredTime:e.target.value})}/></F>
        <F label="Note" wide><input value={r.note} maxLength={200} onChange={e=>setR({...r,note:e.target.value})}/></F>
        <button className="btn primary" disabled={busy}>Record restoration</button></form>}
      {vw==='days'&&<form className="paper-form" onSubmit={e=>{e.preventDefault();void run({type:'PAPER_OUTAGE_DAY',id:o.id,date:d.date,invoiceCount:Number(d.invoiceCount||0),invoiceTotal:paise(d.invoiceTotal),collections:paise(d.collections),key:'paper:day:'+nonce()},'Day totals saved');}}>
        <h3 className="paper-h">Day summary (FO-23) as written on paper</h3>
        <F label="Day"><input type="date" value={d.date} onChange={e=>setD({...d,date:e.target.value})}/></F>
        <F label="Invoices (count)"><input inputMode="numeric" value={d.invoiceCount} onChange={e=>setD({...d,invoiceCount:e.target.value.replace(/\D/g,'')})}/></F>
        <F label="Invoice total (₹)"><input inputMode="decimal" value={d.invoiceTotal} onChange={e=>setD({...d,invoiceTotal:e.target.value})}/></F>
        <F label="Collections (₹)"><input inputMode="decimal" value={d.collections} onChange={e=>setD({...d,collections:e.target.value})}/></F>
        <button className="btn" disabled={busy||!d.invoiceCount}>Save day totals</button></form>}
      {vw==='close'&&<Closing o={o} can={can} why={why} setWhy={setWhy}/>}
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
  const [list,setList]=useState<'needed'|'pending'|'done'>('needed');
  if(sel)return <EnterInvoice id={sel} onDone={()=>setSel('')}/>; // D29-5 / D29-3: the entry is the whole screen while it is open, the lists are back after Enter or Cancel
  const waiting=<ScrollPanel label="Stays waiting for a paper number" title={`Waiting for a paper number (${needed.length})`}>
    {needed.length?needed.map(b=><div key={b.id} className="paper-row"><div><strong>{b.guest}</strong><small>{bookingRef(b)} · room {b.room} · left {b.departure}</small></div>
      <div className="inline"><button className="btn primary" onClick={()=>setSel(b.id)}>Enter the paper invoice</button>
        {permission('approve')&&<button className="text-btn" disabled={busy||why.trim().length<10} title="Write a reason below first" onClick={()=>void run({type:'PAPER_STAY_RELEASE',id:b.id,reason:why,key:'paper:rel:'+b.id},'Back to an ordinary invoice')}>Not a paper bill</button>}</div></div>)
      :<Empty title="Nothing waits for a paper number" body="While an outage is open, Check out on the check-out screen has the box “The guest was given a paper bill”. A stay checked out that way appears here until its invoice number is typed."/>}
    {needed.length>0&&permission('approve')&&<F label="Reason to release a stay to an ordinary invoice" wide><input value={why} maxLength={200} onChange={e=>setWhy(e.target.value)}/></F>}
  </ScrollPanel>;
  const waitingConfirm=<ScrollPanel label="Pending paper invoices" title={`Waiting for confirmation (${pending.length})`}>
    {pending.length?pending.map(b=>{const p=b.paperInvoice;return <div key={b.id} className="paper-row"><div><strong>{p?.no??b.id}</strong><small>{b.guest} · {p?money(p.total):''}{p?.overBand?' · slab difference: Owner decides':''}</small></div>
      <div className="inline">{permission('approve')?<><button className="btn primary" disabled={busy} onClick={()=>void run({type:'PAPER_INVOICE_CONFIRM',id:b.id,key:'paper:ok:'+b.id},'Paper invoice confirmed')}>Confirm</button>
        <button className="text-btn" disabled={busy||why.trim().length<10} onClick={()=>void run({type:'PAPER_INVOICE_REJECT',id:b.id,reason:why,key:'paper:no:'+b.id},'Rejected: the number is free again')}>Reject</button></>:<span className="muted">A Manager or the Owner confirms</span>}</div></div>;})
      :<Empty title="Nothing is waiting" body="A paper invoice entered by the desk waits here for a Manager or the Owner."/>}
    {pending.length>0&&permission('approve')&&<F label="Reason to reject (10 to 200 characters)" wide><input value={why} maxLength={200} onChange={e=>setWhy(e.target.value)}/></F>}
  </ScrollPanel>;
  const confirmed=<ScrollPanel label="Confirmed paper invoices" title={`Confirmed (${done.length})`}>
    {done.length?done.map(b=><div key={b.id} className="paper-row"><div><strong>{b.paperInvoice!.no}</strong><small>{ppFolioLine(b,id=>userName(s,id))}</small></div><Pill tone="green">Confirmed</Pill></div>):<Empty title="No confirmed paper invoices yet"/>}
  </ScrollPanel>;
  return <><Seg label="Paper invoice lists" value={list} onChange={setList} opts={[{id:'needed',label:`Waiting (${needed.length})`},{id:'pending',label:`To confirm (${pending.length})`},{id:'done',label:`Confirmed (${done.length})`}]}/>
    {list==='needed'?waiting:list==='pending'?waitingConfirm:confirmed}</>;
}

/** D29-2: the desk types the GST rate as a percent (5, 12, 18 or 2.5); the command carries hundredths of a percent (500). */
export const gstPercentToBps=(v:string)=>String(v??'').trim()===''?NaN:Math.round(Number(String(v).replace(',','.'))*100); // F4-4: a blank is NaN (refused with "Line n, GST %"), never 0 %
/** What the command carries: NaN (blank or not a number) travels as -1 so that both sides refuse it as "Line n, GST %" (JSON would turn NaN into null). */
export const bpsToSend=(v:string)=>{const n=gstPercentToBps(v);return Number.isNaN(n)?-1:n;};
/** F4-2: the entry date starts at the day recorded at check-out (the prototype's own field; in server mode the Needed row's date from the paper list), then the planned departure. */
export const paperEntryDate=(s:{date:string;paperX?:{stays?:Record<string,{date?:string}>}},b?:{id:string;paperInvoiceNeeded?:string;departure?:string}):string=>b?.paperInvoiceNeeded??s.paperX?.stays?.[b?.id??'']?.date??b?.departure??s.date;
type L={desc:string;sac:string;qty:string;pct:string;gross:string;taxable:string;cgst:string;sgst:string};
const blankLine=():L=>({desc:'',sac:'996311',qty:'1',pct:'5',gross:'',taxable:'',cgst:'',sgst:''});
type Sec='bill'|'buyer'|'line'|'amounts'|'total';
function EnterInvoice({id,onDone}:{id:string;onDone:()=>void}){
  const {s,run,busy}=useHcc();
  const ser=useSeries();
  const b=s.bookings.find(x=>x.id===id);
  const [h,setH]=useState({no:'',date:paperEntryDate(s,b),time:'',copy:'Original',name:b?.guest??'',gstin:'',roundOff:'0',total:'',reason:''});
  const [lines,setLines]=useState<L[]>([blankLine()]);
  const [sec,setSec]=useState<Sec>('bill');
  const [cur,setCur]=useState(0);
  if(!b)return null;
  const set=(i:number,p:Partial<L>)=>setLines(lines.map((l,j)=>j===i?{...l,...p}:l));
  const sum=lines.reduce((a,l)=>a+paise(l.taxable)+paise(l.cgst)+paise(l.sgst),0)+paise(h.roundOff);
  const at=Math.min(cur,lines.length-1),l=lines[at]!;
  const submit=()=>{void run({type:'PAPER_INVOICE_ENTER',id,key:'paper:enter:'+nonce(),paper:{no:h.no,date:h.date,time:h.time,copy:h.copy,recipient:{type:h.gstin?'B2B':'B2C',name:h.name,...(h.gstin?{gstin:h.gstin}:{})},
    lines:lines.map(x=>({desc:x.desc,sac:x.sac,qty:Number(x.qty||1),bps:bpsToSend(x.pct),gross:paise(x.gross),taxable:paise(x.taxable),cgst:paise(x.cgst),sgst:paise(x.sgst)})),roundOff:paise(h.roundOff),total:paise(h.total),...(h.reason?{varianceReason:h.reason}:{})}},'Paper invoice entered').then(ok=>{if(ok)onDone();});};
  return <section className="paper-entry" aria-label="Enter the paper invoice"><h2 className="paper-entry-h">{`Room ${b.room} · ${b.guest}`}</h2>
    <FormSections sections={[{id:'bill',label:'Bill'},{id:'buyer',label:'Buyer'},{id:'line',label:`Line ${at+1}`},{id:'amounts',label:'Amounts'},{id:'total',label:'Totals'}]} value={sec} onChange={v=>setSec(v as Sec)}
      actions={<><button type="button" className="text-btn" onClick={onDone}>Cancel</button><button type="button" className="btn primary" disabled={busy||!h.no||!h.total} onClick={submit}>Enter</button></>}>
      {sec==='bill'&&<div className="paper-form">
        <F label="Number on the paper" wide><input value={h.no} onChange={e=>setH({...h,no:e.target.value})} placeholder={ser.eg(12)} autoCapitalize="characters"/></F>
        <F label="Date on the paper"><input type="date" value={h.date} onChange={e=>setH({...h,date:e.target.value})}/></F>
        <F label="Time"><input type="time" value={h.time} onChange={e=>setH({...h,time:e.target.value})}/></F></div>}
      {sec==='buyer'&&<div className="paper-form">
        <F label="Bill to" wide><input value={h.name} maxLength={120} onChange={e=>setH({...h,name:e.target.value})}/></F>
        <F label="Buyer GSTIN (company bill)" wide><input value={h.gstin} maxLength={15} onChange={e=>setH({...h,gstin:e.target.value.toUpperCase()})}/></F></div>}
      {sec==='line'&&<>
        <div className="paper-steps"><button type="button" className="btn paper-ic" aria-label="Previous line" disabled={at===0} onClick={()=>setCur(at-1)}><ChevronLeft size={20}/></button><strong>Line {at+1} of {lines.length}</strong>
          <button type="button" className="btn paper-ic" aria-label="Next line" disabled={at>=lines.length-1} onClick={()=>setCur(at+1)}><ChevronRight size={20}/></button>
          {lines.length<PAPER_MAX_LINES&&<button type="button" className="btn paper-ic" aria-label="Add a line" onClick={()=>{setLines([...lines,blankLine()]);setCur(lines.length);}}><Plus size={20}/></button>}
          {lines.length>1&&<button type="button" className="btn paper-ic" aria-label="Remove this line" onClick={()=>{setLines(lines.filter((_,j)=>j!==at));setCur(Math.max(0,at-1));}}><Trash2 size={20}/></button>}</div>
        <div className="paper-line-grid">
          <F label="Description" span={6}><input value={l.desc} maxLength={80} onChange={e=>set(at,{desc:e.target.value})}/></F>
          <F label="SAC" span={2}><input inputMode="numeric" value={l.sac} onChange={e=>set(at,{sac:e.target.value})}/></F>
          <F label="Qty" span={2}><input inputMode="numeric" value={l.qty} onChange={e=>set(at,{qty:e.target.value})}/></F>
          <F label="GST %" span={2}><input inputMode="decimal" value={l.pct} onChange={e=>set(at,{pct:e.target.value})}/></F></div></>}
      {sec==='amounts'&&<>
        <div className="paper-steps"><button type="button" className="btn paper-ic" aria-label="Previous line" disabled={at===0} onClick={()=>setCur(at-1)}><ChevronLeft size={20}/></button><strong>Line {at+1} of {lines.length}</strong>
          <button type="button" className="btn paper-ic" aria-label="Next line" disabled={at>=lines.length-1} onClick={()=>setCur(at+1)}><ChevronRight size={20}/></button>
          {lines.length<PAPER_MAX_LINES&&<button type="button" className="btn paper-ic" aria-label="Add a line" onClick={()=>{setLines([...lines,blankLine()]);setCur(lines.length);}}><Plus size={20}/></button>}
          {lines.length>1&&<button type="button" className="btn paper-ic" aria-label="Remove this line" onClick={()=>{setLines(lines.filter((_,j)=>j!==at));setCur(Math.max(0,at-1));}}><Trash2 size={20}/></button>}</div>
        <div className="paper-line-grid">
          <F label="Amount incl. GST (₹)" span={3}><input inputMode="decimal" value={l.gross} onChange={e=>set(at,{gross:e.target.value})}/></F>
          <F label="Taxable (₹)" span={3}><input inputMode="decimal" value={l.taxable} onChange={e=>set(at,{taxable:e.target.value})}/></F>
          <F label="CGST (₹)" span={3}><input inputMode="decimal" value={l.cgst} onChange={e=>set(at,{cgst:e.target.value})}/></F>
          <F label="SGST (₹)" span={3}><input inputMode="decimal" value={l.sgst} onChange={e=>set(at,{sgst:e.target.value})}/></F></div></>}
      {sec==='total'&&<div className="paper-form">
        <F label="Round-off on the paper (₹)"><input inputMode="decimal" value={h.roundOff} onChange={e=>setH({...h,roundOff:e.target.value})}/></F>
        <F label="Total on the paper (₹)"><input inputMode="decimal" value={h.total} onChange={e=>setH({...h,total:e.target.value})}/></F>
        <F label="Reason, if a rate slab differs from HCC (Owner decides)" wide><input value={h.reason} maxLength={200} onChange={e=>setH({...h,reason:e.target.value})}/></F>
        <FitNote className="paper-hint" lines={1} text={<>Lines + round-off add up to {money(sum)} · the total is a whole number of rupees, the folio total rounded to the nearest rupee (a mismatch is refused with the figures).</>}/></div>}
    </FormSections></section>;
}

function MoneyTab(){
  const {s,run,busy,toast}=useHcc();
  const [part,setPart]=useState<'receipt'|'shift'>('receipt');
  const [r,setR]=useState({id:'',no:'',date:s.date,amount:'',method:'Cash',reference:'',kind:'payment'});
  const methods=(s.settings as {paymentMethods?:string[]}).paymentMethods??['Cash','UPI','Card','Bank transfer'];
  const [sh,setSh]=useState({date:s.date,shift:'Morning',from:'',to:'',cashier:'',opening:'',handover:'',counted:'',nos:'',reason:''});
  const [outs,setOuts]=useState<{no:string;purpose:string;amount:string}[]>([]); // FO-12 paid-out vouchers of the shift
  const [po,setPo]=useState(0),at=Math.max(0,Math.min(po,outs.length-1));
  const setOut=(p:Partial<{no:string;purpose:string;amount:string}>)=>setOuts(outs.map((x,j)=>j===at?{...x,...p}:x));
  const [sec,setSec]=useState<'shift'|'cash'|'slips'|'outs'>('shift');
  const [rsec,setRsec]=useState<'stay'|'pay'>('stay');
  const submitReceipt=()=>{void run({type:'PAPER_RECEIPT_ENTER',id:r.id,no:r.no,date:r.date,amount:paise(r.amount),method:r.method,reference:r.reference,kind:r.kind,key:'paper:rc:'+nonce()},'Paper receipt entered').then(ok=>{if(ok){setR({...r,no:'',amount:'',reference:''});setRsec('stay');}});};
  const entered=ppReceipts(s);
  const submitShift=()=>{
    // audit S3: a voucher with anything written on it needs an amount; it is opened and named, never dropped. Wholly empty vouchers are ignored.
    const typed=(o:{no:string;purpose:string;amount:string})=>!!(o.no+o.purpose+o.amount).trim();
    const bad=outs.findIndex(o=>typed(o)&&!(o.amount.trim()&&Number(o.amount)>=0&&Number.isFinite(Number(o.amount))));
    if(bad>=0){setSec('outs');setPo(bad);toast(`Paid-out ${bad+1}: amount. Type the rupees as digits, or remove this paid-out.`,true);return;}
    void run({type:'PAPER_SHIFT_ENTER',date:sh.date,shift:sh.shift,from:sh.from,to:sh.to,cashier:sh.cashier,opening:paise(sh.opening),receiptNos:sh.nos.split(/[ ,]+/).filter(Boolean).map(x=>x.toUpperCase()),paidOuts:outs.filter(typed).map(o=>({no:o.no,purpose:o.purpose,amount:paise(o.amount)})),handover:paise(sh.handover),counted:paise(sh.counted),...(sh.reason?{differenceReason:sh.reason}:{}),key:'paper:sh:'+nonce()},'Paper shift entered');};
  return <><Seg label="Receipts and shifts" value={part} onChange={setPart} opts={[{id:'receipt',label:'Receipt (FO-09)'},{id:'shift',label:'Shift (FO-10)'}]}/>
  {part==='receipt'&&<section className="paper-entry" aria-label="Paper receipt"><h2 className="paper-entry-h paper-entry-h-shift">Paper receipt (FO-09)</h2>
    <FormSections sections={[{id:'stay',label:'Stay'},{id:'pay',label:'Payment'}]} value={rsec} onChange={v=>setRsec(v as 'stay'|'pay')}
      actions={<><span className="muted paper-foot">{entered.length} entered. Paper cash goes on a paper shift, never into a live till.</span><button type="button" className="btn primary" disabled={busy||!r.id||!r.no||!r.amount} onClick={submitReceipt}>Enter receipt</button></>}>
      {rsec==='stay'&&<div className="paper-form">
        <F label="Stay" wide><select value={r.id} onChange={e=>setR({...r,id:e.target.value})}><option value="">Select the stay</option>{s.bookings.filter(b=>['In house','Confirmed'].includes(b.status)).map(b=><option key={b.id} value={b.id}>{b.guest} · room {b.room} · {bookingRef(b)}</option>)}</select></F>
        <F label="Receipt no"><input value={r.no} onChange={e=>setR({...r,no:e.target.value.toUpperCase()})} placeholder="R-0021"/></F>
        <F label="Date on the paper"><input type="date" value={r.date} onChange={e=>setR({...r,date:e.target.value})}/></F></div>}
      {rsec==='pay'&&<div className="paper-form">
        <F label="Amount (₹)"><input inputMode="decimal" value={r.amount} onChange={e=>setR({...r,amount:e.target.value})}/></F>
        <F label="Paid by"><select value={r.method} onChange={e=>setR({...r,method:e.target.value})}>{methods.map(m=><option key={m}>{m}</option>)}</select></F>
        <F label="Reference (UPI, card)"><input value={r.reference} onChange={e=>setR({...r,reference:e.target.value})}/></F>
        <F label="Kind"><select value={r.kind} onChange={e=>setR({...r,kind:e.target.value})}><option value="payment">Payment</option><option value="deposit">Advance / deposit</option></select></F></div>}
    </FormSections></section>}
  {part==='shift'&&<section className="paper-entry" aria-label="Paper shift"><h2 className="paper-entry-h paper-entry-h-shift">Cashier shift sheet (FO-10)</h2>
    <FormSections sections={[{id:'shift',label:'Shift'},{id:'cash',label:'Cash'},{id:'slips',label:'Receipts'},{id:'outs',label:`Paid-outs (${outs.length})`}]} value={sec} onChange={v=>setSec(v as 'shift'|'cash'|'slips'|'outs')}
      actions={<button type="button" className="btn primary" disabled={busy||!sh.cashier||!sh.counted} onClick={submitShift}>Enter shift</button>}>
      {sec==='shift'&&<div className="paper-form">
        <F label="Date"><input type="date" value={sh.date} onChange={e=>setSh({...sh,date:e.target.value})}/></F>
        <F label="Shift"><select value={sh.shift} onChange={e=>setSh({...sh,shift:e.target.value})}><option>Morning</option><option>Evening</option><option>Night</option></select></F>
        <F label="From"><input type="time" value={sh.from} onChange={e=>setSh({...sh,from:e.target.value})}/></F>
        <F label="To"><input type="time" value={sh.to} onChange={e=>setSh({...sh,to:e.target.value})}/></F></div>}
      {sec==='cash'&&<div className="paper-form">
        <F label="Opening cash (₹)"><input inputMode="decimal" value={sh.opening} onChange={e=>setSh({...sh,opening:e.target.value})}/></F>
        <F label="Handed over (₹)"><input inputMode="decimal" value={sh.handover} onChange={e=>setSh({...sh,handover:e.target.value})}/></F>
        <F label="Counted cash (₹)"><input inputMode="decimal" value={sh.counted} onChange={e=>setSh({...sh,counted:e.target.value})}/></F>
        <F label="Cashier"><input value={sh.cashier} maxLength={60} onChange={e=>setSh({...sh,cashier:e.target.value})}/></F></div>}
      {sec==='slips'&&<div className="paper-form">
        <F label="Cash receipts on this shift (R-0034 R-0035 …)" wide><input value={sh.nos} onChange={e=>setSh({...sh,nos:e.target.value})}/></F>
        <F label="Reason, if the count differs" wide><input value={sh.reason} maxLength={200} onChange={e=>setSh({...sh,reason:e.target.value})}/></F></div>}
      {sec==='outs'&&<div className="paper-outs" role="group" aria-label="Paid-out vouchers (FO-12) of this shift">
        {!outs.length?<><FitNote className="paper-warn" lines={2} text={<><AlertTriangle size={14}/> Do not enter paid-out vouchers (FO-12) as ordinary till expenses: they would hit a live drawer. Type them here: expected cash is opening + cash receipts − paid-outs − handed over, so a paid-out left out shows as a false cash short.</>}/>
          <button type="button" className="btn" onClick={()=>{setOuts([{no:'',purpose:'',amount:''}]);setPo(0);}}>Add a paid-out</button></>:<>
          {/* FIX11c: one voucher at a time, like the invoice lines, so the screen never scrolls (DEC-213) */}
          <div className="paper-steps"><button type="button" className="btn paper-ic" aria-label="Previous paid-out" disabled={at===0} onClick={()=>setPo(at-1)}><ChevronLeft size={20}/></button><strong aria-label={`Paid-out ${at+1} of ${outs.length}`}>{at+1} of {outs.length}</strong>
            <button type="button" className="btn paper-ic" aria-label="Next paid-out" disabled={at>=outs.length-1} onClick={()=>setPo(at+1)}><ChevronRight size={20}/></button>
            <button type="button" className="btn paper-ic" aria-label="Add a paid-out" onClick={()=>{setOuts([...outs,{no:'',purpose:'',amount:''}]);setPo(outs.length);}}><Plus size={20}/></button>
            <button type="button" className="btn paper-ic" aria-label="Remove this paid-out" onClick={()=>{setOuts(outs.filter((_,j)=>j!==at));setPo(Math.max(0,at-1));}}><Trash2 size={20}/></button></div>
          <div className="paper-form">
            <F label="Voucher no"><input value={outs[at]!.no} maxLength={20} onChange={e=>setOut({no:e.target.value})}/></F>
            <F label="Amount (₹)"><input inputMode="decimal" value={outs[at]!.amount} onChange={e=>setOut({amount:e.target.value})}/></F>
            <F label="Purpose (not a till expense)" wide><input value={outs[at]!.purpose} maxLength={80} onChange={e=>setOut({purpose:e.target.value})}/></F></div></>}</div>}
    </FormSections></section>}
  </>;
}

function NumbersTab(){
  const {s,run,busy,permission}=useHcc();
  const ser=useSeries();
  const [part,setPart]=useState<'books'|'cancel'|'gaps'>('books');
  const [bk,setBk]=useState({from:'',to:'',issuedTo:''});
  const [c,setC]=useState({no:'',reason:''});
  const [back,setBack]=useState('');
  const o=ppOpenOutage(s)??(s.paperX?.outages??[]).at(-1);
  const gaps=o?ppGapList(s,o):[];
  const can=permission('approve');
  const cancelled=s.paperX?.cancelled??[];
  return <><Seg label="Numbers" value={part} onChange={setPart} opts={[{id:'books',label:'Bill books'},{id:'cancel',label:`Cancelled (${cancelled.length})`},{id:'gaps',label:`Gaps (${gaps.length})`}]}/>
  {part==='books'&&<ScrollPanel label="Bill books" title="Bill books (CC-02)">
    {can?<form className="paper-form" onSubmit={e=>{e.preventDefault();void run({type:'PAPER_BOOK_RECORD',from:Number(bk.from),to:Number(bk.to),issuedTo:bk.issuedTo,date:s.date,key:'paper:bk:'+nonce()},'Bill book recorded');}}>
      <p className="muted paper-hint">Digits only: {ser.eg(101)} → <strong>101</strong>.</p>
      <F label="First number (digits, e.g. 101)"><input inputMode="numeric" placeholder="101" value={bk.from} onChange={e=>setBk({...bk,from:e.target.value.replace(/\D/g,'')})}/></F>
      <F label="Last number (digits, e.g. 150)"><input inputMode="numeric" placeholder="150" value={bk.to} onChange={e=>setBk({...bk,to:e.target.value.replace(/\D/g,'')})}/></F>
      <F label="Issued to" wide><input value={bk.issuedTo} maxLength={60} onChange={e=>setBk({...bk,issuedTo:e.target.value})}/></F>
      <button className="btn" disabled={busy||!bk.from||!bk.to}>Record book</button></form>:<p className="muted padded">A Manager or the Owner records the bill books.</p>}
    {(s.paperX?.books??[]).map(x=><p key={x.id} className="muted padded">FY {x.fy} · M{String(x.from).padStart(4,'0')} – M{String(x.to).padStart(4,'0')}{x.issuedTo?` · ${x.issuedTo}`:''}</p>)}
  </ScrollPanel>}
  {part==='cancel'&&<ScrollPanel label="Cancelled numbers" title="Spoilt and cancelled numbers">
    {can&&<form className="paper-form" onSubmit={e=>{e.preventDefault();void run({type:'PAPER_NO_CANCEL',no:c.no,reason:c.reason,key:'paper:cx:'+nonce()},'Number marked cancelled').then(ok=>{if(ok)setC({no:'',reason:''});});}}>
      <F label="Number" wide><input value={c.no} onChange={e=>setC({...c,no:e.target.value.toUpperCase()})} placeholder={ser.eg(13)}/></F>
      <F label="Reason (10 to 200 characters)" wide><input value={c.reason} maxLength={200} onChange={e=>setC({...c,reason:e.target.value})}/></F>
      <button className="btn" disabled={busy||!c.no||c.reason.trim().length<10}>Mark cancelled</button></form>}
    {cancelled.map(x=><div key={x.no} className="paper-row"><div><strong>{x.no}</strong><small>{x.reason}</small></div>
      {can&&<button className="text-btn" disabled={busy||back.trim().length<10} title="Write the reason first" onClick={()=>void run({type:'PAPER_NO_UNCANCEL',no:x.no,reason:back.trim(),key:'paper:ux:'+x.no},'Number is no longer cancelled').then(ok=>{if(ok)setBack('');})}>Take back</button>}</div>)}
    {can&&cancelled.length>0&&<F label="Reason to take a cancelled number back (10 to 200 characters)" wide><input value={back} maxLength={200} onChange={e=>setBack(e.target.value)}/></F>}
  </ScrollPanel>}
  {part==='gaps'&&<ScrollPanel label="Number gaps" title={`Numbers neither entered nor cancelled (${gaps.length})`}>
    {gaps.length?<ul className="paper-block">{gaps.map(g=><li key={g}><AlertTriangle size={14}/> {g}</li>)}</ul>:<Empty title="No gaps" body="Every number between the first and the last used is entered or marked cancelled."/>}
  </ScrollPanel>}</>;
}

function LogTab(){
  const {s}=useHcc();
  const outages=[...(s.paperX?.outages??[])].sort((a,b)=>b.serial-a.serial);
  return <ScrollPanel label="Re-entry log" title="Re-entry log (CC-03)" actions={<button className="btn" onClick={()=>{void printDocument();}}><Printer size={15}/>Print</button>}>
    {outages.length?outages.map(o=>{const log=ppOutageLog(s,o);return <section key={o.id} className="paper-log"><h3 className="paper-h">CC-01 Sr. {o.serial} · {o.status} · from {o.startDate}{o.restoredDate?` to ${o.restoredDate}`:''}</h3>
      <div className="table-wrap paper-log-table"><table><thead><tr><th>Type</th><th>Number</th><th>Date</th><th>Who</th><th>Amount</th><th>Status</th></tr></thead>
        <tbody>{log.rows.map((r,i)=><tr key={i}><td data-label="Type">{r.type}</td><td data-label="Number">{r.no}</td><td data-label="Date">{r.date||'—'}</td><td data-label="Who">{r.who}</td><td data-label="Amount">{r.type==='cancelled'?'—':money(r.amount)}</td><td data-label="Status">{r.status}</td></tr>)}</tbody></table></div>
      <p className="muted">Paper invoices {money(log.manualTotal)} (FO-23) · HCC {money(log.hccTotal)} · {log.gaps.length} gap{log.gaps.length===1?'':'s'}</p></section>;})
      :<Empty title="No outage recorded" body="The log of paper documents appears here once manual mode has been declared."/>}
  </ScrollPanel>;
}

export function PaperPage(){
  const {s,permission}=useHcc();
  const ser=useSeries();
  const [tab,setTab]=useFitTab<Tab>('paper',TABS,'outage');
  if(!permission('checkout')&&!permission('approve'))return <FitPage title="Paper re-entry" sub="Bills written by hand while HCC was down"><Empty title="No access" body="Paper re-entry is for the front desk, Managers and the Owner."/></FitPage>;
  const o=ppOpenOutage(s);
  const tabs:{id:Tab;label:string;count?:number;badge?:'warn'|'danger'}[]=[{id:'outage',label:'Outage',badge:o&&ppOverdue(s,o)?'danger':undefined},
    {id:'invoices',label:'Invoices',count:s.bookings.filter(b=>ppStayState(s,b)==='Needed'||ppStayState(s,b)==='Pending').length||undefined},{id:'money',label:'Receipts'},{id:'numbers',label:'Numbers'},{id:'log',label:'Log'}]; // short labels: the tab strip is one row of 48 px buttons on the phone (D29-7)
  return <FitPage className="paper-page" title="Paper re-entry" sub={o?`Manual mode since ${o.startDate} · CC-01 Sr. ${o.serial}`:'Bills written by hand while HCC was down'} actions={<span className="muted paper-sub"><FileText size={14}/> Series {ser.head}</span>}
    tabs={<FitTabs page="paper" tabs={tabs} value={tab} onChange={setTab}/>} layout="fill">
    {tab==='outage'&&<OutageTab/>}{tab==='invoices'&&<InvoicesTab/>}{tab==='money'&&<MoneyTab/>}{tab==='numbers'&&<NumbersTab/>}{tab==='log'&&<LogTab/>}
  </FitPage>;
}
