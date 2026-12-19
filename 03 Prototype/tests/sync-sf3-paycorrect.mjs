// SF3 paycorrect · fix round 1 (audit finding 1 and 4): the production sync layer maps PAYMENT_TYPE_CORRECT to the server command CorrectPaymentType (before, the runtime answered
// "Not available on the server yet"), shows "corrected from" from the folio read's CorrectedFrom, knows the 'payment-type' approval, and a refund of a corrected receipt defaults to its CURRENT
// method (the server reads Tender as the current method). Names prefixed [SF3-PC-SYNC].
import {build} from 'esbuild';
import {mkdir,writeFile} from 'node:fs/promises';

await mkdir('tests/.generated',{recursive:true});
await writeFile('tests/.generated/sf3-pc-sync-entry.ts',"export {money,folioTender} from '../../src/clients/sync/money';\nexport {receiptFromServer,approvalFromServer} from '../../src/clients/sync/money/wire';\n"
  +"export {folioKind} from '../../src/domain/streams/folio';\nexport {pcCorrectedFrom,pcMethodOf} from '../../src/domain/streams/payment-correction';\n");
await build({entryPoints:['tests/.generated/sf3-pc-sync-entry.ts'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/sf3-pc-sync.mjs',logLevel:'error'});
const X=await import('./.generated/sf3-pc-sync.mjs');

export async function register({test,assert,M}){
  const T='[SF3-PC-SYNC] ';
  const mapper=type=>X.money.commands.find(c=>c.type===type);
  // a server-mode stay: numeric ids, a Rs 1,200.00 UPI receipt (the server's Tender = the CURRENT method; it was entered as Cash) and a Rs 500.00 Cash receipt
  const base=()=>{let s=M.seed();s=M.execute(s,'owner',{type:'BOOK',guest:'Sync Pay Guest',room:'105',arrival:s.date,departure:'2026-10-26',people:1});
    const id=s.bookings.at(-1).id;s=M.execute(s,'owner',{type:'REGISTER',id});s=M.execute(s,'owner',{type:'CHECKIN',id});
    s={...s,shiftOpen:true,bookings:s.bookings.map(b=>b.id===id?{...b,receipts:[{id:'9001',amount:120000,method:'UPI',date:s.date,kind:'payment',reference:'U-1',actor:'',correctedFrom:'Cash'},
      {id:'9002',amount:50000,method:'Cash',date:s.date,kind:'payment',reference:'',actor:''},{id:'9003',amount:70000,method:'Card',date:s.date,kind:'payment',reference:'C-1',actor:''}]}:b)};
    return [s,id];};
  const [s,id]=base();
  const ctx=(cmd,calls,state=s)=>({cmd:{type:'PAYMENT_TYPE_CORRECT',id,...cmd},state,
    ids:{server:(k,x)=>k==='till'&&x==='desk'?3:undefined,version:()=>'v1'},api:{command:async(name,body,opt)=>{calls.push({name,body,step:opt?.step});return {status:'Corrected',approvalId:7,changeId:8};}}});
  const pre=(cmd,state=s)=>mapper('PAYMENT_TYPE_CORRECT').precheck({type:'PAYMENT_TYPE_CORRECT',id,reason:'paid by UPI, entered as cash',...cmd},state,undefined);

  test(T+'PAYMENT_TYPE_CORRECT is mapped (the runtime no longer refuses it) and sends CorrectPaymentType with the receipt, the method, the reason and the reference',async()=>{
    assert.ok(mapper('PAYMENT_TYPE_CORRECT'),'a mapping exists');
    const calls=[];await mapper('PAYMENT_TYPE_CORRECT').send(ctx({receiptId:'9003',method:'UPI',reference:'UPI-REF-7',reason:'paid by UPI, entered as card'},calls));
    assert.deepEqual(calls.map(c=>[c.name,c.body]),[['CorrectPaymentType',{receiptId:9003,tender:'UPI',reason:'paid by UPI, entered as card',reference:'UPI-REF-7',tillId:null}]]);
  });
  test(T+'the desk till is named only when the NEW method is drawer cash; away from cash (and non-cash to non-cash) names none',async()=>{
    const to=[],from=[],other=[];
    await mapper('PAYMENT_TYPE_CORRECT').send(ctx({receiptId:'9001',method:'Cash',reason:'cash after all, UPI was wrong'},to));
    await mapper('PAYMENT_TYPE_CORRECT').send(ctx({receiptId:'9002',method:'UPI',reference:'U-2',reason:'paid by UPI, entered as cash'},from));
    await mapper('PAYMENT_TYPE_CORRECT').send(ctx({receiptId:'9003',method:'UPI',reference:'U-3',reason:'paid by UPI, entered as card'},other));
    assert.deepEqual([to[0].body.tillId,from[0].body.tillId,other[0].body.tillId],[3,null,null]);
  });
  test(T+'the precheck refuses a short reason, an unknown method, a missing reference, and a cash leg with no open shift (at the request, as the server does)',()=>{
    assert.equal(pre({receiptId:'9003',method:'UPI',reference:'U-1',reason:'short'}),M.PC_REASON_TEXT);
    assert.match(pre({receiptId:'9003',method:'Bitcoin',reference:'x'}),/^Select a payment method \(/);
    assert.equal(pre({receiptId:'9003',method:'UPI',reference:''}),'Enter the transaction reference for a non-cash payment.');
    assert.equal(pre({receiptId:'9003',method:'UPI',reference:'U-1'}),undefined,'control: a non-cash to non-cash correction needs no shift');
    const closed={...s,shiftOpen:false};
    assert.equal(pre({receiptId:'9001',method:'Cash'},closed),'The cash shift is closed. Open a cashier shift first.','to cash');
    assert.equal(pre({receiptId:'9002',method:'UPI',reference:'U-2'},closed),'The cash shift is closed. Open a cashier shift first.','away from cash');
    assert.equal(pre({receiptId:'9003',method:'UPI',reference:'U-1'},closed),undefined,'control: no drawer leg, no shift needed');
  });
  test(T+'the folio read shows "corrected from": the receipt carries CorrectedFrom and the marker reads it; an uncorrected receipt shows none',()=>{
    const row={receiptId:9001,kind:'payment',tender:'UPI',amountPaise:120000,businessDate:'2026-10-24',reference:'U-1',refundOf:null,refundedPaise:0,refundablePaise:120000};
    const corrected=X.receiptFromServer({...row,correctedFrom:'Cash'}),plain=X.receiptFromServer(row);
    assert.deepEqual([corrected.method,corrected.correctedFrom],['UPI','Cash']);assert.equal(plain.correctedFrom,undefined);
    const b={receipts:[corrected,plain],methodChanges:undefined};
    assert.equal(X.pcCorrectedFrom(b,corrected),'Cash');assert.equal(X.pcCorrectedFrom(b,plain),undefined);
    assert.equal(X.pcMethodOf(b,corrected),'UPI','the current method is the receipt method the server sent');
  });
  test(T+'a server approval of action payment-type is a payment-type request on its receipt (never a discount)',()=>{
    const a=X.approvalFromServer({approvalId:7,action:'payment-type',targetKind:'receipt',targetId:9003,amountPaise:70000,status:'Pending',reason:'paid by UPI, entered as card',requestedBy:3,decidedBy:null,
      expiresUtc:'2026-10-25T05:00:00Z',resultId:null,version:'v'},id);
    assert.equal(a.kind,'payment-type');assert.equal(X.folioKind(a),'payment-type');assert.equal(a.target,'9003');assert.equal(a.amount,70000);
  });
  test(T+'a refund of a corrected receipt defaults to its CURRENT method: the receipt read as UPI is refunded as UPI, not as the Cash it was entered with',async()=>{
    const st={...s,approvals:[...s.approvals,{id:'5001',kind:'refund',booking:id,target:'9001',amount:10000,status:'Approved'}]};
    const calls=[];
    await mapper('REFUND_EXECUTE').send({cmd:{type:'REFUND_EXECUTE',approvalId:'5001',reference:'UPI-R-1'},state:st,ids:{server:(k,x)=>k==='till'&&x==='desk'?3:undefined,version:()=>'v1'},
      api:{command:async(name,body)=>{calls.push({name,body});return {approvalId:5001,status:'Executed'};}}});
    assert.deepEqual([calls[0].name,calls[0].body.tender,calls[0].body.tillId],['ExecuteAdjustment','UPI',null]);
  });
}
