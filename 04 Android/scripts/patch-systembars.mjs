// HCC local adaptation of @capacitor/android SystemBars (D28-T9, APK v28 tablet report): the safe-area CSS injection runs from the window-insets
// listener, which fires before the page has a document element. `document.documentElement.style` is then null and the WebView logs
// "Error injecting safe area CSS: TypeError: Cannot read properties of null (reading 'style')" twice on every fresh start.
// The patched script waits for the document body (DOMContentLoaded) and then sets the same four custom properties; nothing else changes.
// Capacitor asks for new insets again when the page commits (onPageCommitVisible), so a skipped call is repeated.
import {readFileSync,writeFileSync,existsSync} from 'node:fs';
import {fileURLToPath} from 'node:url';
import {resolve} from 'node:path';

const MARK='// HCC D28-T9';
const OLD_HEAD=`                    try {
                      document.documentElement.style.setProperty("--safe-area-inset-top", "%dpx");
                      document.documentElement.style.setProperty("--safe-area-inset-right", "%dpx");
                      document.documentElement.style.setProperty("--safe-area-inset-bottom", "%dpx");
                      document.documentElement.style.setProperty("--safe-area-inset-left", "%dpx");
                    } catch(e) { console.error('Error injecting safe area CSS:', e); }
`;
const NEW_HEAD=`                    (function hccSafeArea() {
                      if (!document.documentElement || !document.body) {
                        document.addEventListener("DOMContentLoaded", hccSafeArea, { once: true });
                        return;
                      }
                      try {
                        document.documentElement.style.setProperty("--safe-area-inset-top", "%dpx");
                        document.documentElement.style.setProperty("--safe-area-inset-right", "%dpx");
                        document.documentElement.style.setProperty("--safe-area-inset-bottom", "%dpx");
                        document.documentElement.style.setProperty("--safe-area-inset-left", "%dpx");
                      } catch(e) { console.error('Error injecting safe area CSS:', e); }
                    })();
`;
export function patchSystemBars(source){
  const eol=source.includes('\r\n')?'\r\n':'\n';
  const norm=source.replace(/\r\n/g,'\n');
  if(norm.includes('hccSafeArea'))return source;
  if(!norm.includes(OLD_HEAD))throw new Error('SystemBars.java changed: review the HCC safe-area patch (D28-T9).');
  const out=norm.replace(OLD_HEAD,NEW_HEAD).replace('    private void injectSafeAreaCSS(',`    ${MARK}: the script waits for the document body (see 04 Android/scripts/patch-systembars.mjs)${'\n'}    private void injectSafeAreaCSS(`);
  return eol==='\r\n'?out.replace(/\n/g,'\r\n'):out;
}
export function applySystemBarsPatch(){
  const path=new URL('../node_modules/@capacitor/android/capacitor/src/main/java/com/getcapacitor/plugin/SystemBars.java',import.meta.url);
  if(!existsSync(path)){console.log('HCC safe-area patch: SystemBars.java not found (npm ci first).');return;}
  const before=readFileSync(path,'utf8'),after=patchSystemBars(before);
  if(after!==before)writeFileSync(path,after);
  console.log('HCC safe-area injection: waits for the document body (SystemBars patched).');
}
if(process.argv[1]&&resolve(process.argv[1])===fileURLToPath(import.meta.url))applySystemBarsPatch();
