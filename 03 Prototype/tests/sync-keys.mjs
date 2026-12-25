// AF-SYNC-OPS (OPS-01): KEY_* commands and the keysX loaders in the production sync layer (clients/sync/keys.ts).
import {loadSync,fakeServer,startRuntime,capabilities,netDown} from './_sync-harness.mjs';

const logRow=(jobId,over={})=>({jobId,requestedUtc:'2026-10-24T05:30:00.000Z',event:'issued',reason:null,roomNo:'105',bookingNo:'HPE-0001',reservationId:1201,requestedBy:3,requestedByName:'Desk (fictional)',
  state:'done',errorCode:null,cardNo:'846716913',...over});
const lock=(over={})=>({roomId:7,roomNo:'105',hasLock:true,lockNo:5,doorId:null,doorName:'105',note:null,version:'AAAAAAAAB9E=',...over});
const card={cardId:55,reservationId:1201,roomNo:'105',cardNo:'846716913',status:'active',eventType:'issued',extraCard:false,late:false,partial:false,wrong:false,issuedUtc:'2026-10-24T05:30:00.000Z',endAt:'2026-10-26T12:00'};

export async function register({test,assert}){
  const S=await loadSync();
  const routes=()=>({'GET /keys/log':()=>({rows:[logRow('J2',{event:'cancelled',requestedUtc:'2026-10-25T05:30:00.000Z',cardNo:null}),logRow('J1')],totals:{},total:2}),
    'GET /keys/locks':()=>({locks:[lock(),lock({roomId:8,roomNo:'106',hasLock:false,lockNo:null,doorName:null,note:'Owner ruling: manual key',version:'AAAAAAAAB9F='})],encoders:[]}),
    'GET /keys/encoder':()=>({encoderId:'FRONTDESK-1',pcName:'PC',online:true,adapter:'mock',detail:null,lastSeenUtc:'2026-10-25T05:31:00.000Z'}),
    'GET /keys/cards':()=>({items:[card]}),
    'POST /commands/RequestKey':()=>({}),'POST /commands/RecordManualKey':()=>({}),'POST /commands/CancelKey':()=>({}),'POST /commands/ReadKey':()=>({}),
    'POST /commands/SaveKeyLock':()=>({})});
  const srv=fakeServer(routes());
  const rt=await startRuntime(S,srv);
  const st=rt.get().state;
  const k=st.keysX;
  const req=await rt.run({type:'KEY_REQUEST',booking:'1201',event:'reissued',reason:'lost',validTo:'2026-10-26',key:'k-req'});
  const man=await rt.run({type:'KEY_MANUAL',booking:'1201',event:'issued',note:'Manual key given',key:'k-man'});
  const can=await rt.run({type:'KEY_CANCEL',booking:'1201',key:'k-can'});
  const rd=await rt.run({type:'KEY_READ',key:'k-rd'});
  const sv=await rt.run({type:'KEY_LOCK_SAVE',room:'105',hasLock:true,doorName:'105',lockNo:'6',note:'Re-mapped',key:'k-lock'});
  const unknownRoom=await rt.run({type:'KEY_LOCK_SAVE',room:'999',hasLock:false,doorName:'',lockNo:'',note:'',key:'k-lock2'});
  const step=await rt.run({type:'KEY_AGENT_STEP',key:'k-step'});
  const lowSrv=fakeServer({...routes(),'GET /me/capabilities':()=>capabilities({userId:7,displayName:'Housekeeper',roles:['HKP'],grants:[['PERM-HK-001','A']]})});
  const low=await startRuntime(S,lowSrv);
  const lowGets=['/keys/log','/keys/locks','/keys/encoder','/keys/cards'].map(p=>lowSrv.gets(p).length);

  test('[AF-KEYS] KEY_REQUEST → RequestKey with the server reservation id, event and reason; KEY_MANUAL / CANCEL / READ map the same way',()=>{
    assert.equal(req.ok,true);assert.deepEqual(srv.commands('RequestKey')[0].body,{reservationId:1201,event:'reissued',reason:'lost',validTo:'2026-10-26',cards:1});
    assert.equal(man.ok,true);assert.deepEqual(srv.commands('RecordManualKey')[0].body,{reservationId:1201,event:'issued',note:'Manual key given'});
    assert.equal(can.ok,true);assert.deepEqual(srv.commands('CancelKey')[0].body,{reservationId:1201});
    assert.equal(rd.ok,true);assert.deepEqual(srv.commands('ReadKey')[0].body,{});
    assert.equal(srv.commands('RequestKey')[0].key,'k-req');
  });
  test('[AF-KEYS] KEY_LOCK_SAVE sends the lock version learnt from GET /keys/locks and the server room id',()=>{
    assert.equal(sv.ok,true);
    assert.deepEqual(srv.commands('SaveKeyLock')[0].body,{roomId:7,hasLock:true,lockNo:6,doorName:'105',note:'Re-mapped',expectedVersion:'AAAAAAAAB9E='});
    assert.equal(unknownRoom.ok,false);assert.equal(srv.commands('SaveKeyLock').length,1);
  });
  test('[AF-KEYS] loaders fill keysX from the GETs (jobs oldest first, locks by room, encoder, active cards from the card list); a role without the key permission sends none',()=>{
    assert.deepEqual(k.jobs.map(j=>j.id),['J1','J2']);
    assert.equal(k.jobs[0].booking,'1201');assert.equal(k.jobs[0].room,'105');assert.equal(k.jobs[0].state,'done');assert.equal(k.jobs[0].kind,'issue_guest');assert.equal(k.jobs[1].kind,'cancel');
    assert.equal(k.locks['105'].lockNo,5);assert.equal(k.locks['106'].hasLock,false);assert.equal(k.locks['106'].note,'Owner ruling: manual key');
    assert.equal(k.encoderOnline,true);assert.equal(k.encoderSeen,'2026-10-25T11:01');
    assert.equal(k.cards.length,1);assert.equal(k.cards[0].room,'105');assert.equal(k.cards[0].status,'active');assert.equal(k.cards[0].booking,'1201');
    assert.deepEqual(lowGets,[0,0,0,0]);assert.equal((low.get().state.keysX?.jobs??[]).length,0);
  });
  const TOKEN='0123456789abcdef0123456789abcdef0123456789abcdef';
  const enc={encoderId:'FRONTDESK-1',pcName:'FRONT-PC',online:false,adapter:'mock',detail:'ready',lastSeenUtc:'2026-10-25T05:31:00.000Z'};
  let sent=0;
  const regSrv=fakeServer({...routes(),'GET /keys/locks':()=>({locks:[lock()],encoders:[enc]}),
    'GET /keys/log':()=>({rows:[logRow('L1',{state:'failed',errorCode:'UiTimeout',writtenLate:true})],totals:{},total:1}),
    'GET /keys/cards':()=>({items:[{...card,late:true}]}),
    'POST /commands/RegisterKeyEncoder':()=>({encoderId:'FRONTDESK-1',token:sent++?null:TOKEN})});
  const reg=await startRuntime(S,regSrv);
  const cmd={type:'KEY_ENCODER_REGISTER',encoderId:'FRONTDESK-1',pcName:'FRONT-PC',replace:true,key:'k-reg'};
  const first=await reg.run(cmd);const again=await reg.run(cmd);
  const after=JSON.stringify(reg.get().state);

  test('[AF-KEYS] KEY_ENCODER_REGISTER → RegisterKeyEncoder: the token is only in the command result, once, never in the loaded state',()=>{
    assert.deepEqual(regSrv.commands('RegisterKeyEncoder')[0].body,{encoderId:'FRONTDESK-1',pcName:'FRONT-PC',replace:true});
    assert.equal(first.ok,true);assert.equal(first.result.token,TOKEN);
    assert.equal(again.result.token,null,'a replayed request has no token');
    assert.equal(after.includes(TOKEN),false);
    assert.deepEqual(reg.get().state.keysX.encoders,[{id:'FRONTDESK-1',pcName:'FRONT-PC',online:false,lastSeen:'2026-10-25T11:01',adapter:'mock',detail:'ready'}]);
  });
  test('[AF-KEYS] a card written after its job failed is marked on the log row and the active card',()=>{
    const x=reg.get().state.keysX;
    assert.equal(x.jobs[0].writtenLate,true);assert.equal(x.cards[0].writtenLate,true);
  });
  const more=fakeServer({...routes(),'GET /keys/log':()=>({rows:[logRow('M1',{extraCard:true,cards:4,cardsWritten:2,cardNo:'11, 12',state:'failed',errorCode:'WriteFailed',writtenLate:true,partWritten:true,message:'write failed'})],totals:{},total:1}),
    'GET /keys/cards':()=>({items:[{...card,extraCard:true,partial:true}]})});
  const mrt=await startRuntime(S,more);
  const xr=await mrt.run({type:'KEY_REQUEST',booking:'1201',event:'issued',extraCard:true,cards:3,key:'k-x'});

  test('[AF-KEYS] extra card goes as RequestKey with extraCard and the card count; the log row keeps every card number, the marks and the message',()=>{
    assert.equal(xr.ok,true);assert.deepEqual(more.commands('RequestKey')[0].body,{reservationId:1201,event:'issued',cards:3,extraCard:true});
    const j=mrt.get().state.keysX.jobs[0];
    assert.deepEqual(j.cardNos,['11','12']);assert.deepEqual([j.extraCard,j.cards,j.written,j.partWritten,j.message],[true,4,2,true,'write failed']);
    assert.equal(mrt.get().state.keysX.cards[0].partWritten,true);
  });
  const bad=fakeServer({...routes(),'GET /keys/log':()=>({rows:[logRow('W1',{state:'failed',errorCode:'VerifyFailed',cardNo:'31',cardsWritten:1,wrong:true})],totals:{},total:1}),
    'GET /keys/cards':()=>({items:[{...card,cardNo:'31',status:'failed',wrong:true}]})});
  const wst=(await startRuntime(S,bad)).get().state;

  test('[AF-KEYS] a card written with wrong dates or room is marked, listed for cancelling and never an active card or an issue',()=>{
    assert.equal(wst.keysX.jobs[0].wrong,true);assert.equal(wst.keysX.cards[0].status,'failed');
    assert.equal(S.keyActiveCards(wst,'1201').length,0);assert.equal(S.keyWrongCards(wst,'1201').length,1);
    const c=S.keyCounts(wst,{booking:'1201'});assert.deepEqual([c.issued,c.cards,c.late],[0,1,1]);
  });
  test('[AF-KEYS] register: after a lost answer, "already registered" moves to replace mode instead of a dead end',()=>{
    const lost=S.keyRegisterNext({ok:false,text:'The server did not answer.',error:{wireCode:'UNAVAILABLE'}},false);
    assert.deepEqual([lost.replace,lost.lost,lost.fresh],[false,true,false]);
    const dup={ok:false,text:'This encoder ID is already registered.',error:{wireCode:'VALIDATION'}};
    assert.equal(S.keyRegisterNext(dup,lost.lost).replace,true);
    assert.equal(S.keyRegisterNext(dup,false).replace,false,'a plain duplicate stays an error');
    assert.equal(S.keyRegisterNext({ok:true,result:{token:null}},false).replace,true);
    assert.deepEqual(S.keyRegisterNext({ok:true,result:{token:'t'}},false),{token:'t'});
  });
  // 35 bookings with keys: every card comes from one list, however old its booking is in the log.
  const many=Array.from({length:35},(_,i)=>1301+i);
  const bigSrv=fakeServer({...routes(),'GET /keys/log':()=>({rows:[...many].reverse().map(id=>logRow('B'+id,{reservationId:id})),totals:{},total:35}),
    'GET /keys/cards':()=>({items:many.map((id,i)=>({...card,cardId:100+i,reservationId:id}))})});
  const big=(await startRuntime(S,bigSrv)).get().state;
  const bigGets=[bigSrv.gets('/keys/cards').length,bigSrv.gets('/keys/panel/1301').length];
  test('[AF-KEYS] the cards of every booking are loaded by one GET /keys/cards (no panel reads, no newest-25 limit)',()=>{
    assert.equal(S.keyActiveCards(big,'1301').length,1);assert.equal(S.keyActiveCards(big,'1335').length,1);assert.equal(big.keysX.cards.length,35);
    assert.deepEqual(bigGets,[1,0]);
  });

  const hs=fakeServer({...routes(),'GET /keys/log':()=>({rows:[logRow('H1',{event:'cancelled',state:'failed',errorCode:'NotSupported',cardNo:null,message:'agent text (fictional)',hint:'Cancel the card in BIS by hand, then use Key returned / cancelled by hand here.'})],totals:{},total:1})});
  const hrt=await startRuntime(S,hs);
  const first_=S.keyPanelNotice(hrt.get().state,'1201');
  const xm=await hrt.run({type:'KEY_MANUAL',booking:'1201',event:'issued',extraCard:true,cards:2,note:''});
  const xc=await hrt.run({type:'KEY_MANUAL',booking:'1201',event:'cancelled',roomNo:'105',note:'two cards back'});
  const xk=await hrt.run({type:'KEY_CANCEL',booking:'1201',roomNo:'201'});
  test('[AF-KEYS] by hand: extraCard + cards, cancelled + roomNo; CancelKey takes the room; the row keeps the hint beside the agent message',()=>{
    assert.equal(xm.ok&&xc.ok&&xk.ok,true);
    assert.deepEqual(hs.commands('RecordManualKey')[0].body,{reservationId:1201,event:'issued',extraCard:true,cards:2});
    assert.deepEqual(hs.commands('RecordManualKey')[1].body,{reservationId:1201,event:'cancelled',note:'two cards back',roomNo:'105'});
    assert.deepEqual(hs.commands('CancelKey')[0].body,{reservationId:1201,roomNo:'201'});
    assert.match(first_.hint,/cancelled by hand/);assert.equal(first_.detail,'agent text (fictional)');
  });

  // Every press is a new request; only a lost answer keeps the key.
  let fail=false;
  const ks=fakeServer({...routes(),'POST /commands/ReadKey':()=>fail?netDown():{}});
  const krt=await startRuntime(S,ks,{commandRetries:0});
  await krt.run({type:'KEY_READ'});await krt.run({type:'KEY_READ'});
  fail=true;const lost=await krt.run({type:'KEY_READ'});fail=false;
  await krt.run({type:'KEY_READ'});
  const keysSent=ks.commands('ReadKey').map(c=>c.key);
  test('[AF-KEYS] two presses send two idempotency keys; a press after a lost answer repeats the lost key',()=>{
    assert.notEqual(keysSent[0],keysSent[1]);assert.equal(lost.ok,false);
    assert.notEqual(keysSent[2],keysSent[1]);assert.equal(keysSent.at(-1),keysSent[2]);
  });

  // Background poll: the job state moves on without a command, and without the Loading flag.
  let state_='queued';
  const ps=fakeServer({...routes(),'GET /keys/log':()=>({rows:[logRow('P1',{state:state_,cardNo:null})],totals:{},total:1})});
  const prt=await startRuntime(S,ps);
  const flags=[];const off=prt.subscribe(()=>flags.push(prt.get().loading));
  state_='done';await prt.poll(['keysX']);off();
  const polled=prt.get().state.keysX.jobs[0].state;
  test('[AF-KEYS] poll reloads the key slice quietly (no Loading flash)',()=>{
    assert.equal(polled,'done');assert.equal(flags.includes(true),false);
  });

  // The poller's clock and timers are faked.
  let t=1_000_000,pending=null,open=true,shown=true,loads=0,release=null;
  const p=S.createKeyPoller({reload:()=>{loads++;return new Promise(r=>{release=r;});},jobOpen:()=>open,visible:()=>shown,now:()=>t,setTimer:f=>{pending=f;return f;},clearTimer:h=>{if(pending===h)pending=null;}});
  const fire=async(ms=S.KEY_POLL_TICK_MS)=>{t+=ms;const f=pending;pending=null;f?.();await null;};
  const done_=async()=>{release?.();release=null;for(let i=0;i<5;i++)await null;};
  const seen=[];
  const stopA=p.watch(),stopB=p.watch();seen.push(loads);           // opens: one reload at once, one poller for two screens
  p.visibility();seen.push(loads);                                   // still running: no overlap
  await done_();await fire();seen.push(loads);await done_();         // job open: every tick
  open=false;await fire();seen.push(loads);                          // idle: not yet
  await fire(S.KEY_POLL_IDLE_MS);seen.push(loads);await done_();     // idle period over
  shown=false;open=true;await fire();seen.push(loads);shown=true;     // hidden page
  await fire(S.KEY_POLL_UNATTENDED_MS);seen.push(loads);             // nobody has touched the screen for minutes
  p.activity();await null;seen.push(loads);await done_();
  stopA();const stillOn=pending!==null;stopB();const offNow=pending===null;
  test('[AF-KEYS] poller: at once on open, every tick while a job is open, slower when idle, never overlapping, asleep when hidden or unattended, gone when closed',()=>{
    assert.deepEqual(seen,[1,1,2,2,3,3,3,4]);assert.equal(stillOn,true);assert.equal(offNow,true);
  });
  test('[AF-KEYS] KEY_AGENT_STEP stays unmapped (demo encoder), nothing is sent',()=>{
    assert.equal(step.ok,false);assert.equal(step.reason,'unmapped');
  });
}
