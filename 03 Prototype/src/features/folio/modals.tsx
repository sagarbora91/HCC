// Stream C · Folio dialogs: booking/folio (SCR-08), payment with mixed tenders (SCR-09), charge/discount, checkout with
// company credit (SCR-10), sample invoice, refund request, correction request and credit note.
import {ppStayState,ppFolioLine,ppCopyMark,ppCopyDate} from '../../domain/streams/paper-invoice'; // PAP lane 3: server-mode paper state; lane 5: folio line + copy mark
import {CompStayNote} from './CompStay'; // SF3-C1
import {usePaperCheckout} from './PaperCheckout'; // PAP fix 4 · D29-1
import {PrintTitle,PrintNotes} from '../exports/PrintNotes';
import {DocPrintButton} from '../reports/documents/DocButton'; // F7-R7
import {printDocument} from '../../app/native';
import {FeedbackSheet,FeedbackBillLine} from '../guest-services/Feedback'; // F4-T3
import {bookingRef} from '../../domain/bookingRef';
import React,{useState,useEffect} from 'react';
import {Receipt,Printer,Info,ShieldCheck,Check,ArrowRight,Hotel,Plus,Trash2,RotateCcw,Building2,AlertTriangle} from 'lucide-react';
import {resStatus,Approval,money,nights,totals,mnySameMethod,folioNights,folioRefundable,folioRefunded,folioLineReversed,folioLineCorrectable,folioApprovalsFor,folioApprovalStatus,folioKind,folioKindLabel,folioReceiptLabel,folioCompanyCreditState,folioCheckoutBlockers,FOLIO_MANAGER_CREDIT_LIMIT,mnyNames,mnyMethod,mnyIsDrawer,mnyPick,plural,rbacCanViewFolios,rbacCanDiscount,rbacCanRequestCorrection,rbacDiscountLimit,rbacApprovalLimit,RBAC_OWNER_DECIDES} from '../../services/mock';
import {useHcc} from '../../app/context';
import {cbIsLocked,cbLockedMessage,lineTax,gstLineSplit,gstSplitLines,gstPct,gstHalfPct,gstForFolioAdjustment,GST_CHARGE_CATEGORIES} from '../../services/mock';
import {Pill,Empty,field,amount,submit,shortDate} from '../../components/ui';
import {bookingActionSlots} from '../../app/registry';
import {CompanyCreditPanel} from '../groups/credit';
import {ApplyDepositPanel,useOtaCredit} from './deposit'; // ACC-2
import {useCashBlock} from '../../clients/sync/cashier-ui';
import {recentEqualReceipt,onFolioDuplicate} from '../../domain/streams/folio'; // AF-PAY08
// F8-SF-UI
import {pcMethodOf,pcCorrectedFrom} from '../../services/mock'; // SF3-B1
import {folioLineDesc} from '../../domain/reports/documents/folio'; // D27-2: the one description of a line on every preview and print
import {sfIsSplit,sfView,sfFolio,sfIssueInvoiceDue,sfMoveNote,sfMoveRefusal,sfRouteTarget} from '../../services/mock'; // SF2B-MEALS20: sfRouteTarget
import type {Booking} from '../../domain/types'; // SF2B-INV
import {gstAdjustmentMixed} from '../../domain/gst'; // F8C
import {DiscountLinePicker,CreditLinePicker,creditLinesOf} from './AdjustLines'; // SF2B-MEALS20 (SFQ-20)
import {SfSwitcher,SfFolioBar,SfCheckoutSheet,SfInvoiceList,SfApplyDeposits} from './Split';
import {sfCurrent,sfFolioOfModal,sfOpen,sfWithFolio,sfSettleSheet,sfFolioPayer,sfDocBooking,sfDepositFolio} from './SplitLogic';
// F8-SF-UI end
const useBooking=(id:string)=>{const c=useHcc();return {...c,b:c.s.bookings.find(b=>b.id===id)};};
/** Production only (W4 D1): issue the tax invoice for a departed stay that has none — the step after checkout was refused (e.g. no hotel
 *  GSTIN yet) or the checkout user could not issue invoices. Maps to IssueInvoice (sync/money.ts INVOICE_ISSUE) with a stable key. */
export function IssueInvoiceAction({b,className='btn primary'}:{b:{id:string;status:string;invoiceNo?:string;folios?:Booking['folios'];lines?:Booking['lines'];paperInvoice?:Booking['paperInvoice'];paperInvoiceNeeded?:Booking['paperInvoiceNeeded']};className?:string}){
  const {run,busy,permission,s}=useHcc();
  if(process.env.HCC_BUILD!=='production'||!sfIssueInvoiceDue(b)||!permission('checkout')||ppStayState(s,b))return null; // PAP FIX1 1: never offered on a paper stay; // SF2B-INV: shown while a folio with lines has no number
  return <button className={className} disabled={busy} onClick={()=>run({type:'INVOICE_ISSUE',id:b.id,key:'invoice:'+b.id},'Tax invoice issued')}><Receipt size={16}/> Issue invoice</button>;
}
const Missing=()=><Empty title="This record is unavailable" body="The booking may have been removed when a scenario was reloaded."/>;
const userName=(s:ReturnType<typeof useHcc>['s'],id?:string)=>s.users.find(u=>u.id===id)?.name.split(' · ')[0]??id??'—';
const statusTone=(st:string)=>st==='Pending'?'orange':st==='Approved'||st==='Executed'?'green':'neutral';

/** One folio approval with its decision/execution controls (used in the folio dialog and on the Folios page). */
export function FolioApprovalRow({a,showGuest=false}:{a:Approval;showGuest?:boolean}){
  const {s,uid,user,permission,run,busy,open}=useHcc();
  const kind=folioKind(a),status=folioApprovalStatus(s,a),b=s.bookings.find(x=>x.id===a.booking);
  const own=a.actor===uid,canDecide=status==='Pending'&&permission('approve');
  // DEC-063: corrections / credit notes → Owner only (G3); a Manager approves discounts up to the Manager limit (G1).
  const aprLimit=kind==='discount'?rbacApprovalLimit(s,uid):undefined;
  const ownerOnly=RBAC_OWNER_DECIDES.includes(kind)&&user.role!=='Owner';
  const overLimit=kind==='company-credit'&&a.amount>FOLIO_MANAGER_CREDIT_LIMIT&&user.role!=='Owner'||aprLimit!==undefined&&a.amount>aprLimit||ownerOnly;
  const target=kind==='refund'?` · receipt ${a.target}`:kind==='correction'?` · line ${b?.lines.find(l=>l.id===a.target)?.label??a.target}`:kind==='credit-note'&&a.target?` · invoice ${a.target}`:kind==='payment-type'?` · receipt ${a.target} to ${String((a.meta as {method?:string}|undefined)?.method??'')}`:'';
  const okMsg:Record<string,string>={'stay-complimentary':'Complimentary stay approved — the open nights now post at ₹0','payment-type':'Payment type corrected — the books follow today','line-move':'Move approved — the charge is now on the other folio',discount:'Discount approved and posted',refund:'Refund approved — a cashier can now execute it','company-credit':'Company credit approved — it is applied at checkout',correction:'Correction approved — reversal line posted','credit-note':'Credit note approved and issued'};
  return <div className="request folio-request">
    <div><strong>{folioKindLabel[kind]??kind}{kind==='line-move'&&(a.meta as Record<string,unknown>|undefined)?.toFolio?` ${String((a.meta as Record<string,unknown>).toFolio)}`:''}{kind==='line-move'&&(a.meta as Record<string,unknown>|undefined)?.compChoice?(a.meta as Record<string,unknown>).compChoice==='charge'?' · Charge the company':' · Keep the night free':''} · {money(a.amount)}{showGuest&&b?` · ${b.guest}`:''}</strong>
      <p>{a.id}{showGuest&&b?` · ${bookingRef(b)}`:''}{target} · {a.reason} · requested by {userName(s,a.actor)}{a.approver?` · decided by ${userName(s,a.approver)}`:''}{a.expiresAt&&status==='Pending'?` · expires ${shortDate(a.expiresAt.slice(0,10))} ${a.expiresAt.slice(11)}`:''}</p>
      {status==='Pending'&&own&&<p className="muted">Your own request — another authorised user must decide it.</p>}
      {canDecide&&!own&&overLimit&&<p className="muted">{ownerOnly?'Corrections and credit notes are approved by an Owner.':aprLimit!==undefined?`Above ${money(aprLimit)} — only an Owner can approve this discount.`:`Above ${money(FOLIO_MANAGER_CREDIT_LIMIT)} — only an Owner can approve this company credit.`}</p>}
    </div>
    <Pill tone={statusTone(status)}>{status}</Pill>
    {canDecide&&!own&&<div className="inline">
      <button className="btn small-btn" disabled={busy||overLimit} title={overLimit?'Owner approval required':undefined} onClick={()=>run({type:a.meta?.command as string||'APPROVAL',id:a.id,approve:true,key:'approval:'+a.id},okMsg[kind]??'Request approved')}>Approve</button>
      <button className="text-btn" disabled={busy} onClick={()=>run({type:a.meta?.command as string||'APPROVAL',id:a.id,approve:false,key:'approval-no:'+a.id},'Request rejected')}>Reject</button></div>}
    {status==='Expired'&&a.status==='Pending'&&permission('approve')&&!own&&<button className="text-btn" disabled={busy} onClick={()=>run({type:'APPROVAL',id:a.id,approve:false,key:'approval-no:'+a.id},'Expired request dismissed')}>Dismiss</button>}
    {kind==='refund'&&status==='Approved'&&(permission('payments')
      ?<button className="btn small-btn primary" disabled={busy} onClick={()=>open({type:'refund-execute',id:a.id})}>Execute refund</button>
      :<span className="muted">A cashier executes it</span>)}
  </div>;
}

export function BookingModal({id}:{id:string}){
  const {b,s,uid,permission,act,open,run,busy}=useBooking(id);
  const [chosen,setChosen]=useState('A'); // F8-SF-UI: shown folio
  if(!b)return <Missing/>;
  if(!rbacCanViewFolios(s,uid))return <Empty title="Access denied" body="Your role cannot open guest folios."/>;
  const fol=sfCurrent(b,chosen),v=sfIsSplit(b)?sfView(b,fol):b; // F8-SF-UI: v = the shown folio (identity on a single-folio stay)
  const readOnly=!permission(['billing','reservations']); // DEC-063 G4: the Accountant checks folios read-only
  const canCorrect=rbacCanRequestCorrection(s,uid);
  const t=totals(v),active=['Confirmed','In house'].includes(b.status),n=folioNights(b); // F8-SF-UI: t = shown folio
  const approvals=folioApprovalsFor(s,b.id);
  const closed=(d:string)=>s.closedDates.includes(d);
  return <><div className="modal-heading"><div className="eyebrow">{bookingRef(b)} · ROOM {b.room}{b.invoiceNo?` · INVOICE ${b.invoiceNo}`:''}</div><h2>{b.guest}</h2>
      <div className="inline">{(()=>{const st=resStatus(s,b);return <Pill tone={st==='In house'?'green':st==='Confirmed'?'blue':st==='Held'?'orange':'neutral'}>{st}</Pill>;})()}<span>{shortDate(b.arrival)} — {shortDate(b.departure)} · {plural(nights(b.arrival,b.departure),'night')} · {plural(b.people,'guest')}</span>
        <span className={'folio-nights '+(n.posted<n.agreed?'short':'')} title="Room nights are posted by the nightly audit">Nights posted {n.posted} of {n.agreed} agreed</span></div>
      {b.company&&<p className="folio-company"><Building2 size={14}/>{b.company.name}{b.company.gstin?` · ${process.env.HCC_BUILD==='production'?'GSTIN':'GSTIN (placeholder)'} ${b.company.gstin}`:''}</p>}</div>
    <CompStayNote b={b}/>{/* SF3-C1 */}
    {b.paperInvoice&&<p className="folio-company paper-folio-line" data-testid="paper-folio-line"><Receipt size={14}/>{ppFolioLine(b,id=>userName(s,id))}</p>}{/* PAP lane 5 */}
    <SfSwitcher b={b} value={fol} onChange={setChosen}/>{/* F8-SF-UI */}
    <SfFolioBar b={b} folio={fol}/>{/* F8-SF-UI */}
    <div className="booking-actions">
      {b.status==='Confirmed'&&act('reservations',()=>open({type:'cancel',id:b.id}),'Cancel / no-show','btn subtle')}
      {b.status==='In house'&&act('checkout',()=>open({type:'checkout',id:b.id}),'Checkout','btn primary')}
      {active&&act('reservations',()=>open({type:b.status==='In house'?'stay-move':'move',id:b.id}),b.status==='In house'?'Move / extend stay':'Change dates / room','btn subtle')}
      {b.status==='Departed'&&canCorrect&&<button className="btn subtle" disabled={busy} onClick={()=>open(sfOpen(b,'credit-note',fol))}>Request credit note</button>}
      <IssueInvoiceAction b={b}/>
      {bookingActionSlots.map((Slot,i)=><Slot key={i} b={b} folio={fol}/>)}
    </div>
    {readOnly&&<div className="info-note"><Info size={16}/>Read-only check (Accountant). You can request a correction or credit note; the Owner approves it.</div>}
    <div className="folio-totals"><div><span>Charges + tax</span><strong>{money(t.total)}</strong></div><div><span>Net paid / advance</span><strong>{money(t.paid)}</strong></div><div><span>Deposit held</span><strong>{money(t.deposit)}</strong></div><div className={t.balance>0?'balance-due':'balance-clear'}><span>{t.balance<0?'Credit balance':'Balance due'}</span><strong>{money(t.balance)}</strong></div></div>
    <div className="section-title compact"><h3>{sfIsSplit(b)?`Folio ${fol}`:'Guest folio'}</h3><div className="inline">{active&&act('billing',()=>open(sfOpen(b,'charge',fol)),'Add charge','text-btn')}{active&&rbacCanDiscount(s,uid)&&<button className="text-btn" disabled={busy} onClick={()=>open(sfOpen(b,'discount',fol))}>Discount</button>}{!['Held','Expired','Cancelled','No show'].includes(resStatus(s,b))&&act('payments',()=>open(sfOpen(b,'payment',fol)),'Record payment','btn small-btn')}</div></div>
    <div className="table-wrap folio-table"><table><thead><tr><th>Description</th><th>Service date</th><th>Net amount</th><th>GST</th><th><span className="sr-only">Actions</span></th></tr></thead><tbody>{v.lines.map(l=>{const reversed=folioLineReversed(b,l.id);
      const mv=sfIsSplit(b)?sfMoveNote(s,b,l):undefined; // SF2B-MOVE
      return <tr key={l.id} className={reversed||l.reversalOf?'folio-line-muted':''}><td><strong>{l.label}</strong><small>{l.kind}{l.reversalOf&&!l.movedTo?' · reverses '+l.reversalOf:''}{reversed&&!mv?' · reversed':''}{closed(l.date)?' · closed date (read-only)':''}{mv?` · ${mv.text}${mv.approver?' · approved by '+userName(s,mv.approver):''}`:''}</small></td><td data-label="Service date">{shortDate(l.date)}</td><td className="number" data-label="Net amount">{money(l.amount)}</td><td className="number" data-label="GST">{money(lineTax(l))}<small>{gstPct(l.taxBps)}</small></td>
        <td>{reversed?<Pill>{mv?'Moved':'Reversed'}</Pill>:l.reversalOf?<Pill tone="blue">{l.movedTo?'Move':'Reversal'}</Pill>:<>{active&&canCorrect&&folioLineCorrectable(s,b,l)?<button className="text-btn" disabled={busy} onClick={()=>open({type:'correction',id:b.id,room:l.id})}>Correct</button>:null}{b.status==='In house'&&sfIsSplit(b)&&permission('billing')&&!sfMoveRefusal(b,l)&&!folioApprovalsFor(s,b.id).some(a=>a.kind==='line-move'&&a.status==='Pending'&&a.target===l.id)?<button className="text-btn" disabled={busy} onClick={()=>open({type:'sf-move',id:b.id,room:l.id})}>Move</button>:null}</>}</td></tr>;})}</tbody></table>{!v.lines.length&&<Empty title="No charges yet" body="Room nights are posted by the nightly audit. Add a service charge if needed."/>}</div>
    <div className="section-title compact"><h3>Receipts & deposits</h3><span className="muted">Manual demonstration records</span></div>
    <div className="receipt-list">{v.receipts.map(r=>{const refundable=r.kind==='payment'?folioRefundable(s,b,r.id):0,refunded=r.kind==='payment'?folioRefunded(b,r.id):0;
      return <div key={r.id}><span className="receipt-icon"><Receipt size={16}/></span><div><strong>{folioReceiptLabel[r.kind]??r.kind} · {pcMethodOf(b,r)}</strong><small>{r.id} · {shortDate(r.date)} · {r.reference}{pcCorrectedFrom(b,r)?' · corrected from '+pcCorrectedFrom(b,r):''}{r.refundOf?' · refund of '+r.refundOf:''}{r.tenderGroup?' · mixed tender '+r.tenderGroup:''}{refunded?' · refunded '+money(refunded):''}{r.actor?` · by ${userName(s,r.actor)}`:''}</small></div>
        <strong className="number">{['refund','deposit-return'].includes(r.kind)?'−':''}{money(r.amount)}</strong>
        <DocPrintButton doc="doc.receipt" params={{booking:b.id,receipt:r.id}} label="Receipt" className="text-btn"/>{/* F7-R7 */}
        {refundable>0&&permission('payments')&&(()=>{const locked=cbIsLocked(s,r.date),why=cbLockedMessage(r.date,'a refund against receipt '+r.id);return <><button className="text-btn" disabled={busy||locked} title={locked?why:undefined} onClick={()=>open({type:'refund',id:b.id,room:r.id})}><RotateCcw size={13}/> Request refund</button>{locked&&<small className="f-why">{why}</small>}</>;})()} {/* DEC-065 */}
        {['payment','deposit'].includes(r.kind)&&permission('payments')&&!folioApprovalsFor(s,b.id).some(a=>a.kind==='payment-type'&&a.status==='Pending'&&a.target===r.id)&&<button className="text-btn" disabled={busy} onClick={()=>open({type:'pay-correct',id:b.id,room:r.id})}>Correct payment type</button>}{/* SF3-B1 */}</div>;})}
      {!v.receipts.length&&<p className="muted padded">No receipts recorded.</p>}</div>
    {approvals.length>0&&<><div className="section-title compact"><h3>Folio requests</h3><span className="muted">Someone else decides a request; a Manager's or the Owner's own request is approved in the same step</span></div><div className="request-list folio-requests">{approvals.map(a=><FolioApprovalRow key={a.id} a={a}/>)}</div></>}
    <div className="modal-actions"><span className="footnote">GST per line at its snapshot rate (illustrative — CA to confirm). No real guest documents stored.</span><button className="btn" disabled={busy} onClick={()=>open(sfOpen(b,'invoice',fol))}><Printer size={16}/>{v.invoiceNo?(process.env.HCC_BUILD==='production'?'Invoice ':'Sample invoice ')+v.invoiceNo:sfIsSplit(b)?`Folio ${fol} preview`:'Folio preview'}</button></div></>;
}
type Row={method:string;amount:string;reference:string};
const paise=(v:string)=>Math.round(Number(v||0)*100);
/** SCR-09 payment dialog: one or more tender rows summing to the amount, then a confirmation summary before posting. */
export function PaymentModal({id}:{id:string}){
  const {s,b,run,booking,modal,busy}=useBooking(id);
  const [dup,setDup]=useState<{receiptId:string;message:string}|null>(null),[confirmDup,setConfirmDup]=useState(false); // AF-PAY08
  useEffect(()=>onFolioDuplicate(modal?.key,setDup),[modal?.key]); // AF-PAY08: the shell announces a refused equal receipt for this dialog's key
  const pf=sfFolioOfModal(b,modal?.room),bv=b&&pf?sfView(b,pf):b; // F8-SF-UI: the folio this payment is for
  const t=bv?totals(bv):undefined;
  const [kind,setKind]=useState('payment');
  // MA-3: methods from the payment-methods master (front desk); reference rule and drawer effect from the row.
  const coFolio=!!b&&!!pf&&sfIsSplit(b)&&sfFolio(b,pf)?.payer.kind==='company'; // F8D-FOLIO: SF-CONTRACT 3/6: a company folio takes bank / UPI / card, never cash
  const methods=mnyNames(s,'frontdesk').filter(m=>!(coFolio&&mnyIsDrawer(s,m))),needsRef=(m:string)=>!!mnyMethod(s,m)?.needsReference;
  const firstCash=methods.find(m=>mnyIsDrawer(s,m)),firstOther=methods.find(m=>!mnyIsDrawer(s,m))??methods[0]??'';
  const [total,setTotal]=useState(t&&t.balance>0?String(t.balance/100):'');
  const cashBlock=useCashBlock(); // APK12-3: production, no own cashier shift → cash tender disabled with a hint
  const [rows,setRows]=useState<Row[]>([{method:cashBlock||!firstCash?firstOther:firstCash,amount:'',reference:''}]);
  const [step,setStep]=useState<'form'|'confirm'>('form');
  const [problem,setProblem]=useState('');
  if(!b||!t)return <Missing/>;
  const single=rows.length===1;
  const effective=rows.map(r=>({...r,amount:single?total:r.amount}));
  const sum=effective.reduce((a,r)=>a+paise(r.amount),0),target=paise(total);
  const setRow=(i:number,p:Partial<Row>)=>setRows(rows.map((r,j)=>j===i?{...r,...p}:r));
  const check=()=>{
    if(!(target>0))return 'Enter an amount greater than zero.';
    if(effective.some(r=>!(paise(r.amount)>0)))return 'Every tender row needs an amount greater than zero.';
    if(sum!==target)return `Tender rows total ${money(sum)} but the amount is ${money(target)}. They must be equal.`;
    // AF2-PAYMETHODS (O8): a method the master no longer offers at the front desk (retired while the dialog was open, unknown) is refused with the server's words.
    for(const r of effective){const p=mnyPick(s,r.method,'frontdesk',r.reference,{requireReference:false});if(p.problem!==undefined)return p.problem;}
    if(effective.some(r=>needsRef(r.method)&&!r.reference.trim()))return 'Enter a demonstration transaction reference for each non-cash tender.';
    if(kind==='deposit-return'&&target>t.deposit)return 'Return cannot exceed the deposit held.';
    return '';
  };
  const next=(e:React.FormEvent)=>{e.preventDefault();const p=check();setProblem(p);if(!p)setStep('confirm');};
  const post=()=>{
    const base0=single?{type:'PAYMENT',id:b.id,amount:target,kind,method:effective[0].method,reference:effective[0].reference.trim(),key:modal!.key}
      :{type:'PAYMENT',id:b.id,amount:target,kind,tenders:effective.map(r=>({method:r.method,amount:paise(r.amount),reference:r.reference.trim()})),key:modal!.key};
    const base=sfWithFolio(b,pf,base0); // F8-SF-UI
    const cmd=dup&&confirmDup?{...base,confirmDuplicate:true}:base; // AF-PAY08: the same dialog, the same key; the cashier ticked "second, separate payment"
    run(cmd,single?'Receipt recorded once':`${rows.length} receipts recorded once`,{after:()=>booking(b.id)});
  };
  // AF-PAY08: early amber note (receipts carry their time in the demo; the server enforces the same 10-minute rule on its own clock) and, after a refusal, the confirmation tick.
  const early=recentEqualReceipt(bv!,effective.map(r=>({method:r.method,amount:paise(r.amount)})),s.clock,kind,(p,q)=>mnySameMethod(s,p,q));
  const dupNote=<>{early&&!dup&&<div className="info-note folio-dup-note" role="note"><AlertTriangle size={16}/><span>A {money(early.receipt.amount)} {early.receipt.method} receipt was recorded at {((early.receipt as {at?:string}).at??'').slice(11,16)}. Post again only for a second, separate payment.</span></div>}
    {dup&&<div className="info-note folio-dup-confirm" role="alert"><AlertTriangle size={16}/><span><strong className="folio-dup-title">Needs your confirmation</strong>{dup.message}</span></div>}
    {dup&&<label className="folio-dup-tick"><input type="checkbox" checked={confirmDup} onChange={e=>setConfirmDup(e.target.checked)}/><span>This is a second, separate payment</span></label>}</>;
  // AF-PAY08 end
  const kindLabel:Record<string,string>={payment:'Payment / advance against folio',deposit:'Receive refundable deposit','deposit-return':'Return refundable deposit'};
  if(step==='confirm')return <><div className="modal-heading"><div className="eyebrow">{bookingRef(b)} · {b.guest}</div><h2>Confirm before posting</h2><p>{kindLabel[kind]} · {money(target)}</p></div>
    <div className="summary-list">{effective.map((r,i)=><div key={i}><span>{r.method}{r.reference.trim()?' · '+r.reference.trim():''}</span><strong>{money(paise(r.amount))}</strong></div>)}
      <div><span>Total</span><strong>{money(target)}</strong></div>
      {kind==='payment'&&<div><span>Balance after posting</span><strong>{money(t.balance-target)}</strong></div>}</div>
    {dupNote}
    <div className="info-note folio-unverified"><AlertTriangle size={16}/><span><strong>Manual entry — bank/UPI transaction not verified</strong>. This is a fictional demonstration receipt; no money moves. Retrying after an unclear result reuses the same request and never creates a second receipt.</span></div>
    <div className="modal-actions"><button type="button" className="btn" disabled={busy} onClick={()=>setStep('form')}>Edit</button><button className="btn primary" disabled={busy||(!!dup&&!confirmDup)} onClick={post}>{busy?'Posting…':'Post '+(single?'receipt':rows.length+' receipts')} <Check size={16}/></button></div></>;
  return <><div className="modal-heading"><div className="eyebrow">{bookingRef(b)} · {b.guest}</div><h2>Record a payment{pf?` · folio ${pf}`:''}</h2><p>Balance {money(t.balance)} · Deposit held {money(t.deposit)}</p></div>
    <form className="form" onSubmit={next} noValidate>
      <label>Entry type<select name="kind" value={kind} onChange={e=>{setKind(e.target.value);if(e.target.value==='deposit-return')setRows(rows.slice(0,1));}}>{Object.entries(kindLabel).map(([k,v])=><option key={k} value={k}>{v}</option>)}</select></label>
      <label>Amount (₹)<input type="number" name="amount" min="0.01" step="0.01" value={total} onChange={e=>setTotal(e.target.value)} required/></label>
      <fieldset className="folio-tenders"><legend>Tender{single?'':'s'}</legend>
        {rows.map((r,i)=><div className="form-row folio-tender" key={i}>
          <label>Method<select value={r.method} onChange={e=>setRow(i,{method:e.target.value})}>{(methods.includes(r.method)?methods:[r.method,...methods]).map(x=><option key={x} disabled={mnyIsDrawer(s,x)&&!!cashBlock}>{x}</option>)}</select></label>
          {!single&&<label>Amount (₹)<input type="number" min="0.01" step="0.01" value={r.amount} onChange={e=>setRow(i,{amount:e.target.value})} aria-label={`Tender ${i+1} amount`}/></label>}
          <label>Reference{needsRef(r.method)?'':' (optional)'}<input value={r.reference} maxLength={100} placeholder={mnyIsDrawer(s,r.method)?'Demo cash':'Demo transaction reference'} onChange={e=>setRow(i,{reference:e.target.value})}/></label>
          {!single&&<button type="button" className="icon-btn" aria-label={`Remove tender ${i+1}`} onClick={()=>setRows(rows.filter((_,j)=>j!==i))}><Trash2 size={16}/></button>}
        </div>)}
        <div className="inline">{kind!=='deposit-return'&&rows.length<4&&<button type="button" className="text-btn" onClick={()=>setRows(single?[{...rows[0],amount:total},{method:firstOther,amount:'',reference:''}]:[...rows,{method:firstOther,amount:'',reference:''}])}><Plus size={14}/> Split across another tender</button>}
          {!single&&<span className={'muted '+(sum!==target?'folio-mismatch':'')}>Allocated {money(sum)} of {money(target||0)}{sum!==target?` · ${money(target-sum)} left`:' ✓'}</span>}</div>
      </fieldset>
      {coFolio&&<div className="info-note" role="note"><Info size={16}/>This folio belongs to the company: bank transfer, UPI or card only, never cash (DEC-076). It is otherwise settled on company credit at check-out.</div>}
      {cashBlock&&<div className="info-note" role="status"><Info size={16}/>{cashBlock}</div>}
      {early&&dupNote}
      {[...new Set(rows.map(r=>mnyMethod(s,r.method)).filter(m=>m&&Number(m.surchargePct)>0))].map(m=><div key={m!.id} className="info-note" role="note"><Info size={16}/>{m!.name}: surcharge {Number(m!.surchargePct)/100} % (payment methods master) — not added automatically; post it as a charge if the hotel applies it.</div>)}
      {problem&&<p className="field-error" role="alert">{problem}</p>}
      <div className="info-note"><Info size={16}/>Refunds are requested from the original receipt on the folio and need approval before a cashier executes them.</div>
      <div className="modal-actions"><button type="button" className="btn" onClick={()=>booking(b.id)}>Back to folio</button><button className="btn primary" disabled={busy}>Review <ArrowRight size={16}/></button></div></form></>;
}
export function ChargeModal({id,discount}:{id:string;discount:boolean}){
  const {b,s,uid,run,booking,modal,busy}=useBooking(id);
  if(!b)return <Missing/>;
  const cf=sfFolioOfModal(b,modal?.room); // F8-SF-UI
  const lim=rbacDiscountLimit(s,uid); // DEC-063 G1: limit of the signed-in role (undefined = Owner, no limit)
  const dv=discount?(cf?sfView(b,cf):sfIsSplit(b)?sfView(b,sfRouteTarget(b,'room')):b):b,needLine=discount&&gstAdjustmentMixed(dv); // SF2B-MEALS20 (SFQ-20): the line picker only when the folio needs it
  return <><div className="modal-heading"><h2>{discount?'Add a discount':'Add a service charge'}{cf?` · folio ${cf}`:''}</h2><p>{b.guest} · {bookingRef(b)}{cf?` · posts to folio ${cf}`:sfIsSplit(b)?' · posts by routing':''}</p></div>
    <form className="form" onSubmit={e=>submit(e,f=>run(sfWithFolio(b,cf,discount?{type:'DISCOUNT',id:b.id,amount:amount(f),reason:field(f,'description'),...(needLine?{lineId:field(f,'line')}:{}),key:modal!.key}:{type:'CHARGE',id:b.id,amount:amount(f),label:field(f,'description'),...(field(f,'gst')?{gst:field(f,'gst')}:{}),key:modal!.key}),discount?'Discount recorded or submitted for approval':'Service charge posted',{after:()=>booking(b.id)}))}>
      <label>{discount?'Reason for discount':'Service description'}<input required name="description" maxLength={120} placeholder={discount?'e.g. Service recovery':'e.g. Laundry service'}/></label>
      <label>Amount before GST (₹)<input name="amount" type="number" min="0.01" step="0.01" required/></label>
      {!discount&&<label>GST category<select name="gst" defaultValue=""><option value="">Automatic (from the description)</option>{GST_CHARGE_CATEGORIES.map(c=><option key={c.id} value={c.id}>{c.label}</option>)}</select></label>}
      {needLine&&<DiscountLinePicker v={dv}/>}{/* SF2B-MEALS20 */}
      {discount&&!needLine&&<p className="footnote">GST on the discount follows the room-night rate ({gstPct(gstForFolioAdjustment(s,b,s.date).bps)}).</p>}
      {discount&&<div className="info-note"><ShieldCheck size={16}/>{lim===undefined?'No discount limit for the Owner — it posts at once.':<>Your limit is {money(lim)}. Above it, another authorized user must approve within 24 simulated hours.</>} Any folio change while it is pending invalidates the request.</div>}
      <div className="modal-actions"><button type="button" className="btn" onClick={()=>booking(b.id)}>Back</button><button className="btn primary" disabled={busy}>{discount?'Submit discount':'Post charge'}</button></div></form></>;
}
export function CheckoutModal({id}:{id:string}){
  const {b,s,run,booking,open,busy,permission}=useBooking(id);
  const ota=useOtaCredit(b);
  const paperBox=usePaperCheckout(b,!!b&&sfIsSplit(b)); // D29-1: only while an outage (CC-01) is open; a split stay takes no paper number (PAPER_SPLIT_V1)
  if(!b)return <Missing/>;
  const split=sfIsSplit(b); // F8-SF-UI: a split stay settles every folio on one sheet
  const paper=paperBox.on;
  const t=totals(b),n=folioNights(b),blockers=split?sfSettleSheet(s,b).blockers:folioCheckoutBlockers(s,b,t);
  const pending=folioApprovalsFor(s,b.id).filter(a=>folioApprovalStatus(s,a)==='Pending');
  return <><div className="modal-heading"><h2>Ready to say goodbye?</h2><p>Review {b.guest}’s folio before releasing Room {b.room}.</p></div>
    <div className="summary-list co-summary"><div><span>Room nights posted / agreed</span><strong>{n.posted} of {n.agreed}</strong></div><div><span>Total charges including GST</span><strong>{money(t.total)}</strong></div><div><span>Net payments</span><strong>{money(t.paid)}</strong></div><div><span>Outstanding balance</span><strong>{money(t.balance)}</strong></div><div><span>Deposit to return</span><strong>{money(t.deposit)}</strong></div><div><span>Pending approvals</span><strong>{pending.length?pending.map(a=>a.id).join(', '):'None'}</strong></div></div>
    <div className="co-grid"><div className="co-main">{/* F8D-FOLIO: two columns so the task fits without a body scroll */}
    {split?<><SfCheckoutSheet b={b}/><SfApplyDeposits b={b}/></>:<><ApplyDepositPanel b={b}/>
    {ota.node}
    {paperBox.node}{/* D29-1 */}
    <CompanyCreditPanel b={b}/>{blockers.length>0&&<div className="info-note folio-blockers" role="status"><AlertTriangle size={17}/><div><strong>Checkout is blocked until:</strong><ul>{blockers.map(x=><li key={x}>{x}</li>)}</ul></div></div>}{/* F8E-FIT: the blockers sit in the left column of a plain stay (the right one holds the feedback sheet) */}</>}{/* F8-SF-UI */}
    </div><div className="co-side">
    {blockers.length>0?null:paper?<div className="info-note"><Info size={17}/>Checkout preserves all stay charges, marks the room dirty and creates exactly one housekeeping task. No invoice number is issued: the stay then waits under Paper re-entry › Invoices for the number written on the paper bill.</div>:<div className="info-note"><Info size={17}/>Checkout preserves all stay charges, marks the room dirty, creates exactly one housekeeping task and {process.env.HCC_BUILD==='production'?'then issues the tax invoice':'allocates a sample invoice number once'}. Repeating checkout returns the same result.</div>}
    <FeedbackSheet booking={b.id}/>{/* F4-T3 */}
    </div></div>
    <div className="modal-actions"><button className="btn" onClick={()=>booking(b.id)}>Review folio</button>
      {permission('payments')&&(split?t.deposit>0:t.balance>0||t.deposit>0)&&<button className="btn subtle" disabled={busy} onClick={()=>open(sfOpen(b,'payment',sfDepositFolio(b)))}>{split?'Return deposit':'Settle / return deposit'}</button>}
      <button className="btn primary" disabled={busy} onClick={()=>run({type:'CHECKOUT',id:b.id,...(ota.on&&!split?{otaCredit:true}:{}),...(paper?{paperNeeded:true}:{}),key:'checkout:'+b.id+(ota.on&&!split?':ota':'')+(paper?':paper':'')},paper?'Checkout completed. The stay waits for its paper invoice number (Paper re-entry › Invoices).':'Checkout completed. Housekeeping task created.',{after:()=>split?open(sfOpen(b,'invoice','A')):booking(b.id)})}>{paper?'Check out on paper':'Confirm checkout'} <ArrowRight size={16}/></button></div></>;
}
export function InvoiceModal({id}:{id:string}){
  const {b:b0,s,booking,modal}=useBooking(id);
  const [chosen,setChosen]=useState(sfFolioOfModal(b0,modal?.room)??'A'); // F8-SF-UI: one document per folio
  if(!b0)return <Missing/>;
  const fol=sfCurrent(b0,chosen),b=sfIsSplit(b0)?sfView(b0,fol):b0; // F8-SF-UI: the shown folio (identity on a single-folio stay)
  const t=totals(b);
  return <><SfSwitcher b={b0} value={fol} onChange={setChosen}/><SfInvoiceList b={b0}/><div className="invoice"><div className="invoice-top"><Hotel size={34}/><div><h2>{s.settings.hotel}</h2><p>{process.env.HCC_BUILD==='production'?'Hotel Control Centre':'Hotel Control Centre · Fictional property'}</p></div></div>
    {process.env.HCC_BUILD==='production'?<div className="invoice-stamp">Folio summary — the tax invoice is issued and kept on the hotel server</div>
      :<div className="invoice-stamp" aria-label="Demonstration — not a tax invoice">Demonstration — not a tax invoice · fictional records only</div>}
    <PrintTitle doc="invoice"/>
    {b.paperInvoice?.status==='Confirmed'&&<div className="invoice-stamp" aria-label="Copy of a manual invoice">{ppCopyMark({no:b.paperInvoice.no,date:ppCopyDate(b.paperInvoice.date)})}</div>}{/* PAP lane 5: never "Original" */}
    <div className="invoice-meta"><div><small>GUEST</small><h3>{sfIsSplit(b0)?sfFolioPayer(b0,fol):b.guest}</h3><p>Room {b.room} · {plural(b.people,'guest')}{sfIsSplit(b0)?` · folio ${fol}`:''}</p>{b.company&&<p>Bill to: {b.company.name}{b.company.gstin?<><br/>GSTIN (placeholder): {b.company.gstin}</>:null}</p>}</div>
      <div><small>{b.invoiceNo?(process.env.HCC_BUILD==='production'?'TAX INVOICE NO.':'SAMPLE INVOICE NO.'):'FOLIO PREVIEW'}</small><h3>{b.invoiceNo??'Not yet issued'}</h3><p>{process.env.HCC_BUILD==='production'?(b.invoiceNo?'Issued by the hotel server':'Issued after checkout'):b.invoiceNo?'Allocated once at checkout':'A number is allocated once at checkout'}</p><IssueInvoiceAction b={b} className="btn small-btn no-print"/><p>{shortDate(b.arrival)} — {shortDate(b.departure)} · {b.id}</p></div></div>
    <table><thead><tr><th>Description</th><th>Date</th><th>Net</th><th>GST rate</th><th>CGST</th><th>SGST</th></tr></thead><tbody>{b.lines.map(l=>{const g=gstLineSplit(l);return <tr key={l.id}><td>{folioLineDesc(s,b0,l,sfIsSplit(b0))}</td><td>{shortDate(l.date)}</td><td>{money(l.amount)}</td><td>{gstPct(l.taxBps)}</td><td>{money(g.cgst)} <small>@{gstHalfPct(l.taxBps)}</small></td><td>{money(g.sgst)} <small>@{gstHalfPct(l.taxBps)}</small></td></tr>;})}</tbody></table>
    <div className="summary-list invoice-summary"><div><span>Net charges</span><strong>{money(t.net)}</strong></div><div><span>CGST</span><strong>{money(gstSplitLines(b.lines).cgst)}</strong></div><div><span>SGST</span><strong>{money(gstSplitLines(b.lines).sgst)}</strong></div><div><span>Total including GST</span><strong>{money(t.total)}</strong></div><div><span>Net receipts applied</span><strong>{money(t.paid)}</strong></div>
      {b.receipts.some(r=>r.kind==='company-credit')&&<div><span>On company credit (receivable)</span><strong>{money(b.receipts.filter(r=>r.kind==='company-credit').reduce((a,r)=>a+r.amount,0))}</strong></div>}
      <div><span>Balance</span><strong>{money(t.balance)}</strong></div><div><span>Refundable deposit held separately</span><strong>{money(t.deposit)}</strong></div></div>
    {!!b.creditNotes?.length&&<div className="folio-cn-list"><small>{process.env.HCC_BUILD==='production'?'CREDIT NOTES':'SAMPLE CREDIT NOTES'}</small>{b.creditNotes.map(c=><p key={c.id}>{c.no} · {shortDate(c.date)} · {money(c.amount)} before tax · {c.reason}</p>)}</div>}
    <p className="footnote">{process.env.HCC_BUILD==='production'?'GST from the dated GST master, intra-state (CGST + SGST), per line, half away from zero. The issued tax invoice is the hotel server’s document.':'GST from the dated GST master, intra-state (CGST + SGST), per line, half away from zero — illustrative, CA to confirm. All names, transactions and references are fictional. Demonstration — not a tax invoice.'}</p></div>
    <PrintNotes doc="invoice"/>
    <FeedbackBillLine/>{/* F4-T3 */}
    {!!b.creditNotes?.length&&<PrintNotes doc="credit-note"/>}
    <div className="modal-actions no-print"><button className="btn" onClick={()=>booking(b.id)}>Back to folio</button>{/* F7-R7 */}<DocPrintButton doc={b.invoiceNo?'doc.invoice':'doc.folio'} params={{booking:sfDocBooking(b0,fol)}} label={b.invoiceNo?'Print invoice (Lodge look)':'Print folio (Lodge look)'}/>{(b.creditNotes??[]).map(c=><DocPrintButton key={c.id} doc="doc.credit-note" params={{booking:b.id,creditNote:c.id}} label={`Credit note ${c.no}`}/>)}{/* F7-R7 end */}<button className="btn primary" onClick={()=>{void printDocument();}}><Printer size={16}/> Print / save PDF</button></div></>;
}

/** Refund request (open with {type:'refund', id: bookingId, room: receiptId}). */
export function RefundRequestModal({id,room}:{id?:string;room?:string}){
  const {b,s,run,booking,modal,busy}=useBooking(id??'');
  const r=b?.receipts.find(r=>r.id===room);
  if(!b||!r)return <Missing/>;
  const max=folioRefundable(s,b,r.id),departedCredit=b.status==='Departed'?Math.max(0,-totals(b).balance):undefined;
  return <><div className="modal-heading"><div className="eyebrow">{bookingRef(b)} · {b.guest}</div><h2>Request a refund</h2><p>Against {r.id} · {r.method} · {money(r.amount)} on {shortDate(r.date)}</p></div>
    <form className="form" onSubmit={e=>submit(e,f=>run({type:'REFUND_REQUEST',id:b.id,receiptId:r.id,amount:amount(f),reason:field(f,'reason'),key:modal!.key},'Refund requested — awaiting approval by another user',{after:()=>booking(b.id)}))}>
      <label>Refund amount (₹)<input name="amount" type="number" min="0.01" step="0.01" max={max/100} defaultValue={(()=>{const bal=totals(b).balance;return bal<0?Math.min(max,-bal)/100:'';})()} required/></label>
      <label>Reason<input name="reason" required maxLength={120} placeholder="e.g. Overpayment at check-in"/></label>
      <div className="info-note"><ShieldCheck size={16}/><span>Refundable remainder of this receipt: <strong>{money(max)}</strong>.{departedCredit!==undefined?` Departed stay: refunds are limited to the credit balance (${money(departedCredit)}); issue an approved credit note first if needed.`:''} A Manager or Owner other than you approves it; a cashier then executes it. No money moves until execution.</span></div>
      <div className="modal-actions"><button type="button" className="btn" onClick={()=>booking(b.id)}>Back</button><button className="btn primary" disabled={busy||max<=0}>{max<=0?'Nothing left to refund':'Submit refund request'}</button></div></form></>;
}
/** Execute an approved refund (open with {type:'refund-execute', id: approvalId}). */
export function RefundExecuteModal({id}:{id?:string}){
  const {s,run,booking,modal,busy}=useHcc();
  const a=s.approvals.find(a=>a.id===id&&a.kind==='refund'),b=a&&s.bookings.find(b=>b.id===a.booking),r=b?.receipts.find(r=>r.id===a!.target);
  const [method,setMethod]=useState(r?.method??'Cash');
  if(!a||!b||!r)return <Missing/>;
  return <><div className="modal-heading"><div className="eyebrow">{a.id} · {bookingRef(b)} · {b.guest}</div><h2>Execute approved refund</h2><p>{money(a.amount)} against {r.id} ({r.method}) · approved by {userName(s,a.approver)}</p></div>
    <form className="form" onSubmit={e=>submit(e,f=>run({type:'REFUND_EXECUTE',approvalId:a.id,method,reference:field(f,'reference'),key:modal!.key},'Refund executed and linked to the original receipt',{after:()=>booking(b.id)}))}>
      <label>Refund via<select value={method} onChange={e=>setMethod(e.target.value)}>{(mnyNames(s,'frontdesk').includes(r.method)?mnyNames(s,'frontdesk'):[r.method,...mnyNames(s,'frontdesk')]).map(x=><option key={x}>{x}</option>)}</select></label>
      <label>Reference{mnyMethod(s,method)?.needsReference?'':' (optional)'}<input name="reference" maxLength={100} required={!!mnyMethod(s,method)?.needsReference} placeholder={'Refund of '+r.id}/></label>
      <div className="info-note folio-unverified"><AlertTriangle size={16}/><span><strong>Manual entry — bank/UPI transaction not verified</strong>. Cash refunds reduce the expected drawer.</span></div>
      <div className="modal-actions"><button type="button" className="btn" onClick={()=>booking(b.id)}>Back to folio</button><button className="btn primary" disabled={busy}>Execute refund {money(a.amount)}</button></div></form></>;
}
/** Correction request for a posted line (open with {type:'correction', id: bookingId, room: lineId}). */
export function CorrectionModal({id,room}:{id?:string;room?:string}){
  const {b,run,booking,modal,busy}=useBooking(id??'');
  const l=b?.lines.find(l=>l.id===room);
  if(!b||!l)return <Missing/>;
  return <><div className="modal-heading"><div className="eyebrow">{bookingRef(b)} · {b.guest}</div><h2>Request a correction</h2><p>{l.label} · {shortDate(l.date)} · {money(l.amount)}</p></div>
    <form className="form" onSubmit={e=>submit(e,f=>run({type:'CORRECTION_REQUEST',id:b.id,lineId:l.id,reason:field(f,'reason'),key:modal!.key},'Correction requested — awaiting approval',{after:()=>booking(b.id)}))}>
      <label>Reason<input name="reason" required maxLength={120} placeholder="e.g. Posted to the wrong folio"/></label>
      <div className="info-note"><Info size={16}/>Posted lines are never edited. On approval, a reversal line of {money(-l.amount)} is posted on today’s business date with the original tax snapshot, linked to this line. Post the correct charge separately if needed.</div>
      <div className="modal-actions"><button type="button" className="btn" onClick={()=>booking(b.id)}>Back</button><button className="btn primary" disabled={busy}>Submit correction request</button></div></form></>;
}
/** Sample credit note for a departed stay (open with {type:'credit-note', id: bookingId}). */
export function CreditNoteModal({id}:{id?:string}){
  const {b,s,run,booking,modal,busy}=useBooking(id??'');
  if(!b)return <Missing/>;
  const cnf=sfFolioOfModal(b,modal?.room)??(sfIsSplit(b)?'A':undefined),cv=cnf?sfView(b,cnf):b; // F8-SF-UI: the folio whose invoice is credited
  const cnMixed=gstAdjustmentMixed(cv); // F8C → SF2B-MEALS20 (SFQ-20): a mixed-rate folio with no room night credits line by line: the line picker replaces the single amount
  return <><div className="modal-heading"><div className="eyebrow">{bookingRef(b)} · {b.guest}{cv.invoiceNo?' · '+cv.invoiceNo:''}</div><h2>Request a sample credit note{cnf&&sfIsSplit(b)?` · folio ${cnf}`:''}</h2><p>Net charges {money(totals(cv).net)}</p></div>
    <form className="form" onSubmit={e=>submit(e,f=>run(sfWithFolio(b,cnf,cnMixed?(()=>{const lines=creditLinesOf(f,cv);return {type:'CREDIT_NOTE',id:b.id,amount:lines.reduce((a,x)=>a+x.amount,0),lines,reason:field(f,'reason'),key:modal!.key};})():{type:'CREDIT_NOTE',id:b.id,amount:amount(f),reason:field(f,'reason'),key:modal!.key}),'Credit note requested — awaiting approval',{after:()=>booking(b.id)}))}>
      {cnMixed?<CreditLinePicker v={cv}/>:<label>Credit amount before GST (₹)<input name="amount" type="number" min="0.01" step="0.01" required/></label>}{/* SF2B-MEALS20 */}
      <label>Reason<input name="reason" required maxLength={120} placeholder="e.g. Service recovery after departure"/></label>
      {cnMixed?<div className="info-note"><ShieldCheck size={16}/>Needs approval by another user. On approval a sample credit-note number is issued with one line for each credited charge, at that charge’s own GST rate (CGST + SGST); a refund against the resulting credit can then be requested.</div>:<div className="info-note"><ShieldCheck size={16}/>Needs approval by another user. On approval a sample number from DEMO-CN/2026-27/ is issued with GST at {cnf&&sfIsSplit(b)?`the rate of folio ${cnf}`:'the stay’s room-night rate'} ({gstPct(gstForFolioAdjustment(s,cv,s.date).bps)}, CGST + SGST); a refund against the resulting credit can then be requested.</div>}
      <div className="modal-actions"><button type="button" className="btn" onClick={()=>booking(b.id)}>Back</button><button className="btn primary" disabled={busy}>Submit credit note request</button></div></form></>;
}
