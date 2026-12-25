// TN2 · the fake DOM of the React component-state harness. Imported FIRST by react-harness-entry.tsx so `document` / `window` exist before react-dom loads.
// ───────────────────────────── fake DOM ─────────────────────────────
type Attrs=Record<string,string>;
class FNode{
  nodeType=1;nodeName='';tagName='';namespaceURI='http://www.w3.org/1999/xhtml';ownerDocument!:FDocument;parentNode:FNode|null=null;childNodes:FNode[]=[];
  attrs:Attrs={};style:Record<string,unknown>&{setProperty:(k:string,v:string)=>void;removeProperty:(k:string)=>void};
  nodeValue:string|null=null;data='';
  // form-control properties React sets directly
  value:unknown;checked=false;defaultChecked=false;defaultValue='';disabled=false;selected=false;defaultSelected=false;multiple=false;name='';
  constructor(doc:FDocument,tag:string,ns?:string){
    this.ownerDocument=doc;this.nodeName=this.tagName=ns&&ns!=='http://www.w3.org/1999/xhtml'?tag:tag.toUpperCase();if(ns)this.namespaceURI=ns;
    const st:Record<string,unknown>={};
    this.style=Object.assign(st,{setProperty:(k:string,v:string)=>{st[k]=v;},removeProperty:(k:string)=>{delete st[k];}}) as FNode['style'];
    if(tag==='option')Object.defineProperty(this,'value',{get:()=>this.valueOf_(),set:(v:string)=>{this.attrs.value=String(v);},configurable:true});
    if(tag==='select'||tag==='SELECT')Object.defineProperty(this,'value',{get:()=>this.selectedValue(),set:(v:string)=>{for(const o of this.options)o.selected=o.valueOf_()===String(v);},configurable:true});
  }
  get firstChild(){return this.childNodes[0]??null;}
  get lastChild(){return this.childNodes[this.childNodes.length-1]??null;}
  get nextSibling(){const p=this.parentNode;return p?p.childNodes[p.childNodes.indexOf(this)+1]??null:null;}
  get previousSibling(){const p=this.parentNode;return p?p.childNodes[p.childNodes.indexOf(this)-1]??null:null;}
  get type(){return this.attrs.type??'text';}
  set type(v:string){this.attrs.type=v;}
  get options():FNode[]{return this.descendants().filter(n=>n.nodeName==='OPTION');}
  valueOf_(){return this.attrs.value!==undefined?this.attrs.value:this.textContent;}
  selectedValue(){const sel=this.options.find(o=>o.selected)??this.options[0];return sel?sel.valueOf_():'';}
  descendants():FNode[]{return this.childNodes.flatMap(c=>[c,...c.descendants()]);}
  get textContent():string{return this.nodeType===3?(this.nodeValue??''):this.childNodes.map(c=>c.textContent).join('');}
  set textContent(t:string){for(const c of this.childNodes)c.parentNode=null;this.childNodes=t?[this.ownerDocument.createTextNode(t)]:[];if(this.childNodes[0])this.childNodes[0].parentNode=this;}
  appendChild(c:FNode){return this.insertBefore(c,null);}
  insertBefore(c:FNode,ref:FNode|null){c.parentNode?.removeChild(c);const i=ref?this.childNodes.indexOf(ref):-1;if(i<0)this.childNodes.push(c);else this.childNodes.splice(i,0,c);c.parentNode=this;return c;}
  removeChild(c:FNode){const i=this.childNodes.indexOf(c);if(i>=0)this.childNodes.splice(i,1);c.parentNode=null;return c;}
  setAttribute(k:string,v:unknown){this.attrs[k]=String(v);if(k==='value'&&this.nodeName!=='SELECT')this.defaultValue=String(v);}
  setAttributeNS(_ns:string|null,k:string,v:unknown){this.setAttribute(k,v);}
  getAttribute(k:string){return k in this.attrs?this.attrs[k]:null;}
  hasAttribute(k:string){return k in this.attrs;}
  removeAttribute(k:string){delete this.attrs[k];}
  removeAttributeNS(_ns:string|null,k:string){delete this.attrs[k];}
  addEventListener(){} removeEventListener(){} focus(){} blur(){} contains(n:FNode|null):boolean{return !!n&&(n===this||this.childNodes.some(c=>c.contains(n)));}
  getRootNode(){return this.ownerDocument;}
  querySelector():FNode|null{return null;} querySelectorAll():FNode[]{return [];} // no selector engine: the fit tab bar measures nothing here
}
class FDocument extends FNode{
  documentElement:FNode;body:FNode;defaultView:Record<string,unknown>;activeElement:FNode;
  constructor(){
    super(null as never,'#document');this.ownerDocument=this;this.nodeType=9;this.nodeName='#document';
    this.documentElement=new FNode(this,'html');this.body=new FNode(this,'body');this.documentElement.appendChild(this.body);this.appendChild(this.documentElement);
    this.activeElement=this.body;this.defaultView={document:this,HTMLIFrameElement:class{},event:undefined,addEventListener(){},removeEventListener(){},getComputedStyle:()=>({}),matchMedia:()=>({matches:false,addEventListener(){},removeEventListener(){},addListener(){},removeListener(){}})};
  }
  createElement(tag:string){return new FNode(this,tag);}
  createElementNS(ns:string,tag:string){return new FNode(this,tag,ns);}
  createTextNode(t:string){const n=new FNode(this,'#text');n.nodeType=3;n.nodeName='#text';n.nodeValue=t;n.data=t;return n;}
  createComment(t:string){const n=this.createTextNode(t);n.nodeType=8;n.nodeName='#comment';return n;}
}
const g=globalThis as Record<string,unknown>;
let doc:FDocument|undefined;
const mc=g.MessageChannel;
/** Installs the fake `document` / `window` (idempotent). MessageChannel is replaced by a timer-based stand-in while installed: the real one leaves open ports that keep node alive after the tests end. */
export function installDom(){
  if(!doc)doc=new FDocument();
  g.document=doc;g.window=doc.defaultView;g.IS_REACT_ACT_ENVIRONMENT=true;
  g.MessageChannel=class{port1:Record<string,unknown>={onmessage:null};port2={postMessage:()=>{setTimeout(()=>(this.port1.onmessage as (()=>void)|null)?.(),0);}};};
  return doc;
}
/** Removes what installDom added, so later test suites of the same process see no browser globals. */
export function uninstallDom(){delete g.document;delete g.window;delete g.IS_REACT_ACT_ENVIRONMENT;if(mc)g.MessageChannel=mc;else delete g.MessageChannel;}
installDom();


export {FNode};
