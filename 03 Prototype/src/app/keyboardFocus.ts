// FIX9 D31-5 (APK v31): on a phone held sideways with the keyboard open the visible area is about 127 px high and the focused field was cut in half (the page scrolled the field to the edge).
// While the visible area is small, a focused field is centred in it (scrollIntoView block:center walks every scrolling parent, the sheet included), once when it gets focus and again when the keyboard
// finishes opening (the visual viewport resizes). No effect on a normal screen (visible height above the limit) and none for a mouse.
export const KEYBOARD_VISIBLE_LIMIT=420;
const isField=(el:Element|null):el is HTMLElement=>!!el&&/^(INPUT|SELECT|TEXTAREA)$/.test(el.tagName)&&!['checkbox','radio','button','submit','hidden'].includes((el as HTMLInputElement).type);
export const visibleHeight=():number=>(typeof window==='undefined'?9999:window.visualViewport?.height??window.innerHeight);
/** Pure: should the focused field be centred now? */
export const shouldCentre=(visible:number)=>visible<=KEYBOARD_VISIBLE_LIMIT;
export function keepFocusVisible():void{
  if(typeof document==='undefined')return;
  const centre=()=>{const el=document.activeElement;if(isField(el)&&shouldCentre(visibleHeight()))el.scrollIntoView({block:'center',inline:'nearest'});};
  document.addEventListener('focusin',e=>{if(isField(e.target as Element))window.setTimeout(centre,250);});
  window.visualViewport?.addEventListener('resize',()=>window.setTimeout(centre,60));
}
