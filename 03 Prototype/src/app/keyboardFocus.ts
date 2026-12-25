// FIX9 D31-5 (APK v31): on a phone held sideways with the keyboard open the visible area is about 127 px high and the focused field was cut in half (the page scrolled the field to the edge).
// While the visible area is small, a focused field is centred in it (scrollIntoView block:center walks every scrolling parent, the sheet included), once when it gets focus and again when the keyboard
// finishes opening (the visual viewport resizes). No effect on a normal screen (visible height above the limit) and none for a mouse.
export const KEYBOARD_VISIBLE_LIMIT=420;
const isField=(el:Element|null):el is HTMLElement=>!!el&&/^(INPUT|SELECT|TEXTAREA)$/.test(el.tagName)&&!['checkbox','radio','button','submit','hidden'].includes((el as HTMLInputElement).type);
export const visibleHeight=():number=>(typeof window==='undefined'?9999:window.visualViewport?.height??window.innerHeight);
/** Pure: should the focused field be centred now? */
export const shouldCentre=(visible:number)=>visible<=KEYBOARD_VISIBLE_LIMIT;
/** FIX11c D34-1 / D34-2: the on-screen keyboard of an upright phone. The paper page then gives the form the whole height (y-paper.css, `html[data-kbd]`).
 *  It is open when the visible height dropped by at least this much below the tallest seen at the same width (an address bar is under 100 px, a hardware
 *  keyboard shrinks nothing, a rotation changes the width) while a text field is focused, and it stays open until the height comes back, so nothing
 *  moves under the finger when focus goes to Enter or Cancel. */
export const KEYBOARD_MIN_SHRINK=150;
export const keyboardOpen=(x:{visible:number;full:number;portrait:boolean;touch:boolean;typing:boolean;wasOpen:boolean}):boolean=>
  x.portrait&&x.touch&&x.full-x.visible>=KEYBOARD_MIN_SHRINK&&(x.typing||x.wasOpen);
const TYPED=['text','search','tel','url','email','password','number','decimal'];
const isTyping=(el:Element|null)=>!!el&&(el.tagName==='TEXTAREA'||(el.tagName==='INPUT'&&TYPED.includes((el as HTMLInputElement).type||'text')));
/** Audit S3: how long focus may be on no typing field before the mark is cleared (longer than a tap on Save or a move to the next field takes). */
export const KEYBOARD_LEAVE_MS=400;
export function keepFocusVisible():void{
  if(typeof document==='undefined')return;
  const full=new Map<number,number>(); // tallest visible height seen, per window width
  const match=(q:string)=>window.matchMedia?.(q).matches??false;
  const track=()=>{
    const vv=window.visualViewport,width=Math.round(window.innerWidth),visible=Math.round(vv?vv.height*vv.scale:window.innerHeight);
    const typing=isTyping(document.activeElement),wasOpen=document.documentElement.dataset.kbd==='open';
    // audit S3: a height that drops while nobody is typing (split screen, a smaller window) is the new full height, not a keyboard
    full.set(width,typing||wasOpen?Math.max(full.get(width)??0,visible):visible);
    const kind=window.screen?.orientation?.type;
    const open=keyboardOpen({visible,full:full.get(width)!,portrait:kind?kind.startsWith('portrait'):window.screen.width<window.screen.height,
      touch:match('(pointer: coarse)'),typing,wasOpen});
    if(open)document.documentElement.dataset.kbd='open';else delete document.documentElement.dataset.kbd;
  };
  const centre=()=>{track();const el=document.activeElement;
    if(isField(el)&&(shouldCentre(visibleHeight())||document.documentElement.dataset.kbd==='open'&&!!el.closest('.paper-page')))(el.closest('.paper-f')??el).scrollIntoView({block:'center',inline:'nearest'});};
  track();
  document.addEventListener('focusin',e=>{if(isField(e.target as Element))window.setTimeout(centre,250);});
  // audit S3: once focus has stayed away from typing fields for a moment the keyboard is gone, whatever the height says; the next field measures afresh
  let leaving:number|undefined;
  document.addEventListener('focusout',()=>{window.clearTimeout(leaving);leaving=window.setTimeout(()=>{
    if(isTyping(document.activeElement))return;
    delete document.documentElement.dataset.kbd;full.delete(Math.round(window.innerWidth));track();},KEYBOARD_LEAVE_MS);});
  window.visualViewport?.addEventListener('resize',()=>{track();window.setTimeout(centre,60);});
}
