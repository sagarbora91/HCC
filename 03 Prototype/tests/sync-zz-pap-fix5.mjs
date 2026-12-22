// PAP fix round 5 (APK v30 report): D30-1 phone check-out tick box label grows with its text; D30-2 Paper re-entry on a phone held sideways.
// Rule / markup tests only (no browser here); the measured sizes are in 05 Delivery Evidence/Paper/pap-apk30-FIX.md. File name sorts last (shard 1 is near the heap limit).
import {readFileSync} from 'node:fs';
export async function register({test,assert}){
  const T='[PAP-FIX5] ';
  const css=readFileSync('src/styles/y-paper.css','utf8');
  const block=()=>{ // the FIX5 landscape media block, from its opening line to the matching brace
    const i=css.indexOf('@media (orientation:landscape) and (max-height:500px){');assert.ok(i>0,'landscape block exists');
    let d=0,j=css.indexOf('{',i);for(;j<css.length;j++){if(css[j]==='{')d++;else if(css[j]==='}'){d--;if(d===0)break;}}
    return css.slice(i,j+1);
  };
  test(T+'D30-1: the tick-box label is never squeezed by its flex column and has a 48 px tick target',()=>{
    const r=css.match(/\.co-paper\{([^}]*)\}/);assert.ok(r,'.co-paper rule');
    assert.match(r[1],/flex:none/,'flex-shrink 0: a scrolling flex column cannot squeeze it to 48 px');
    assert.match(r[1],/height:auto/);assert.match(r[1],/min-height:48px/);
    assert.doesNotMatch(r[1],/[^-]height:\s*48px/,'no fixed 48 px height');
    const i=css.match(/\.co-paper input\{([^}]*)\}/);assert.ok(i);
    assert.match(i[1],/width:24px/);assert.match(i[1],/margin:12px/,'24 px box + 12 px around = 48 px target');
    assert.match(css,/\.co-paper>span\{[^}]*min-width:0/,'the text wraps inside the label');
  });
  test(T+'D30-1: one label for the desktop and the phone dialog, same words, text not shrunk',()=>{
    const s=readFileSync('src/features/folio/PaperCheckout.tsx','utf8');
    assert.match(s,/<label className=\{'info-note co-paper'\+\(mobile\?' mm-cc':''\)\}>/);
    assert.match(s,/The guest was given a paper bill<\/strong> \(HCC was down\)/);
    assert.doesNotMatch(css.match(/\.co-paper[^{]*\{[^}]*\}/g).join(''),/font-size/);
    assert.match(readFileSync('src/features/folio/modals.tsx','utf8'),/usePaperCheckout\(b,!!b&&sfIsSplit\(b\)\)/);
    assert.match(readFileSync('src/mobile/money/Checkout.tsx','utf8'),/usePaperCheckout\(b,!!b&&sfIsSplit\(b\),true\)/);
  });
  test(T+'D30-2: the landscape rules apply to a phone held sideways only (height <= 500 px, landscape), any width, phone shell and paper page only',()=>{
    const b=block();
    for(const line of b.split('\n').slice(1,-1)){const sel=line.trim().split('{')[0];if(!sel||line.trim().startsWith('/*'))continue;assert.match(sel,/\.m-shell/,'scoped to the phone shell: '+sel);assert.match(sel,/paper-page/,'scoped to the paper page: '+sel);}
    assert.doesNotMatch(css.slice(0,css.indexOf('@media (orientation:landscape) and (max-height:500px)')),/orientation:landscape/,'no other landscape rule in the sheet');
  });
  test(T+'D30-2: crumbs and bottom bar give way, one thing at a time, the rail replaces the sub-screen row, the action bar stays',()=>{
    const b=block();
    assert.match(b,/\.m-crumbs,\.m-shell:has\(\.paper-page\)>\.m-tabbar\{display:none\}/);
    assert.match(b,/\.paper-seg\{[^}]*flex-direction:column[^}]*overflow-y:auto/);
    assert.match(b,/\.fit-form\{[^}]*grid-template-columns:168px minmax\(0,1fr\)/);
    assert.match(b,/\.fit-form-actions\{flex:none/,'Cancel / Enter never scroll away');
    assert.match(b,/\.fit-page-body\{[^}]*overflow:hidden/,'the task never scrolls as a whole');
    assert.match(b,/\.fit-panel-body\{[^}]*overflow:auto/,'lists scroll in their own panel');
    assert.match(b,/100dvh/);
  });
  test(T+'D30-2: 48 px controls at every width, no shrunk text, no hex colours',()=>{
    const b=block();
    assert.match(b,/\.fit-form-nav button\{min-height:48px;min-width:48px\}/,'the rail buttons are 48 px at 900 px and wider too');
    assert.match(b,/\.fit-form-actions \.paper-foot\{display:none\}/,'the long foot note does not take the form height at 900 px and wider');
    assert.doesNotMatch(b.replace(/\.paper-entry-h\{[^}]*\}/,''),/font-size/,'text is never shrunk (only the entry heading keeps its 1rem)');
    assert.doesNotMatch(b,/#[0-9a-f]{3,8}\b/i);
  });
  test(T+'D30-2: invoice line screen is one row of four and the amounts are one row of four (12-column grid)',()=>{
    const b=block();
    assert.match(b,/\.paper-line-grid\{grid-template-columns:repeat\(12,minmax\(0,1fr\)\)/);
    assert.match(b,/\.paper-f\.s6\{grid-column:span 6\}/);assert.match(b,/\.paper-f\.s2\{grid-column:span 2\}/);
    // the page markup that rule relies on is unchanged: Description s6, SAC / Qty / GST % s2
    const p=readFileSync('src/features/paper/PaperPage.tsx','utf8');
    assert.match(p,/paper-line-grid/);
  });
  test(T+'D30-2: the portrait phone and tablet rules of fix round 4 are still in the sheet, unchanged',()=>{
    for(const frag of ['@media(max-width:899.98px){\n  .m-shell .paper-page{display:flex;flex-direction:column;height:calc(100vh','.m-shell:has(.paper-page){height:100vh;height:100dvh;min-height:0;box-sizing:border-box;display:flex;flex-direction:column;overflow:hidden}','.paper-seg{display:flex;flex-wrap:wrap;gap:6px;flex:none;margin:0 0 8px}'])assert.ok(css.includes(frag),frag.slice(0,60));
  });
}
