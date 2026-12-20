// SCRFIX · four small phone-screen defects older than SF3 (D27-1, F11, Split bill button, O27-1 / F4 targets). Markup / CSS rule tests; the measured sizes are in
// 05 Delivery Evidence/SF3/sf3-scrfix-DONE.md. Names prefixed [SF3-SCRFIX].
import {readFileSync} from 'node:fs';
export async function register({test,assert}){
  const T='[SF3-SCRFIX] ';
  const src=f=>readFileSync(f,'utf8');
  test(T+'D27-1: the phone folio action bar may wrap and no button may shrink below its text',()=>{
    const css=src('src/styles/y-scrfix.css');
    assert.match(css,/\.modal\.m-sheet \.modal-actions\.mm-foot\{flex-wrap:wrap\}/);
    assert.match(css,/\.mm-foot \.btn\{flex:1 1 auto;min-width:max-content\}/);
    assert.doesNotMatch(css,/mm-foot[^{]*\{[^}]*font-size/,'text is not shrunk');
    assert.match(src('src/styles/mobile-money.css'),/@media\(max-width:400px\)\{\.modal\.m-sheet \.modal-actions\.mm-foot\{flex-wrap:wrap\}/);
  });
  test(T+'F11: the Owner digest table turns into stacked rows below 900 px and the page never scrolls sideways',()=>{
    assert.match(src('src/features/digest/OwnerDigest.tsx'),/<table className="dgs-table">/);
    const css=src('src/styles/y-scrfix.css');
    assert.match(css,/@media\(max-width:899\.98px\)\{[^@]*\.dgs-table tr\{[^}]*\}/);
    assert.match(css,/\.table-wrap \.dgs-table,\.dgs-table tbody,\.dgs-table tr,\.dgs-table td\{display:block;width:100%;min-width:0/);
  });
  test(T+'Split bill is a button: btn small-btn on desktop, btn on the phone (48 px by the phone rule)',()=>{
    const s=src('src/features/folio/Split.tsx');
    assert.match(s,/'Split bill',mobile\?'btn':'btn small-btn'\)/);
    assert.doesNotMatch(s,/'Split bill',mobile\?'btn':'text-btn'/);
    assert.match(src('src/styles/y-scrfix.css'),/\.sf-bar \.btn[^{]*\{min-height:48px\}|\.sf-bar \.btn,[^{]*\{min-height:48px\}/);
  });
  test(T+'O27-1: the phone controls the reports measured under 48 px get a 48 px minimum, the toast close is 48 x 48, tokens only',()=>{
    const css=src('src/styles/y-scrfix.css');
    for(const sel of ['.cs-note .btn','.qs-renew','.cmx-pending .btn'])assert.ok(css.includes(sel),sel);
    assert.match(css,/\.m-toast\.toast button\{min-width:48px;min-height:48px/);
    assert.match(css,/\.mm-inline-btn\{min-height:48px\}/);
    assert.doesNotMatch(css,/#[0-9a-fA-F]{3,8}\b/,'no hex colours');
  });
  test(T+'D28-1 / D28-2: the digest date select and the "are also in Master configuration" link get a 48 px minimum on the phone',()=>{
    const css=src('src/styles/y-scrfix.css');
    assert.match(css,/\.m-shell \.fit-page-toolbar select\{min-height:48px/);
    assert.match(css,/\.m-shell \.cfg-hublink,\.modal\.m-sheet \.cfg-hublink\{min-height:48px\}/);
    assert.match(src('src/features/overview/DigestMeasurement.tsx'),/minHeight:48/,'the digest check boxes sit in 48 px labels');
  });
}
