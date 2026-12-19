// SF3 compstay · the production sync layer maps STAY_COMPLIMENTARY / STAY_COMPLIMENTARY_REVOKE to the server commands MarkStayComplimentary / RevokeStayComplimentary
// (before: "Not available on the server yet"), with the same first refusals and words as the server. Names prefixed [SF3-CS-SYNC].
import {build} from 'esbuild';
import {mkdir,writeFile} from 'node:fs/promises';

await mkdir('tests/.generated',{recursive:true});
await writeFile('tests/.generated/sf3-cs-sync-entry.ts',"export {AREAS} from '../../src/clients/sync/registry';\nexport {CS_TEXT} from '../../src/domain/streams/comp-stay';\nexport {lineFromServer,folioIntoBooking,approvalFromServer} from '../../src/clients/sync/money/wire';\nexport {csNightOn,isCompNight} from '../../src/domain/streams/comp-stay';\n");
await build({entryPoints:['tests/.generated/sf3-cs-sync-entry.ts'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/sf3-cs-sync.mjs',logLevel:'error'});
const X=await import('./.generated/sf3-cs-sync.mjs');

export async function register({test,assert}){
  const T='[SF3-CS-SYNC] ';
  const all=X.AREAS.flatMap(a=>a.commands);
  const mapper=type=>all.find(c=>c.type===type);
  const ctx=(type,cmd,calls,learned=true)=>({cmd:{type,id:learned?'41':'',...cmd},state:{},ids:{server:()=>undefined},
    api:{command:async(name,body)=>{calls.push({name,body});return {status:'Applied'};}}});
  test(T+'both commands are in the registered sync areas and send the server commands with the stay id, the reason and the scope (default tonight and later)',async()=>{
    assert.ok(mapper('STAY_COMPLIMENTARY')&&mapper('STAY_COMPLIMENTARY_REVOKE'),'a mapping exists for each (without it the runtime refuses the command in server mode)');
    const a=[],b=[];
    await mapper('STAY_COMPLIMENTARY').send(ctx('STAY_COMPLIMENTARY',{reason:"owner's guest"},a));
    await mapper('STAY_COMPLIMENTARY_REVOKE').send(ctx('STAY_COMPLIMENTARY_REVOKE',{reason:'guest will pay from tonight',scope:'next'},b));
    assert.deepEqual(a,[{name:'MarkStayComplimentary',body:{reservationId:41,reason:"owner's guest",scope:'today-next'}}]);
    assert.deepEqual(b,[{name:'RevokeStayComplimentary',body:{reservationId:41,reason:'guest will pay from tonight',scope:'next'}}]);
  });
  test(T+'the precheck refuses a short or long reason and an unknown scope with the server words; a good request passes (control)',()=>{
    for(const type of ['STAY_COMPLIMENTARY','STAY_COMPLIMENTARY_REVOKE']){
      const pre=cmd=>mapper(type).precheck({type,id:'HCC-1',reason:"owner's guest",...cmd},{},undefined);
      assert.equal(pre({reason:'short'}),X.CS_TEXT.COMP_REASON);
      assert.equal(pre({reason:'x'.repeat(201)}),X.CS_TEXT.COMP_REASON);
      assert.match(pre({scope:'forever'}),/^Choose when the change applies/);
      assert.equal(pre({}),undefined,'control: a valid request passes');
      assert.equal(pre({scope:'all'}),undefined);
    }
  });
  test(T+'a stay the server does not know is refused with a clear message, and nothing is sent',async()=>{
    const calls=[];
    await assert.rejects(()=>mapper('STAY_COMPLIMENTARY').send(ctx('STAY_COMPLIMENTARY',{reason:"owner's guest"},calls,false)),/not on the server/);
    assert.equal(calls.length,0);
  });
  // the server's folio read: a Rs 0 room line with its memo, and the stay's log (null for an ordinary stay)
  const srvLine=(o={})=>({chargeId:501,kind:'room',serviceDate:'2026-12-20',label:'Room 105',amountPaise:0,taxBps:0,taxPaise:0,reversesChargeId:null,reversed:false,memoPaise:350000,...o});
  const srvFolio=(o={})=>({folioId:9,reservationId:41,reservationStatus:'InHouse',businessDate:'2026-12-20',version:'v1',lines:[srvLine()],receipts:[],approvals:[],
    totals:{netPaise:0,taxPaise:0,totalPaise:0,paidPaise:0,depositPaise:0,companyCreditPaise:0,balancePaise:0},
    complimentary:[{kind:'set',from:'2026-12-20',reason:"owner's guest",requestedBy:2,approvedBy:1,approvedUtc:'2026-12-19T10:00:00Z',memoPaise:350000}],...o});
  const book={id:'41',lines:[],receipts:[]};
  test(T+'the folio read carries the memo on a Rs 0 night and the stay\'s complimentary log into the booking',()=>{
    const b=X.folioIntoBooking(book,srvFolio(),null);
    assert.equal(b.lines[0].memo,350000);assert.equal(b.lines[0].amount,0);
    assert.equal(b.complimentary.kind,'set');assert.equal(b.complimentary.from,'2026-12-20');assert.equal(b.complimentaryLog.length,1);assert.equal(b.complimentary.memoPaise,350000);
    assert.equal(X.isCompNight(b,b.lines[0]),true);assert.equal(X.csNightOn(b,'2026-12-20'),true);
  });
  test(T+'controls: an ordinary stay (no log, no memo) stays ordinary; a revoke as the last record leaves nothing in force',()=>{
    const ord=X.folioIntoBooking({...book,complimentary:{kind:'set'}},srvFolio({complimentary:null,lines:[srvLine({memoPaise:null,amountPaise:350000,taxBps:500,taxPaise:17500})],totals:{netPaise:350000,taxPaise:17500,totalPaise:367500,paidPaise:0,depositPaise:0,companyCreditPaise:0,balancePaise:367500}}),null);
    assert.equal(ord.complimentary,undefined);assert.equal(ord.complimentaryLog,undefined);assert.equal(ord.lines[0].memo,undefined);
    const rev=X.folioIntoBooking(book,srvFolio({complimentary:[{kind:'set',from:'2026-12-20',reason:"owner's guest",requestedBy:2,approvedBy:1,approvedUtc:'2026-12-19T10:00:00Z',memoPaise:350000},
      {kind:'revoke',from:'2026-12-21',reason:'guest will pay',requestedBy:2,approvedBy:1,approvedUtc:'2026-12-20T10:00:00Z',memoPaise:null}]}),null);
    assert.equal(rev.complimentaryLog.length,2);assert.equal(rev.complimentary,undefined);
  });
  test(T+'a stay-complimentary approval from the server keeps its own kind (never a discount)',()=>{
    const a=X.approvalFromServer({approvalId:7,action:'stay-complimentary',targetKind:'reservation',targetId:41,amountPaise:0,status:'Pending',reason:"owner's guest",requestedBy:3,decidedBy:null,expiresUtc:'2026-12-21T00:00:00Z',resultId:null,version:'v1'},'41');
    assert.equal(a.kind,'stay-complimentary');
  });
}
