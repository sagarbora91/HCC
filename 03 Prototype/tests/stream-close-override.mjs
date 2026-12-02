// SF2A-CLOSEBLOCK (owner answer QWQ-1, 2 Dec 2026): open POS checks, key cards of departed rooms not cancelled and a backup that is not OK block DAY_CLOSE,
// each with its own typed error code; an Owner or Manager closes past those three with a written reason (at least 10 characters), logged and on the Owner's
// digest; the override never passes any other blocker. Names prefixed [SF2A-CLOSEBLOCK]. Server twin: tests/Hcc.Closing.Tests CloseBlockerTests.
import {build} from 'esbuild';
import {readFileSync} from 'node:fs';
import {tillClear} from './_till.mjs';

const REASON='Backup runs at 02:00; closing now';
const code=c=>e=>e.code===c;
const says=(c,re)=>e=>e.code===c&&re.test(e.message);

export async function register({test,M,assert}){
  /** BASE with every older blocker resolved (arrivals checked in, expense decided, nights posted, cash counted, POS checks settled) but NOT closed. */
  function ready(){
    let x=M.seed();
    for(const b of x.bookings.filter(b=>b.status==='Confirmed')){x=M.execute(x,'owner',{type:'REGISTER',id:b.id});x=M.execute(x,'owner',{type:'CHECKIN',id:b.id});}
    x=M.execute(x,'owner',{type:'EXPENSE_APPROVE',id:'EXP-102',approve:true});x=M.execute(x,'owner',{type:'NIGHT_POST'});
    x=M.execute(x,'cashier',{type:'SHIFT_SUBMIT',counted:M.drawer(x)});return tillClear(M,x);
  }
  const ids=s=>M.closingPreflight(s).filter(p=>p.items.length).map(p=>p.id);
  const withKeys=s=>{s=structuredClone(s);const b=s.bookings.find(x=>x.status==='In house');b.status='Departed';b.departure=s.date;
    s.keysX={...(s.keysX||{}),cards:[{id:'K1',job:'J1',event:'issued',booking:b.id,room:b.room,from:s.date,to:s.date,by:'reception',at:s.clock,status:'active'}]};return [s,b];};
  const noBackup=s=>{s=structuredClone(s);s.sysHealthX={source:'server',parked:[]};return s;};
  const withPos=s=>{s=M.execute(s,'reception',{type:'POS_ORDER_OPEN',outlet:'room-service',room:'102'});const id=M.posSlice(s).orders.at(-1).id;
    s=M.execute(s,'reception',{type:'POS_ITEM_ADD',id,item:'m-tea'});return M.execute(s,'reception',{type:'POS_KOT_SEND',id});};
  const close=(s,u='manager',extra={})=>M.execute(s,u,{type:'DAY_CLOSE',...extra});
  const s0=ready();

  test('[SF2A-CLOSEBLOCK] Setup: the three blockers are genuinely clear in the ready day (no key card, a backup today, no open POS check) and it closes without an override',()=>{
    assert.deepEqual(ids(s0),[]);
    const s=close(s0);assert.ok(s.closedDates.includes(s0.date));
    assert.equal(s.closings[s0.date].overrides,undefined);
    assert.ok(!s.digestX.drafts.some(d=>/override/i.test(d.body)),'no override line on a normal close');});

  test('[SF2A-CLOSEBLOCK] Key cards not cancelled for a departed room block the close alone: CLOSE_KEYS_OPEN, plain message naming the room; cancelling the card clears it',()=>{
    const [s,b]=withKeys(s0);assert.deepEqual(ids(s),['keys']);
    assert.throws(()=>close(s),e=>e.code==='CLOSE_KEYS_OPEN'&&e.message.includes(`rooms ${b.room}`)&&/Room keys/.test(e.message)&&/Owner or Manager can close with a written reason/.test(e.message));
    s.keysX.cards[0].status='cancelled';assert.deepEqual(ids(s),[]);assert.ok(close(s).closedDates.includes(s.date));});

  test('[SF2A-CLOSEBLOCK] A backup that is not OK blocks the close alone: no record (server, not configured), a failed latest run, a good backup on an older date; a good one today clears it',()=>{
    const d=s0.date;
    for(const h of [{source:'server',parked:[]},{source:'server',parked:[],lastOkBackupAt:d+'T02:00',lastBackup:{kind:'Full',ok:false,at:d+'T03:30'}},{source:'server',parked:[],lastOkBackupAt:'2026-10-23T23:59'}]){
      const s=structuredClone(s0);s.sysHealthX=h;assert.deepEqual(ids(s),['backup']);
      assert.throws(()=>close(s),says('CLOSE_BACKUP_NOT_OK',/backup is not OK today/));}
    const ok=structuredClone(s0);ok.sysHealthX={source:'server',parked:[],lastOkBackupAt:d+'T02:00',lastBackup:{kind:'Full',ok:true,at:d+'T02:00'}};
    assert.deepEqual(ids(ok),[]);assert.ok(close(ok).closedDates.includes(d));
    // the demo's simulated backup history is the equivalent: nightly run after 02:00 is OK, before 02:00 it is not
    const early=structuredClone(s0);early.clock=d+'T01:00';assert.deepEqual(ids(early),['backup']);});

  test('[SF2A-CLOSEBLOCK] Open POS checks block the close alone with their own code CLOSE_POS_OPEN',()=>{
    const s=withPos(s0);assert.deepEqual(ids(s),['pos']);
    assert.throws(()=>close(s),says('CLOSE_POS_OPEN',/open restaurant \/ room-service check/));});

  test('[SF2A-CLOSEBLOCK] Override by a Manager passes all three at once, is logged (audit, closing record, exceptions) and shows on the Owner digest; WhatsApp carries a count only',()=>{
    let [s]=withKeys(withPos(s0));s=noBackup(s);assert.deepEqual(ids(s).sort(),['backup','keys','pos']);
    assert.throws(()=>close(s),code('CLOSE_POS_OPEN'));
    const r=close(s,'manager',{overrideReason:'  '+REASON+'  '}),rec=r.closings[s.date];
    assert.ok(r.closedDates.includes(s.date));
    assert.equal(rec.overrides.length,1);
    const o=rec.overrides[0];assert.deepEqual([o.by,o.at,o.reason,o.open],['manager',s.clock,REASON,['pos','keys','backup']]);
    assert.match(o.detail,/POS checks \(1\), key cards \(rooms .+\), backup not OK/);
    const a=r.audit.find(x=>x.action==='DAY CLOSE OVERRIDE');assert.ok(a);assert.ok(a.detail.includes(REASON)&&a.detail.includes('backup not OK'));
    assert.ok(rec.exceptions.some(e=>e.includes('Close override')&&e.includes(REASON)));
    assert.ok(r.audit.some(x=>x.action==='DAY CLOSE'&&x.detail.includes('override')));
    const email=r.digestX.drafts.find(d=>d.channel==='Email'&&d.date===s.date).body,wa=r.digestX.drafts.find(d=>d.channel==='WhatsApp'&&d.date===s.date).body;
    assert.match(email,/Day close overrides: 1\n  .+ at \d\d:\d\d · closed past POS checks \(1\), key cards \(rooms .+\), backup not OK · reason: Backup runs at 02:00; closing now/);
    assert.match(wa,/Day close overrides 1/);assert.ok(!wa.includes(REASON)&&!wa.includes('POS checks'),'counts only, no reason');
    assert.equal(M.dgsCard(r,s.date).closeOverrides.length,1);
    // the Owner may override as well
    assert.ok(close(s,'owner',{overrideReason:REASON}).closings[s.date].overrides);});

  test('[SF2A-CLOSEBLOCK] Reception, Cashier and others cannot override (FORBIDDEN, nothing changes); an override with nothing open closes normally and records none',()=>{
    const s=withPos(s0);const before=JSON.stringify(s);
    for(const u of ['reception','cashier','accountant','housekeeper'])assert.throws(()=>close(s,u,{overrideReason:REASON}),code('FORBIDDEN'),u);
    assert.equal(JSON.stringify(s),before);
    const clean=close(s0,'manager',{overrideReason:REASON});assert.equal(clean.closings[s0.date].overrides,undefined);
    assert.ok(!clean.audit.some(x=>x.action==='DAY CLOSE OVERRIDE'));});

  test('[SF2A-CLOSEBLOCK] A reason under 10 characters after trimming is refused (VALIDATION), also an empty one; 10 characters pass',()=>{
    const [s]=withKeys(s0);
    assert.throws(()=>close(withKeys(s0)[0],'manager',{overrideReason:null}),code('CLOSE_KEYS_OPEN')); // null = no override
    for(const r of ['',' ','too short','   123456789   '])assert.throws(()=>close(s,'manager',{overrideReason:r}),code('VALIDATION'),String(r));
    assert.ok(close(s,'manager',{overrideReason:'  1234567890 '}).closedDates.includes(s.date));
    assert.throws(()=>close(s,'manager',{overrideReason:'x'.repeat(301)}),says('VALIDATION',/300/));});

  test('[SF2A-CLOSEBLOCK] The override never passes an older blocker: arrivals, nights, approvals, expenses, an open shift',()=>{
    const [k]=withKeys(s0);const go=s=>close(s,'owner',{overrideReason:REASON});
    // pending arrivals (BASE: arrivals not checked in)
    const base=M.seed();assert.throws(()=>go(base),says('INVALID_TRANSITION',/pending arrivals/));
    // plus all three soft blockers open: the older blocker is still reported first
    const mixed=noBackup(withKeys(withPos(base))[0]);assert.throws(()=>go(mixed),says('INVALID_TRANSITION',/pending arrivals/));
    // an open cash shift
    const shift=structuredClone(k);shift.shiftOpen=true;assert.throws(()=>go(shift),says('INVALID_TRANSITION',/cash shift/));
    // a pending expense
    const exp=structuredClone(k);exp.expenses.push({...exp.expenses[0],id:'EXP-ZZ',status:'Pending'});assert.throws(()=>go(exp),says('INVALID_TRANSITION',/pending approvals and expenses/));
    // unposted night
    const night=structuredClone(k);const nb=night.bookings.find(x=>x.status==='In house');nb.lines=nb.lines.filter(l=>!(l.kind==='room'&&l.date===night.date));
    assert.throws(()=>go(night),says('INVALID_TRANSITION',/post room nights/i));
    // the three soft ones alone pass
    assert.ok(go(k).closedDates.includes(k.date));});

  test('[SF2A-CLOSEBLOCK] Night-audit lines: keys, backup and POS carry blocking=true with their detail; measurement lines still never block',()=>{
    const [k]=withKeys(noBackup(withPos(s0)));
    const line=(s,key)=>M.naChecklist(s).find(l=>l.key===key);
    for(const key of ['na.keys','na.backup','na.pos']){assert.equal(line(k,key).ok,false,key);assert.equal(line(k,key).blocking,true,key);}
    for(const l of M.naChecklist(k).filter(l=>l.group==='measurement'))assert.equal(l.blocking,false);
    assert.match(line(k,'na.backup').detail,/No backup recorded/);
    for(const key of ['na.keys','na.backup','na.pos'])assert.equal(line(s0,key).ok,true,key+' clear in the ready day');});

  // ── UI: night-audit panel + override form (desktop), phone Day closing (48 px, no new scroll), no hex colours ──
  await build({entryPoints:['tests/close-override-entry.tsx'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/close-override.mjs',
    external:['react','react-dom','lucide-react'],logLevel:'error',loader:{'.css':'empty'},define:{'process.env.HCC_BUILD':'"prototype"','process.env.NODE_ENV':'"production"'}});
  const F=await import('./.generated/close-override.mjs');
  const {renderToStaticMarkup}=await import('react-dom/server');
  const React=(await import('react')).default;const h=React.createElement;
  const ctx=(s,uid,mobile)=>({s,uid,user:s.users.find(u=>u.id===uid),m:F.metrics(s),page:'closing',go(){},modal:null,open(){},closeModal(){},booking(){},error:'',busy:false,run:async()=>true,toast(){},
    permission:p=>F.can(s,uid,p),act:()=>null,search:'',setSearch(){},filter:'All',setFilter(){},tab:'',setTab(){},arrivals:[],departures:[],pending:0,taskList:s.tasks,roomStatus:()=>'Vacant',
    switchUser(){},fault:'none',setFault(){},loadScenario:async()=>{},resetScenario(){},display:{isMobile:mobile,framed:false,mode:mobile?'mobile':'desktop',setMode(){}},setDirty(){},openSearch(){},
    openMenu(){},signOut(){},prefs:{prefs:{textScale:1},save(){},reset(){}}});
  const render=(el,s,uid,mobile=false)=>renderToStaticMarkup(h(F.HccContext.Provider,{value:ctx(s,uid,mobile)},h(F.FitNavContext.Provider,{value:{desktop:!mobile,page:'closing',tabKey:'',seq:1,setTabCrumb(){}}},el)));
  const text=t=>t.replace(/<!-- -->/g,'').replace(/<[^>]+>/g,'').replace(/&#x27;|&#39;/g,"'").replace(/&amp;/g,'&');
  const [sk]=withKeys(noBackup(withPos(s0)));

  test('[SF2A-CLOSEBLOCK] Desktop night-audit panel: the three lines show "Blocks the close"; Owner and Manager see "Override and close" with a reason box, Reception does not',()=>{
    const owner=render(h(F.NightAuditPanel),sk,'owner'),mgr=render(h(F.NightAuditPanel),sk,'manager'),rec=render(h(F.NightAuditPanel),sk,'reception');
    for(const html of [owner,mgr]){assert.ok(html.includes('>Override and close</button>'),'button');assert.ok(html.includes('<textarea'),'reason box');
      assert.equal((text(html).match(/Blocks the close · override/g)||[]).length,3,'three overridable lines labelled');}
    assert.ok(!rec.includes('>Override and close</button>')&&!rec.includes('<textarea'));assert.match(text(rec),/Only an Owner or a Manager can close past these checks/);
    assert.ok(!render(h(F.NightAuditPanel),s0,'owner').includes('f-close-override'),'nothing open: no override form');});

  test('[SF2A-CLOSEBLOCK] The override form is disabled until the reason has 10 characters and while an older blocker is open',()=>{
    const btn=html=>html.match(/<button[^>]*>Override and close<\/button>/)[0];
    assert.match(btn(render(h(F.CloseOverride),sk,'owner')),/disabled/);assert.match(text(render(h(F.CloseOverride),sk,'owner')),/at least 10 characters/);
    const hard=structuredClone(sk);hard.shiftOpen=true;const html=render(h(F.CloseOverride),hard,'owner');
    assert.match(btn(html),/disabled/);assert.match(text(html),/Resolve the other checks first/);});

  test('[SF2A-CLOSEBLOCK] Phone Day closing: night-audit cards say "Blocks the close", the override form is there for the Manager (phone class), not for Reception',()=>{
    const m=render(h(F.MaClosing),sk,'manager',true),r=render(h(F.MaClosing),sk,'reception',true);
    assert.ok(m.includes('f-close-override-m')&&m.includes('>Override and close</button>'));assert.ok(/Blocks the close · Owner or Manager can override/.test(text(m)));
    assert.ok(!r.includes('>Override and close</button>'));});

  test('[SF2A-CLOSEBLOCK] CSS: 48 px targets on the phone form, full-width reason box, token colours only (no hex), wraps (no sideways scroll)',()=>{
    const css=readFileSync('src/styles/v22-fixes.css','utf8'),block=css.slice(css.indexOf('/* SF2A-CLOSEBLOCK */'),css.indexOf('/* /SF2A-CLOSEBLOCK */'));
    assert.ok(block.length>200);assert.ok(!/#[0-9a-fA-F]{3,8}\b/.test(block),'no hex colour');
    assert.match(block,/\.f-close-override-m \.btn\{[^}]*min-height:48px/);assert.match(block,/\.f-close-override-m \.f-override-reason textarea\{[^}]*min-height:48px/);
    assert.match(block,/\.f-override-reason textarea\{[^}]*width:100%;box-sizing:border-box/);assert.match(block,/\.f-close-override\{[^}]*max-width:100%/);
    assert.match(block,/\.f-close-override-m \.f-checks>li\{flex-wrap:wrap\}/);});
}
