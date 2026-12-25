// FIX11c (25 Dec 2026): paper page on an upright phone. D34-1 / D34-2 keyboard open, the sub-screens that scrolled at 360 px / text 1.3, D34-3 basis full stop.
// Names prefixed [FIX11c]. Source and pure-function checks: the sizes are measured by tools/paper-fit-check.mjs (browser, by hand) and on the emulator (report).
import {readFileSync} from 'node:fs';
import {build} from 'esbuild';
export async function register({test,assert}){
  const T='[FIX11c] ';
  await build({stdin:{contents:"export {keyboardOpen,KEYBOARD_MIN_SHRINK,keepFocusVisible} from './src/app/keyboardFocus';",resolveDir:'.',loader:'ts'},bundle:true,platform:'node',format:'esm',outfile:'tests/.generated/fix11c.mjs',logLevel:'error'});
  const K=await import('./.generated/fix11c.mjs');
  const rd=p=>readFileSync(p,'utf8').replace(/\r\n/g,'\n');
  const css=rd('src/styles/y-paper.css'),page=rd('src/features/paper/PaperPage.tsx');
  const base={visible:460,full:800,portrait:true,touch:true,typing:true,wasOpen:false};
  test(T+'the keyboard is open for a big drop of the visible height while typing on an upright touch screen only',()=>{
    assert.equal(K.keyboardOpen(base),true);
    assert.equal(K.keyboardOpen({...base,portrait:false}),false,'sideways');
    assert.equal(K.keyboardOpen({...base,touch:false}),false,'desktop');
    assert.equal(K.keyboardOpen({...base,typing:false}),false,'a list or date picker is not typing');
    assert.equal(K.keyboardOpen({...base,visible:800}),false,'hardware keyboard: nothing shrinks');
    assert.equal(K.keyboardOpen({...base,visible:800-(K.KEYBOARD_MIN_SHRINK-1)}),false,'an address bar is smaller');
    assert.equal(K.keyboardOpen({...base,typing:false,wasOpen:true}),true,'stays while focus moves to Enter / Cancel');
    assert.equal(K.keyboardOpen({...base,visible:800,wasOpen:true}),false,'closes when the height is back');
  });
  test(T+'in a page: the mark follows the visual viewport, a rotation (new width) is not a keyboard',()=>{
    const saved={w:globalThis.window,d:globalThis.document};const on={};
    const vv={height:800,scale:1,addEventListener:(t,f)=>{on[t]=f;}};
    const doc={documentElement:{dataset:{}},activeElement:null,addEventListener:()=>{}};
    const win={innerWidth:360,innerHeight:800,visualViewport:vv,screen:{width:360,height:800},matchMedia:()=>({matches:true}),setTimeout:()=>0};
    try{
      globalThis.window=win;globalThis.document=doc;K.keepFocusVisible();
      doc.activeElement={tagName:'INPUT',type:'text'};vv.height=470;on.resize();assert.equal(doc.documentElement.dataset.kbd,'open');
      doc.activeElement={tagName:'BUTTON'};on.resize();assert.equal(doc.documentElement.dataset.kbd,'open','focus on Enter: nothing moves');
      vv.height=800;on.resize();assert.equal(doc.documentElement.dataset.kbd,undefined);
      doc.activeElement={tagName:'INPUT',type:'text'};win.innerWidth=800;vv.height=360;win.screen={width:800,height:360};on.resize();
      assert.equal(doc.documentElement.dataset.kbd,undefined,'rotation');
    }finally{globalThis.window=saved.w;globalThis.document=saved.d;}
  });
  const block=css.slice(css.indexOf(':root[data-kbd] .m-shell:has(.paper-page){'));
  test(T+'keyboard open: tabs, sub-screen buttons and the bottom bar hide; the action bar is not hidden',()=>{
    for(const s of ['>.m-tabbar','.paper-page .fit-tabs-bar','.paper-page .paper-seg','.paper-page .fit-form-nav','.paper-page .paper-entry-h'])assert.ok(block.includes(s),s);
    assert.match(block,/\.fit-panel-head\{display:none\}/);
    assert.doesNotMatch(block,/fit-form-actions/);assert.doesNotMatch(css.slice(css.indexOf('FIX11c (APK v34')),/font-size/,'no text is made smaller');
  });
  test(T+'upright phone: the crumbs give their rows to the task; the Outage panel title and a two-line stay heading go',()=>{
    assert.match(css,/@media\(max-width:899\.98px\)\{\n  \.m-shell:has\(\.paper-page\) \.m-crumbs\{display:none\}/);
    assert.match(css,/\.fit-panel:has\(>\.fit-panel-body\[aria-label="Outage"\]\)>\.fit-panel-head\{display:none\}/);
    assert.match(css,/\.paper-entry-h\{white-space:nowrap;overflow:hidden;text-overflow:ellipsis\}/);
  });
  test(T+'paid-outs are one voucher at a time (previous / next / add / remove), and all of them are sent',()=>{
    for(const l of ['Previous paid-out','Next paid-out','Remove this paid-out'])assert.ok(page.includes(`aria-label="${l}"`),l);
    assert.doesNotMatch(page,/outs\.map\(\(o,i\)=><fieldset/);assert.match(page,/paidOuts:outs\.filter\(o=>o\.amount\)/);
  });
  test(T+'the declaration is two sub-screens and a refusal about a number goes to the numbers one',()=>{
    assert.match(page,/label="Declare steps"/);assert.match(page,/\/number\|series\/i\.test\(error\)\?'numbers':'what'/);
    assert.match(page,/type:'PAPER_OUTAGE_OPEN',\.\.\.f,/,'the whole form is still sent');
  });
  test(T+'D34-3: the report view ends the basis with one full stop',()=>{
    assert.match(rd('src/features/reports/ReportView.tsx'),/\(a\.dateBasis\|\|def\.dateBasis\)\.replace\(\/\[\\s\.\]\+\$\/,''\)\}\. Run/);
  });
}
