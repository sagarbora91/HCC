// SF3 moveview · SFQ-5: the statement and the printed documents of a moved charge say "Moved to folio B" / "Moved from folio A" with the approver.
// Golden stay of SF-CONTRACT §5.7 / tests/sf-golden.fixture.json (Deccan Agro, 3 nights at ₹3,000, laundry ₹500, food ₹1,200; unsplit control ₹11,300.00).
// Fictional data. Money is integer paise; every figure is checked to the paisa.
import {readFileSync} from 'node:fs';
import {build} from 'esbuild';
await build({entryPoints:['tests/rpt-docs-entry.ts'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/sf3-moveview-docs.mjs',logLevel:'error'});
const D=await import('./.generated/sf3-moveview-docs.mjs'); // the document builders (folioDocument)
const FX=JSON.parse(readFileSync(new URL('./sf-golden.fixture.json',import.meta.url),'utf8'));
export async function register({test,M,assert}){
  const {seed,execute,totals}=M;
  const T='[SF3-MOVEVIEW] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  function golden(){
    let s=seed();
    s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:FX.company.name,gstin:FX.company.gstin,city:'Latur',creditLimit:FX.company.creditLimitPaise});
    const co=s.groupsX.companies.at(-1).id;
    const dep=addDays(s.date,FX.room.nights);
    const room=s.rooms.find(r=>r.type===FX.room.type&&r.rate===FX.room.ratePaise&&!r.blocked&&r.hk==='Ready'&&M.available(s,r.id,s.date,dep));
    assert.ok(room,'a free '+FX.room.type+' room at the fixture rate');
    s=execute(s,'owner',{type:'BOOK',guest:'Sf Golden Guest',room:room.id,arrival:s.date,departure:dep,people:1});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'company',ref:co},routes:['room'],reason:'Company pays the room'});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Laundry',amount:FX.postings.laundryPaise,gst:'laundry'});
    s=execute(s,'owner',{type:'CHARGE',id,label:'Room service food',amount:FX.postings.foodPaise,gst:'food'});
    return {s,id};
  }
  const descs=(s,id,folio)=>D.folioDocument(s,'owner',id+'#'+folio,'folio').tables[0].rows.map(r=>r.cells?.desc??r.desc);
  const moved=()=>{
    const g=golden(),lau=bk(g.s,g.id).lines.find(l=>l.label==='Laundry'&&!l.reversalOf);
    const s=execute(g.s,'owner',{type:'SF_LINE_MOVE',id:g.id,lineId:lau.id,toFolio:'B',reason:'Company pays the laundry'});
    return {...g,s,lau};
  };

  test(T+'golden: the laundry moves A → B: A ₹1,260.00, B ₹10,040.00, sum ₹11,300.00, the laundry keeps 18 % on B',()=>{
    const g=golden(),A0=totals(M.sfView(bk(g.s,g.id),'A')),B0=totals(M.sfView(bk(g.s,g.id),'B'));
    assert.deepEqual([A0.net,A0.tax,A0.total],[170000,15000,185000]);assert.deepEqual([B0.net,B0.tax,B0.total],[900000,45000,945000]);
    assert.equal(A0.total+B0.total,FX.stay.totalPaise);
    const {s,id,lau}=moved(),b=bk(s,id);
    const A=totals(M.sfView(b,'A')),B=totals(M.sfView(b,'B'));
    assert.deepEqual([A.net,A.tax,A.total],[120000,6000,126000]);
    assert.deepEqual([B.net,B.tax,B.total],[950000,54000,1004000]);
    assert.equal(A.total+B.total,FX.stay.totalPaise,'sum unchanged');
    const nw=b.lines.find(l=>l.movedFrom===lau.id);
    assert.deepEqual([nw.folio,nw.amount,nw.taxBps,M.lineTax(nw)],['B',50000,1800,9000]);
  });

  test(T+'the statement of A names the laundry and its reversal "Moved to folio B", the statement of B the new line "Moved from folio A", each with the approver',()=>{
    const {s,id,lau}=moved(),b=bk(s,id);
    const rev=b.lines.find(l=>l.reversalOf===lau.id),nw=b.lines.find(l=>l.movedFrom===lau.id);
    const n0=M.sfMoveNote(s,b,lau),n1=M.sfMoveNote(s,b,rev),n2=M.sfMoveNote(s,b,nw);
    assert.equal(n0.text,'Moved to folio B');assert.equal(n1.text,'Reversal of the move to folio B');assert.equal(n2.text,'Moved from folio A');
    assert.ok(n0.approver&&n1.approver&&n2.approver,'the approver is known on all three lines');
  });

  test(T+'the printed folio of A prints the words in the server\'s format: "Laundry (Moved to folio B · approved by Sagar)", the reversal "Moved to folio B · Laundry (Reversal of the move to folio B · approved by Sagar)"; B prints "Laundry (Moved from folio A · approved by Sagar)"',()=>{
    const {s,id}=moved();
    const a=descs(s,id,'A'),b=descs(s,id,'B');
    // the same literal strings are pinned on the server side (Sf3MoveViewTests / SplitFolioMoveViewSqlTests, folio print and invoice line)
    assert.ok(a.includes('Laundry (Moved to folio B · approved by Sagar)'),'A: '+JSON.stringify(a));
    assert.ok(a.includes('Moved to folio B · Laundry (Reversal of the move to folio B · approved by Sagar)'),'the reversal: '+JSON.stringify(a));
    assert.ok(!a.some(d=>/Moved from folio/.test(d)));
    assert.ok(a.includes('Room service food'),'an unmoved line prints as before');
    assert.ok(b.includes('Laundry (Moved from folio A · approved by Sagar)'),'B: '+JSON.stringify(b));
    assert.ok(!b.some(d=>/Moved to folio/.test(d)));
  });

  test(T+'an approver who is not a known user prints the words alone, never a raw user id (as the server does)',()=>{
    const {s,id,lau}=moved(),b=bk(s,id),rev=b.lines.find(l=>l.reversalOf===lau.id);
    rev.moveApprover='u-unknown-99';
    const n=M.sfMoveNote(s,b,lau);assert.equal(n.approver,'u-unknown-99');
    const a=descs(s,id,'A');
    assert.ok(a.includes('Laundry (Moved to folio B)'),'A: '+JSON.stringify(a));
    assert.ok(!a.some(d=>d.includes('u-unknown-99')),'no raw id');
  });

  test(T+'a stay that never moved a charge prints exactly today\'s text (no suffix anywhere)',()=>{
    const {s,id}=golden();
    for(const f of ['A','B'])assert.ok(!descs(s,id,f).some(d=>/Moved (to|from) folio/.test(d)),'folio '+f);
  });

  test(T+'a moved pair is no correction or void: the allowances / voids report has 0 rows for it, and a real discount in the same stay does appear (positive control)',()=>{
    const {s,id}=moved(),b=bk(s,id);
    assert.ok(b.lines.filter(l=>M.sfIsMoveLine(l)).length===2,'the reversal and the new line');
    const rep=M.runReport(s,'owner','rpt.money.allowances-voids',{},{all:true});
    assert.equal(rep.rows.length,0,'the pair is not listed: '+JSON.stringify(rep.rows));
    const s2=execute(s,'owner',{type:'DISCOUNT',id,amount:10000,reason:'Positive control'});
    const rep2=M.runReport(s2,'owner','rpt.money.allowances-voids',{},{all:true});
    assert.ok(rep2.rows.length>=1,'a real discount appears');
    assert.ok(!JSON.stringify(rep2.rows).includes('Moved to folio'),'and the moved pair still does not');
  });

  // D27-2 (APK v27, tablet): the folio dialog's preview (and the Android print of it) and the phone checkout preview drew `l.label` only, so a moved charge printed without the words.
  test(T+'D27-2 the folio preview and the phone checkout preview use the document builder\'s line description: A "Laundry (Moved to folio B · approved by Sagar)", B "(Moved from folio A · …)", the same strings as folioDocument',()=>{
    const {s,id}=moved(),whole=bk(s,id);
    const prev=(folio)=>M.sfView(whole,folio).lines.map(l=>D.folioLineDesc(s,whole,l,true));
    for(const f of ['A','B'])assert.deepEqual([...prev(f),'Total'],descs(s,id,f),'preview = document (plus its Total row), folio '+f);
    assert.ok(prev('A').includes('Laundry (Moved to folio B · approved by Sagar)'),JSON.stringify(prev('A')));
    assert.ok(prev('B').includes('Laundry (Moved from folio A · approved by Sagar)'),JSON.stringify(prev('B')));
    // a stay that never moved anything is unchanged
    const g=golden();assert.deepEqual(M.sfView(bk(g.s,g.id),'A').lines.map(l=>D.folioLineDesc(g.s,bk(g.s,g.id),l,true)),M.sfView(bk(g.s,g.id),'A').lines.map(l=>l.label));
    // the screens call the shared function (no second copy of the words)
    for(const f of ['src/features/folio/modals.tsx','src/mobile/money/Checkout.tsx']){
      const src=readFileSync(new URL('../'+f,import.meta.url),'utf8');
      assert.ok(/folioLineDesc\(s,b0,l,sfIsSplit\(b0\)\)/.test(src),f+' renders the line through folioLineDesc');
    }
    // the move dialog never says "on folio the chosen folio"
    const mv=readFileSync(new URL('../src/features/folio/SplitMove.tsx',import.meta.url),'utf8');
    assert.ok(!/on folio \{to\|\|/.test(mv)&&/on the folio you choose/.test(mv),'move sentence reads correctly before a folio is chosen');
  });
}
