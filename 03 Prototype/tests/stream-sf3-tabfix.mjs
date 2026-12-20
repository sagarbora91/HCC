// TABFIX · the defects of the first real-tablet run (Galaxy Tab A 8.0, APK v28; report 05 Delivery Evidence/Acceptance/APK_v28_RealDevice_TabA8_Report.md).
// CSS rule tests (sheet src/styles/z-tabfix.css), the T6 toast wording, the T2 status-bar look and the T9 safe-area patch. Measured sizes: 05 Delivery Evidence/SF3/tabfix-DONE.md.
import {build} from 'esbuild';
import {readFileSync,mkdirSync} from 'node:fs';
export async function register({test,M,assert}){
  const T='[SF3-TABFIX] ';
  const src=f=>readFileSync(f,'utf8').replace(/\r\n/g,'\n');
  const css=()=>src('src/styles/z-tabfix.css');
  mkdirSync('tests/.generated',{recursive:true});
  await build({entryPoints:['src/app/native.ts'],bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/tabfix-native.mjs',logLevel:'error',external:['react']});
  const N=await import('./.generated/tabfix-native.mjs');
  const block=(c,media)=>{const i=c.indexOf(media);assert.ok(i>=0,media);let d=0,j=c.indexOf('{',i);const s=j;for(;j<c.length;j++){if(c[j]==='{')d++;else if(c[j]==='}'){d--;if(!d)break;}}return c.slice(s+1,j);};
  test(T+'the sheet is a sheet of its own, tokens only: no hex colour, no font-size below 10 px, nothing of the phone shell',()=>{
    const c=css();
    assert.doesNotMatch(c.replace(/\/\*[\s\S]*?\*\//g,''),/#[0-9a-fA-F]{3,8}\b/,'colours are tokens');
    assert.doesNotMatch(c.replace(/\/\*[\s\S]*?\*\//g,''),/\.m-shell/);
    for(const m of c.matchAll(/font-size:\s*(\d+)px/g))assert.ok(+m[1]>=10,'font size '+m[1]);
    for(const f of ['y-scrfix.css','z-themefix.css'])assert.ok(!c.includes(f.replace('.css','')+'{'),'does not edit '+f);
  });
  test(T+'every rule of the sheet starts with :root (it sorts before z-tablet.css and z-fit.css, so equal specificity would lose)',()=>{
    const c=css().replace(/\/\*[\s\S]*?\*\//g,'');
    for(const m of c.matchAll(/(^|[{}])\s*([^@{}]+?)\s*\{/g)){for(const sel of m[2].split(/,(?![^(]*\))/))assert.match(sel.trim(),/^:root /,sel.trim().slice(0,60));}
  });
  test(T+'D28-T1: top bar in portrait: DEMO pill icon only, the user chip never clips, the bar may wrap and the squeeze counts a wrapped bar as tight',()=>{
    const b=block(css(),'@media (min-width:481px) and (max-width:899.98px)');
    assert.match(b,/\.topbar\.fit-topbar\{[^}]*flex-wrap:wrap/);
    assert.match(b,/\.fit-demo-pill\{font-size:0/);
    assert.match(b,/\.current-user\{flex:none;[^}]*overflow:visible[^}]*white-space:nowrap/);
    assert.match(src('src/app/App.tsx'),/const tight=\(\)=>el\.scrollWidth>el\.clientWidth\+1\|\|el\.offsetHeight>/);
  });
  test(T+'D28-T3: the action column (empty last header) is sticky inside the scrolling panel below 1024 px',()=>{
    const c=css();
    assert.match(c,/@media \(max-width:1023\.98px\)\{\s*:root \.fit-panel-body table:has\(thead th:last-child:empty\) :is\(th,td\):last-child\{position:sticky;right:0;[^}]*background:var\(--surface\)/);
  });
  test(T+'D28-T5 / D28-T7: the page header and its actions wrap, nothing is clipped; the step rail wraps',()=>{
    const c=css();
    assert.match(c,/\.fit-page>\.fit-page-head\{flex-wrap:wrap/);
    assert.match(c,/\.fit-page-actions\{[^}]*flex-wrap:wrap;[^}]*overflow:visible/);
    assert.match(c,/\.fit-step-rail\{display:grid;grid-template-columns:repeat\(auto-fill,minmax\(150px,1fr\)\);overflow-x:hidden/);
  });
  test(T+'D28-T8: the folio tab buttons take the dialog button size (10 px, as .booking-actions .btn), not the 16 px of the touch rule',()=>{
    assert.match(css(),/:root \.modal \.sf-switcher button,:root \.app-shell \.sf-switcher button\{font-size:10px\}/);
    assert.match(src('src/styles/folio.css'),/\.sf-switcher button\{/);
    assert.match(src('src/styles/z-tablet.css'),/\.modal button[^{]*\{\s*min-height:\s*var\(--hcc-touch-dense\)\s*!important;\s*font-size:\s*16px;/);
    assert.match(src('src/styles.css'),/\.booking-actions \.btn\{font-size:10px\}/);
  });
  test(T+'D28-T4: 48 px for touch screens below 1024 px (chips, search field, row links, icon buttons, breadcrumb), a 48 px label area for tick boxes and radios, the closing banner is 11 px',()=>{
    const c=css();
    const b=block(c,'@media screen and (pointer:coarse) and (max-width:1023.98px){\n  :root .app-shell button,:root .modal:not(.m-sheet) button');
    for(const s of [':root .app-shell button,:root .modal:not(.m-sheet) button','.filters button','.m-chips button','input:not([type=checkbox]):not([type=radio])','.guest-link','.icon-btn','.crumbs button'])assert.ok(b.includes(s),s);
    assert.match(b,/min-height:48px!important/);
    assert.match(b,/label:has\(>input\[type=checkbox\]\)[\s\S]*label:has\(>input\[type=radio\]\)[\s\S]*\{min-height:48px/);
    assert.match(c,/\[data-fit-page="closing"\] \.closing-banner \.eyebrow[\s\S]*\{font-size:11px\}/);
    assert.match(src('src/styles.css'),/\.closing-banner \.eyebrow\{font-size:8px/);
    assert.ok(!/min-width:\s*1024px/.test(c),'the desktop is not touched');
  });
  test(T+'D28-T6: a request that waits for approval says so; a real approval keeps the approved words',()=>{
    assert.equal(M.csToastText(true,false),'Complimentary stay approved');
    assert.equal(M.csToastText(true,true),'Complimentary stay stopped');
    for(const revoke of [false,true]){const t=M.csToastText(false,revoke);assert.match(t,/requested/);assert.match(t,/Manager or the Owner/);assert.ok(!/stay approved$/.test(t),'not the approved words');}
    const c=src('src/features/folio/CompStay.tsx');
    assert.match(c,/csToastText\(approves,revoke\)/);
    assert.match(c,/approves=user\.role==='Owner'\|\|user\.role==='Manager'/);
  });
  test(T+'D28-T2: the status bar of the tablet shell is the top bar colour with icons that follow its luminance; phone and high contrast keep their maroon band with light icons',()=>{
    const L=N.statusBarLook;
    assert.deepEqual(L('light',false,'rgb(255, 252, 248)'),{color:'#fffcf8',style:'LIGHT'},'light theme, tablet: light bar, dark icons');
    assert.deepEqual(L('light',false,undefined,'#ffffff'),{color:'#ffffff',style:'LIGHT'});
    assert.deepEqual(L('dark',false,'rgb(32, 25, 22)'),{color:'#201916',style:'DARK'},'dark theme, tablet: dark bar, light icons');
    assert.deepEqual(L('dark',false),{color:'#201916',style:'DARK'});
    assert.deepEqual(L('hc',false,'rgb(255, 255, 255)'),{color:N.STATUS_BAR_COLOURS.hc,style:'DARK'},'high contrast: dark band, light icons');
    for(const t of ['light','dark','hc'])assert.deepEqual(L(t,true,'rgb(255, 255, 255)'),{color:N.STATUS_BAR_COLOURS[t],style:'DARK'},'phone shell: unchanged');
    assert.deepEqual(L('light',false,'rgba(0, 0, 0, 0)','#ffffff'),{color:'#ffffff',style:'LIGHT'},'a transparent top bar falls back to the surface colour');
    assert.ok(N.hexLuminance('#ffffff')>0.99&&N.hexLuminance('#000000')===0);
    const j=src('../04 Android/android/app/src/main/java/in/hcc/prototype/StatusBarColorPlugin.java');
    assert.match(j,/static boolean needed\(\)\s*\{\s*return true;\s*\}/);
  });
  test(T+'D28-T9: the safe-area injection waits for the document body (patch of SystemBars.java run by npm postinstall, idempotent)',async()=>{
    const P=await import('../../04 Android/scripts/patch-systembars.mjs');
    const orig=`        getBridge().executeOnMainThread(() -> {
                String script = String.format(
                    Locale.US,
                    """
                    try {
                      document.documentElement.style.setProperty("--safe-area-inset-top", "%dpx");
                      document.documentElement.style.setProperty("--safe-area-inset-right", "%dpx");
                      document.documentElement.style.setProperty("--safe-area-inset-bottom", "%dpx");
                      document.documentElement.style.setProperty("--safe-area-inset-left", "%dpx");
                    } catch(e) { console.error('Error injecting safe area CSS:', e); }
                    """,
        }
        private void injectSafeAreaCSS(WindowInsetsCompat insets) {`.replace(/\n/g,'\r\n');
    const once=P.patchSystemBars(orig);
    assert.match(once,/DOMContentLoaded/);assert.match(once,/!document\.documentElement \|\| !document\.body/);
    assert.ok(once.includes('\r\n')&&!/[^\r]\n/.test(once),'line endings kept');
    assert.equal(P.patchSystemBars(once),once,'idempotent');
    assert.throws(()=>P.patchSystemBars('class X {}'),/review the HCC safe-area patch/);
    assert.match(src('../04 Android/package.json'),/"postinstall": "node scripts\/patch-printer\.mjs && node scripts\/patch-systembars\.mjs"/);
  });
}
