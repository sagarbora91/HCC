// LEFTOVERS2 · audit note 2: production sync mapping of the paper round-off mark. The server says which line is the round-off (roundOff:true);
// a typed charge with the same words is not one.
import {build} from 'esbuild';
await build({stdin:{contents:"export {lineFromServer} from './src/clients/sync/money/wire';",resolveDir:'.',loader:'ts'},bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/leftovers2-roundoff-wire.mjs',logLevel:'error'});
const W=await import('./.generated/leftovers2-roundoff-wire.mjs');
export async function register({test,assert}){
  const T='[LEFTOVERS2-ROUNDOFF-SYNC] ';
  const base={kind:'correction',serviceDate:'2026-10-24',label:'Round-off · paper invoice INV/2627/M0012',taxBps:0,taxPaise:0,reversed:false,reversesChargeId:null};
  test(T+'a line marked by the server carries the mark, and so does its marked reversal',()=>{
    assert.equal(W.lineFromServer({...base,chargeId:10,amountPaise:-40,roundOff:true}).roundOff,true);
    assert.equal(W.lineFromServer({...base,chargeId:11,amountPaise:40,reversesChargeId:10,roundOff:true}).roundOff,true);
  });
  test(T+'the words alone make no round-off line',()=>{
    const typed={...base,kind:'service',chargeId:12,amountPaise:40,taxBps:1800,taxPaise:7};
    assert.equal(W.lineFromServer(typed).roundOff,undefined);
    assert.equal(W.lineFromServer({...typed,roundOff:false}).roundOff,undefined);
    assert.equal(W.lineFromServer({...base,chargeId:13,amountPaise:-40}).roundOff,undefined,'an older server sends no mark');
  });
}
