// File name: sorts near the end of the list like the other sync-zz-* files (shard 1 of npm test is near the heap limit).
// FIX10 (24 Dec 2026): Part A screens and wording (APK v32 D32-2 … D32-8). Names prefixed [FIX10]. Source checks: the sizes themselves are measured in the browser (report).
import {readFile} from 'node:fs/promises';
import {build} from 'esbuild';
export async function register({test,M,assert}){
  const read=async p=>(await readFile(p,'utf8')).replace(/\r\n/g,'\n');
  const css=await read('src/styles/y-scrfix.css'),hub=await read('src/styles/rpt-hub.css'),pm=await read('src/features/maintenance/PmCalendar.tsx');
  test('[FIX10] D32-2 phone sheet tabs are 48 px',()=>{assert.match(css,/\.modal\.m-sheet \.tabs button,\.m-shell \.tabs button\{min-height:48px/);});
  test('[FIX10] D32-3 PM calendar occurrences and month arrows are 48 px',()=>{
    assert.match(pm,/minHeight:phone\?48:0/);assert.equal((pm.match(/pmc-arrow/g)||[]).length,2);assert.match(css,/\.pmc-arrow\{min-width:48px;min-height:48px/);});
  test('[FIX10] D32-4 wake-up banner buttons are 48 px',()=>{assert.match(css,/\.dk-alerts \.dk-act \.btn[^{]*\{min-width:48px;min-height:48px/);});
  test('[FIX10] D32-6 the toast dismiss button is 48 px on touch and narrow screens',()=>{assert.match(css,/\.toast button\{min-width:48px;min-height:48px/);});
  test('[FIX10] D32-7 the favourite stars are 48 px wide',()=>{assert.match(hub,/\.rpt-fav\{[^}]*min-width:48px;min-height:48px/);});
  test('[FIX10] paper form: room for the focus ring under the label',()=>{assert.match(css,/\.paper-f\{gap:8px\}/);});
  test('[FIX10] D32-8 the paper rounding basis describes the slab rule the code enforces, the same words on both sides',async()=>{
    const app=(await read('src/domain/reports/tax/paper-reports.ts')),srv=(await read('../08 Production/src/Hcc.Reporting/Reports/Tax/PaperReports.cs'));
    const words='differs from HCC\'s by more than 5 paise needs a written reason and is confirmed by the Owner only.';
    assert.ok(app.replace(/\\'/g,"'").includes(words));assert.ok(srv.includes(words));
    assert.ok(!app.includes('5-paise band')&&!srv.includes('5-paise band'));});

  await build({stdin:{contents:"export {sfMoveRequestText} from './src/domain/streams/folio-move-text';export {approvalFromServer} from './src/clients/sync/money/wire';",resolveDir:'.',loader:'ts'},
    bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/fix10.mjs',logLevel:'error'});
  const W=await import('./.generated/fix10.mjs');
  const {seed,execute}=M;
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  test('[FIX10] point 9: a move with a discount shows the approver the NET amount and names the discount',()=>{
    let s=seed();
    s=execute(s,'owner',{type:'BOOK',guest:'Net Amount Guest (fictional)',room:'105',arrival:s.date,departure:addDays(s.date,3),people:1});
    const id=s.bookings.at(-1).id;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer:{kind:'guest',name:'Brother (fictional)'},routes:[]});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    s=execute(s,'owner',{type:'DISCOUNT',id,amount:20000,reason:'Loyalty'});
    const night=bk(s,id).lines.find(l=>l.kind==='room'),disc=bk(s,id).lines.find(l=>l.kind==='discount');
    s=execute(s,'reception',{type:'SF_LINE_MOVE',id,lineId:night.id,alsoMove:[disc.id],toFolio:'B',reason:'Brother pays tonight with its discount'});
    const a=s.approvals.at(-1),net=night.amount+disc.amount;
    assert.equal(a.status,'Pending');assert.equal(a.amount,net,'stored net');
    const mv=W.sfMoveRequestText(s,a),inr=p=>(p/100).toLocaleString('en-IN');
    assert.ok(mv.amount.includes(inr(net)),'amount is net: '+mv.amount);assert.ok(!mv.amount.includes(inr(night.amount-disc.amount)),'not the sum of the absolute amounts');
    assert.ok(mv.where.includes('less '+disc.label)&&mv.where.includes(inr(-disc.amount)),'the discount is named: '+mv.where);
    // an approval stored before this fix carries the sum of the absolute amounts: the words still say the net
    assert.ok(W.sfMoveRequestText(s,{...a,amount:night.amount-disc.amount}).amount.includes(inr(net)));
    s=execute(s,'manager',{type:'APPROVAL',id:a.id,approve:true});
    assert.ok(W.sfMoveRequestText(s,s.approvals.find(x=>x.id===a.id)).amount.includes(inr(net)),'after the move too');
  });
  test('[FIX10] point 9: the server approval carries the discount lines, so the words name them in production',()=>{
    const row={approvalId:8,action:'line-move',targetKind:'charge',targetId:9102,amountPaise:90000,status:'Pending',reason:'Brother pays',requestedBy:3,decidedBy:null,expiresUtc:'2026-10-25T05:00:00Z',resultId:null,version:'v',toFolioLetter:'B'};
    const got=W.approvalFromServer({...row,alsoChargeIds:[9103]},'1201').meta.alsoMove;
    assert.equal(got.length,1);assert.ok(String(got[0]).includes('9103'));assert.equal(W.approvalFromServer(row,'1201').meta.alsoMove,undefined);
  });
}
