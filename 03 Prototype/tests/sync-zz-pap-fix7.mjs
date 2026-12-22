// File name: sorts LAST of tests/stream-*.mjs + sync-*.mjs on purpose (npm test cuts the sorted list into four shards by position; shard 1 is near the 8 GB heap limit).
// FIX7 (22 Dec 2026, afternoon): the Opus audit of fix round 6. DEC-331 (a night charged to the company is not touched by a rate change), DEC-332 (the paper round-off is a folio line, check-out with the rounded
// payment goes through), DEC-333 (Charge the company follows the per-night cap), F6-5 (the approval amount of a kept-free move), F6-7 (report wording), F6-8 (server sends the day totals apart).
// Names prefixed [FIX7]. Fictional data; money is integer paise. Every test here fails on the state of 66db5916 (the audit's head).
import {build} from 'esbuild';
import {writeFile,mkdir} from 'node:fs/promises';
export async function register({test,M,assert}){
  await mkdir('tests/.generated',{recursive:true});
  await writeFile('tests/.generated/pap-fix7-entry.ts',`
import {paperFromServer} from '../../src/clients/sync/paper-invoice';
export {paperFromServer};
`);
  await build({entryPoints:['tests/.generated/pap-fix7-entry.ts'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/pap-fix7.mjs',logLevel:'error',
    define:{'process.env.NODE_ENV':'"production"','process.env.HCC_BUILD':'"demo"'},loader:{'.css':'empty'},
    banner:{js:"import {createRequire as __papReq} from 'node:module';const require=__papReq(import.meta.url);"}});
  const X=await import('./.generated/pap-fix7.mjs');
  const {seed,execute,totals,ppHccFigures,csNightsOf}=M;
  const T='[FIX7] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const reason=fn=>{try{fn();}catch(e){return e.details?.reason??e.code;}return 'none';};
  const msgOf=fn=>{try{fn();}catch(e){return e.message;}return 'none';};
  const withMan=s=>execute(s,'owner',{type:'MST_MASTER_SAVE',master:'numberSeries',row:{code:'MAN',name:'Manual bill book',document:'MAN',prefix:'HPE',start:1,padding:4,reset:'FY',activeFrom:s.date,active:true,sortOrder:80}});
  const NO=n=>'HPE/2627/M'+String(n).padStart(4,'0');
  const liveRoom=b=>b.lines.filter(l=>l.kind==='room'&&!l.reversalOf&&!b.lines.some(r=>r.reversalOf===l.id));
  const GSTIN='27AAPFU0939F1ZV',WHY="owner's guest";

  // ───────────────────────── DEC-331 / DEC-333 · a free night charged to the company ─────────────────────────
  function moveSetup(nights=2,cap){
    let s=execute(seed(),'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro (fictional)',gstin:GSTIN,city:'Latur',creditLimit:50000000});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Comp Move Guest (fictional)',room:'106',arrival:s.date,departure:addDays(s.date,nights),people:1});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=300000;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes:['extras'],reason:'Company pays the extras'});
    s=execute(s,'manager',{type:'STAY_COMPLIMENTARY',id,reason:WHY});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    if(cap)s=execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'B',routes:['room','extras'],reason:'Cap the room',capPerNight:cap}); // later nights only: the posted free night stays on folio A
    return {s,id};
  }
  const firstNight=(s,id)=>liveRoom(bk(s,id)).sort((a,b)=>a.date<b.date?-1:1)[0];
  const charge=(s,id,over={},who='owner')=>execute(s,who,{type:'SF_LINE_MOVE',id,lineId:firstNight(s,id).id,toFolio:'B',reason:'Company is the host',compChoice:'charge',...over});

  test(T+'DEC-331 (F6-1): a night charged to the company is NOT touched by a rate change: same line, same amount and GST, never free again',()=>{
    const {s:s0,id}=moveSetup(2);
    const s=charge(s0,id);
    const onB0=liveRoom(bk(s,id)).filter(l=>l.folio==='B');assert.equal(onB0.length,1);assert.equal(onB0[0].amount,300000);
    const before=totals(bk(s,id)).total;assert.equal(before,315000,'Rs 3,000.00 + GST Rs 150.00 (probe A of the audit)');
    const t=execute(s,'owner',{type:'STAY_RATE_CHANGE',booking:id,rate:400000,scope:'today-next',reason:'Rate corrected'});
    const b=bk(t,id),onB=liveRoom(b).filter(l=>l.folio==='B');
    assert.equal(onB.length,1,'one live night on folio B');
    assert.deepEqual([onB[0].id,onB[0].amount,onB[0].taxBps,onB[0].memo],[onB0[0].id,300000,500,undefined],'the very same line: Rs 3,000.00, 5 % slab, no memo: not re-posted, not free');
    assert.equal(totals(M.sfView(b,'B')).total,315000,'folio B still holds Rs 3,000.00 + GST Rs 150.00');
    assert.equal(b.lines.filter(l=>l.reversalOf&&/rate change/.test(l.label)&&l.reversalOf===onB0[0].id).length,0,'no reversal of the charged night');
    // a night that was free (not charged) still follows DEC-329
    for(const l of liveRoom(b).filter(x=>x.folio!=='B'))assert.deepEqual([l.amount,l.memo],[0,400000],'free nights stay free with the new memo');
  });
  test(T+'DEC-333 (F6-3): "Charge the company" on a company folio with a per-night cap: the company pays up to the cap, the rest goes to folio A, tax of the pair = tax of the night, one night in every report',()=>{
    const {s:s0,id}=moveSetup(2,200000);
    const n0=csNightsOf(bk(s0,id)),old=firstNight(s0,id);
    const t=charge(s0,id);const b=bk(t,id);
    const cap=b.lines.find(l=>l.movedFrom===old.id);assert.ok(cap,'the moved line');
    assert.deepEqual([cap.folio,cap.amount,cap.taxBps],['B',200000,500],'the company: Rs 2,000.00 at 5 %');
    const rest=b.lines.find(l=>l.nightRestOf===cap.id);assert.ok(rest,'the guest share');
    assert.deepEqual([rest.folio,rest.amount,rest.taxBps,rest.date],['A',100000,500,old.date],'the rest on folio A at the same slab and date');
    const tax=l=>Math.round(l.amount*l.taxBps/10000);
    assert.equal(tax(cap)+tax(rest),15000,'tax of the pair = tax of the whole night (Rs 3,000.00 at 5 %)');
    assert.equal(totals(b).total,315000,'the stay total is the night with its GST once');
    assert.equal(totals(M.sfView(b,'B')).total,210000,'folio B');assert.equal(totals(M.sfView(b,'A')).total,105000,'folio A');
    // one night in every report: the rest line is no night; the free night is no longer complimentary
    assert.equal(liveRoom(b).filter(l=>!l.nightRestOf&&l.date===old.date).length,1,'one night on that date');
    assert.equal(csNightsOf(b).nights,n0.nights-1);
    // the rate change afterwards cuts by the cap in force (DEC-331 with DEC-303): the pair is re-posted
    const u=execute(t,'owner',{type:'STAY_RATE_CHANGE',booking:id,rate:400000,scope:'today-next',reason:'Rate corrected'});
    const b2=bk(u,id),cap2=liveRoom(b2).find(l=>l.folio==='B'&&l.date===old.date);
    assert.deepEqual([cap2.id,cap2.amount,cap2.memo],[cap.id,200000,undefined],'DEC-331: the pair is not touched by a later rate change');
    assert.equal(b2.lines.find(l=>l.nightRestOf===cap2.id)?.amount,100000,'the guest share keeps its amount');
  });
  test(T+'DEC-333: a night at or under the cap is one line on the company folio (no rest line)',()=>{
    const {s:s0,id}=moveSetup(2,350000);
    const t=charge(s0,id);const b=bk(t,id);
    assert.equal(b.lines.filter(l=>l.nightRestOf).length,0);
    assert.deepEqual(liveRoom(b).filter(l=>l.folio==='B').map(l=>l.amount),[300000]);
  });
  test(T+'F6-5: the approval of a night kept free carries its memo value, as the server does (srv1 C), not Rs 0.00',()=>{
    const {s,id}=moveSetup(2);
    const t=execute(s,'reception',{type:'SF_LINE_MOVE',id,lineId:firstNight(s,id).id,toFolio:'B',reason:'Company is the host',compChoice:'free'});
    const apr=t.approvals.at(-1);assert.deepEqual([apr.kind,apr.meta.compChoice,apr.amount],['line-move','free',300000]);
  });

  // ───────────────────────── DEC-332 · the paper round-off is a folio line ─────────────────────────
  function stay(s,room='105'){
    s=execute(s,'owner',{type:'BOOK',guest:'Meera Joshi (fictional)',room,arrival:s.date,departure:addDays(s.date,1),people:1});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});s=execute(s,'owner',{type:'POST_NIGHTS',id});
    return {s,id};
  }
  /** A stay whose folio total ends in `frac` paise, NOT yet paid. */
  function unpaid(frac){
    const {s:s0,id}=stay(withMan(seed()));const b0=bk(s0,id);
    for(let a=2000;a<60000;a++){
      const f=ppHccFigures({...b0,lines:[...b0.lines,{id:'probe',label:'Food',amount:a,date:s0.date,kind:'food',taxBps:500}]});
      if(f.total%100===frac){
        const s=execute(s0,'owner',{type:'CHARGE',id,label:'Room service food',amount:a,gst:'food'});
        const hcc=ppHccFigures(bk(s,id));assert.equal(hcc.total%100,frac);return {s,id,hcc};
      }
    }
    throw new Error('no net');
  }
  const paperOf=(hcc,total,over={})=>{
    const lines=hcc.slabs.map(sl=>({desc:'Room accommodation',sac:'996311',qty:1,bps:sl.bps,gross:sl.taxable+sl.cgst+sl.sgst,taxable:sl.taxable,cgst:sl.cgst,sgst:sl.sgst}));
    const parts=lines.reduce((n,l)=>n+l.taxable+l.cgst+l.sgst,0);
    return {no:NO(12),date:'',time:'14:05',copy:'Original',recipient:{type:'B2C',name:'Meera Joshi (fictional)'},lines,roundOff:total-parts,total,...over};
  };
  const pay=(s,id,amount)=>execute(s,'cashier',{type:'PAYMENT',id,amount,method:'UPI',reference:'FIX7'});
  const out=(s,id,user,hcc,total)=>execute(s,user,{type:'CHECKOUT',id,paper:{...paperOf(hcc,total),date:s.date}});
  const sold=b=>b.lines.filter(l=>['room','service','food'].includes(l.kind)).reduce((n,l)=>n+l.amount,0);
  const tbSum=s=>M.accTrialBalance(M.accVouchersUpTo(s,s.date)).reduce((n,r)=>n+r.balance,0);
  const roundLines=b=>b.lines.filter(l=>l.roundOff);

  test(T+'DEC-332 (F6-2): the guest pays the ROUNDED paper total (not the folio balance), the paper check-out goes through: the round-off is a folio line, the folio equals the paper total',()=>{
    const {s,id,hcc}=unpaid(40);const P=hcc.total-40;
    const t0=pay(s,id,P);assert.equal(totals(bk(t0,id)).balance,40,'Rs 0.40 still on the folio (the audit\'s probe B)');
    const t=out(t0,id,'owner',hcc,P);const b=bk(t,id);
    assert.equal(b.status,'Departed');assert.equal(b.paperInvoice.status,'Confirmed');assert.equal(b.invoiceNo,NO(12));
    const rl=roundLines(b);assert.equal(rl.length,1);
    assert.deepEqual([rl[0].kind,rl[0].taxBps,rl[0].amount],['adjustment',0,-40],'a round-off line of minus Rs 0.40, no GST');
    assert.equal(totals(b).balance,0,'the folio is settled');assert.equal(totals(b).total,P,'the folio equals the paper total');
    assert.equal(b.paperInvoice.hcc.total,hcc.total,'HCC\'s own figures never include the line (DEC-327)');assert.equal(ppHccFigures(b).total,hcc.total);
    assert.equal(sold(b),sold(bk(t0,id)),'no room, service or food revenue changed');
    assert.equal(tbSum(t),0,'the trial balance still balances');
  });
  test(T+'DEC-332: rounded UP (a folio of Rs ..60 paid at the next rupee): a round-off line of +Rs 0.40 settles it',()=>{
    const {s,id,hcc}=unpaid(60);const P=hcc.total+40;
    const t=out(pay(s,id,P),id,'owner',hcc,P);const b=bk(t,id);
    assert.deepEqual(roundLines(b).map(l=>l.amount),[40]);assert.equal(totals(b).balance,0);assert.equal(totals(b).total,P);assert.equal(tbSum(t),0);
  });
  test(T+'DEC-332: a folio paid at HCC\'s exact figure gets no round-off line (the cash was HCC\'s figure); the paper total rounds alone',()=>{
    const {s,id,hcc}=unpaid(40);
    const t=out(pay(s,id,hcc.total),id,'owner',hcc,hcc.total-40);const b=bk(t,id);
    assert.equal(roundLines(b).length,0);assert.equal(totals(b).balance,0);assert.equal(b.paperInvoice.status,'Confirmed');
  });
  test(T+'DEC-332: a payment that fits neither the paper total nor HCC\'s figure is refused at check-out',()=>{
    const {s,id,hcc}=unpaid(40);
    const t=pay(s,id,hcc.total-40+10);assert.match(msgOf(()=>out(t,id,'owner',hcc,hcc.total-40)),/Settle the folio exactly/);
  });
  test(T+'DEC-332: checked out on paper first (paperNeeded) after paying the rounded total: the bill entered later posts the line; a payment that does not fit is refused',()=>{
    const {s,id,hcc}=unpaid(50);const P=hcc.total-50;
    const t0=execute(pay(s,id,P),'owner',{type:'CHECKOUT',id,paperNeeded:true});
    assert.equal(bk(t0,id).status,'Departed');assert.equal(totals(bk(t0,id)).balance,50,'up to the round-off may stay open at a paper check-out');
    // the paper total rounded the other way (exactly 0.50 may go either way): the money does not fit
    assert.equal(reason(()=>execute(t0,'owner',{type:'PAPER_INVOICE_ENTER',id,...paperOf(hcc,hcc.total+50),date:t0.date})),'PAPER_ROUND_SETTLE');
    const t=execute(t0,'owner',{type:'PAPER_INVOICE_ENTER',id,...paperOf(hcc,P),date:t0.date});const b=bk(t,id);
    assert.deepEqual(roundLines(b).map(l=>l.amount),[-50]);assert.equal(totals(b).balance,0);assert.equal(b.paperInvoice.status,'Confirmed');assert.equal(tbSum(t),0);
    // more than the round-off open at check-out is still refused
    const far=pay(s,id,hcc.total-200);assert.match(msgOf(()=>execute(far,'owner',{type:'CHECKOUT',id,paperNeeded:true})),/collect ₹2 more/); // DEC-334: the desk's words
  });
  test(T+'DEC-332: rejecting the entry withdraws the line (a reversal of the same words); the stay needs a corrected paper bill',()=>{
    const {s,id,hcc}=unpaid(40);const P=hcc.total-40;
    const t0=execute(pay(s,id,P),'reception',{type:'CHECKOUT',id,paper:{...paperOf(hcc,P),date:s.date}});
    assert.equal(bk(t0,id).paperInvoice.status,'Pending');assert.equal(totals(bk(t0,id)).balance,0);
    const t=execute(t0,'manager',{type:'PAPER_INVOICE_REJECT',id,reason:'Typed from the wrong copy'});const b=bk(t,id);
    assert.equal(totals(b).balance,40,'back to Rs 0.40 open: the entry is withdrawn');assert.equal(roundLines(b).filter(l=>l.reversalOf).length,1);assert.equal(b.paperInvoiceNeeded,t.date);
    assert.equal(tbSum(t),0);
    const u=execute(t,'owner',{type:'PAPER_INVOICE_ENTER',id,...paperOf(hcc,P),date:t.date});assert.equal(totals(bk(u,id)).balance,0,'the corrected entry posts it once');
  });

  // ───────────────────────── F6-7 / F6-8 ─────────────────────────
  test(T+'F6-7: the paper reports no longer say the totals agree to the paisa',()=>{
    const fs=process.getBuiltinModule('node:fs');
    const src=fs.readFileSync('src/domain/reports/tax/paper-reports.ts','utf8');
    assert.doesNotMatch(src,/agree to the paisa/);assert.match(src,/rounded to the nearest rupee/);
  });
  test(T+'F6-8: when the server sends the day-total differences apart (totals), the client uses them whatever their words',()=>{
    const srv={outageId:5,serial:1,startDate:'2026-10-24',startTime:'22:10',cause:'Server stopped',firstInvoiceNo:null,firstReceiptNo:null,firstGrcNo:null,declaredBy:1,status:'Restored',restoredDate:'2026-10-24',restoredTime:'23:00',restoreNote:null,
      closeReason:null,closedBy:null,countersignedBy:null,days:[],gaps:[],blockers:['Paper number X is open','differences in a new wording'],totals:['differences in a new wording']};
    const o=X.paperFromServer([],[srv]).outages[0];
    assert.deepEqual(o.serverBlockers,{hard:['Paper number X is open'],totals:['differences in a new wording']});
  });
}
