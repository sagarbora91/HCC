// File name: sorts near the end of the list like the other sync-zz-* files (shard 1 of npm test is near the heap limit).
// FIX10 (24 Dec 2026): Part A screens and wording (APK v32 D32-2 … D32-8). Names prefixed [FIX10]. Source checks: the sizes themselves are measured in the browser (report).
import {readFile} from 'node:fs/promises';
export async function register({test,assert}){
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
}
