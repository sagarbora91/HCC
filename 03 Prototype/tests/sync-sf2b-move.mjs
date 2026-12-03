// SF2B move · production sync mapping: a server `line-move` approval is a 'line-move' request (never a discount), and the move links of the folio read
// (movedTo on the reversal, movedFrom on the new line, the approver) reach the prototype lines, so the statement shows "Moved to folio B" / "Moved from folio A".
import {build} from 'esbuild';
await build({stdin:{contents:"export {approvalFromServer,lineFromServer} from './src/clients/sync/money/wire';export {folioKind} from './src/domain/streams/folio';export {sfMoveNote} from './src/domain/streams/folio-split';",resolveDir:'.',loader:'ts'},bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/sf2b-move-wire.mjs',logLevel:'error'});
const W=await import('./.generated/sf2b-move-wire.mjs');
export async function register({test,assert}){
  const T='[SF2B-MOVE-SYNC] ';
  test(T+'approval action line-move → kind line-move with its charge as target (not a discount)',()=>{
    const a=W.approvalFromServer({approvalId:7,action:'line-move',targetKind:'charge',targetId:9102,amountPaise:300000,status:'Pending',reason:'Brother pays the night',requestedBy:3,decidedBy:null,expiresUtc:'2026-10-25T05:00:00Z',resultId:null,version:'v'},'1201');
    assert.equal(a.kind,'line-move');assert.equal(W.folioKind(a),'line-move');assert.ok(a.target);assert.notEqual(W.folioKind(a),'discount');
    assert.equal(a.amount,300000);assert.equal(a.status,'Pending');
  });
  test(T+'folio lines carry the move links and the approver; the note reads Moved to / from',()=>{
    const base={kind:'service',serviceDate:'2026-10-24',label:'Laundry',taxBps:1800,reversed:false};
    const orig=W.lineFromServer({...base,chargeId:10,amountPaise:50000,taxPaise:9000,reversesChargeId:null,reversed:true});
    const rev=W.lineFromServer({...base,chargeId:11,amountPaise:-50000,taxPaise:-9000,reversesChargeId:10,movedToChargeId:12,moveApprovedBy:2});
    const nw=W.lineFromServer({...base,chargeId:12,amountPaise:50000,taxPaise:9000,reversesChargeId:null,movedFromChargeId:10,moveApprovedBy:2});
    assert.equal(rev.movedTo,nw.id);assert.equal(nw.movedFrom,orig.id);assert.ok(rev.moveApprover&&rev.moveApprover===nw.moveApprover);assert.equal(orig.movedTo,undefined);
    const b={id:'1201',lines:[{...orig,folio:'A'},{...rev,folio:'A'},{...nw,folio:'B'}],receipts:[],folios:[{id:'A',payer:{kind:'guest',name:'G'},routes:[],openedAt:'',openedBy:''},{id:'B',payer:{kind:'guest',name:'X'},routes:[],openedAt:'',openedBy:''}]};
    const s={approvals:[]};
    assert.match(W.sfMoveNote(s,b,orig).text,/Moved to folio B/);assert.match(W.sfMoveNote(s,b,nw).text,/Moved from folio A/);
    assert.equal(W.sfMoveNote(s,b,nw).approver,nw.moveApprover);
  });
  test(T+'a line-move approval carries the target folio (meta.toFolio) so the list can say "Move charge to folio B"',()=>{
    const row={approvalId:8,action:'line-move',targetKind:'charge',targetId:9102,amountPaise:300000,status:'Pending',reason:'Brother pays the night',requestedBy:3,decidedBy:null,expiresUtc:'2026-10-25T05:00:00Z',resultId:null,version:'v'};
    assert.equal(W.approvalFromServer({...row,toFolioLetter:'B'},'1201').meta.toFolio,'B');
    assert.equal(W.approvalFromServer(row,'1201').meta.toFolio,undefined,'an older server row without the letter still maps');
    assert.equal(W.approvalFromServer({...row,action:'refund',toFolioLetter:'B'},'1201').meta.toFolio,undefined,'only a line-move carries it');
  });
}
