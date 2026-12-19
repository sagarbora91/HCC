// SF3 lane C2 qrsurvey · prototype side (owner decision D-4, 19 Dec 2026). The guest QR survey: the public route is built, controlled by the Owner's switch
// meas.survey.qrPublic (default OFF), rate limited per token, no personal data, comment at most 300 characters, one token per room naming the ROOM only; the answers land in the
// existing survey capture (s.measX.surveys, via 'qr'). Names prefixed [SF3-QRSURVEY]. Server twins: tests/Hcc.Meas.Tests (Sf3QrSurvey*), tests/Hcc.Integration.Tests/Sf3QrSurveyTests.cs.
import {build} from 'esbuild';
import {readFileSync,writeFileSync} from 'node:fs';

const DATA=`
export * from '../../src/services/mock/index';
export {satisfactionExceptions,npsOf} from '../../src/domain/reports/meas-guest/satisfaction';
export {qrEncode,qrSvg,qrReedSolomon,qrFormatBits,qrCodewords,qrMaskFn,QR_MAX_BYTES} from '../../src/domain/qr';
export {csvSafe} from '../../src/domain/csv';
export {measGuest} from '../../src/clients/sync/meas-guest';
export {measXFromServer} from '../../src/clients/sync/meas-captures';
export {surveyTokenFromHash,surveyCardUrl} from '../../src/features/services/QrSurvey';
export {gsvLooksLikeContact,gsvGuestAddressProblem,gsvGuestBase,gsvDailyCap} from '../../src/domain/streams/services';
`;
const UI=`
import React from 'react';
import {renderToStaticMarkup} from 'react-dom/server';
import {HccContext} from '../../src/app/context';
import {can,metrics} from '../../src/services/mock';
import {GuestSurveyView,MeasSurveyCards,RenewConfirm} from '../../src/features/services/QrSurvey';
export const view=(phase:string,message?:string)=>renderToStaticMarkup(<GuestSurveyView phase={phase as any} message={message} onSubmit={()=>{}}/>);
export const confirm=(room:string)=>renderToStaticMarkup(<RenewConfirm room={room} busy={false} onYes={()=>{}} onNo={()=>{}}/>);
export function cards(s:any,uid:string){
  const noop=()=>{};const user=s.users.find((u:any)=>u.id===uid);
  const ctx:any={s,uid,user,m:metrics(s),page:'home',go:noop,modal:null,open:noop,closeModal:noop,booking:noop,error:'',busy:false,run:async()=>true,toast:noop,
    permission:(p:any)=>can(s,uid,p),display:{isMobile:false,mode:'desktop',setMode:noop},setDirty:noop,openSearch:noop,signOut:noop,taskList:[]};
  return renderToStaticMarkup(<HccContext.Provider value={ctx}><MeasSurveyCards onClose={noop}/></HccContext.Provider>);
}`;

export async function register({test,M:_M,assert}){
  const T='[SF3-QRSURVEY] ';
  await writeFile2('tests/.generated/sf3-qr-data.ts',DATA);
  await writeFile2('tests/.generated/sf3-qr-ui.tsx',UI);
  const opts={bundle:true,platform:'node',format:'esm',logLevel:'error',jsx:'automatic',define:{'process.env.NODE_ENV':'"production"','process.env.HCC_BUILD':'"demo"'},loader:{'.css':'empty'},
    banner:{js:"import {createRequire as __r} from 'node:module';const require=__r(import.meta.url);"}};
  await build({entryPoints:['tests/.generated/sf3-qr-data.ts'],outfile:'tests/.generated/sf3-qr-data.mjs',...opts});
  await build({entryPoints:['tests/.generated/sf3-qr-ui.tsx'],outfile:'tests/.generated/sf3-qr-ui.mjs',...opts});
  const M=await import(new URL('./.generated/sf3-qr-data.mjs',import.meta.url).href);
  const UIM=await import(new URL('./.generated/sf3-qr-ui.mjs',import.meta.url).href);
  const {seed,execute,HccError}=M;
  const err=fn=>{try{fn();}catch(e){return {code:e instanceof HccError?e.code:'UNTYPED:'+e.message,reason:e.reason,message:e.message};}return {code:'NO_ERROR'};};
  const KEY='meas.survey.qrPublic';
  const base=(on=false)=>{let s=seed();s.guests??=[];if(on)s=execute(s,'owner',{type:'SETTING_SET',setting:KEY,value:true});return s;};
  const ADDR='https://hcc-hotel.test:5443';
  const withAddr=s=>execute(s,'owner',{type:'SETTING_SET',setting:'meas.survey.guestAddress',value:ADDR});
  const withCards=s=>execute(withAddr(s),'owner',{type:'MEAS_SURVEY_CARDS_ISSUE'});
  const tokenOf=(s,room)=>s.measX.surveyTokens[room];
  const ans=(o={})=>({type:'MEAS_SURVEY_PUBLIC',overall:5,cleanliness:4,staff:5,value:4,recommend:9,consent:true,...o});
  const open=()=>withCards(base(true));
  const CLOSED='The survey is closed.',LIMITED='Too many answers just now. Please wait a few minutes and try again.',THANKS='Thank you. Your answers were received.';

  // ── the switch ──
  test(T+'the switch meas.survey.qrPublic is an Owner-only Master configuration boolean, default OFF, in the measure group',()=>{
    const d=M.cfgGroupDefs(seed(),'measure').find(x=>x.key===KEY);
    assert.ok(d,'registered');assert.equal(d.type,'boolean');assert.equal(d.default,false);assert.equal(d.approver,'Owner');
    assert.equal(M.gsvQrPublicOn(seed()),false,'off in a new state');
    assert.equal(M.gsvQrPublicOn(base(true)),true);
    for(const uid of ['manager','reception','techadmin'])assert.equal(err(()=>execute(seed(),uid,{type:'SETTING_SET',setting:KEY,value:true})).code,'FORBIDDEN',uid);
    assert.ok(M.MEAS_OTHER.includes(KEY));
  });
  test(T+'server and prototype pin the same literals (switch key, 300, 5 per token, the three sentences)',()=>{
    const cs=readFileSync(new URL('../../08 Production/src/Hcc.Operations/Meas/GuestRules.cs',import.meta.url),'utf8');
    assert.match(cs,new RegExp(`QrPublicSwitch = "${KEY.replace(/\./g,'\\.')}"`));
    assert.match(cs,new RegExp(`PublicCommentMax = ${M.GSV_PUBLIC_COMMENT_MAX}\\b`));assert.match(cs,new RegExp(`QrTokenMax = ${M.GSV_QR_TOKEN_LIMIT.max}\\b`));
    assert.match(cs,new RegExp(`QrWindowMinutes = ${M.GSV_QR_TOKEN_LIMIT.windowMinutes}\\b`));
    assert.ok(cs.includes(`PublicClosedMessage = "${M.GSV_PUBLIC_CLOSED}"`));assert.ok(cs.includes(`PublicThanks = "${M.GSV_PUBLIC_THANKS}"`));
    const ep=readFileSync(new URL('../../08 Production/src/Hcc.Api/Endpoints/QrSurveyEndpoints.cs',import.meta.url),'utf8');
    assert.ok(ep.includes(M.GSV_PUBLIC_LIMITED),'the 429 sentence');
    const cat=readFileSync(new URL('../../08 Production/src/Hcc.Application/Configuration/MeasurementCatalogue.cs',import.meta.url),'utf8');
    assert.match(cat,new RegExp(`Flag\\("${KEY.replace(/\./g,'\\.')}", "[^"]*", false\\)`),'default false on the server');
  });

  // ── OFF refuses and stores nothing; the signed-in paths keep working ──
  test(T+'switch OFF: the public command is refused as closed, nothing is stored, the desk and signed-in paths still work',()=>{
    let s=withCards(base(false));const tok=tokenOf(s,'105');assert.ok(tok);
    const before=JSON.stringify(s.measX);
    const e=err(()=>execute(s,'owner',ans({token:tok})));assert.deepEqual([e.code,e.message],['NOT_FOUND',CLOSED]);
    assert.equal(JSON.stringify(s.measX),before,'state untouched');
    s=execute(s,'reception',{type:'MEAS_SURVEY_ADD',via:'desk',overall:5,cleanliness:4,staff:5,value:4,recommend:9,consent:true,id:'D-1'});assert.equal(s.measX.surveys.at(-1).via,'desk');
    s=execute(s,'housekeeper',{type:'MEAS_SURVEY_ADD',via:'qr',overall:5,cleanliness:4,staff:5,value:4,recommend:9,consent:true,id:'Q-1'});assert.equal(s.measX.surveys.at(-1).via,'qr');
  });
  test(T+'the measurement item meas.guest.survey (or its pack) switched off: the public route answers closed too',()=>{
    let s=open();const tok=tokenOf(s,'105');
    s=execute(s,'owner',{type:'MEAS_ITEM_SET',setting:'meas.guest.survey',on:false});
    assert.equal(M.gsvQrPublicOn(s),false);
    const e=err(()=>execute(s,'owner',ans({token:tok})));assert.deepEqual([e.code,e.message],['NOT_FOUND',CLOSED]);
    assert.equal(s.measX.surveys?.length??0,0);
    let p=open();p=execute(p,'owner',{type:'MEAS_PACK_SET',pack:'guest',on:false});
    assert.equal(err(()=>execute(p,'owner',ans({token:tokenOf(p,'105')}))).message,CLOSED);
  });

  // ── the cards (one token per room) ──
  test(T+'cards: one 22-character token per room, only the Owner / Manager make them, repeat makes none, renew replaces one',()=>{
    let s=withAddr(base(true));
    for(const uid of ['reception','housekeeper','supervisor','cashier'])assert.equal(err(()=>execute(s,uid,{type:'MEAS_SURVEY_CARDS_ISSUE'})).code,'FORBIDDEN',uid);
    s=execute(s,'manager',{type:'MEAS_SURVEY_CARDS_ISSUE'});
    const ids=s.rooms.map(r=>r.id),toks=ids.map(id=>tokenOf(s,id));
    assert.ok(toks.every(t=>/^[A-Za-z0-9_-]{22}$/.test(t)),'shape');assert.equal(new Set(toks).size,ids.length,'distinct');
    const again=execute(s,'owner',{type:'MEAS_SURVEY_CARDS_ISSUE'});assert.deepEqual(again.measX.surveyTokens,s.measX.surveyTokens,'nothing replaced');
    const old=tokenOf(s,'105');const n=execute(s,'owner',{type:'MEAS_SURVEY_CARDS_ISSUE',rotate:['105']});
    assert.notEqual(tokenOf(n,'105'),old);assert.equal(tokenOf(n,'106'),tokenOf(s,'106'));
    const before=JSON.stringify(n.measX.surveys??[]);const x=execute(n,'owner',ans({token:old}));assert.equal(JSON.stringify(x.measX.surveys??[]),before,'the renewed-out card stores nothing');
    assert.equal(err(()=>execute(s,'owner',{type:'MEAS_SURVEY_CARDS_ISSUE',rotate:['999']})).message,'Room 999 was not found.');
  });

  // ── happy path: the answer lands in the existing capture ──
  test(T+'switch ON, valid token: one survey via qr with the room TYPE only (no room, stay, booking or person), counted by the satisfaction report',()=>{
    let s=open();const tok=tokenOf(s,'105'),type=s.rooms.find(r=>r.id==='105').type;
    const clock=s.clock;
    s=execute(s,'housekeeper',ans({token:tok,id:'P-1',comment:'Quiet room, friendly staff',breakfast:4}));
    const before1=M.runReport(s,'owner','rpt.guests.satisfaction',{month:s.clock.slice(0,7)},{all:true}).rows.find(x=>x.kind==='row').cells.responses;
    assert.equal(before1,1,'the satisfaction report counts the public answer');
    const r=s.measX.surveys.at(-1);
    assert.deepEqual(Object.keys(r).sort(),['at','breakfast','cleanliness','comment','consent','id','overall','recommend','roomType','staff','value','via']);
    assert.deepEqual([r.via,r.roomType,r.overall,r.recommend,r.consent,r.comment,r.at,r.id],['qr',type,5,9,true,'Quiet room, friendly staff',clock,'qr-P-1']);
    assert.equal(r.booking,undefined);assert.equal(r.enteredBy,undefined);
    assert.equal(M.gsvSurveyNps(s.measX.surveys.filter(x=>x.id==='qr-P-1')),Math.round(100),'one promoter');
    const dup=execute(s,'owner',ans({token:tok,id:'P-1'}));assert.equal(dup.measX.surveys.length,s.measX.surveys.length,'same client id = same answer');
  });
  test(T+'unknown, malformed, empty and other-shaped tokens get the SAME answer as a valid one, store nothing, and say nothing about rooms',()=>{
    const s=open();const good=execute(s,'owner',ans({token:tokenOf(s,'105'),id:'A'}));
    const msgs=[];
    for(const t of ['Zz9_-aaaaaaaaaaaaaaaaaa','short','',undefined,'x'.repeat(40),'../etc/passwd','105',tokenOf(s,'105')+'x']){
      const e=err(()=>{const n=execute(s,'owner',ans({token:t,id:'U'}));msgs.push(n.measX.surveys?.length??0);});
      assert.equal(e.code,'NO_ERROR',String(t));
    }
    assert.ok(msgs.every(n=>n===0),'nothing stored for any of them');assert.equal(good.measX.surveys.length,1);
    const detail=M.execute.length; void detail;
  });

  // ── rate limit ──
  test(T+'rate limit: 5 answers from one token inside 10 minutes are accepted, the 6th is refused (RESTRICTED, MEAS_RATE_LIMIT); another token and a later window are fine',()=>{
    let s=open();const a=tokenOf(s,'105'),b=tokenOf(s,'106');
    for(let i=0;i<M.GSV_QR_TOKEN_LIMIT.max;i++){s=execute(s,'owner',ans({token:a,id:'R'+i}));}
    const e=err(()=>execute(s,'owner',ans({token:a,id:'R-x'})));assert.deepEqual([e.code,e.reason,e.message],['RESTRICTED','MEAS_RATE_LIMIT',LIMITED]);
    assert.equal(s.measX.surveys.length,5);
    s=execute(s,'owner',ans({token:b,id:'B1'}));assert.equal(s.measX.surveys.length,6,'another room is not limited');
    s.clock=M.gsvAddMinutes(s.clock,M.GSV_QR_TOKEN_LIMIT.windowMinutes+1);s=execute(s,'owner',ans({token:a,id:'R-later'}));assert.equal(s.measX.surveys.length,7);
  });
  test(T+'rate limit: an UNKNOWN token is limited exactly like a valid one (same refusal), so the limit does not reveal which tokens exist',()=>{
    let s=open();const bogus='Zz9_-aaaaaaaaaaaaaaaaaa';
    for(let i=0;i<M.GSV_QR_TOKEN_LIMIT.max;i++){s=execute(s,'owner',ans({token:bogus,id:'U'+i}));}
    const e=err(()=>execute(s,'owner',ans({token:bogus,id:'U-x'})));assert.deepEqual([e.code,e.reason,e.message],['RESTRICTED','MEAS_RATE_LIMIT',LIMITED]);
    assert.equal(s.measX.surveys?.length??0,0);
  });

  // ── no personal data, comment limit ──
  test(T+'comment: 300 characters are kept, 301 are refused; whitespace around the comment is trimmed first',()=>{
    const s=open();const tok=tokenOf(s,'105');
    const ok=execute(s,'owner',ans({token:tok,id:'C1',comment:'  '+'a'.repeat(300)+'  '}));assert.equal(ok.measX.surveys.at(-1).comment.length,300);
    const e=err(()=>execute(s,'owner',ans({token:tok,id:'C2',comment:'a'.repeat(301)})));assert.deepEqual([e.code,e.reason,e.message],['VALIDATION','MEAS_VALIDATION','The comment is at most 300 characters.']);
    const bad=execute(s,'owner',ans({token:'Zz9_-aaaaaaaaaaaaaaaaaa',id:'C3',comment:'a'.repeat(300)}));assert.equal(bad.measX.surveys?.length??0,0);
    assert.equal(err(()=>execute(s,'owner',ans({token:'Zz9_-aaaaaaaaaaaaaaaaaa',id:'C4',comment:'a'.repeat(301)}))).reason,'MEAS_VALIDATION','same refusal for an unknown token');
  });
  test(T+'personal data: name, phone, e-mail, room, stay, booking, ID fields are refused (MEAS_ID_DATA), an ID number in the comment is refused, consent is required',()=>{
    const s=open();const tok=tokenOf(s,'105');
    for(const f of ['name','guest','phone','mobile','email','room','stay','booking','idNumber','aadhaar','address','photo']){
      const e=err(()=>execute(s,'owner',ans({token:tok,[f]:'x'})));assert.deepEqual([e.code,e.reason,f],['VALIDATION','MEAS_ID_DATA',f],f+' '+e.message);
    }
    assert.equal(err(()=>execute(s,'owner',ans({token:tok,comment:'My Aadhaar is 2345 6789 0124'}))).reason,'MEAS_ID_DATA');
    assert.equal(err(()=>execute(s,'owner',ans({token:tok,consent:false}))).reason,'MEAS_NO_CONSENT');
    assert.equal(err(()=>execute(s,'owner',ans({token:tok,overall:6}))).reason,'MEAS_VALIDATION');
    assert.equal(err(()=>execute(s,'owner',ans({token:tok,recommend:11}))).reason,'MEAS_VALIDATION');
    assert.equal(s.measX.surveys?.length??0,0);
  });
  test(T+'CSV formula guard: a stored comment that starts with = is kept as typed and is neutralised on the way out (csvSafe)',()=>{
    const s=open();const n=execute(s,'owner',ans({token:tokenOf(s,'105'),id:'F1',comment:'=HYPERLINK("http://x.test")'}));
    const c=n.measX.surveys.at(-1).comment;assert.equal(c,'=HYPERLINK("http://x.test")');assert.equal(M.csvSafe(c),"'"+c);
  });

  // ── token scheme / security ──
  test(T+'the token never reaches a survey row, the audit text or a report; the public command has no room, stay or booking input and no read of hotel data',()=>{
    const s=open();const tok=tokenOf(s,'105');const n=execute(s,'owner',ans({token:tok,id:'S1'}));
    assert.ok(!JSON.stringify(n.measX.surveys).includes(tok));assert.ok(!JSON.stringify(n.audit??[]).includes(tok));
    const h=readFileSync(new URL('../src/services/mock/handlers/meas-guest.ts',import.meta.url),'utf8');
    const block=h.slice(h.indexOf('const MEAS_SURVEY_PUBLIC'),h.indexOf('const MEAS_SURVEY_CARDS_ISSUE'));
    assert.doesNotMatch(block,/bookings|k\.b\(|\.guests|\.lines|receipts/,'the public handler reads no booking, guest or money');
  });
  test(T+'surveyTokenFromHash: only #/survey/<shape-checked token> is a survey address; anything else opens the app',()=>{
    const t='AbC-_9xyzAbC-_9xyz1234';
    assert.equal(M.surveyTokenFromHash('#/survey/'+t),t);assert.equal(M.surveyTokenFromHash('#/survey/'+t+'?x=1'),t);
    assert.equal(M.surveyTokenFromHash('#/survey/short'),'');assert.equal(M.surveyTokenFromHash('#/survey/'),'');
    for(const h of ['','#','#/reports','#/surveys/'+t,'#survey/'+t])assert.equal(M.surveyTokenFromHash(h),undefined,h);
    assert.equal(M.surveyCardUrl('https://hotel.example:5443/#/x','TOK'),'https://hotel.example:5443/#/survey/TOK');
  });

  // ── the page ──
  test(T+'page: five questions from the staff form, no name / phone / e-mail / ID input, comment capped at 300, consent box, closed and thank-you screens say the exact words',()=>{
    const f=UIM.view('form');
    assert.equal((f.match(/role="radiogroup"/g)||[]).length,6,'four scores + breakfast + recommend');
    assert.match(f,/How likely are you to recommend us\?/);assert.match(f,/Overall stay/);assert.match(f,/Cleanliness/);assert.match(f,/Staff and service/);assert.match(f,/Value for money/);
    assert.match(f,/<textarea[^>]*maxLength="300"|<textarea[^>]*maxlength="300"/i);
    const inputs=[...f.matchAll(/<(input|textarea|select)\b[^>]*>/gi)].map(m=>m[0]);
    assert.equal(inputs.length,2,'one textarea and one checkbox only');assert.ok(inputs.some(x=>/type="checkbox"/.test(x)));
    assert.doesNotMatch(f,/type="(text|tel|email|number|password)"/);assert.doesNotMatch(f,/name="(name|phone|mobile|email|room|booking|id)"/);
    assert.match(f,/We do not ask for your name, phone number or any ID/);
    assert.match(UIM.view('closed'),new RegExp(CLOSED.replace('.','\\.')));assert.doesNotMatch(UIM.view('closed'),/<form/);
    assert.match(UIM.view('thanks'),/Thank you\. Your answers were received\./);assert.doesNotMatch(UIM.view('thanks'),/<form/);
    assert.match(UIM.view('form','Too many'),/role="alert"[^>]*>Too many/);assert.match(UIM.view('loading'),/Just a moment/);
    assert.doesNotMatch(f+UIM.view('closed'),/₹|Rs\.? ?\d|room \d|Room \d/,'no money and no room on the page');
  });
  test(T+'page styles: 48 px targets, 16 px text, one column, no sideways scroll rules, tokens only (no hex)',()=>{
    const css=readFileSync('src/styles/v22-fixes.css','utf8');const b=css.slice(css.indexOf('/* SF3-QRSURVEY'),css.indexOf('/* /SF3-QRSURVEY */'));
    assert.ok(b.length>200);assert.match(b,/\.qs-page\{[^}]*font-size:16px/);assert.match(b,/\.qs-form \.btn,\.qs-send\{min-height:48px;font-size:16px\}/);
    assert.match(b,/\.qs-page \*\{box-sizing:border-box;max-width:100%\}/);assert.match(b,/\.qs-form textarea\{width:100%;font-size:16px/);
    assert.doesNotMatch(b.replace(/\/\*[\s\S]*?\*\//g,''),/#[0-9a-fA-F]{3,8}\b/,'no hex colour');
    const sf=readFileSync('src/features/services/SurveyForm.tsx','utf8');assert.match(sf,/minWidth:48,minHeight:48/,'every score button is 48 px');
    assert.match(sf,/flexWrap:'wrap'/,'11 buttons wrap at 360 px instead of scrolling');
  });
  test(T+'staff card sheet: the Owner / Manager see one card per room with an inline QR image and the address; no cards yet = an empty state',()=>{
    assert.match(UIM.cards(withAddr(base(true)),'owner'),/No cards yet/);
    const s=open();const html=UIM.cards(s,'manager');
    assert.equal((html.match(/class="qs-card"/g)||[]).length,s.rooms.length);assert.match(html,/<svg[^>]*aria-label="QR code"/);assert.match(html,new RegExp('hcc-hotel.test:5443/#/survey/'+tokenOf(s,'105')));
    assert.match(html.replace(/<!-- -->/g,''),/guest page is <strong>open<\/strong>/);assert.match(UIM.cards(withCards(base(false)),'owner').replace(/<!-- -->/g,''),/guest page is <strong>closed<\/strong>/);
  });
  test(T+'sync: MEAS_SURVEY_CARDS_ISSUE maps to MeasSurveyCardsIssue; the loader turns surveyCards into surveyTokens; the guest page has no staff mapper',async()=>{
    const calls=[];const api={command:async(t,b)=>{calls.push([t,b]);}};
    const cmd=M.measGuest.commands.find(c=>c.type==='MEAS_SURVEY_CARDS_ISSUE');assert.ok(cmd);
    await cmd.send({cmd:{type:'MEAS_SURVEY_CARDS_ISSUE',rotate:['105',' ','106']},api,key:'k1'});assert.deepEqual(calls,[['MeasSurveyCardsIssue',{rotateRooms:['105','106']}]]);
    assert.ok(M.measGuest.unmapped.MEAS_SURVEY_PUBLIC);assert.ok(!M.measGuest.commands.some(c=>c.type==='MEAS_SURVEY_PUBLIC'));
    const v=M.measXFromServer({surveyCards:[{room:'105',roomType:'Deluxe',token:'T1'}]});assert.deepEqual(v.surveyTokens,{'105':'T1'});
    assert.equal(M.measXFromServer({}).surveyTokens,undefined,'other roles get none');
  });

  // ── screens pass (stage D, findings F3, F6, F7) ──
  test(T+'SCREENS F3: the guest page has no control under 48 px and no text under 16 px (the consent box is a 48 px target)',()=>{
    const css=readFileSync('src/styles/v22-fixes.css','utf8');
    const rule=sel=>{const i=css.indexOf(sel+'{');assert.ok(i>=0,sel);return css.slice(i,css.indexOf('}',i));};
    const chk=rule('.qs-form label.check input');assert.match(chk,/width:48px/);assert.match(chk,/height:48px/);
    assert.match(css,/\.qs-form label\.check\{align-items:center;min-height:48px\}/);
    const page=css.slice(css.indexOf('.qs-page{'),css.indexOf('.qs-cards{'));
    for(const m of page.matchAll(/font-size:(\d+)px/g))assert.ok(+m[1]>=16,'guest page rule below 16 px: '+m[0]);
    assert.match(rule('.qs-form .btn,.qs-send'),/min-height:48px/);
  });
  test(T+'SCREENS F6: the card sheet intro follows the switch (open: says it is open; closed: says it waits for the Owner)',()=>{
    const strip=h=>h.replace(/<!-- -->/g,'');
    const off=strip(UIM.cards(withCards(base(false)),'owner')),on=strip(UIM.cards(withCards(base(true)),'owner'));
    assert.match(off,/guest page is <strong>closed<\/strong> until the Owner switches/);assert.doesNotMatch(off,/guest page is <strong>open/);
    assert.match(on,/guest page is <strong>open<\/strong>: guests can answer without signing in/);assert.doesNotMatch(on,/until the Owner switches/);assert.doesNotMatch(on,/stays open/);
  });
  test(T+'SCREENS F7: no Master configuration help text starts with a project or lane code',()=>{
    const src=readFileSync('src/domain/streams/measure.ts','utf8');
    for(const m of src.matchAll(/help:'([^']|\\')*'/g))assert.doesNotMatch(m[0],/help:'(SF\d|[A-D]\d\b|D-\d|DEC-|lane\b)|\(D-4\)|owner answer|contract §/,m[0].slice(0,60));
  });
  // ── fix round 2 (re-check N1) ──
  test(T+'ROUND2 N1: in server mode the card sheet shows the day figures the server sent (7 accepted, 2 dropped), not 0',()=>{
    const s=open();const v=M.measXFromServer({surveyCards:[{room:'105',roomType:'Deluxe',token:tokenOf(s,'105'),acceptedToday:7,refusedToday:2}]});
    assert.equal(v.surveyInfo['105'].day,undefined,'the server sends no day: its figures are already today\'s');
    const html=UIM.cards({...s,measX:{...s.measX,surveyTokens:v.surveyTokens,surveyInfo:v.surveyInfo}},'owner').replace(/<!-- -->/g,'');
    assert.match(html,/7 accepted · 2 dropped over the daily cap/);
  });
  // ── fix round 1 (audit findings 1-5, notes 8 and 11) ──
  const PHONE='call me on 98765 43210',MAIL='mail asha.rao@example.com please';
  test(T+'FIX1: a reused key (same or other answers), an over-limit card and a retired card all end in the same thanks as an unknown token',()=>{
    let s=open();const good=tokenOf(s,'105'),bogus='Zz9_-aaaaaaaaaaaaaaaaaa';
    const a=execute(s,'owner',ans({token:good,id:'K'}));const again=execute(a,'owner',ans({token:good,id:'K',overall:1}));
    assert.equal(again.measX.surveys.length,1,'the reused key stored no second answer');
    assert.equal(again.measX.surveys.at(-1).overall,5);
    for(const t of [good,bogus])assert.equal(err(()=>execute(a,'owner',ans({token:t,id:'K',overall:1}))).code,'NO_ERROR');
    assert.equal(err(()=>execute(s,'owner',ans({token:bogus,id:'K',overall:1,name:'x'}))).reason,err(()=>execute(s,'owner',ans({token:good,id:'K2',overall:1,name:'x'}))).reason);
  });
  test(T+'FIX2: renewing retires the old card (counted for staff, same thanks, nothing stored); made / renewed / last used / attempts are kept per card; a confirmation precedes the renewal',()=>{
    let s=open();const old=tokenOf(s,'105');
    assert.ok(s.measX.surveyInfo['105'].made);assert.equal(s.measX.surveyInfo['105'].renewed,undefined);
    s=execute(s,'owner',ans({token:old,id:'F1'}));assert.equal(s.measX.surveyInfo['105'].last,M.gsvAddMinutes(s.clock,-1),'last used = the clock of that command');
    s=execute(s,'manager',{type:'MEAS_SURVEY_CARDS_ISSUE',rotate:['105']});
    const i=s.measX.surveyInfo['105'];assert.ok(i.renewed);assert.equal(i.retiredAttempts,0);assert.equal(s.measX.surveyRetired[old],'105');
    const n=s.measX.surveys.length;
    s=execute(s,'owner',ans({token:old,id:'F2'}));s=execute(s,'owner',ans({token:old,id:'F3'}));
    assert.equal(s.measX.surveyInfo['105'].retiredAttempts,2);assert.equal(s.measX.surveys.length,n,'nothing stored for the retired card');
    s=execute(s,'owner',ans({token:'Zz9_-aaaaaaaaaaaaaaaaaa',id:'F4'}));assert.equal(s.measX.surveyInfo['105'].retiredAttempts,2,'an unknown value is not counted');
    const html=UIM.cards(s,'owner');assert.match(html,/Old card tried/);assert.match(html,/2 times since the renewal/);assert.match(html,/accepted/);
    const c=UIM.confirm('105');assert.match(c,/Renew the card of room 105\?/);assert.match(c,/stops working at once/);assert.match(c,/Print the new card and put it in the room/);assert.match(c,/Yes, renew room 105/);assert.match(c,/No, keep it/);
    const src=readFileSync('src/features/services/QrSurvey.tsx','utf8');
    assert.match(src,/className="btn qs-renew"[^>]*onClick=\{\(\)=>setRenew\(r\.id\)\}/,'the card button only asks');
    assert.equal((src.match(/issue\(\[r\]\)/g)||[]).length,1,'the only renewal call is the confirmed one');assert.doesNotMatch(src,/issue\(\[r\.id\]\)/);
  });
  test(T+'FIX3: no cards while the guest-facing address is empty, localhost, a capacitor / file origin or not http(s); the sheet uses the configured address, not the browser address',()=>{
    const table=[['',M.GSV_ADDRESS_MISSING],['  ',M.GSV_ADDRESS_MISSING],['hcc-hotel:5443',M.GSV_ADDRESS_SCHEME],['capacitor://localhost',M.GSV_ADDRESS_SCHEME],['file:///E:/x.html',M.GSV_ADDRESS_SCHEME],
      ['http://localhost:4173/',M.GSV_ADDRESS_LOCAL],['https://127.0.0.1:5443',M.GSV_ADDRESS_LOCAL],['https://[::1]:5443',M.GSV_ADDRESS_LOCAL],['https://x.localhost',M.GSV_ADDRESS_LOCAL]];
    for(const [a,w] of table){assert.equal(M.gsvGuestAddressProblem(a),w,a);
      const s=a.trim()?execute(base(true),'owner',{type:'SETTING_SET',setting:'meas.survey.guestAddress',value:a}):base(true);
      const e=err(()=>execute(s,'owner',{type:'MEAS_SURVEY_CARDS_ISSUE'}));assert.deepEqual([e.code,e.reason,e.message],['VALIDATION','MEAS_ADDRESS',w],a);}
    for(const a of ['https://hcc-hotel:5443','http://192.168.1.20:5000/','https://hotel.example/app?x=1#h'])assert.equal(M.gsvGuestAddressProblem(a),undefined,a);
    assert.equal(M.gsvGuestBase('https://hotel.example/app?x=1#h'),'https://hotel.example/');
    const empty=UIM.cards(base(true),'owner');assert.match(empty,/Set the guest-facing address/);assert.match(empty,/<button[^>]*disabled[^>]*>Make the missing cards/);
    const src=readFileSync('src/features/services/QrSurvey.tsx','utf8').replace(/\/\/.*$/gm,'');assert.doesNotMatch(src.slice(src.indexOf('export function MeasSurveyCards')),/location\./,'the sheet never reads the browser address');
    const s=open();assert.match(UIM.cards(s,'owner'),/Guests will open <strong>https:\/\/hcc-hotel\.test:5443\/<\/strong>/);
  });
  test(T+'FIX4: a daily cap per card (default 20, Owner setting) counted in the saved state; over it the guest gets the same thanks, nothing is stored, the dropped answer is counted; a new day starts again',()=>{
    assert.equal(M.gsvDailyCap(seed()),20);
    let s=execute(open(),'owner',{type:'SETTING_SET',setting:'meas.survey.qrDailyCap',value:3});assert.equal(M.gsvDailyCap(s),3);
    const a=tokenOf(s,'105'),b=tokenOf(s,'106');
    for(let i=0;i<4;i++)s=execute(s,'owner',ans({token:a,id:'D'+i}));
    assert.equal(s.measX.surveys.length,3);const i0=s.measX.surveyInfo['105'];assert.deepEqual([i0.accepted,i0.refused],[3,1]);
    s=execute(s,'owner',ans({token:b,id:'E1'}));assert.equal(s.measX.surveys.length,4,'another card has its own count');
    assert.equal(err(()=>execute(s,'owner',{type:'SETTING_SET',setting:'meas.survey.qrDailyCap',value:0})).code,'VALIDATION');
    s.clock=M.gsvAddMinutes(s.clock,25*60);s=execute(s,'owner',ans({token:a,id:'D9'}));assert.equal(s.measX.surveys.length,5,'tomorrow the card counts from zero');
    assert.deepEqual([s.measX.surveyInfo['105'].accepted,s.measX.surveyInfo['105'].refused],[1,0]);
    const html=UIM.cards(s,'owner');assert.match(html,/1 accepted · 0 dropped over the daily cap/);
  });
  test(T+'NOTE 8: a malformed % escape in the address is not a token and does not throw (the page opens closed)',()=>{
    for(const h of ['#/survey/%E0','#/survey/%','#/survey/%ZZ%E0%A4'])assert.equal(M.surveyTokenFromHash(h),'',h);
  });
  test(T+'NOTE 11: a phone number or an e-mail in the comment is refused (MEAS_ID_DATA, the server\'s words); ordinary numbers pass',()=>{
    const s=open();const tok=tokenOf(s,'105');
    for(const c of [PHONE,MAIL,'0987654321','my number +91 98765-43210 thanks','(022) 2345 6789']){
      const e=err(()=>execute(s,'owner',ans({token:tok,comment:c})));assert.deepEqual([e.code,e.reason,e.message],['VALIDATION','MEAS_ID_DATA',M.GSV_CONTACT_IN_COMMENT],c);
      assert.equal(err(()=>execute(s,'owner',ans({token:'Zz9_-aaaaaaaaaaaaaaaaaa',comment:c}))).reason,'MEAS_ID_DATA','the same for an unknown token');}
    for(const c of ['Room 105 was great in 2026','Breakfast 7 to 10, 4 stars','Paid 1,250 for 2 nights','only 123456789 here'])assert.equal(M.gsvLooksLikeContact(c),false,c);
    const cs=readFileSync(new URL('../../08 Production/src/Hcc.Operations/Meas/GuestRules.cs',import.meta.url),'utf8');
    for(const lit of [M.GSV_CONTACT_IN_COMMENT,M.GSV_ADDRESS_MISSING,M.GSV_ADDRESS_SCHEME,M.GSV_ADDRESS_LOCAL])assert.ok(cs.includes(lit),lit.slice(0,40));
    assert.match(cs,new RegExp(`QrDailyCapDefault = ${M.GSV_QR_DAILY_CAP_DEFAULT}\\b`));assert.ok(cs.includes(`QrDailyCapKey = "${M.GSV_QR_DAILY_CAP_KEY}"`));assert.ok(cs.includes(`GuestAddressKey = "${M.GSV_GUEST_ADDRESS_KEY}"`));
  });

  // ── the QR code ──
  test(T+'QR encoder: Reed-Solomon of the standard worked example, the 8 format words, and a round trip through an independent decoder',()=>{
    assert.deepEqual(M.qrReedSolomon([32,91,11,120,209,114,220,77,67,64,236,17,236,17,236,17],10),[196,35,39,119,235,215,231,226,93,23]);
    const L=[0x77c4,0x72f3,0x7daa,0x789d,0x662f,0x6318,0x6c41,0x6976];
    for(let m=0;m<8;m++)assert.equal(M.qrFormatBits(m),L[m],'format bits level L mask '+m);
    for(const text of ['https://hotel.example/#/survey/AbC-_9xyzAbC-_9xyz1234','x','https://192.168.1.20:5443/#/survey/AbC-_9xyzAbC-_9xyz1234','é'.repeat(60),'a'.repeat(134)]){
      const m=M.qrEncode(text);assert.equal(decodeQr(m),text,text.slice(0,30));
    }
    assert.throws(()=>M.qrEncode('a'.repeat(135)));
    const svg=M.qrSvg('https://hotel.example/#/survey/AbC-_9xyzAbC-_9xyz1234',100);assert.match(svg,/^<svg[^>]*viewBox="0 0 (\d+) \1"/);assert.doesNotMatch(svg,/#[0-9a-f]{3,6}/i);
    // a damaged module breaks the decode (the decoder really checks the Reed-Solomon syndromes)
    const m=M.qrEncode('https://hotel.example/#/survey/AbC-_9xyzAbC-_9xyz1234');m[m.length-1][m.length-1]=!m[m.length-1][m.length-1];m[m.length-3][m.length-3]=!m[m.length-3][m.length-3];
    assert.notEqual(safe(()=>decodeQr(m)),'https://hotel.example/#/survey/AbC-_9xyzAbC-_9xyz1234');
  });
}

import {writeFile} from 'node:fs/promises';
const writeFile2=(p,c)=>writeFile(p,c);
const safe=f=>{try{return f();}catch(e){return 'ERR:'+e.message;}};

// ───────────────── an independent QR decoder for the test (level L, versions 1-6, byte mode) ─────────────────
function decodeQr(m){
  const n=m.length,v=(n-17)/4;
  const exp=[],log=[];{let x=1;for(let i=0;i<255;i++){exp[i]=x;log[x]=i;x<<=1;if(x&256)x^=0x11d;}for(let i=255;i<512;i++)exp[i]=exp[i-255];}
  const mul=(a,b)=>a&&b?exp[log[a]+log[b]]:0;
  // function-pattern map, rebuilt from the standard's geometry
  const fn=Array.from({length:n},()=>Array(n).fill(false));
  const box=(x0,y0,x1,y1)=>{for(let y=y0;y<=y1;y++)for(let x=x0;x<=x1;x++)if(x>=0&&y>=0&&x<n&&y<n)fn[y][x]=true;};
  box(0,0,8,8);box(n-8,0,n-1,8);box(0,n-8,8,n-1);box(6,0,6,n-1);box(0,6,n-1,6);
  const AC=[0,18,22,26,30,34][v-1];if(v>1)box(AC-2,AC-2,AC+2,AC+2);
  // format word: first copy around the top-left finder
  let f=0;const pos=[[8,0],[8,1],[8,2],[8,3],[8,4],[8,5],[8,7],[8,8],[7,8],[5,8],[4,8],[3,8],[2,8],[1,8],[0,8]];
  pos.forEach(([x,y],i)=>{if(m[y][x])f|=1<<i;});
  let mask=-1;for(let k=0;k<8;k++){let d=(1<<3)|k,r=d;for(let i=0;i<10;i++)r=(r<<1)^((r>>>9)*0x537);if((((d<<10)|r)^0x5412)===f)mask=k;}
  if(mask<0)throw new Error('format');
  const MF=[(r,c)=>(r+c)%2===0,r=>r%2===0,(r,c)=>c%3===0,(r,c)=>(r+c)%3===0,(r,c)=>(Math.floor(r/2)+Math.floor(c/3))%2===0,(r,c)=>(r*c)%2+(r*c)%3===0,(r,c)=>((r*c)%2+(r*c)%3)%2===0,(r,c)=>((r+c)%2+(r*c)%3)%2===0];
  const bits=[];
  for(let right=n-1;right>=1;right-=2){if(right===6)right=5;
    for(let vert=0;vert<n;vert++)for(let j=0;j<2;j++){const x=right-j,up=((right+1)&2)===0,y=up?n-1-vert:vert;if(!fn[y][x])bits.push(m[y][x]!==MF[mask](y,x)?1:0);}}
  const T={1:[26,19,7,1],2:[44,34,10,1],3:[70,55,15,1],4:[100,80,20,1],5:[134,108,26,1],6:[172,136,18,2]}[v];const [total,dataCw,ec,blocks]=T;
  const cw=[];for(let i=0;i<total;i++){let b=0;for(let k=0;k<8;k++)b=b<<1|bits[i*8+k];cw.push(b);}
  const per=dataCw/blocks,data=[];
  for(let b=0;b<blocks;b++){const blk=[];for(let i=0;i<per;i++)blk.push(cw[i*blocks+b]);const e=[];for(let i=0;i<ec;i++)e.push(cw[per*blocks+i*blocks+b]);
    const all=[...blk,...e];for(let i=0;i<ec;i++){let s=0;for(const c of all)s=mul(s,exp[i])^c;if(s!==0)throw new Error('syndrome '+i);}data.push(...blk);}
  const bs=[];for(const c of data)for(let k=7;k>=0;k--)bs.push((c>>k)&1);
  const take=(len,at)=>{let x=0;for(let i=0;i<len;i++)x=x<<1|bs[at+i];return x;};
  if(take(4,0)!==4)throw new Error('mode');const len=take(8,4);const out=[];for(let i=0;i<len;i++)out.push(take(8,12+8*i));
  return new TextDecoder().decode(new Uint8Array(out));
}
