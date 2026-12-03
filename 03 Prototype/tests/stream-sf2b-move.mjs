// SF2B move · SFQ-5 move a posted charge to another folio (reversal + identical line, atomic, approved) and SFQ-12 deposit on the folio of whoever paid it.
// Fictional data on the BASE fixture. Money is integer paise; every figure is checked to the paisa.
import {build} from 'esbuild';
await build({entryPoints:['src/domain/analytics/legacy-input.ts'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/sf2b-move-an-input.mjs',logLevel:'error'});
const AN=await import('./.generated/sf2b-move-an-input.mjs');
export async function register({test,M,assert}){
  const {seed,execute,totals}=M;
  const T='[SF2B-MOVE] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const reason=fn=>{try{fn();}catch(e){return e.details?.reason??e.code;}return 'none';};
  const codeOf=fn=>{try{fn();}catch(e){return e.code;}return 'none';};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const withLimit=(s,co,limit)=>({...s,groupsX:{...s.groupsX,companies:s.groupsX.companies.map(c=>c.id===co?{...c,creditLimit:limit}:c)}});
  /** In-house 3-night stay, a guest folio B (the brother) paying nothing by routing, a company with a limit. Nights posted, laundry on A. */
  function stay(limit=5000000){
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro Ltd (fictional)',gstin:'27AAACD1111A1Z1',city:'Latur',creditLimit:limit});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Move Test Guest',room:'105',arrival:s.date,departure:addDays(s.date,3),people:1});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'guest',name:'Brother (fictional)'},routes:[]});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Room service food',amount:120000,gst:'food'});
    return {s,id,co};
  }
  const lineOf=(s,id,label)=>bk(s,id).lines.find(l=>l.label===label&&!l.reversalOf);
  // closing balance of every ledger (the gross debit / credit movement of the period grows by the pair — reversal Dr, identical line Cr — the balances do not)
  const tb=s=>{const t=M.accTrialBalance6(s,s.date,addDays(s.date,1),false);assert.equal(t.balanced,true);return JSON.stringify(t.rows.map(r=>[r.account,r.closingDebit,r.closingCredit]));};
  const nets=(b)=>({A:totals(M.sfView(b,'A')),B:totals(M.sfView(b,'B')),all:totals(b)});

  test(T+'a laundry line moves A → B and back: reversal + identical line, totals, GST and trial balance unchanged to the paisa',()=>{
    let {s,id}=stay();
    const lau=lineOf(s,id,'Laundry'),before=nets(bk(s,id)),tb0=tb(s);
    assert.equal(lau.folio,'A');
    s=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:lau.id,toFolio:'B',reason:'Brother asked to pay his laundry'});
    let b=bk(s,id);
    const rev=b.lines.find(l=>l.reversalOf===lau.id),nw=b.lines.find(l=>l.movedFrom===lau.id);
    assert.ok(rev&&nw);
    assert.equal(rev.movedTo,nw.id);assert.equal(rev.folio,'A');assert.equal(nw.folio,'B');
    // identical new line: kind, label, date of supply, net, tax snapshot
    assert.deepEqual([nw.kind,nw.label,nw.date,nw.amount,nw.taxBps],[lau.kind,lau.label,lau.date,lau.amount,lau.taxBps]);
    assert.deepEqual([rev.kind,rev.date,rev.amount,rev.taxBps],[lau.kind,lau.date,-lau.amount,lau.taxBps]);
    assert.equal(M.lineTax(rev),-M.lineTax(lau));assert.equal(M.lineTax(nw),M.lineTax(lau));
    const after=nets(b);
    assert.equal(after.all.total,before.all.total,'stay total unchanged');
    assert.equal(after.all.net,before.all.net);assert.equal(after.all.tax,before.all.tax);
    assert.equal(after.A.total+after.B.total,after.all.total,'I2: Σ folio totals = stay');
    assert.equal(after.B.net,lau.amount);assert.equal(after.B.tax,M.lineTax(lau));
    assert.equal(after.A.net,before.A.net-lau.amount);
    assert.equal(tb(s),tb0,'trial balance identical before and after');
    assert.equal(s.approvals.at(-1).kind,'line-move');assert.equal(s.approvals.at(-1).status,'Executed');assert.equal(s.approvals.at(-1).approver,'owner');
    // and back (the moved line may be moved again)
    s=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:nw.id,toFolio:'A',reason:'Moved back after a mistake'});
    b=bk(s,id);const back=nets(b);
    assert.equal(back.A.total,before.A.total);assert.equal(back.B.total,before.B.total);assert.equal(back.all.total,before.all.total);
    assert.equal(tb(s),tb0);
    // the statement of folio B is "nothing posted" again: every line on it is a moved-away pair
    assert.ok(M.sfFolioEmpty(b,'B'));
    s=execute(s,'owner',{type:'SF_FOLIO_REMOVE',id,folio:'B'});
    assert.ok(bk(s,id).folios.find(f=>f.id==='B').removedAt,'a folio emptied by moves may be removed (SFQ-17 with SFQ-5)');
  });

  test(T+'a night moves with its discount (named): net and tax of both folios stay right; the night is counted once',()=>{
    let {s,id}=stay();
    s=execute(s,'owner',{type:'DISCOUNT',id,amount:20000,reason:'Loyalty'});
    const night=bk(s,id).lines.find(l=>l.kind==='room'),disc=bk(s,id).lines.find(l=>l.kind==='discount');
    const before=nets(bk(s,id));
    assert.equal(reason(()=>execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:disc.id,toFolio:'B',reason:'Move the discount alone'})),'SF_MOVE_LINE','a discount moves with its line only');
    s=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:night.id,alsoMove:[disc.id],toFolio:'B',reason:'Brother pays tonight with its discount'});
    const b=bk(s,id),after=nets(b);
    assert.equal(b.lines.filter(l=>l.movedFrom).length,2);assert.equal(b.lines.filter(l=>l.movedTo).length,2);
    assert.equal(after.all.total,before.all.total);
    assert.equal(after.B.net,night.amount+disc.amount);
    assert.equal(after.B.tax,M.lineTax(night)+M.lineTax(disc));
    assert.equal(after.A.net+after.B.net,after.all.net);
    const liveNights=b.lines.filter(l=>l.kind==='room'&&l.date===night.date&&l.amount>0&&!b.lines.some(r=>r.reversalOf===l.id));
    assert.equal(liveNights.length,1,'R5: the night counts once');
    // a later night run does not post the night again
    const again=execute(s,'owner',{type:'POST_NIGHTS',id});
    assert.equal(bk(again,id).lines.filter(l=>l.kind==='room'&&l.date===night.date&&l.amount>0&&!bk(again,id).lines.some(r=>r.reversalOf===l.id)).length,1);
  });

  test(T+'refusals: departed / invoiced, same folio, reversed line, reversal line, adjustment, short reason, unknown folio, single-folio stay',()=>{
    let {s,id}=stay();
    const lau=lineOf(s,id,'Laundry');
    const mv=(lineId,toFolio,why='A long enough reason')=>execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId,toFolio,reason:why});
    assert.equal(reason(()=>mv(lau.id,'A')),'SF_MOVE_SAME_FOLIO');
    assert.equal(reason(()=>mv(lau.id,'B','too short')),'SF_MOVE_REASON');
    assert.equal(reason(()=>mv(lau.id,'D')),'SF_FOLIO_UNKNOWN');
    assert.equal(reason(()=>mv('nope','B')),'SF_MOVE_LINE');
    s=mv(lau.id,'B');
    assert.equal(reason(()=>mv(lau.id,'B')),'SF_MOVE_LINE','an already reversed (moved) line');
    const rev=bk(s,id).lines.find(l=>l.reversalOf===lau.id);
    assert.equal(reason(()=>execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:rev.id,toFolio:'B',reason:'A long enough reason'})),'SF_MOVE_LINE','a reversal line');
    // corrected line: an ordinary correction reversal is refused too
    s=execute(s,'manager',{type:'CORRECTION_REQUEST',id,lineId:lineOf(s,id,'Room service food').id,reason:'Wrong room'});s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    const food=bk(s,id).lines.find(l=>l.label==='Room service food');
    assert.equal(reason(()=>execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:food.id,toFolio:'B',reason:'A long enough reason'})),'SF_MOVE_LINE','a line already reversed by a correction');
    // single-folio stay: no other folio
    let u=seed();u=execute(u,'owner',{type:'BOOK',guest:'Single Guest',room:'106',arrival:u.date,departure:addDays(u.date,2),people:1});
    const uid=u.bookings.at(-1).id;u=execute(u,'owner',{type:'REGISTER',id:uid});u=execute(u,'owner',{type:'CHECKIN',id:uid});u=execute(u,'owner',{type:'CHARGE',id:uid,label:'Laundry',amount:1000,gst:'laundry'});
    assert.equal(reason(()=>execute(u,'owner',{type:'SF_LINE_MOVE',id:uid,lineId:bk(u,uid).lines.at(-1).id,toFolio:'B',reason:'A long enough reason'})),'SF_FOLIO_UNKNOWN');
  });

  test(T+'a departed stay refuses a move (SF_MOVE_INVOICED)',()=>{
    let {s,id}=stay();
    const lau=lineOf(s,id,'Laundry');
    const tA=totals(M.sfView(bk(s,id),'A')),tB=totals(M.sfView(bk(s,id),'B'));
    s=execute(s,'owner',{type:'PAYMENT',id,amount:tA.balance,method:'UPI',reference:'UPI-A'});
    if(tB.balance>0)s=execute(s,'owner',{type:'PAYMENT',id,amount:tB.balance,method:'UPI',reference:'UPI-B',folio:'B'});
    s=execute(s,'owner',{type:'CHECKOUT',id});
    assert.equal(bk(s,id).status,'Departed');
    assert.equal(reason(()=>execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:lau.id,toFolio:'B',reason:'A long enough reason'})),'SF_MOVE_INVOICED');
  });

  test(T+'approval: Reception alone cannot complete a move; a Manager or the Owner approves; the requester never approves their own',()=>{
    let {s,id}=stay();
    const lau=lineOf(s,id,'Laundry'),before=nets(bk(s,id)),n0=bk(s,id).lines.length;
    s=execute(s,'reception',{type:'SF_LINE_MOVE',id,lineId:lau.id,toFolio:'B',reason:'Brother will pay his laundry'});
    const apr=s.approvals.at(-1);
    assert.equal(apr.kind,'line-move');assert.equal(apr.status,'Pending');assert.equal(bk(s,id).lines.length,n0,'nothing posted until it is approved');
    assert.equal(reason(()=>execute(s,'reception',{type:'SF_LINE_MOVE',id,lineId:lau.id,toFolio:'B',reason:'Brother will pay his laundry'})),'INVALID_TRANSITION','one pending request per line');
    assert.equal(codeOf(()=>execute(s,'reception',{type:'APPROVAL',id:apr.id,approve:true})),'FORBIDDEN','Reception cannot approve');
    s=execute(s,'manager',{type:'APPROVAL',id:apr.id,approve:true});
    assert.equal(s.approvals.find(a=>a.id===apr.id).status,'Executed');
    const b=bk(s,id);
    assert.equal(b.lines.length,n0+2);assert.equal(nets(b).all.total,before.all.total);assert.equal(nets(b).B.net,lau.amount);
    // rejected request posts nothing
    let r=stay();
    r.s=execute(r.s,'reception',{type:'SF_LINE_MOVE',id:r.id,lineId:lineOf(r.s,r.id,'Laundry').id,toFolio:'B',reason:'Brother will pay his laundry'});
    const n1=bk(r.s,r.id).lines.length;
    r.s=execute(r.s,'owner',{type:'APPROVAL',id:r.s.approvals.at(-1).id,approve:false});
    assert.equal(bk(r.s,r.id).lines.length,n1);
  });

  test(T+'company folio as target: the D7 guard refuses a move over the limit (no override); as source the exposure falls',()=>{
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro Ltd (fictional)',gstin:'27AAACD1111A1Z1',city:'Latur',creditLimit:5000000});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Limit Test Guest',room:'105',arrival:s.date,departure:addDays(s.date,3),people:1});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes:[],reason:'Company pays what is moved'});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});
    const lau=lineOf(s,id,'Laundry');
    const tight=withLimit(s,co,10000);
    let d7;try{execute(tight,'owner',{type:'SF_LINE_MOVE',id,lineId:lau.id,toFolio:'B',reason:'Company pays the laundry'});}catch(e){d7=e;}
    assert.equal(d7?.code,'INVALID_TRANSITION','over the company limit');
    assert.match(d7.message,/credit limit/i);assert.match(d7.message,/split folio/);
    s=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:lau.id,toFolio:'B',reason:'Company pays the laundry'});
    const exp=M.sfFolioExposure(s,bk(s,id),'B');assert.ok(exp>0);
    const nw=bk(s,id).lines.find(l=>l.movedFrom===lau.id);
    // moving it back (source = company folio) is never refused by the limit, even when the limit is now below the exposure
    const low=withLimit(s,co,1000);
    const back=execute(low,'owner',{type:'SF_LINE_MOVE',id,lineId:nw.id,toFolio:'A',reason:'Guest pays the laundry after all'});
    assert.ok(M.sfFolioExposure(back,bk(back,id),'B')<exp,'exposure falls');
  });

  test(T+'reports: the pair is not a void, correction, cancelled line or second discount; ADR / revenue / service lines count it once',()=>{
    let {s,id}=stay();
    s=execute(s,'owner',{type:'DISCOUNT',id,amount:20000,reason:'Loyalty'});
    const p={from:s.date,to:s.date};
    const run=(st,u,rid)=>{try{return M.runReport(st,u,rid,p,{all:true});}catch(e){return {error:e.code??e.message};}};
    const IDS=['rpt.money.allowances-voids','rpt.admin.cancelled-lines','rpt.guests.service-lines','rpt.rooms.room-wise-revenue','rpt.guests.company-business','rpt.guests.manager-flash','rpt.money.discount-log'];
    const snap=st=>IDS.map(r=>{const x=run(st,'owner',r);return JSON.stringify((x?.rows??x)instanceof Array?(x.rows??x).map(q=>JSON.stringify(q)).sort():x);}); // the same rows (the order follows the posting order, which a move changes)
    const before=snap(s);
    const lau=lineOf(s,id,'Laundry'),night=bk(s,id).lines.find(l=>l.kind==='room'),disc=bk(s,id).lines.find(l=>l.kind==='discount');
    s=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:lau.id,toFolio:'B',reason:'Brother pays his laundry'});
    s=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:night.id,alsoMove:[disc.id],toFolio:'B',reason:'Brother pays tonight with discount'});
    const after=snap(s);
    IDS.forEach((r,i)=>assert.equal(after[i],before[i],`${r} is identical before and after a move`));
    const entries=M.allowanceEntries?M.allowanceEntries(s):[];
    assert.ok(entries.every(e=>e.kind!=='void'&&e.kind!=='correction'),'no void / correction entry');
  });

  // ── SFQ-12 ──
  test(T+'SFQ-12 a deposit on folio B is held on B, returned from B, cannot be applied to A; checkout needs each folio\'s own deposit settled',()=>{
    let {s,id}=stay();
    s=execute(s,'owner',{type:'PAYMENT',id,kind:'deposit',amount:100000,method:'UPI',reference:'UPI-DEP-B',folio:'B'});
    let b=bk(s,id);
    assert.equal(b.receipts.at(-1).folio,'B');
    assert.equal(totals(M.sfView(b,'B')).deposit,100000);assert.equal(totals(M.sfView(b,'A')).deposit,0);
    // not across folios: A has no deposit to apply, and B's deposit is never taken into A's balance
    assert.equal(codeOf(()=>execute(s,'owner',{type:'DEPOSIT_APPLY',booking:id,folio:'A',amount:10000})),'INVALID_TRANSITION');
    // return is capped by that folio's deposit
    assert.equal(codeOf(()=>execute(s,'owner',{type:'PAYMENT',id,kind:'deposit-return',amount:100001,method:'UPI',reference:'R',folio:'B'})),'VALIDATION');
    assert.equal(codeOf(()=>execute(s,'owner',{type:'PAYMENT',id,kind:'deposit-return',amount:10000,method:'UPI',reference:'R',folio:'A'})),'VALIDATION','A holds no deposit');
    // checkout is refused while B still holds its deposit
    const settleAll=st=>{let x=st;for(const f of ['A','B']){const bal=totals(M.sfView(bk(x,id),f)).balance;if(bal>0)x=execute(x,'owner',{type:'PAYMENT',id,amount:bal,method:'UPI',reference:'UPI-'+f,folio:f});}return x;};
    assert.equal(reason(()=>execute(settleAll(s),'owner',{type:'CHECKOUT',id})),'INVALID_TRANSITION');
    // apply part of it to B's own balance, return the rest from B
    const balB=totals(M.sfView(b,'B')).balance;
    if(balB>0){
      const ap=Math.min(balB,100000);
      s=execute(s,'owner',{type:'DEPOSIT_APPLY',booking:id,folio:'B',amount:ap});
      assert.equal(bk(s,id).receipts.at(-1).folio,'B');assert.equal(bk(s,id).receipts.at(-1).kind,'deposit-apply');
      assert.equal(totals(M.sfView(bk(s,id),'B')).balance,balB-ap);
    }
    const left=totals(M.sfView(bk(s,id),'B')).deposit;
    if(left>0)s=execute(s,'owner',{type:'PAYMENT',id,kind:'deposit-return',amount:left,method:'UPI',reference:'RET-B',folio:'B'});
    assert.equal(totals(M.sfView(bk(s,id),'B')).deposit,0);assert.equal(bk(s,id).receipts.at(-1).folio,'B');
    s=settleAll(s);
    s=execute(s,'owner',{type:'CHECKOUT',id});assert.equal(bk(s,id).status,'Departed');
  });

  test(T+'SFQ-12 deposits on two folios; check-out names the folio that still holds one; company folio refuses a cash deposit',()=>{
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro Ltd (fictional)',gstin:'27AAACD1111A1Z1',city:'Latur',creditLimit:5000000});
    const co=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Deposit Test Guest',room:'105',arrival:s.date,departure:addDays(s.date,1),people:1});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes:['room'],reason:'Company pays the room'});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    assert.equal(reason(()=>execute(s,'owner',{type:'PAYMENT',id,kind:'deposit',amount:100000,method:'Cash',folio:'B'})),'SF_COMPANY_FOLIO','no cash deposit on a company folio (DEC-076)');
    s=execute(s,'owner',{type:'PAYMENT',id,kind:'deposit',amount:100000,method:'Bank transfer',reference:'NEFT-1',folio:'B'}); // a non-cash deposit by the company is allowed
    s=execute(s,'owner',{type:'PAYMENT',id,kind:'deposit',amount:50000,method:'UPI',reference:'UPI-G',folio:'A'});
    const b=bk(s,id);
    assert.equal(totals(M.sfView(b,'A')).deposit,50000);assert.equal(totals(M.sfView(b,'B')).deposit,100000);
    const rows=M.advHeld(s).filter(r=>r.booking===id);
    assert.deepEqual(rows.map(r=>[r.folio,r.deposit]).sort(),[['A',50000],['B',100000]],'Advances held: one row per folio that holds money');
    // each folio settles its own balance first, then its own deposit
    const pay=(st,f)=>{const bal=totals(M.sfView(bk(st,id),f)).balance;return bal>0?execute(st,'owner',{type:'PAYMENT',id,amount:bal,method:'UPI',reference:'UPI-'+f,folio:f}):st;};
    let t=pay(pay(s,'A'),'B');
    assert.match((()=>{try{execute(t,'owner',{type:'CHECKOUT',id});}catch(e){return e.message;}return '';})(),/folio [AB]/);
    t=execute(t,'owner',{type:'PAYMENT',id,kind:'deposit-return',amount:50000,method:'UPI',reference:'RA',folio:'A'});
    assert.match((()=>{try{execute(t,'owner',{type:'CHECKOUT',id});}catch(e){return e.message;}return '';})(),/folio B/);
    t=execute(t,'owner',{type:'PAYMENT',id,kind:'deposit-return',amount:100000,method:'Bank transfer',reference:'RB',folio:'B'});
    t=execute(t,'owner',{type:'CHECKOUT',id});assert.equal(bk(t,id).status,'Departed');
  });

  // ── fix round 1 (audit findings) ──
  test(T+'analytics input: a moved night is one charged night; study bill totals are unchanged by a move',()=>{
    let {s,id}=stay();
    const night=bk(s,id).lines.find(l=>l.kind==='room');
    const inp=st=>AN.buildAnInput(st,{rooms:[],stays:[],bills:[],receipts:[]}).bills.find(x=>x.stay===id);
    const b0=inp(s);
    s=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:night.id,toFolio:'B',reason:'Brother pays tonight'});
    const b1=inp(s);
    assert.equal(b1.chargedNights,b0.chargedNights,'the moved night counts once');
    for(const k of ['roomChargePaise','fnbPaise','otherPaise','discountPaise','gstPaise','totalPaise'])assert.equal(b1[k],b0[k],k);
  });

  test(T+'a discount rides only at the same GST rate (SF_MOVE_DISCOUNT_RATE)',()=>{
    let {s,id}=stay();
    s=execute(s,'owner',{type:'DISCOUNT',id,amount:20000,reason:'Loyalty'});
    const lau=lineOf(s,id,'Laundry'),disc=bk(s,id).lines.find(l=>l.kind==='discount');
    assert.notEqual(lau.taxBps,disc.taxBps);
    assert.equal(reason(()=>execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:lau.id,alsoMove:[disc.id],toFolio:'B',reason:'Laundry with a discount of another rate'})),'SF_MOVE_DISCOUNT_RATE');
  });

  const MV=(id,lineId,more={})=>({type:'SF_LINE_MOVE',id,lineId,toFolio:'B',reason:'Brother pays this charge',...more});
  const withRoomLock=(s,date)=>({...s,accountingX:{...s.accountingX,locks:{...(s.accountingX?.locks??{}),[date]:{lockedBy:'owner',lockedAt:s.clock}}}});
  const WORDS='accounting day or GST month';

  test(T+'a line dated in a locked accounting day is refused (SF_MOVE_LOCKED_PERIOD, same words as the server)',()=>{
    const {s,id}=stay();const night=bk(s,id).lines.find(l=>l.kind==='room');
    let msg='';try{execute(withRoomLock(s,night.date),'owner',MV(id,night.id));}catch(e){msg=e.message;assert.equal(e.details?.reason,'SF_MOVE_LOCKED_PERIOD');}
    assert.ok(msg.includes('locked '+WORDS),msg);
  });

  test(T+'a line dated in a locked GST month is refused (SF_MOVE_LOCKED_PERIOD)',()=>{
    const {s,id}=stay();const night=bk(s,id).lines.find(l=>l.kind==='room');
    const locked={...s,accountingX:{...s.accountingX,monthLocks:{...(s.accountingX?.monthLocks??{}),[night.date.slice(0,7)]:{lockedBy:'owner',lockedAt:s.clock,unlocks:[]}}}};
    assert.equal(M.accMonthLocked(locked,night.date),true);
    assert.equal(reason(()=>execute(locked,'owner',MV(id,night.id))),'SF_MOVE_LOCKED_PERIOD');
  });

  test(T+'a line dated in a locked financial year is refused (SF_MOVE_LOCKED_PERIOD, names the year)',()=>{
    const {s,id}=stay();const night=bk(s,id).lines.find(l=>l.kind==='room');
    const fy=M.accFyOfDate(night.date);
    const locked={...s,accYearX:{years:[{fy,status:'locked'}],carryForwards:[]}};
    assert.equal(M.accYearLockedOn(locked,night.date),true);
    let msg='';try{execute(locked,'owner',MV(id,night.id));}catch(e){msg=e.message;assert.equal(e.details?.reason,'SF_MOVE_LOCKED_PERIOD');}
    assert.ok(msg.includes('locked financial year '+fy),msg);
  });

  test(T+'a past business day that is closed but not locked still allows the move (the pair nets to zero there)',()=>{
    const {s:s0,id}=stay();
    const past=addDays(s0.date,-1);
    let s={...s0,closedDates:[...s0.closedDates,past],bookings:s0.bookings.map(b=>b.id!==id?b:{...b,lines:b.lines.map(l=>l.label==='Laundry'?{...l,date:past}:l)})};
    const lau=lineOf(s,id,'Laundry');assert.equal(lau.date,past);
    s=execute(s,'owner',MV(id,lau.id));
    const rev=bk(s,id).lines.find(l=>l.reversalOf===lau.id);
    assert.equal(rev.date,past,'the pair keeps the date of supply');
  });

  test(T+"today's business day not open refuses with its own reason (DAY_CLOSED), not a lock reason",()=>{
    const {s,id}=stay();const night=bk(s,id).lines.find(l=>l.kind==='room');
    const closedToday={...s,closedDates:[...s.closedDates,s.date]};
    assert.equal(reason(()=>execute(closedToday,'owner',MV(id,night.id))),'DAY_CLOSED');
  });

  /** The live charge lines of folio A at the discount's GST rate (nights, and any other line at that rate). */
  const sameRate=(s,id,disc)=>bk(s,id).lines.filter(l=>l.kind!=='discount'&&!l.reversalOf&&!bk(s,id).lines.some(r=>r.reversalOf===l.id)&&l.taxBps===disc.taxBps);
  test(T+'SF_MOVE_LEAVES_DISCOUNT: refused when the discount stays behind; passes when it is named; passes while another live charge at the same rate stays',()=>{
    let {s,id}=stay();
    s=execute(s,'owner',{type:'DISCOUNT',id,amount:20000,reason:'Loyalty'});
    const disc=bk(s,id).lines.find(l=>l.kind==='discount');
    const same=sameRate(s,id,disc);
    assert.ok(same.length>=3,'three nights at the discount rate');
    // other charges at the same rate remain, the net stays >= 0: passes
    const ok=execute(s,'owner',MV(id,same[0].id));
    assert.equal(bk(ok,id).lines.filter(l=>l.movedFrom).length,1);
    // move every same-rate line but the last; the last one would strand the discount
    let u=s;for(const l of same.slice(0,-1))u=execute(u,'owner',MV(id,l.id));
    const last=same.at(-1);
    let msg='';try{execute(u,'owner',MV(id,last.id));}catch(e){msg=e.message;assert.equal(e.details?.reason,'SF_MOVE_LEAVES_DISCOUNT');assert.equal(e.code,'INVALID_TRANSITION');}
    assert.equal(msg,'This charge has a discount on the same folio. Move the discount with it (name it), or the folio would be left with a discount and nothing to reduce.');
    // named: the last charge moves with its discount
    const done=execute(u,'owner',MV(id,last.id,{alsoMove:[disc.id]}));
    assert.equal(M.sfMoveLeavesDiscount(bk(done,id),'B',[]),null,'B holds charges and the discount');
    assert.equal(bk(done,id).lines.filter(l=>l.movedFrom===disc.id).length,1);
  });

  test(T+'SF_MOVE_LEAVES_DISCOUNT is checked again at the approval (a discount posted after the request strands the source)',()=>{
    let {s,id}=stay();
    const probe=execute(s,'owner',{type:'DISCOUNT',id,amount:20000,reason:'Loyalty'});
    const same=sameRate(probe,id,bk(probe,id).lines.find(l=>l.kind==='discount'));
    for(const l of same.slice(0,-1))s=execute(s,'owner',MV(id,s.bookings.find(b=>b.id===id).lines.find(y=>y.label===l.label&&y.date===l.date&&!y.reversalOf&&!y.movedFrom&&!s.bookings.find(b=>b.id===id).lines.some(r=>r.reversalOf===y.id)).id));
    const lastLine=bk(s,id).lines.find(y=>y.label===same.at(-1).label&&y.date===same.at(-1).date&&!y.reversalOf&&!y.movedFrom&&!bk(s,id).lines.some(r=>r.reversalOf===y.id));
    s=execute(s,'reception',MV(id,lastLine.id));
    const apr=s.approvals.find(a=>a.kind==='line-move'&&a.status==='Pending');
    assert.ok(apr,'a pending move');
    s=execute(s,'owner',{type:'DISCOUNT',id,amount:20000,reason:'Loyalty',lineId:lastLine.id}); // SF2B-MEALS20 fix 5: the moved-away originals are no rate on the folio, so the folio is mixed: the discount names the line the pending move takes
    // the stay's version moved on, so the plain approval is stale; refresh the request's version to reach the re-check inside the move itself
    s={...s,approvals:s.approvals.map(x=>x.id===apr.id?{...x,version:bk(s,id).version}:x)};
    assert.equal(reason(()=>execute(s,'manager',{type:'APPROVAL',id:apr.id,approve:true})),'SF_MOVE_LEAVES_DISCOUNT');
  });

  test(T+'sfFolioHasLiveLine ignores moved-away pairs (a folio emptied by moves has no live line); other lines count',()=>{
    let {s,id}=stay();
    const lau=lineOf(s,id,'Laundry');
    assert.equal(M.sfFolioHasLiveLine(bk(s,id),'B'),false);
    s=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:lau.id,toFolio:'B',reason:'Brother pays his laundry'});
    assert.equal(M.sfFolioHasLiveLine(bk(s,id),'B'),true);
    const nw=bk(s,id).lines.find(l=>l.movedFrom===lau.id);
    s=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:nw.id,toFolio:'A',reason:'Moved back after a mistake'});
    assert.equal(M.sfFolioHasLiveLine(bk(s,id),'B'),false,'B holds only a moved-away pair');
    assert.equal(M.sfFolioHasLiveLine(bk(s,id),'A'),true);
  });
}
