// CTL1 (Dec 2026): 48 px touch targets outside the paper page (APK v30 D30-3, D30-4, D29-T2 leftovers) + thm T-9 / T-11. Rule tests only (no browser here);
// the measured sizes are in 05 Delivery Evidence/SF3/ctl1-DONE.md. File name sorts last (shard 1 is near the heap limit).
import {readFileSync,readdirSync} from 'node:fs';
export async function register({test,assert}){
  const T='[CTL1] ';
  const css=readFileSync('src/styles/y-ctl1.css','utf8');
  const strip=s=>s.replace(/\/\*[\s\S]*?\*\//g,'');
  const code=strip(css);
  const tabfix=strip(readFileSync('src/styles/z-tabfix.css','utf8'));
  test(T+'the sheet is loaded after the feature sheets by name order and before y-paper.css / y-scrfix.css / z-touch.css',()=>{
    const f=readdirSync('src/styles').filter(x=>x.endsWith('.css')).sort();
    assert.ok(f.includes('y-ctl1.css'));assert.ok(f.indexOf('y-ctl1.css')>f.indexOf('mobile.css'));assert.ok(f.indexOf('y-ctl1.css')<f.indexOf('y-scrfix.css'));
  });
  test(T+'tokens only: no hex colour, no font-size anywhere in the sheet (text is never shrunk)',()=>{
    assert.doesNotMatch(code,/#[0-9a-fA-F]{3,8}\b/);
    assert.doesNotMatch(code,/font-size/);
    assert.doesNotMatch(code,/rgba?\(/);
  });
  test(T+'D30-3: phone "Manage list…" / "Payment methods…" links, search fields and the Reason input get 48 px',()=>{
    assert.match(code,/\.m-shell \.text-btn\.mst-link,:root \.modal\.m-sheet \.text-btn\.mst-link\{min-height:48px\}/);
    assert.match(code,/label\.search[^{]*\{min-height:48px/);
    assert.match(code,/\.m-shell input:not\(\[type=checkbox\]\)[^{]*,\s*:root \.modal\.m-sheet input:not\(\[type=checkbox\]\)[^{]*\{min-height:48px/);
    assert.match(code,/\.m-demo-pill\{min-width:48px/);
    assert.match(code,/\.m-shell \.display-toggle button\{min-height:48px\}/);
  });
  test(T+'T-9: the phone Reports footer wraps and no button shrinks below its text',()=>{
    assert.match(code,/\.m-shell \.ma-footer-actions\{flex-wrap:wrap\}/);
    assert.match(code,/\.ma-footer-actions \.btn\{flex:1 1 auto;min-width:max-content;min-height:48px\}/);
    assert.match(readFileSync('src/mobile/admin/Reports.tsx','utf8'),/className="ma-footer-actions"/);
  });
  test(T+'D30-4: the 48 px rule also holds on touch screens of 1024 px and up, with the same selectors as z-tabfix.css for touch screens below 1024 px',()=>{
    assert.match(code,/@media screen and \(pointer:coarse\) and \(min-width:1024px\)\{/);
    const take=s=>{const m=s.match(/@media screen and \(pointer:coarse\) and \(max-width:1023\.98px\)\{\s*:root \.app-shell button[\s\S]*?min-height:48px!important\}/);assert.ok(m,'z-tabfix block');return m[0];};
    const sels=take(tabfix).match(/:root \.(app-shell|modal:not\(\.m-sheet\)) [^,{]+/g).map(x=>x.trim());
    for(const sel of sels.filter(x=>/button|select|textarea|guest-link|text-btn|icon-btn|crumbs|input/.test(x)&&!/label:has/.test(x)&&!/sf-switcher/.test(x)))
      assert.ok(code.includes(sel),'selector carried over: '+sel);
    assert.match(code,/\{min-height:48px!important\}/);
  });
  test(T+'touch tablets (600 px and up): search icon, breadcrumb buttons, small buttons, text buttons and chips are 48 px wide as well as high; a mouse desktop is not touched',()=>{
    const i=code.indexOf('@media screen and (pointer:coarse) and (min-width:600px){');assert.ok(i>=0);
    const b=code.slice(i,code.indexOf('\n}',i));
    for(const sel of ['.search-btn','.crumbs button','.btn.small-btn','.text-btn','.filters button','.display-toggle button'])assert.ok(b.includes(sel),sel);
    assert.match(b,/min-width:48px;min-height:48px/);
    assert.match(b,/\.fit-topbar \.crumbs li>button/,'overrides the z-fit.css ellipsis crumb that may shrink to 0');
    // every rule outside the phone block sits inside a pointer:coarse media query
    const outside=code.replace(/@media[^{]*\{[\s\S]*?\n\}/g,'');
    for(const line of outside.split('\n').filter(l=>l.trim().startsWith(':root')))assert.match(line,/\.m-shell|\.modal\.m-sheet/,'unscoped rule: '+line.slice(0,60));
  });
  test(T+'the paper page and the folio files stay untouched by this sheet',()=>{
    assert.doesNotMatch(code,/paper|\.sf-|\.folio|\.mm-foot/);
  });
}
