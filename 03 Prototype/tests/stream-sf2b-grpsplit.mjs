// SF2B-GRPSPLIT · a group member may be split (owner 2 Dec 2026, SFQ-10; DEC-303 / DEC-304). Prototype twin of the server tests (SplitFolioRules,
// GroupLedger, GroupCommands, company credit). The prototype has no master ledger or routing: a `billTo: 'company'` block bills folio A of its member to the
// block company; other folios are paid by their own payer. Fictional data. GSTINs: 27AAPFU0939F1ZV (Deccan Agro) and 27AABCM4521K1ZI (Marathwada Steels).
import {build} from 'esbuild';
import {readFileSync} from 'node:fs';
export async function register({test,M,assert}){
  await build({entryPoints:['src/mobile/frontdesk/routing.ts'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/sf2b-grpsplit-routing.mjs',logLevel:'error'});
  const R=await import('./.generated/sf2b-grpsplit-routing.mjs?'+Date.now());
  const {seed,execute,totals}=M;
  const T='[SF2B-GRPSPLIT] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  const reason=fn=>{try{fn();}catch(e){return e.details?.reason??e.code;}return 'none';};
  const msg=fn=>{try{fn();}catch(e){return e.message;}return '';};
  const run=(s,uid,id,p={})=>M.runReport(s,uid,id,p,{all:true});
  /** One in-house member (Classic, 3 nights) of a block billed to company X; Y is a second company; nothing posted, nothing split. */
  function member(limX=50000000,limY=50000000){
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro Ltd (fictional)',gstin:'27AAPFU0939F1ZV',city:'Latur',creditLimit:limX});
    const x=s.groupsX.companies.at(-1).id;
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Marathwada Steels Ltd (fictional)',gstin:'27AABCM4521K1ZI',city:'Latur',creditLimit:limY});
    const y=s.groupsX.companies.at(-1).id;
    const a=s.date,ty=s.rooms.find(r=>r.id==='105').type;
    s=execute(s,'owner',{type:'GRP_BLOCK_CREATE',name:'Deccan annual meet (fictional)',billTo:'company',company:x,arrival:a,departure:addDays(a,3),cutoff:a,allot:{[ty]:1}});
    const blk=M.grpSlice(s).blocks.at(-1).id;
    s=execute(s,'owner',{type:'GRP_ROOMING',block:blk,rows:[{guest:'Member Guest (fictional)',type:ty,room:'105',people:1}]});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    return {s,id,x,y,blk};
  }
  const openCo=(s,id,co,routes,uid='owner')=>execute(s,uid,{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes,reason:'Company pays'});

  test(T+'a group member may open a split folio: a company other than the block company, an Udhaar-free guest folio; the block company is refused SF_GROUP_SAME_COMPANY',()=>{
    const {s,id,x,y}=member();
    assert.equal(M.sfBlockCompanyOf(s,bk(s,id)),x,'the block bills its member to X');
    const t=openCo(s,id,y,['extras']);
    assert.deepEqual(bk(t,id).folios.map(f=>[f.id,f.payer.kind,f.payer.ref??'-',f.routes.join('+')]),[['A','guest','-','room'],['B','company',y,'extras']]);
    const g=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'guest',name:'Another Guest (fictional)'},routes:['extras'],reason:'Pays extras'});
    assert.equal(bk(g,id).folios.length,2);
    assert.equal(reason(()=>openCo(s,id,x,['extras'])),'SF_GROUP_SAME_COMPANY');
    assert.equal(reason(()=>openCo(t,id,x,[])),'SF_GROUP_SAME_COMPANY','also after a different company already holds a folio');
    assert.match(msg(()=>openCo(s,id,x,[])),/Deccan Agro Ltd \(fictional\) is already billed for this stay through the group master\. A member's company folio is for a different company\./);
    assert.equal(reason(()=>execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'group',ref:'GB-9'},routes:[]})),'SF_PAYER_KIND','the organiser is never a folio payer');
    assert.ok(!M.SF_REASONS.includes('SF_GROUP_MEMBER')&&M.SF_REASONS.includes('SF_GROUP_SAME_COMPANY'));
    // a stay that is NOT a group member may still open a folio for company X
    let n=seed();
    n=execute(n,'owner',{type:'GRP_COMPANY_SAVE',name:'Deccan Agro Ltd (fictional)',gstin:'27AAPFU0939F1ZV',city:'Latur',creditLimit:1000000});
    const cx=n.groupsX.companies.at(-1).id;
    n=execute(n,'owner',{type:'BOOK',guest:'Walk In (fictional)',room:'105',arrival:n.date,departure:addDays(n.date,2),people:1});
    const nid=n.bookings.at(-1).id;n=execute(n,'owner',{type:'REGISTER',id:nid});n=execute(n,'owner',{type:'CHECKIN',id:nid});
    assert.equal(bk(openCo(n,nid,cx,['room']),nid).folios.length,2);
  });

  test(T+'golden: room to the block company (folio A), laundry to a second company (folio B): stay total and tax equal the unsplit member, nothing counted twice',()=>{
    const un=member();
    let u=execute(un.s,'owner',{type:'POST_NIGHTS',id:un.id});
    u=execute(u,'owner',{type:'CHARGE',id:un.id,label:'Laundry',amount:50000,gst:'laundry'});
    const ut=totals(bk(u,un.id));
    let {s,id,x,y}=member();
    s=openCo(s,id,y,['extras']);
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});
    const b=bk(s,id),ta=totals(M.sfView(b,'A')),tb=totals(M.sfView(b,'B')),t=totals(b);
    assert.equal(t.net,ut.net);assert.equal(t.tax,ut.tax);assert.equal(t.total,ut.total,'split equals unsplit member');
    assert.equal(ta.total+tb.total,t.total,'stay total = sum of the folios');
    assert.equal(tb.net,50000);assert.equal(tb.tax,Math.round(50000*0.18),'the laundry (and its 18 % GST) is on the company folio');
    assert.ok(M.sfView(b,'A').lines.every(l=>l.kind==='room'),'folio A holds only the nights');
    // exposure: X (the block company) counts folio A only, Y counts folio B only; together they are the whole stay, never more
    const ex=M.sfStayExposureFor(s,b,x),ey=M.sfStayExposureFor(s,b,y);
    assert.equal(ex,M.sfFolioExposure(s,b,'A'));assert.equal(ey,M.sfFolioExposure(s,b,'B'));
    assert.equal(ey,tb.total,'Y: the laundry with its GST, nothing paid');
    assert.equal(ex+ey,M.grpBookingExposure(s,b),'no double count: A + B = the whole stay');
    assert.equal(ex,M.grpBookingExposure(s,b)-tb.total);
    // a guest-only split (folio B paid by another guest): X still counts folio A and NOT the guest's folio
    let g=member();g.s=execute(g.s,'owner',{type:'SF_FOLIO_OPEN',id:g.id,payer:{kind:'guest',name:'Paying Guest (fictional)'},routes:['extras'],reason:'Pays extras'});
    g.s=execute(g.s,'owner',{type:'CHARGE',id:g.id,label:'Laundry',amount:50000,gst:'laundry'});
    const gb=bk(g.s,g.id);
    assert.equal(M.sfStayExposureFor(g.s,gb,g.x),M.sfFolioExposure(g.s,gb,'A'));
    assert.ok(M.sfStayExposureFor(g.s,gb,g.x)<M.grpBookingExposure(g.s,gb),'the guest\'s folio is not the company\'s');
  });

  test(T+'check-out: folio A goes to the block company on company credit, folio B to its own company; one invoice per folio; receivable and reports count each once',()=>{
    let {s,id,x,y}=member();
    s=openCo(s,id,y,['extras']);
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry'});
    const b0=bk(s,id),balA=totals(M.sfView(b0,'A')).balance,balB=totals(M.sfView(b0,'B')).balance;
    assert.ok(balA>0&&balB>0);
    // company credit on folio A is for the block company; with two credit folios the request must name its folio
    assert.equal(reason(()=>execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id})),'SF_COMPANY_FOLIO');
    for(const f of ['A','B']){s=execute(s,'reception',{type:'COMPANY_CREDIT_REQUEST',id,folio:f});s=execute(s,'owner',{type:'APPROVAL',id:s.approvals.at(-1).id,approve:true});}
    s=execute(s,'owner',{type:'CHECKOUT',id});
    const b=bk(s,id);
    assert.equal(b.status,'Departed');
    const cc=b.receipts.filter(r=>r.kind==='company-credit');
    assert.deepEqual(cc.map(r=>[r.folio,r.amount]),[['A',balA],['B',balB]]);
    assert.match(cc[0].reference,/Deccan Agro Ltd/);assert.match(cc[1].reference,/Marathwada Steels Ltd/);
    assert.ok(b.folios.every(f=>f.invoiceNo),'one invoice per folio with a line');
    assert.equal(new Set(b.folios.map(f=>f.invoiceNo)).size,2);
    const c=gx=>M.grpReceivable(s,s.groupsX.companies.find(k=>k.id===gx));
    const ox=s.groupsX.companies.find(k=>k.id===x).openingOutstanding,oy=s.groupsX.companies.find(k=>k.id===y).openingOutstanding;
    assert.equal(c(x),ox+balA,'X is owed folio A once');assert.equal(c(y),oy+balB,'Y is owed folio B once');
    // reports: company-business gives X the nights (folio A) and Y the laundry (folio B), nothing twice
    const rep=run(s,'owner','rpt.guests.company-business',{from:b.arrival,to:s.date}); // a report cannot run past the business date: the nights dated up to today
    const rowOf=cid=>rep.rows.find(r=>r.id===cid||r.cells?.company===s.groupsX.companies.find(k=>k.id===cid).name);
    const cell=(r,k)=>r?.cells?r.cells[k]:r?.[k];
    assert.equal(cell(rowOf(x),'tariff'),M.sfView(b,'A').lines.filter(l=>l.date<=s.date).reduce((a,l)=>a+l.amount,0));
    assert.equal(cell(rowOf(y),'other'),50000);
    // the company-credit statement of X lists folio A's credit only, Y's lists folio B's only
    const stmt=cid=>run(s,'owner','rpt.money.company-credit',{company:cid}).sections.find(k=>k.key==='statement').rows.filter(r=>r.kind==='row');
    const credits=rows=>rows.map(r=>(r.cells??r).credit).filter(v=>v>0);
    const stX=stmt(x),stY=stmt(y);
    assert.deepEqual(credits(stX),[balA]);assert.deepEqual(credits(stY),[balB]);
  });

  test(T+'a charge may move between folio A and a company folio of a member (no routed line in the prototype); the stay total does not change',()=>{
    let {s,id,y}=member();
    s=openCo(s,id,y,['extras']);
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:50000,gst:'laundry',folio:'A'});
    const before=totals(bk(s,id)).total;
    const lid=bk(s,id).lines.find(l=>l.label==='Laundry').id;
    s=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:lid,toFolio:'B',reason:'Company pays the laundry'});
    assert.equal(totals(bk(s,id)).total,before);
    assert.equal(totals(M.sfView(bk(s,id),'B')).net,50000);
  });

  test(T+'phone: the Who-pays editor opens for a group member (a note, no longer a refusal) and its plan opens the other company\'s folio',()=>{
    let {s,id,y}=member();
    const c=readFileSync('src/mobile/frontdesk/BillRouting.tsx','utf8');
    assert.ok(R.mfIsGroupMember(s,bk(s,id)),'the stay is a block member');
    assert.ok(!/if\(mfIsGroupMember\(s,b\)\)return/.test(c),'the editor is no longer replaced by the group message');
    assert.ok(/mfIsGroupMember\(s,b\)&&<div className="info-note"/.test(c)&&/mfRoutingPlan/.test(c));
    for(const cmd of R.mfRoutingPlan(bk(s,id),{room:'guest',extras:'company:'+y},'k1'))s=execute(s,'reception',cmd);
    assert.equal(bk(s,id).folios.find(f=>f.id==='B')?.payer.ref,y);
  });
}
