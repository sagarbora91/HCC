// TN2 · the small React component-state harness (inventory note 12). No new npm package: react-dom/client renders into a tiny fake DOM
// (below), and a test changes a select, types into an input, clicks or submits by calling the handler React stored on the node, inside React's own act().
// Bundled by tests/stream-tn2-components.mjs for node. It is NOT a browser: no layout, no CSS, no native events, no focus. What it proves is state:
// what the component renders after a change, and which command it sends to run() on submit.
import {installDom,uninstallDom,FNode} from './react-harness-dom'; // first: the fake document must exist before react-dom is evaluated
import React,{useRef,useState} from 'react';
import {createRoot} from 'react-dom/client';
import {HccContext} from '../src/app/context';
import type {Ctx} from '../src/app/context';

export {MfBillRouting} from '../src/mobile/frontdesk/BillRouting';
export {SplitBillModal} from '../src/features/folio/Split';
export {PaperPage} from '../src/features/paper/PaperPage';
export {KeyEncoderModal} from '../src/features/keys/KeyEncoder';
export {KeyPanelModal} from '../src/features/keys/KeyPanel';
export {HccContext,React,installDom,uninstallDom};
export {seed,execute,can,sfFolios} from '../src/services/mock';

// ───────────────────────────── queries and actions ─────────────────────────────
export type Node_=FNode;
const propsOf=(n:FNode):Record<string,unknown>=>{const k=Object.keys(n).find(x=>x.startsWith('__reactProps$'));return k?(n as unknown as Record<string,Record<string,unknown>>)[k]:{};};
const walk=(n:FNode):FNode[]=>n.childNodes.flatMap(c=>[c,...walk(c)]);
export const textOf=(n:FNode)=>n.textContent;
/** All elements under `root` with this tag name (lower case). */
export const all=(root:FNode,tag:string)=>walk(root).filter(n=>n.nodeType===1&&n.nodeName.toLowerCase()===tag);
/** The first element for which `pred` holds. Throws with `what` when none, so a test fails with a reason, not a null dereference. */
export function pick(root:FNode,pred:(n:FNode)=>boolean,what:string):FNode{const n=walk(root).find(x=>x.nodeType===1&&pred(x));if(!n)throw new Error('harness: no element for '+what+'\n'+textOf(root).slice(0,400));return n;}
export const byLabel=(root:FNode,tag:string,label:string)=>pick(root,n=>n.nodeName.toLowerCase()===tag&&(n.attrs['aria-label']===label||(n.parentNode?.nodeName==='LABEL'&&textOf(n.parentNode).startsWith(label))),`${tag} labelled "${label}"`);
export const button=(root:FNode,text:string)=>pick(root,n=>n.nodeName==='BUTTON'&&textOf(n).trim()===text,`button "${text}"`);
export const selectValue=(sel:FNode)=>String(sel.selectedValue());
export const optionValues=(sel:FNode)=>sel.options.map(o=>o.valueOf_());

export type Mounted={root:FNode;render:(el:React.ReactElement)=>Promise<void>;act:(fn:()=>void|Promise<void>)=>Promise<void>;
  change:(n:FNode,value:string)=>Promise<void>;click:(n:FNode)=>Promise<void>;submit:(form:FNode)=>Promise<void>;unmount:()=>Promise<void>};
/** Mounts into a fresh container of the fake document. Every action runs inside act() and waits for the promises it started. */
export async function mount(el:React.ReactElement):Promise<Mounted>{
  const d=installDom(),root=d.createElement('div');d.body.appendChild(root);
  const r=createRoot(root as unknown as Element);
  const act=async(fn:()=>void|Promise<void>)=>{await (React as unknown as {act:(f:()=>unknown)=>Promise<void>}).act(async()=>{await fn();});};
  const ev=(target:FNode,type:string)=>({type,target,currentTarget:target,preventDefault(){},stopPropagation(){},persist(){},nativeEvent:{}});
  const call=(n:FNode,name:string,e:unknown)=>{const f=propsOf(n)[name];if(typeof f!=='function')throw new Error(`harness: <${n.nodeName.toLowerCase()}> has no ${name} handler`);(f as (e:unknown)=>void)(e);};
  const m:Mounted={root,
    render:async e=>{await act(()=>{r.render(e);});},
    act,
    change:async(n,value)=>{await act(()=>{
      if(n.nodeName==='SELECT'){const has=n.options.some(o=>o.valueOf_()===value);if(!has)throw new Error(`harness: select has no option "${value}" (has ${optionValues(n).join(', ')})`);for(const o of n.options)o.selected=o.valueOf_()===value;}
      else n.value=value;
      call(n,'onChange',ev(n,'change'));});},
    click:async n=>{if((n as FNode).disabled||propsOf(n).disabled)throw new Error('harness: the element is disabled');await act(()=>{call(n,'onClick',ev(n,'click'));});},
    submit:async f=>{await act(()=>{call(f,'onSubmit',ev(f,'submit'));});},
    unmount:async()=>{await act(()=>{r.unmount();});d.body.removeChild(root);}};
  await m.render(el);
  return m;
}

/** A host with the mock's real command engine behind run(): it sends every command through `execute`, keeps the new state, and records what it was asked. */
export function Host({init,uid,exec,permission,log,toasts,children}:{init:unknown;uid:string;exec:(s:unknown,uid:string,cmd:unknown)=>unknown;permission:(s:unknown,uid:string,p:string)=>boolean;log:unknown[];toasts?:string[];children:React.ReactNode}){
  const [s,setS]=useState(init),[error,setError]=useState(''),[busy]=useState(false);
  const cur=useRef(s);cur.current=s;
  const ctx={s,uid,error,busy,modal:{type:'x',key:'k1'},
    permission:(p:string)=>permission(cur.current,uid,p),
    run:async(cmd:unknown)=>{log.push(cmd);try{const n=exec(cur.current,uid,cmd);cur.current=n;setS(n);setError('');return true;}catch(e){setError((e as Error).message);return false;}},
    booking(){},open(){},closeModal(){},go(){},toast(t:string){toasts?.push(t);},setDirty(){},act:()=>null} as unknown as Ctx;
  return <HccContext.Provider value={ctx}>{children}</HccContext.Provider>;
}
