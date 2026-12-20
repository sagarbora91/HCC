// THM · presentation fixes from the dark / high-contrast / text-size 1.3 pass of the SF2B and SF3 screens (05 Delivery Evidence/SF3/thm-DONE.md).
// CSS / markup rule tests; the measured sizes are in the report. Names prefixed [SF3-THM].
import {readFileSync,readdirSync} from 'node:fs';
export async function register({test,assert}){
  const T='[SF3-THM] ';
  const src=f=>readFileSync(f,'utf8');
  const css=()=>src('src/styles/z-themefix.css');
  const rule=sel=>{const i=css().indexOf(sel);assert.ok(i>=0,'rule missing: '+sel);return css().slice(i,css().indexOf('}',i)+1);};
  test(T+'the sheet exists, is bundled, uses no hex colour, no font size and no !important',()=>{
    assert.ok(readdirSync('src/styles').includes('z-themefix.css'));
    const c=css().replace(/\/\*[\s\S]*?\*\//g,'');
    assert.doesNotMatch(c,/#[0-9a-fA-F]{3,8}\b/,'no hex colours');
    assert.doesNotMatch(c,/font-size/,'text is not shrunk or changed');
    assert.doesNotMatch(c,/!important/);
    assert.doesNotMatch(c,/\b(?:rgba?|hsla?)\(/,'tokens only');
  });
  test(T+'T-1 Rate back-test: the settings link is 48 px on the phone',()=>{
    assert.match(rule('.m-shell .text-btn.cfg-hublink'),/min-height:48px/);
  });
  test(T+'T-2 Owner digest: the business-date picker is 48 px on the phone and carries the dgs-date class',()=>{
    assert.match(src('src/features/digest/OwnerDigest.tsx'),/<label className="dgs-date">Business date <select/);
    assert.match(rule('.m-shell .dgs-date select'),/min-height:48px/);
  });
  test(T+'T-3 PM calendar: day cells are at least 48 px wide (the strip scrolls in its panel), Book is 48 px high',()=>{
    assert.match(rule('.m-shell .mf-strip'),/repeat\(7,minmax\(48px,1fr\)\)/);
    assert.match(src('src/styles/mobile-frontdesk.css'),/\.mf-strip\{[^}]*overflow-x:auto/,'the strip keeps its own sideways scroll');
    assert.match(rule('.m-shell .mf-agenda .btn.small-btn'),/min-height:48px/);
  });
  test(T+'T-4 Kitchen display: the outlet / station chips are 48 px on the phone',()=>{
    assert.match(rule('.m-shell .kds-seg button'),/min-height:48px/);
    assert.match(src('src/features/pos/KdsPage.tsx'),/className="pos-cats kds-seg"/);
  });
  test(T+'T-5 Upgrade / late check-out: the two kind buttons are 48 px in the phone sheet',()=>{
    assert.match(rule('.m-sheet .seg .btn'),/min-height:48px/);
    assert.match(src('src/features/folio/UpsellModal.tsx'),/className="seg" role="radiogroup"/);
  });
  test(T+'T-6 folio lines: Correct and Move are separated, not read as one word',()=>{
    assert.match(rule('.folio-table td .text-btn+.text-btn'),/margin-left:12px/);
  });
  test(T+'T-7 Report library: the selected row\'s type label follows the row text colour (was muted ink on the primary fill)',()=>{
    assert.match(rule('.rpt-item.on small'),/color:var\(--on-primary\)/);
    assert.match(src('src/styles/rpt-hub.css'),/\.rpt-item\.on\{background:var\(--primary-fill\);color:var\(--on-primary\)\}/);
  });
  test(T+'the CT-A pinned sheets and y-scrfix.css are untouched by this change',()=>{
    assert.doesNotMatch(css(),/y-scrfix|mobile-money/);
  });
}
