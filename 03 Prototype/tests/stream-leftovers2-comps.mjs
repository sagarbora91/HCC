// LEFTOVERS2 · tn2-AUDIT finding 1: a complimentary night moved to another folio (DEC-328, kept free) still counts in the flash "Comps" row.
// Server twin: Sf3CompStayTests.SRV1_C (the same row read before and after MoveFolioCharge). Fictional data; money is integer paise.
export function register({test,M,assert}){
  const {seed,execute}=M;
  const T='[LEFTOVERS2-COMPS] ';
  const addDays=(d,n)=>{const x=new Date(d+'T00:00:00Z');x.setUTCDate(x.getUTCDate()+n);return x.toISOString().slice(0,10);};
  const bk=(s,id)=>s.bookings.find(b=>b.id===id);
  function postedCompNight(){
    let s=seed();
    s=execute(s,'owner',{type:'BOOK',guest:'Comp Move Guest (fictional)',room:'106',arrival:s.date,departure:addDays(s.date,2),people:1});
    const id=s.bookings.at(-1).id;s=structuredClone(s);bk(s,id).rate=300000;
    s=execute(s,'owner',{type:'REGISTER',id});s=execute(s,'owner',{type:'CHECKIN',id});
    s=execute(s,'manager',{type:'STAY_COMPLIMENTARY',id,reason:"owner's guest"});
    s=execute(s,'owner',{type:'POST_NIGHTS',id});
    return {s,id};
  }
  const only=(s,id)=>{const c=structuredClone(s);c.bookings=c.bookings.filter(b=>b.id===id);return c;};
  const comps=(s,id)=>M.flashKpis(only(s,id),s.date).find(k=>k.kpi==='Comps').actual;
  const night=(s,id)=>bk(s,id).lines.find(l=>l.kind==='room'&&l.date===s.date&&!l.reversalOf&&!bk(s,id).lines.some(r=>r.reversalOf===l.id));

  for(const to of ['guest','company'])test(T+`Comps stays 1 after the free night moves to a second ${to} folio`,()=>{
    let {s,id}=postedCompNight();
    assert.equal(comps(s,id),1,'before the move');
    let payer={kind:'guest',name:'Brother (fictional)'};
    if(to==='company'){
      s=execute(s,'owner',{type:'GRP_COMPANY_SAVE',name:'Comp Host Co (fictional)',gstin:'27AAPFU0939F1ZV',city:'Latur',creditLimit:5000000});
      payer={kind:'company',ref:s.groupsX.companies.at(-1).id};
    }
    s=execute(s,'owner',{type:'SF_FOLIO_OPEN',id,payer,routes:[],reason:'Another pays'});
    s=execute(s,'owner',{type:'SF_LINE_MOVE',id,lineId:night(s,id).id,toFolio:'B',reason:'Moved for the test',...(to==='company'?{compChoice:'free'}:{})});
    assert.equal(night(s,id).folio,'B','the night is on folio B now');
    assert.equal(comps(s,id),1,'after the move: still one room slept free');
  });
}
