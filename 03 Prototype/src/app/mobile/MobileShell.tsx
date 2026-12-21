// MB-02 Mobile shell (SCR-M00): app bar, role tabs + More, safe areas. Same context, run(), registry and modals as desktop.
import React,{useEffect,useRef,useState} from 'react';
import {Search,Hotel,ArrowLeft,Menu,FlaskConical,CalendarDays} from 'lucide-react';
import {useHcc} from '../context';
import {navItems} from '../nav';
import {HOME_PAGE,parseCatPage,categoryOf} from '../navmap';
import {Breadcrumb} from '../ModulesHome';
import {tabsFor,MobileTab,isLargeText,isLongTitle,tabLabel} from './tabs';
import {usePrefs} from '../prefs';
import {dateLabel} from '../../components/ui';
import {isDayClosed} from '../../services/mock';
/** V15-4: a tab label wraps between words only (never "Approval" / "s") and shrinks a little on a 360 px phone instead. */
const TAB_LABEL_STYLE:React.CSSProperties={overflowWrap:'normal',wordBreak:'keep-all',fontSize:'min(calc(16px * min(var(--hcc-text,1), 1.1)), 4vw)'};
/** D29-6: the phone's own system font size (Android "Font size", WebView text zoom) is not the in-app text size, so isLargeText never saw it and "Approvals" was cut
 *  to "Approva" at 130 %. Measure instead: the full labels are measured (canvas text width at the label's own font) against the room each tab has; when one does not fit,
 *  the bar uses the short labels. Re-measured when the window or the in-app text size changes, always with the full labels (so it cannot flip back and forth). */
function useTightTabs(nav:React.RefObject<HTMLElement|null>,labels:string[],deps:unknown[]):boolean{
  const [tight,setTight]=useState(false);const [tick,setTick]=useState(0);
  useEffect(()=>{const off=()=>setTick(x=>x+1);window.addEventListener('resize',off);return ()=>window.removeEventListener('resize',off);},[]);
  useEffect(()=>{const el=nav.current;if(!el||typeof document==='undefined')return;
    const cv=document.createElement('canvas').getContext('2d');if(!cv)return;
    const spans=Array.from(el.querySelectorAll<HTMLElement>('button>span:last-child'));
    const over=spans.some((sp,i)=>{const full=labels[i];if(!full)return false;const cs=getComputedStyle(sp),btn=sp.parentElement as HTMLElement;
      cv.font=`${cs.fontWeight} ${cs.fontSize} ${cs.fontFamily}`;const room=btn.clientWidth-(parseFloat(getComputedStyle(btn).paddingLeft)||0)-(parseFloat(getComputedStyle(btn).paddingRight)||0);
      return room>0&&cv.measureText(full).width>room+0.5;});
    setTight(over);},[tick,...deps]); // eslint-disable-line react-hooks/exhaustive-deps
  return tight;
}
export function MobileShell({allowedIds,children,canGoBack,onBack,tabKey,onTab}:{allowedIds:string[];children:React.ReactNode;canGoBack:boolean;onBack:()=>void;tabKey:string;onTab:(t:MobileTab|'more')=>void}){
  const {s,user,page,open,pending,taskList,arrivals,display,openSearch,openMenu}=useHcc();
  const tabs=tabsFor(user.role,allowedIds);
  const largePref=isLargeText(usePrefs().prefs.textScale); // V14-4
  const navRef=useRef<HTMLElement>(null);
  const tight=useTightTabs(navRef,[...tabs.map(x=>x.label),'Menu'],[largePref,allowedIds.join('|')]);
  const large=largePref||tight; // D29-6 (tight = the full labels do not fit at the phone's own font size)
  const tabPages=tabs.map(t=>t.page);
  const showBack=canGoBack&&page!=='more'&&!tabPages.includes(page)&&page!==HOME_PAGE;
  const cid=parseCatPage(page);
  const title=page===HOME_PAGE?'Modules':cid?categoryOf(cid).label:page==='more'?'More':navItems.find(n=>n.id===page)?.label||'Hotel Control Centre';
  const closed=isDayClosed(s);
  const badge=(t:MobileTab)=>t.badge==='approvals'?pending:t.badge==='tasks'?taskList.filter(x=>x.status!=='Done').length:t.badge==='arrivals'?arrivals.length:0;
  const active=(t:MobileTab)=>tabKey?tabKey===t.key:page===t.page;
  return <div className={'m-shell'+(display.framed?' framed':'')+(large?' m-large':'')+(isLongTitle(title)?' m-longtitle':'')}> {/* V15-3 */}
    <header className="m-appbar">
      {showBack?<button className="m-icon" aria-label="Back" onClick={onBack}><ArrowLeft size={22}/></button>:<span className="m-brand" aria-hidden><Hotel size={20}/></span>}
      <div className="m-titles"><div className="m-title">{title}</div>
        <span className={'m-date '+(closed?'closed':'open')} title="Simulated business date" style={{minWidth:0}}><CalendarDays size={12} style={{flexShrink:0}}/><span style={{minWidth:0,overflow:'hidden',textOverflow:'ellipsis',whiteSpace:'nowrap'}}><span className="sr-only">Business date </span>{dateLabel(s.date).replace(/ \d{4}$/,'')} ·</span><b style={{flexShrink:0}}>{closed?'Closed':'Open'}</b></span></div>
      <button className="m-search" aria-label="Search pages and actions" onClick={openSearch}><Search size={22}/></button>
      {process.env.HCC_BUILD==='production'?null:<button className="m-demo-pill" onClick={()=>open({type:'demo'})} aria-label="Open demo controls"><FlaskConical size={14}/><span className="m-demo-text">DEMO</span></button>}
      <button className="m-avatar" aria-label={`User menu: ${user.name}`} onClick={()=>open({type:'user-menu'})}>{user.name[0]}</button>
    </header>
    <main className="m-content" id="m-content">{page!==HOME_PAGE&&<div className="m-crumbs"><Breadcrumb page={page} label={navItems.find(n=>n.id===page)?.label||''}/></div>}{children}</main>
    <nav className="m-tabbar" aria-label="Main tabs" ref={navRef}>
      {tabs.map(t=>{const n=badge(t);return <button key={t.key} className={active(t)?'on':''} aria-current={active(t)?'page':undefined} onClick={()=>onTab(t)}><span className="m-tab-icon"><t.icon size={22}/>{n>0&&<b aria-label={`${n} open`}>{n}</b>}</span><span style={TAB_LABEL_STYLE}>{tabLabel(t,large)}</span></button>;})}
      <button onClick={openMenu} aria-haspopup="dialog"><span className="m-tab-icon"><Menu size={22}/></span><span style={TAB_LABEL_STYLE}>Menu</span></button>
    </nav>
  </div>;
}
