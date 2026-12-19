// SF3 lcoupg · server mode: the paid upgrade / late check-out reach the server with their AMOUNT (the late check-out had none before: the server used to refuse it with MEAS_CHARGE_NOT_WIRED),
// and a waiver sends none. A mapping that dropped `amountPaise` for the late check-out would leave the server with "no amount typed" and the master empty: refused. Names prefixed [SF3-LCOUPG-SYNC].
import {loadSync,fakeServer,startRuntime} from './_sync-harness.mjs';

const EMPTY={turnaway:[],walked:[],allowanceReasons:[],bookingExtra:[],preference:[],taskTimes:[],offline:[],meters:[],readings:[],assetLife:[],discards:[],surveys:[],reviews:[],
  rootCauseList:[],rootCause:[],training:[],exit:[],pulse:[],events:[],otb:[],competitors:[],rateshop:[],restrictions:[]};

export async function register({test,assert}){
  const S=await loadSync();
  const srv=fakeServer({'GET /meas/captures':()=>EMPTY,'POST /commands/SetBookingExtra':()=>({id:'41',message:'ok'})});
  const rt=await startRuntime(S,srv);
  const upg=await rt.run({type:'MEAS_BOOKING_EXTRA_SET',id:'41',item:'UPG',upgrade:'paid',amount:190476,key:'k-upg'});
  const lco=await rt.run({type:'MEAS_BOOKING_EXTRA_SET',id:'41',item:'LCO2',time:'19:00',amount:100000,key:'k-lco'});
  const waive=await rt.run({type:'MEAS_BOOKING_EXTRA_SET',id:'41',item:'LCO1',time:'15:00',waive:true,reason:'Guest is a VIP',key:'k-wv'});
  const bare=await rt.run({type:'MEAS_BOOKING_EXTRA_SET',id:'41',item:'LCO2',time:'19:00',key:'k-bare'});
  const calls=srv.commands('SetBookingExtra');
  test('[SF3-LCOUPG-SYNC] SetBookingExtra carries amountPaise for a paid upgrade AND for a paid late check-out; the idempotency key rides along',()=>{
    for(const r of [upg,lco,waive,bare])assert.equal(r.ok,true,JSON.stringify(r));
    assert.equal(calls.length,4);
    const body=i=>JSON.parse(JSON.stringify(calls[i].body));
    assert.deepEqual(body(0),{reservationId:41,item:'UPG',upgrade:'paid',amountPaise:190476});
    assert.deepEqual(body(1),{reservationId:41,item:'LCO2',time:'19:00',amountPaise:100000});
    assert.equal(calls[0].key,'k-upg');assert.equal(calls[1].key,'k-lco');
  });
  test('[SF3-LCOUPG-SYNC] a waiver sends no amount (nothing is posted); a late check-out with no amount typed sends none, so the server applies the Master default or refuses',()=>{
    assert.deepEqual(JSON.parse(JSON.stringify(calls[2].body)),{reservationId:41,item:'LCO1',time:'15:00',waive:true,reason:'Guest is a VIP'});
    assert.equal('amountPaise' in JSON.parse(JSON.stringify(calls[3].body)),false);
  });
}
