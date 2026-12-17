// SF2B-FU · the per-night cap screen (desktop "Split bill" dialog + phone "Who pays" card) and the cap tests the cap audit (finding 3) found missing:
// room move and early departure of a capped stay, sfCapInput, the Save payload, who may use the field, the phone plan, the command round trip, the refusal texts.
// Fictional data. Integer paise. Owner answer 13 Dec 2026 (DEC-303): anyone with billing permission sets / changes / clears the cap, no approval.
import {build} from 'esbuild';
import {writeFile} from 'node:fs/promises';
export async function register({test,M,assert}){
  const {seed,execute,totals}=M;
  const T='[SF2B-FU] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const reason=fn=>{try{fn();}catch(e){return e.details?.reason??e.code;}return 'none';};
  const refusal=fn=>{try{fn();}catch(e){return {reason:e.details?.reason??e.code,code:e.code,message:e.message};}return {reason:'none'};};
  const live=(b,pred=()=>true)=>b.lines.filter(l=>l.kind==='room'&&!l.reversalOf&&!b.lines.some(r=>r.reversalOf===l.id)&&pred(l));
  const GST_X='27AAPFU0939F1ZV';

  // ── bundles: the new pure helpers, the phone plan, the readers, the dialog (static markup) ──
  await build({entryPoints:['src/features/folio/SplitLogic.ts'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/sf2b-fu-logic.mjs',logLevel:'error'});
  await build({entryPoints:['src/mobile/frontdesk/routing.ts'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/sf2b-fu-routing.mjs',logLevel:'error'});
  await build({stdin:{contents:`export {flashKpis} from './src/domain/reports/meas-daily/flash.ts';export {isLiveNight} from './src/domain/reports/p2-a/common.ts';export {SF_CAP_AMOUNT_TEXT,SF_CAP_NEEDS_ROOM_TEXT} from './src/domain/streams/folio-cap.ts';`,
    resolveDir:process.cwd(),loader:'ts'},bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/sf2b-fu-readers.mjs',logLevel:'error'});
  const L=await import('./.generated/sf2b-fu-logic.mjs?'+Date.now());
  const R=await import('./.generated/sf2b-fu-routing.mjs?'+Date.now());
  const X=await import('./.generated/sf2b-fu-readers.mjs?'+Date.now());
  let D=null,dialogError='';
  try{
    await writeFile('tests/.generated/sf2b-fu-dialog-entry.tsx',`
import React from 'react';import {renderToStaticMarkup} from 'react-dom/server';
import {HccContext} from '../../src/app/context';
import {can} from '../../src/services/mock';
import {SplitBillModal,SfFolioBar} from '../../src/features/folio/Split';
export function renderDialog(s:any,uid:string,id:string){
  const noop=()=>{};const user=s.users.find((u:any)=>u.id===uid);
  const ctx:any={s,uid,user,page:'folios',go:noop,modal:{type:'sf-split',key:'k1'},open:noop,closeModal:noop,booking:noop,error:'',busy:false,run:async()=>false,toast:noop,
    permission:(p:any)=>can(s,uid,p),act:(p:any,fn:any,label:string,style='btn')=>can(s,uid,p)?<button className={style}>{label}</button>:null,display:{isMobile:false,mode:'desktop',setMode:noop}};
  return renderToStaticMarkup(<HccContext.Provider value={ctx}><SplitBillModal id={id}/></HccContext.Provider>);
}
export function renderBar(s:any,uid:string,id:string,folio:string){
  const noop=()=>{};
  const ctx:any={s,uid,page:'folios',open:noop,permission:(p:any)=>can(s,uid,p),act:(p:any,fn:any,label:string,style='btn')=>can(s,uid,p)?<button className={style}>{label}</button>:null};
  return renderToStaticMarkup(<HccContext.Provider value={ctx}><SfFolioBar b={s.bookings.find((x:any)=>x.id===id)} folio={folio}/></HccContext.Provider>);
}`);
    await build({entryPoints:['tests/.generated/sf2b-fu-dialog-entry.tsx'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/sf2b-fu-dialog.mjs',logLevel:'silent',jsx:'automatic',
      define:{'process.env.NODE_ENV':'"production"','process.env.HCC_BUILD':'"demo"'},loader:{'.css':'empty'},
      banner:{js:"import {createRequire as __r} from 'node:module';const require=__r(import.meta.url);"}});
    D=await import('./.generated/sf2b-fu-dialog.mjs?'+Date.now());
  }catch(e){dialogError=String(e.message).split('\n')[0];}

  /** In-house stay, 3 nights at `rate` paise from today; company X pays the room on folio B with cap `cap` (undefined = no cap, null = no split). `post` = false leaves the nights unposted. */
  function stay(rate,cap,nights=3,{post=true}={}){
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro Ltd (fictional)',gstin:GST_X,city:'Latur',creditLimit:90000000});
    const x=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Cap FU Guest (fictional)',room:'105',arrival:s.date,departure:addDays(s.date,nights),people:1});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s={...s,bookings:s.bookings.map(b=>b.id===id?{...b,rate}:b)};
    if(cap!==null)s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:x},routes:['room'],reason:'Company pays the room',...(cap?{capPerNight:cap}:{})});
    if(post)s=execute(s,'owner',{type:'POST_NIGHTS',id});
    return {s,id,x};
  }
  const flashAdr=s=>X.flashKpis(s,s.date).find(k=>k.kpi==='ADR').actual;
  const sums=(s,id)=>{const t=totals(bk(s,id));return {net:t.net,tax:t.tax};};
  /** A vacant, ready room the booking can move to (the first that the MOVE command accepts). */
  function moveTarget(s,id){
    const b=bk(s,id);
    for(const r of s.rooms){if(r.id===b.room)continue;try{execute(s,'owner',{type:'MOVE',id,room:r.id,departure:b.departure});return r.id;}catch{/* next room */}}
    throw new Error('no room accepts the move');
  }

  // ── 1. room move ──
  test(T+'room move of a capped stay: a pair is one posted date',()=>{
    let {s,id}=stay(300000,200000,3);
    const before=live(bk(s,id)).map(l=>l.id);
    assert.equal(before.length,6);
    const to=moveTarget(s,id);
    s=execute(s,'owner',{type:'MOVE',id,room:to,departure:bk(s,id).departure});
    assert.equal(bk(s,id).room,to);
    // readers on the MOVED stay, against a control moved the same way (audit finding 3): ADR of the day is 3,000 (not half), no night counted twice
    const ctl0=stay(300000,undefined,3),ctlMoved=execute(ctl0.s,'owner',{type:'MOVE',id:ctl0.id,room:to,departure:bk(ctl0.s,ctl0.id).departure});
    assert.equal(flashAdr(s),flashAdr(ctlMoved),'ADR of the moved capped stay equals the moved uncapped control');
    assert.equal(flashAdr(s),300000);
    assert.equal(bk(s,id).lines.filter(l=>X.isLiveNight(bk(s,id),l)).length,3,'moved: a pair is still one live night');
    assert.deepEqual(live(bk(s,id)).map(l=>l.id),before,'a move reposts nothing: the same 3 cap + 3 rest lines');
    const n=bk(s,id).lines.length;
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    assert.equal(bk(s,id).lines.length,n,'POST_NIGHTS posts nothing new after the move');
    // a later extend posts exactly one new pair, cut by the cap still on B
    s=execute(s,'owner',{type:'MOVE',id,room:to,departure:addDays(bk(s,id).departure,1)});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    const b=bk(s,id);
    assert.equal(live(b,l=>!l.nightRestOf).length,4);assert.equal(live(b,l=>!!l.nightRestOf).length,4);
    const last=addDays(b.arrival,3);
    assert.deepEqual(live(b,l=>l.date===last).map(l=>[l.amount,l.folio,!!l.nightRestOf]).sort(),[[100000,'A',true],[200000,'B',false]]);
    // readers: no night counted twice; ADR of the day equals the uncapped control's
    assert.equal(b.lines.filter(l=>X.isLiveNight(b,l)).length,4,'after the extend: 4 live nights, not 8 lines');
  });

  // ── 2. early departure ──
  test(T+'early departure of a capped stay releases the unposted nights and keeps the posted pairs',()=>{
    let {s,id}=stay(300000,200000,3,{post:false});
    const day1=s.date;
    s=execute(s,'owner',{type:'NIGHT_POST'});
    s={...s,date:addDays(day1,1)};s=execute(s,'owner',{type:'NIGHT_POST'});
    s={...s,date:addDays(day1,2)}; // day 3: the third night is not posted yet
    const night=210000,restNight=105000;
    assert.equal(live(bk(s,id)).length,4);
    assert.equal(M.sfFolioExposure(s,bk(s,id),'B'),3*night,'before: two posted pairs + the unposted third night (min(rate,cap) + tax)');
    const posted=live(bk(s,id)).map(l=>l.id);
    s=execute(s,'owner',{type:'STAY_EARLY_DEPARTURE',id,reason:'Guest leaves early'});
    const b=bk(s,id);
    assert.equal(b.departure,addDays(day1,2));
    assert.deepEqual(live(b).map(l=>l.id),posted,'the posted pairs are untouched');
    assert.equal(M.sfFolioExposure(s,b,'B'),2*night,'company exposure = the posted lines only (cap line + tax)');
    assert.equal(M.sfFolioExposure(s,b,'A'),2*restNight,'nothing of the released night counts on the guest side either');
    // the released night is never posted: another night audit adds nothing
    s=execute(s,'owner',{type:'NIGHT_POST'});
    assert.equal(live(bk(s,id)).length,4);
    assert.equal(bk(s,id).lines.filter(l=>l.kind==='room'&&l.date===addDays(day1,2)).length,0);
    assert.equal(bk(s,id).lines.filter(l=>X.isLiveNight(bk(s,id),l)).length,2,'two nights, not four lines');
    // the stay checks out: A in cash, B on approved company credit
    const balA=totals(M.sfView(bk(s,id),'A')).balance;
    s=execute(s,'owner',{type:'PAYMENT',id,amount:balA,method:'Cash',folio:'A'});
    s=execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id,folio:'B'});
    s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});
    s=execute(s,'owner',{type:'CHECKOUT',id});
    assert.equal(bk(s,id).status,'Departed');
    assert.equal(live(bk(s,id)).length,4);
  });

  // ── 3. sfCapInput ──
  test(T+'sfCapInput: empty = none; 2000 and 2,000 = 200000 paise; zero, signs, decimals and words are bad with the SF_CAP_AMOUNT text',()=>{
    assert.deepEqual(L.sfCapInput(''),{kind:'none'});assert.deepEqual(L.sfCapInput('   '),{kind:'none'});assert.deepEqual(L.sfCapInput(undefined),{kind:'none'});
    assert.deepEqual(L.sfCapInput('2000'),{kind:'set',paise:200000});
    assert.equal(L.sfCapInput('99999999999999999').kind,'bad','a value beyond the safe integer range is refused with the same text (audit note 9)');
    assert.deepEqual(L.sfCapInput('2,000'),{kind:'set',paise:200000});
    assert.deepEqual(L.sfCapInput(' 1,50,000 '),{kind:'set',paise:15000000},'Indian commas and spaces are ignored');
    for(const bad of ['0','00','-5','12.5','abc','2000rs','1e3','₹2000','0,0'])assert.deepEqual(L.sfCapInput(bad),{kind:'bad',text:X.SF_CAP_AMOUNT_TEXT},`"${bad}" is bad`);
    // the helper agrees with the command: what it calls good the command accepts, what it calls bad the command refuses
    const {s,id}=stay(300000,undefined,3,{post:false});
    const ok=L.sfCapInput('2,000');
    assert.doesNotThrow(()=>execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'B',routes:['room'],reason:'Cap it',capPerNight:ok.paise}));
    assert.equal(reason(()=>execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'B',routes:['room'],reason:'Cap it',capPerNight:150050})),'SF_CAP_AMOUNT');
  });

  // ── 4. Save routing payload ──
  test(T+'Save routing payload: a changed cap sends a number, "No cap" sends null, an untouched field omits the key',()=>{
    const {s,id}=stay(300000,200000,3,{post:false});const b=bk(s,id);
    const fB=b.folios.find(f=>f.id==='B');
    const has=(c,k)=>Object.prototype.hasOwnProperty.call(c,k);
    // untouched
    let p=L.sfCapPayload(fB.capPerNight,undefined);assert.equal(p.send,undefined);
    let c=L.sfRouteCommand(b,'B',['room'],'Same routes','k1',p.send);assert.equal(has(c,'capPerNight'),false,'no key when untouched');
    // changed
    p=L.sfCapPayload(fB.capPerNight,'1,500');assert.equal(p.send,150000);
    c=L.sfRouteCommand(b,'B',['room'],'Lower cap','k2',p.send);assert.equal(c.capPerNight,150000);assert.equal(c.type,'SF_ROUTE_SET');assert.deepEqual(c.routes,['room']);
    // typed the same value: nothing to send
    assert.equal(L.sfCapPayload(fB.capPerNight,'2000').send,undefined);
    // "No cap" / emptied field on a capped folio: null; on an uncapped folio nothing
    p=L.sfCapPayload(fB.capPerNight,'');assert.equal(p.send,null);
    c=L.sfRouteCommand(b,'B',['room'],'No cap now','k3',p.send);assert.equal(has(c,'capPerNight'),true);assert.equal(c.capPerNight,null);
    assert.equal(L.sfCapPayload(undefined,'').send,undefined);
    // a bad entry is refused before a round trip
    assert.equal(L.sfCapPayload(fB.capPerNight,'12.5').problem,X.SF_CAP_AMOUNT_TEXT);assert.equal(L.sfCapPayload(fB.capPerNight,'12.5').send,undefined);
    // open: the cap rides only when a number was typed
    const o1=L.sfOpenCommand(b,{kind:'company',ref:'x',routes:['room'],cap:200000},'k4');assert.equal(o1.capPerNight,200000);
    const o2=L.sfOpenCommand(b,{kind:'company',ref:'x',routes:['room']},'k5');assert.equal(has(o2,'capPerNight'),false);
    // and the commands do what the payload says
    let t=execute(s,'owner',L.sfRouteCommand(b,'B',['room'],'Lower cap','k2',150000));assert.equal(bk(t,id).folios.find(f=>f.id==='B').capPerNight,150000);
    t=execute(t,'owner',L.sfRouteCommand(bk(t,id),'B',['room'],'No cap now','k3',null));assert.equal(bk(t,id).folios.find(f=>f.id==='B').capPerNight,undefined);
  });

  // ── 5. who may use the field, and where it is shown ──
  test(T+'sfCanSetCap follows billing permission (DEC-303; housekeeping never sees hotel money, DEC-061)',()=>{
    const s=seed();
    assert.equal(L.sfCanSetCap(p=>M.can(s,'owner',p)),true);
    assert.equal(L.sfCanSetCap(p=>M.can(s,'reception',p)),M.can(s,'reception','billing'),'reception: exactly what billing says');
    assert.equal(L.sfCanSetCap(p=>M.can(s,'housekeeper',p)),false);
    assert.equal(L.sfCanSetCap(p=>M.can(s,'supervisor',p)),false);
  });
  test(T+'the cap row is offered only on a live, uninvoiced company folio that holds room (or still carries a cap); never folio A, guest, Udhaar, a company folio without room or an invoiced folio',()=>{
    let {s,id,x}=stay(300000,200000,3,{post:false});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'guest',name:'Aunt Pays'},routes:['extras'],reason:'Aunt pays extras'});
    const b=bk(s,id),f=l=>b.folios.find(q=>q.id===l);
    assert.equal(L.sfCapRowShown(f('A')),false,'folio A');
    assert.equal(L.sfCapRowShown(f('B')),true,'company folio holding room');
    assert.equal(L.sfCapRowShown(f('C')),false,'guest folio');
    assert.equal(L.sfCapRowShown(f('C'),['room']),false,'a guest folio never, even with room ticked');
    assert.equal(L.sfCapRowShown({...f('B'),payer:{kind:'udhaar',name:'U',ref:'g'}}),false,'Udhaar folio');
    assert.equal(L.sfCapRowShown({...f('B'),capPerNight:undefined,routes:['extras']}),false,'company folio without room and without a cap');
    assert.equal(L.sfCapRowShown({...f('B'),capPerNight:undefined},['room']),true,'room ticked in the edit state');
    assert.equal(L.sfCapRowShown({...f('B'),routes:['extras']},['extras']),true,'a capped folio keeps the row so the cap can be cleared when room is taken away');
    assert.equal(L.sfCapRowShown({...f('B'),invoiceNo:'HPE/2627/0001'}),false,'invoiced folio');
    void x;
  });
  test(T+'the dialog renders the cap row for a company folio holding room only, and the folio line says "cap ... a night"',()=>{
    assert.ok(D,'the dialog harness builds: '+dialogError);
    let {s,id}=stay(300000,200000,3,{post:false});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'guest',name:'Aunt Pays'},routes:['extras'],reason:'Aunt pays extras'});
    const html=D.renderDialog(s,'owner',id);
    assert.equal((html.match(/Company pays up to \(Rs per night, before GST\)<input/g)||[]).length,1,'one cap field: the company folio B (not the guest folio C, not folio A)');
    assert.match(html,/aria-label="Company pays up to per night, folio B"/);
    assert.doesNotMatch(html,/aria-label="Company pays up to per night, folio C"/);
    assert.match(html,/value="2000"/,'prefilled in rupees');
    assert.match(html,/No cap on folio B/);
    assert.match(html,/Applies to nights posted after you save; posted nights are not changed\. The guest pays the rest on folio A\./);
    assert.match(html,/cap [^<]*2,000[^<]* a night/,'the row subtitle names the cap');
    // the open form: Company + Room ticked by default offers the optional field
    assert.match(html,/Company pays up to \(Rs per night, before GST\) — optional/);
    // an invoiced folio shows no field
    const inv={...s,bookings:s.bookings.map(q=>q.id===id?{...q,folios:q.folios.map(f=>f.id==='B'?{...f,invoiceNo:'HPE/2627/0001'}:f)}:q)};
    assert.doesNotMatch(D.renderDialog(inv,'owner',id).replace(/ — optional/g,''),/aria-label="Company pays up to per night, folio B"/);
    // the summary bar
    assert.match(D.renderBar(s,'owner',id,'B'),/cap [^<]*2,000[^<]* a night/);
    assert.doesNotMatch(D.renderBar(s,'owner',id,'A'),/a night/);
    // a role without billing never gets the dialog's cap controls (and never opens the dialog: act('billing') hides the entry)
    assert.doesNotMatch(D.renderBar(s,'housekeeper',id,'B'),/Split bill/);
  });

  // ── 6. phone plan ──
  function phone(){
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro Ltd (fictional)',gstin:GST_X,city:'Latur',creditLimit:5000000});
    const co='company:'+s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'BOOK',guest:'Phone Cap Guest (fictional)',room:'105',arrival:s.date,departure:addDays(s.date,3),people:1});
    const id=s.bookings.at(-1).id;s=execute(s,'owner',{type:'REGISTER',id});
    return {s,id,co};
  }
  const apply=(s,id,plan)=>{for(const c of plan)s=execute(s,'reception',c);return s;};
  test(T+'phone plan: a room company with a cap emits SF_FOLIO_OPEN with capPerNight; cap-only change emits ONE SF_ROUTE_SET; "No cap" emits null; no change emits nothing',()=>{
    let {s,id,co}=phone();
    const want={room:co,extras:'guest'};
    // open with a cap
    let plan=R.mfRoutingPlan(bk(s,id),want,'k',undefined,200000);
    assert.deepEqual(plan.map(c=>c.type),['SF_FOLIO_OPEN']);assert.equal(plan[0].capPerNight,200000);assert.deepEqual(plan[0].routes,['room']);
    // open with no cap typed (undefined) or "No cap" on a new folio (null): the key is absent
    for(const c0 of [undefined,null]){const q=R.mfRoutingPlan(bk(s,id),want,'k',undefined,c0);assert.deepEqual(q.map(c=>c.type),['SF_FOLIO_OPEN']);assert.equal(Object.prototype.hasOwnProperty.call(q[0],'capPerNight'),false);}
    s=apply(s,id,plan);
    assert.equal(bk(s,id).folios.find(f=>f.id==='B').capPerNight,200000);
    // untouched or the same cap: nothing
    assert.deepEqual(R.mfRoutingPlan(bk(s,id),want,'k2'),[]);
    assert.deepEqual(R.mfRoutingPlan(bk(s,id),want,'k2',undefined,200000),[]);
    // cap-only change: ONE SF_ROUTE_SET, routes unchanged
    plan=R.mfRoutingPlan(bk(s,id),want,'k3',undefined,150000);
    assert.equal(plan.length,1);assert.equal(plan[0].type,'SF_ROUTE_SET');assert.equal(plan[0].folio,'B');assert.deepEqual(plan[0].routes,['room']);assert.equal(plan[0].capPerNight,150000);
    s=apply(s,id,plan);assert.equal(bk(s,id).folios.find(f=>f.id==='B').capPerNight,150000);
    // "No cap"
    plan=R.mfRoutingPlan(bk(s,id),want,'k4',undefined,null);
    assert.equal(plan.length,1);assert.equal(plan[0].capPerNight,null);assert.equal(Object.prototype.hasOwnProperty.call(plan[0],'capPerNight'),true);
    s=apply(s,id,plan);assert.equal(bk(s,id).folios.find(f=>f.id==='B').capPerNight,undefined);
    assert.deepEqual(R.mfRoutingPlan(bk(s,id),want,'k5',undefined,null),[],'clearing a cap that is not there changes nothing');
    // the extras payer changes at the same time: the cap rides on the folio's one SF_ROUTE_SET, no second command
    plan=R.mfRoutingPlan(bk(s,id),{room:co,extras:co},'k6',undefined,100000);
    assert.equal(plan.filter(c=>c.folio==='B').length,1);assert.equal(plan[0].capPerNight,100000);assert.deepEqual(plan[0].routes.slice().sort(),['extras','room']);
    // the phone plan and the desk command write the same state
    const u=apply(s,id,R.mfRoutingPlan(bk(s,id),want,'k7',undefined,250000));
    assert.equal(bk(u,id).folios.find(f=>f.id==='B').capPerNight,250000);
  });
  test(T+'phone plan: giving the room back to the guest needs the cap cleared (same save when "No cap" is passed); otherwise the command refuses with SF_CAP_NEEDS_ROOM',()=>{
    let {s,id,co}=phone();
    s=apply(s,id,R.mfRoutingPlan(bk(s,id),{room:co,extras:'guest'},'a',undefined,200000));
    const back={room:'guest',extras:'guest'};
    // audit finding 1: the give-back of a capped room ALWAYS carries the clear (whatever the cap argument is), so one save never trips SF_CAP_NEEDS_ROOM
    for(const arg of [undefined,null]){
      const ok=R.mfRoutingPlan(bk(s,id),back,'c',undefined,arg);
      assert.equal(ok[0].capPerNight,null,'the give-back carries capPerNight:null');
      const t=apply(s,id,ok);
      assert.equal(R.mfCurrentRouting(bk(t,id)).room,'guest');
      assert.equal(bk(t,id).folios.every(f=>f.capPerNight===undefined),true,'no cap is left on any folio');
    }
    // the desk command still refuses a give-back without the clear (the rule itself is unchanged)
    assert.equal(reason(()=>execute(s,'reception',{type:'SF_ROUTE_SET',id,folio:'B',routes:[],reason:'room back',key:'raw-b'})),'SF_CAP_NEEDS_ROOM');
  });
  test(T+'phone plan: a capped room moves to another payer in ONE save (X capped -> Y with a new cap; X capped -> guest), through the real handlers',()=>{
    let {s,id,co}=phone();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Konkan Foods Ltd (fictional)',gstin:'27AAACK1234F1Z5',city:'Latur',creditLimit:5000000});
    const co2='company:'+s.groupsX.companies.at(-1).id;
    s=apply(s,id,R.mfRoutingPlan(bk(s,id),{room:co,extras:'guest'},'a',undefined,200000));
    const folioOf=(b,ref)=>b.folios.find(f=>f.payer.ref===ref.slice(8));
    // X(capped) -> Y with a cap of Rs 1,500
    const plan=R.mfRoutingPlan(bk(s,id),{room:co2,extras:'guest'},'m',undefined,150000);
    const giveBack=plan.find(c=>c.type==='SF_ROUTE_SET'&&c.folio==='B');
    assert.equal(giveBack.capPerNight,null,'X give-back clears the old cap');
    assert.equal(plan.find(c=>c.type==='SF_FOLIO_OPEN').capPerNight,150000,'Y opens with its own cap');
    const t=apply(s,id,plan),b=bk(t,id);
    assert.equal(R.mfCurrentRouting(b).room,co2);
    assert.equal(folioOf(b,co2).capPerNight,150000);
    assert.equal(b.folios.filter(f=>f.capPerNight!==undefined).length,1,'only Y carries a cap');
    // the same save, Y typed no cap: X ends, Y has none
    const u=apply(s,id,R.mfRoutingPlan(bk(s,id),{room:co2,extras:'guest'},'m2'));
    assert.equal(bk(u,id).folios.every(f=>f.capPerNight===undefined),true);
    assert.equal(R.mfCurrentRouting(bk(u,id)).room,co2);
  });
  test(T+'sfCapPayloadIf: a bad cap in a field that is hidden blocks nothing (re-check R1: desktop Save and phone Save)',()=>{
    // shown: the error is real and blocks
    assert.equal(L.sfCapPayloadIf(true,undefined,'12.5').problem,X.SF_CAP_AMOUNT_TEXT);
    assert.notEqual(L.sfCapPayloadIf(true,undefined,'12.5').problem,'');
    // hidden (desktop: Room unticked on an uncapped company folio; phone: room payer switched to the guest): no error, nothing sent
    for(const bad of ['12.5','0','abc','-5','99999999999999999'])assert.deepEqual(L.sfCapPayloadIf(false,undefined,bad),{send:undefined,problem:''});
    assert.deepEqual(L.sfCapPayloadIf(false,200000,'12.5'),{send:undefined,problem:''},'also on a capped folio whose row is hidden');
    // shown behaves exactly like sfCapPayload
    for(const t of [undefined,'','2000','2,000','1500'])assert.deepEqual(L.sfCapPayloadIf(true,200000,t),L.sfCapPayload(200000,t));
    // the phone: switching the room payer to the guest with a bad cap typed for company Y leaves a plan that the user can save (no cap argument, so only the give-back / extras commands)
    let {s,id,co}=phone();
    const want={room:'guest',extras:co},cap=L.sfCapPayloadIf(false,undefined,'12.5');
    assert.equal(cap.problem,'');
    const plan=R.mfRoutingPlan(bk(s,id),want,'r1',undefined,cap.send);
    assert.equal(plan.length>0,true);assert.equal(plan.every(c=>!Object.prototype.hasOwnProperty.call(c,'capPerNight')),true);
    s=apply(s,id,plan);assert.equal(R.mfCurrentRouting(bk(s,id)).extras,co);
  });
  test(T+'sfCapToSend: a cap row that is not shown sends nothing, whatever was typed before (audit finding 2)',()=>{
    assert.equal(L.sfCapToSend(false,150000),undefined);assert.equal(L.sfCapToSend(false,null),undefined);
    assert.equal(L.sfCapToSend(true,150000),150000);assert.equal(L.sfCapToSend(true,null),null);assert.equal(L.sfCapToSend(true,undefined),undefined);
    // the row is hidden for an uncapped folio once Room is unticked, but still shown on a capped one (so the clear can go in the same save)
    const f={id:'B',payer:{kind:'company',ref:'x',name:'X'},routes:['room'],capPerNight:undefined};
    assert.equal(L.sfCapRowShown(f,['extras']),false);
    assert.equal(L.sfCapRowShown({...f,capPerNight:200000},['extras']),true);
  });

  // ── 7. the commands the screens send, through the real handlers ──
  test(T+'command round trip: set Rs 2,000, change to Rs 1,500, clear: each next night follows; posted nights are never re-cut; three NIGHT CAP audit lines',()=>{
    let {s,id}=stay(300000,undefined,3,{post:false});
    const day1=s.date;
    const send=(text,key)=>{const b=bk(s,id),f=b.folios.find(q=>q.id==='B'),p=L.sfCapPayload(f.capPerNight,text);assert.equal(p.problem,'');
      s=execute(s,'owner',L.sfRouteCommand(b,'B',f.routes,'Cap changed at the desk','fu-'+key,p.send));};
    send('2000','set');
    s=execute(s,'owner',{type:'NIGHT_POST'});                                   // night 1: a pair at 2,000 / 1,000
    send('1,500','change');
    s={...s,date:addDays(day1,1)};s=execute(s,'owner',{type:'NIGHT_POST'});     // night 2: cut at 1,500 / 1,500
    send('','clear');
    s={...s,date:addDays(day1,2)};s=execute(s,'owner',{type:'NIGHT_POST'});     // night 3: a plain line on B
    const b=bk(s,id);
    const night=d=>live(b,l=>l.date===d).map(l=>[l.amount,l.folio,!!l.nightRestOf]).sort();
    assert.deepEqual(night(day1),[[100000,'A',true],[200000,'B',false]]);
    assert.deepEqual(night(addDays(day1,1)),[[150000,'A',true],[150000,'B',false]]);
    assert.deepEqual(night(addDays(day1,2)),[[300000,'B',false]]);
    const caps=s.audit.filter(a=>a.action==='NIGHT CAP').map(a=>a.detail);
    assert.equal(caps.length,3);
    assert.match(caps[2],/none → .*2,000/);assert.match(caps[1],/2,000.* → .*1,500/);assert.match(caps[0],/1,500.* → none/);   // newest first
    assert.ok(caps.every(d=>/Cap changed at the desk/.test(d)&&/later nights only/.test(d)));
    // the same stay uncapped throughout has the same revenue and tax
    const ctrl=stay(300000,undefined,3);
    assert.deepEqual(sums(s,id),sums(ctrl.s,ctrl.id));
  });

  // ── 8. refusals ──
  test(T+'refusals reach the user with the exact texts: SF_CAP_AMOUNT, SF_CAP_NEEDS_ROOM on a guest folio, SF_CAP_NEEDS_ROOM on taking room off a capped folio',()=>{
    const {s,id}=stay(300000,200000,3,{post:false});
    // run() shows `${title}: ${error.message}`: the error carries the screen's text unchanged, with the typed reason
    let r=refusal(()=>execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'B',routes:['room'],reason:'Cap it',capPerNight:150050}));
    assert.deepEqual([r.reason,r.code,r.message],['SF_CAP_AMOUNT','VALIDATION',X.SF_CAP_AMOUNT_TEXT]);
    assert.equal(L.sfCapInput('1500.50').text,r.message,'the helper uses the command\'s own words');
    const g=stay(300000,null,3,{post:false});
    r=refusal(()=>execute(g.s,'owner',{type:'SF_FOLIO_OPEN',id:g.id,payer:{kind:'guest',name:'Aunt Pays'},routes:['room'],capPerNight:100000,reason:'Aunt pays the room'}));
    assert.deepEqual([r.reason,r.code,r.message],['SF_CAP_NEEDS_ROOM','VALIDATION',X.SF_CAP_NEEDS_ROOM_TEXT]);
    r=refusal(()=>execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'B',routes:[],reason:'No room now'}));
    assert.deepEqual([r.reason,r.code,r.message],['SF_CAP_NEEDS_ROOM','VALIDATION',X.SF_CAP_NEEDS_ROOM_TEXT]);
    // clearing it in the same save is accepted
    const t=execute(s,'owner',{type:'SF_ROUTE_SET',id,folio:'B',routes:[],reason:'No room now',capPerNight:null});
    assert.equal(bk(t,id).folios.find(f=>f.id==='B').capPerNight,undefined);
    // a role without billing is refused before anything (the screen is never reached)
    assert.equal(reason(()=>execute(s,'housekeeper',{type:'SF_ROUTE_SET',id,folio:'B',routes:['room'],reason:'Cap it',capPerNight:100000})),'FORBIDDEN');
  });
}
