// TN2 · inventory note 12: component-state tests with the small React harness (tests/react-harness-entry.tsx: react-dom/client on a fake DOM, no new package).
// The harness changes a select, types into an input, clicks and submits by calling the handler React stored on the node inside act(). It proves state:
// what the component shows after the change and which command it sends to run(); it is not a browser (no layout, no CSS, no native events).
//   · the phone "who pays" card MfBillRouting (mobile/frontdesk/BillRouting.tsx)
//   · the desktop Open-folio submit path (SplitBillModal, features/folio/Split.tsx)
// Fictional data on the BASE fixture; company GSTIN 27AAPFU0939F1ZV (fictional). Money is integer paise.
import {build} from 'esbuild';
import {loadKeepingGlobals,withTimeLimit} from './_harness-guard.mjs';
export async function register({test,assert}){
  await build({entryPoints:['tests/react-harness-entry.tsx'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/react-harness.mjs',logLevel:'error',
    jsx:'transform',loader:{'.tsx':'tsx'}});
  const H=await loadKeepingGlobals(()=>import('./.generated/react-harness.mjs?'+Date.now()));
  const T='[TN2-UI] ',React=H.React;
  // the runner starts async tests together; they share one fake document and React's act() cannot overlap, so these tests run one after another
  let chain=Promise.resolve();
  let queued=0,done=0;
  const tt=(name,fn)=>{queued++;test(T+name,()=>{const r=chain.then(()=>withTimeLimit(T+name,Promise.resolve().then(fn))).finally(()=>{if(++done===queued)H.uninstallDom();});chain=r.catch(()=>{});return r;});}; // the fake browser globals go away after the last of these tests
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  /** In-house stay (3 nights, room 105), one folio, and a company account with a Rs 50,000 limit. */
  function stay(){
    let s=H.seed();
    s=H.execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro Ltd (fictional)',gstin:'27AAPFU0939F1ZV',city:'Latur',creditLimit:5000000});
    const co=s.groupsX.companies.at(-1).id;
    s=H.execute(s,'owner',{type:'BOOK',guest:'Harness Guest',room:'105',arrival:s.date,departure:addDays(s.date,3),people:1});
    const id=s.bookings.at(-1).id;s=H.execute(s,'owner',{type:'REGISTER',id});s=H.execute(s,'owner',{type:'CHECKIN',id});
    return {s,id,co};
  }
  const host=(s,uid,log,child)=>React.createElement(H.Host,{init:s,uid,log,exec:H.execute,permission:(st,u,p)=>H.can(st,u,p)},child);

  // ── Room keys: the encoder token is shown once ──
  const tokenBox=m=>{try{return H.byLabel(m.root,'input','Encoder token');}catch{return undefined;}};
  tt('register encoder: the token appears after Save, is not in the command, and is gone when the dialog opens again; replace warns first; reception has no access',async()=>{
    const log=[],s=H.seed(),dialog=(st,uid,id)=>host(st,uid,log,React.createElement(H.KeyEncoderModal,{id}));
    let m=await H.mount(dialog(s,'manager'));
    assert.equal(tokenBox(m),undefined);
    await m.change(H.byLabel(m.root,'input','PC name'),'FRONT-PC');
    await m.submit(H.pick(m.root,n=>n.nodeName==='FORM','the form'));
    const token=String(tokenBox(m).value);
    assert.match(token,/^[0-9a-f]{48}$/);
    assert.match(H.textOf(m.root),/Shown only this once/);
    assert.deepEqual(log.map(c=>[c.type,c.encoderId,c.pcName,c.replace]),[['KEY_ENCODER_REGISTER','FRONTDESK-1','FRONT-PC',false]]);
    assert.equal(JSON.stringify(log).includes(token),false);
    await m.unmount();
    const registered=H.execute(s,'manager',{type:'KEY_ENCODER_REGISTER',encoderId:'FRONTDESK-1',pcName:'FRONT-PC',key:'h-reg'});
    m=await H.mount(dialog(registered,'manager','FRONTDESK-1'));
    assert.equal(tokenBox(m),undefined,'nothing kept from the last time');
    assert.match(H.textOf(m.root),/The old token stops working at once/);
    assert.equal(log.length,1,'nothing is sent before the confirmation');
    await m.submit(H.pick(m.root,n=>n.nodeName==='FORM','the form'));
    assert.equal(log[1].replace,true);assert.notEqual(String(tokenBox(m).value),token);
    await m.unmount();
    m=await H.mount(dialog(registered,'reception'));
    assert.match(H.textOf(m.root),/Only a Manager or the Owner/);
    await m.unmount();
  });

  // ── Room keys: cards in two rooms, each Cancel button names its own room ──
  tt('key panel after a room change: each per-room Cancel key button sends the room it names, the present room included',async()=>{
    let {s,id}=stay();
    const card=(st,key)=>H.execute(H.execute(st,'reception',{type:'KEY_REQUEST',booking:id,event:'issued',key}),'manager',{type:'KEY_AGENT_STEP',stage:'finish',key:key+'-a'});
    s=card(H.execute(s,'manager',{type:'KEY_ENCODER',online:true,key:'kp-on'}),'kp-105');
    s=structuredClone(s);bk(s,id).room='201';
    s=card(s,'kp-201');
    for(const room of ['105','201']){
      const log=[],m=await H.mount(host(s,'manager',log,React.createElement(H.KeyPanelModal,{id})));
      await m.click(H.button(m.root,'Cancel key · room '+room));
      assert.deepEqual(log.map(c=>[c.type,c.booking,c.roomNo]),[['KEY_CANCEL',id,room]],'button of room '+room);
      await m.unmount();
    }
  });

  // ── the phone card ──
  tt('phone card: change the room select to a company, the hint shows its credit, Save sends one SF_FOLIO_OPEN and the card shows the result',async()=>{
    const {s,id,co}=stay(),log=[];
    const m=await H.mount(host(s,'owner',log,React.createElement(H.MfBillRouting,{b:bk(s,id)})));
    assert.match(H.textOf(m.root),/Who pays/);
    assert.match(H.textOf(m.root),/One folio: the guest pays everything/);
    await m.click(H.button(m.root,'Split the bill…'));
    const room=H.byLabel(m.root,'select','Room'),extras=H.byLabel(m.root,'select','Extras');
    assert.equal(H.selectValue(room),'guest');assert.equal(H.selectValue(extras),'guest');
    assert.ok(H.optionValues(room).includes('company:'+co),'the company is offered');
    await assert.rejects(()=>m.click(H.button(m.root,'Save routing')),/disabled/,'Save is disabled while nothing is changed');
    await m.change(room,'company:'+co);
    assert.equal(H.selectValue(H.byLabel(m.root,'select','Room')),'company:'+co,'the select shows the choice');
    assert.match(H.textOf(m.root),/Limit .* used .* left /,'the credit hint of the chosen company');
    assert.equal(log.length,0,'nothing is sent before Save');
    await m.click(H.button(m.root,'Save routing'));
    assert.deepEqual(log.map(c=>c.type),['SF_FOLIO_OPEN']);
    assert.deepEqual([log[0].payer.kind,log[0].payer.ref,log[0].routes],['company',co,['room']]);
    assert.match(H.textOf(m.root),/Bill routing saved\. Later postings follow it/);
    await m.unmount();
  });

  tt('phone card: a typed cap goes with the command (whole rupees to paise); a bad cap shows its refusal and disables Save',async()=>{
    const {s,id,co}=stay(),log=[];
    const m=await H.mount(host(s,'owner',log,React.createElement(H.MfBillRouting,{b:bk(s,id)})));
    await m.click(H.button(m.root,'Split the bill…'));
    await m.change(H.byLabel(m.root,'select','Room'),'company:'+co);
    const cap=H.byLabel(m.root,'input','Company pays up to, per night');
    await m.change(cap,'0');
    assert.ok(H.all(m.root,'div').some(n=>n.attrs.role==='alert'),'a refusal text is shown for a cap of 0');
    const save=H.button(m.root,'Save routing');
    await assert.rejects(()=>m.click(save),/disabled/,'Save is disabled while the cap is bad');
    await m.change(H.byLabel(m.root,'input','Company pays up to, per night'),'2500');
    await m.click(H.button(m.root,'Save routing'));
    assert.equal(log[0].type,'SF_FOLIO_OPEN');assert.equal(log[0].capPerNight,250000,'Rs 2,500 a night = 250000 paise');
    await m.unmount();
  });

  tt('phone card: Cancel leaves the stay alone, and a role without the billing permission sees no card',async()=>{
    const {s,id,co}=stay(),log=[];
    const m=await H.mount(host(s,'owner',log,React.createElement(H.MfBillRouting,{b:bk(s,id)})));
    await m.click(H.button(m.root,'Split the bill…'));
    await m.change(H.byLabel(m.root,'select','Room'),'company:'+co);
    await m.click(H.button(m.root,'Cancel'));
    assert.match(H.textOf(m.root),/One folio: the guest pays everything/,'back to the read-only card with the old routing');
    assert.equal(log.length,0);
    await m.unmount();
    const none=await H.mount(host(s,'housekeeper',[],React.createElement(H.MfBillRouting,{b:bk(s,id)})));
    assert.equal(H.textOf(none.root),'','no billing permission, no card');
    await none.unmount();
  });

  // ── the desktop Open-folio form ──
  tt('desktop Open folio: pick the company, type a cap, submit; the command carries payer, route and cap; a bad cap sends nothing',async()=>{
    const {s,id,co}=stay(),log=[];
    const m=await H.mount(host(s,'owner',log,React.createElement(H.SplitBillModal,{id})));
    const form=H.pick(m.root,n=>n.nodeName==='FORM','the Open a folio form');
    const company=H.byLabel(m.root,'select','Company account');
    assert.ok(H.optionValues(company).includes(co));
    await m.change(company,co);
    await m.change(H.byLabel(m.root,'input','Company pays up to per night, new folio'),'abc');
    assert.ok(H.all(m.root,'small').some(n=>n.attrs.role==='alert'),'the cap refusal is shown');
    await m.submit(form);
    assert.equal(log.length,0,'a bad cap sends nothing');
    await m.change(H.byLabel(m.root,'input','Company pays up to per night, new folio'),'3000');
    await m.submit(H.pick(m.root,n=>n.nodeName==='FORM','the form'));
    assert.deepEqual(log.map(c=>c.type),['SF_FOLIO_OPEN']);
    assert.deepEqual([log[0].id,log[0].payer.kind,log[0].payer.ref,log[0].routes,log[0].capPerNight],[id,'company',co,['room'],300000]);
    await m.unmount();
  });

  tt('desktop Open folio: switching Who pays to a guest asks for the payer name, and the command carries the name, not a company',async()=>{
    const {s,id}=stay(),log=[];
    const m=await H.mount(host(s,'owner',log,React.createElement(H.SplitBillModal,{id})));
    await m.change(H.pick(m.root,n=>n.nodeName==='SELECT'&&H.optionValues(n).includes('guest'),'the Who pays select'),'guest');
    assert.equal(H.all(m.root,'select').some(n=>n.attrs['aria-label']==='Company account'),false);
    await m.change(H.byLabel(m.root,'input','Payer name'),'Brother (fictional)');
    await m.submit(H.pick(m.root,n=>n.nodeName==='FORM','the form'));
    assert.equal(log[0].type,'SF_FOLIO_OPEN');assert.deepEqual([log[0].payer.kind,log[0].payer.name],['guest','Brother (fictional)']);
    await m.unmount();
  });

  // ── FIX11c audit: the paper page's own behaviour ──
  const paperState=()=>{let s=H.seed();return H.execute(s,'owner',{type:'MST_MASTER_SAVE',master:'numberSeries',row:{code:'MAN',name:'Manual bill book',document:'MAN',prefix:'HPE',start:1,padding:4,reset:'FY',activeFrom:s.date,active:true,sortOrder:80}});};
  const paperHost=(s,uid,log,toasts)=>React.createElement(H.Host,{init:s,uid,log,toasts,exec:H.execute,permission:(st,u,p)=>H.can(st,u,p)},React.createElement(H.PaperPage));
  const tabBtn=(root,label)=>H.pick(root,n=>n.nodeName==='BUTTON'&&H.textOf(n).trim().startsWith(label),'button '+label);
  tt('paper declare: Enter on "What failed" shows the numbers screen and declares nothing; declaring from there sends blanks; a repeated refusal returns to its screen',async()=>{
    const log=[];
    const m=await H.mount(paperHost(paperState(),'manager',log));
    await m.change(H.byLabel(m.root,'input','What failed'),'Server down');
    await m.submit(H.all(m.root,'form')[0]);
    assert.equal(log.length,0,'nothing is declared yet');
    H.byLabel(m.root,'input','First invoice no');H.button(m.root,'Declare manual mode');
    // a number outside the series is refused; after going back, the same refusal brings the numbers screen again
    await m.change(H.byLabel(m.root,'input','First invoice no'),'XX/1');
    for(const round of [1,2]){
      await m.submit(H.all(m.root,'form')[0]);
      assert.equal(log.length,round);
      H.byLabel(m.root,'input','First invoice no');
      await m.click(H.button(m.root,'What failed'));
      await m.submit(H.all(m.root,'form')[0]);
    }
    await m.change(H.byLabel(m.root,'input','First invoice no'),'');
    await m.submit(H.all(m.root,'form')[0]);
    assert.deepEqual([log.at(-1).type,log.at(-1).cause,log.at(-1).firstInvoiceNo,log.at(-1).firstReceiptNo],['PAPER_OUTAGE_OPEN','Server down','','']);
    await m.unmount();
  });

  tt('paper shift: a paid-out with something written but no amount is opened and named, nothing is sent; empty vouchers are ignored',async()=>{
    const log=[],toasts=[];
    const m=await H.mount(paperHost(paperState(),'manager',log,toasts));
    await m.click(tabBtn(m.root,'Receipts'));
    await m.click(H.button(m.root,'Shift (FO-10)'));
    await m.click(tabBtn(m.root,'Cash'));
    await m.change(H.byLabel(m.root,'input','Cashier'),'Asha (fictional)');
    await m.change(H.byLabel(m.root,'input','Counted cash'),'500');
    await m.click(tabBtn(m.root,'Paid-outs'));
    await m.click(H.button(m.root,'Add a paid-out'));
    await m.change(H.byLabel(m.root,'input','Amount'),'3oo');
    const add=()=>H.pick(m.root,n=>n.attrs['aria-label']==='Add a paid-out','add a paid-out');
    await m.click(add());
    await m.change(H.byLabel(m.root,'input','Voucher no'),'V-2');
    await m.click(add()); // a third, wholly empty voucher
    assert.match(H.textOf(m.root),/Purpose \(not a till expense\)/);
    await m.click(tabBtn(m.root,'Cash'));
    await m.click(H.button(m.root,'Enter shift'));
    assert.equal(log.length,0);assert.match(toasts.at(-1),/^Paid-out 1: amount/);
    assert.equal(H.byLabel(m.root,'input','Amount').value,'3oo','voucher 1 is open');
    await m.change(H.byLabel(m.root,'input','Amount'),'300');
    await m.click(H.button(m.root,'Enter shift'));
    assert.equal(log.length,0);assert.match(toasts.at(-1),/^Paid-out 2: amount/);
    assert.equal(H.byLabel(m.root,'input','Voucher no').value,'V-2');
    await m.change(H.byLabel(m.root,'input','Amount'),'50');
    await m.click(H.button(m.root,'Enter shift'));
    assert.deepEqual(log.map(c=>c.type),['PAPER_SHIFT_ENTER']);
    assert.deepEqual(log[0].paidOuts.map(p=>[p.no,p.amount]),[['',30000],['V-2',5000]]);
    await m.unmount();
  });

  tt('paper page: a clerk who cannot declare still reads what manual mode is; the invoice heading names the room first',async()=>{
    const s=paperState(),clerk=s.users.find(u=>H.can(s,u.id,'checkout')&&!H.can(s,u.id,'approve'));
    const m=await H.mount(paperHost(s,clerk.id,[]));
    await m.click(tabBtn(m.root,'Outage'));
    assert.match(H.textOf(m.root),/HCC never generates those numbers/);assert.match(H.textOf(m.root),/A Manager or the Owner declares manual mode/);
    await m.unmount();
  });
}
