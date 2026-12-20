// Front desk area (W4-1): guests, registration, check-in / check-out, room move / extend / shorten, guest profile edits.
// (Bookings, BOOK, CHANGE_DATES, CANCEL, CONFIRM live in sync/reservations.ts; customers 360 is derived from `bookings` + `guests`.)
// Server: GET /guests (W4-1 list), POST /commands/RegisterGuest, CheckIn, CheckoutStay, MoveRoom, ExtendStay, ShortenStay,
// EarlyDeparture, SaveGuestProfile (W4-1).
//
//   loaders   guests ← GET /guests (all pages, 500 each, at most 10 pages). Masked values stay masked ("Restricted", ••••1041); the full ID
//             number is never loaded ("Show ID" calls RevealGuestId directly — see guestid.ts).
//   commands  REGISTER   → RegisterGuest (guest draft, or only the chosen guestId; reservation + guest versions from the load)
//             CHECKIN    → CheckIn
//             CHECKOUT   → CheckoutStay (stay version; companyCreditApprovalId when the command carries one). Folio settlement is
//                          enforced by the server (money area W4-3 may take this mapper over — one type, one owner). Then IssueInvoice
//                          (step "invoice"); if that is refused the checkout still counts: reload + `warning` (W4 D1).
//             MOVE       → Confirmed/Held booking: AmendReservation (room and/or departure, tariff kept);
//                          In house: MoveRoom (step "room") then ExtendStay / ShortenStay (step "depart") with the stay version
//                          returned by the first call.
//             STAY_EARLY_DEPARTURE → EarlyDeparture (A02b-02): an in-house guest leaves today, the remaining nights are released and CheckoutStay
//                          can follow. The reason is required (ShortenStay refuses today's date). Same stay version as MOVE.
//             GUEST_SAVE → with a booking and `verified`: RegisterGuest; otherwise SaveGuestProfile (create / edit, versioned).
//   Customers 360 has no command of its own in the prototype (read only); the server's CRM commands (tags, notes, consent, merge)
//   have no prototype screen yet — see `unmapped`.
import {paperBody} from './paper-invoice'; // PAP lanes 1-2
import {PAPER_TEXT} from '../../domain/streams/paper-invoice'; // PAP FIX1
import type {Command,State} from '../../services/mock';
import {HccClientError} from '../errors';
import {isIsoDate} from '../wire';
import type {SyncArea,LoaderCtx,CommandCtx,SliceKey} from './types';
import {serverId} from './map';
import {allPages,bookingOf,roomIdOf,versionOf,type SrvGuestPage} from './frontdesk/shared';
import {companyCreditApprovalId,issueInvoiceAfterCheckout,invoiceStepWarning,FOLIO_SLICES} from './money';
import {creditAccountsFromServer} from './lfmoney';
import {sfIsSplit} from '../../domain/streams/folio-split'; // F8C-SYNC
import {sfCheckoutCreditApprovals,sfInvoiceWarning,type SrvCheckoutResult} from './money-split'; // F8C-SYNC

type Guest=NonNullable<State['guests']>[number];

async function loadGuests(c:LoaderCtx):Promise<Guest[]>{
  const items=await allPages(async page=>{const r=await c.api.get<SrvGuestPage>('/guests',{page,pageSize:500});return {items:r.items,total:r.total};});
  const credit=c.mayRead('GET /guests/credit')?creditAccountsFromServer(await c.api.get<Parameters<typeof creditAccountsFromServer>[0]>('/guests/credit').catch(()=>[])):new Map();   // LF-finish: money roles only
  return items.map(g=>{
    const id=String(g.guestId);c.ids.learn('guest',id,g.guestId);c.ids.setVersion('guest',id,g.version);
    const out:Guest={id,name:g.name,phone:g.phone,email:g.email??'',address:g.address??'',nationality:g.nationality,idType:g.idType??'',idLast4:g.idLast4??'',
      preferences:g.preferences??'',notes:g.notes??'',party:g.party.map(p=>{const m:Guest['party'][number]={name:p.name,ageBand:p.ageBand,relation:p.relation??''}; // DEC-193: the member's own ID, masked (never the number)
        if(p.idType)m.idType=p.idType;if(p.idLast4&&/^[0-9A-Za-z]{4}$/.test(p.idLast4))m.idLast4=p.idLast4;return m;}),verified:g.verified,
      origin:g.origin==='auto'?'auto':'manual',version:1};
    const ca=credit.get(id);if(ca)out.creditAccount=ca;
    if(g.company)out.company=g.company;if(g.gstin)out.gstin=g.gstin;
    if(g.dob)out.dob=String(g.dob).slice(0,10);   // LG: returned only to contact-detail readers (LG-R5)
    return out;
  }).sort((a,b)=>Number(a.id)-Number(b.id));
}

const MASKED=/[•*]/;
/** Guest draft (prototype) → GuestDraftDto. A masked placeholder ("Restricted") is never sent back as a value. */
function guestDto(d:Record<string,unknown>):Record<string,unknown>{
  const s=(v:unknown)=>{const t=String(v??'').trim();return t===''||t==='Restricted'?undefined:t;};
  // DEC-193: per member ID type + number (write-only on the server; blank number = keep the stored one when the member keeps name and ID type).
  const party=Array.isArray(d.party)?(d.party as {name?:unknown;ageBand?:unknown;relation?:unknown;idType?:unknown;idNumber?:unknown}[]).map(p=>({name:String(p.name??''),ageBand:String(p.ageBand??''),relation:s(p.relation),
    idType:s(p.idType),idNumber:MASKED.test(String(p.idNumber??''))?undefined:s(p.idNumber)})):undefined;
  return {name:s(d.name),phone:s(d.phone),email:s(d.email),address:s(d.address),nationality:s(d.nationality),idType:s(d.idType),idLast4:s(d.idLast4),
    company:s(d.company),gstin:s(d.gstin),preferences:s(d.preferences),notes:s(d.notes),party,idNumber:s(d.idNumber),
    // LG-R6: dob omitted = the server keeps the stored date; an explicit empty value clears it.
    dob:d.dob===undefined||d.dob===null?undefined:String(d.dob).trim()};
}
const maskedContact=(d:Record<string,unknown>)=>MASKED.test(String(d.phone??''))||MASKED.test(String(d.email??''));
const MASK_MSG='Contact details are hidden for your role — ask someone with guest-registration access to save this profile.';

/** LF-DESK (A3–A6): the desk fields of a CHECKIN command on the wire (CheckInRequest PurposeCode / VehicleNo / VehicleType / CheckoutBasis / FormC / Desk). */
export function deskCheckInFields(cmd:Record<string,unknown>):Record<string,unknown>{
  const out:Record<string,unknown>={};
  if(cmd.purpose)out.purposeCode=String(cmd.purpose);
  const v=cmd.vehicle as {no?:string;type?:string}|undefined;if(v?.no){out.vehicleNo=v.no;if(v.type)out.vehicleType=v.type;}
  if(cmd.checkoutBasis)out.checkoutBasis=String(cmd.checkoutBasis);
  if(cmd.formC&&typeof cmd.formC==='object')out.formC=cmd.formC;
  if(cmd.desk===true)out.desk=true;
  return out;
}
const stayIdOf=(c:Pick<CommandCtx,'ids'>,bookingId:string)=>{
  const s=c.ids.server('stay',bookingId);
  if(s===undefined)throw new HccClientError('VALIDATION','This stay is not in house on the server. Refresh and try again.');
  return s;
};

/** Booking edit from the stay dialogs: Confirmed/Held → AmendReservation; In house → MoveRoom + ExtendStay/ShortenStay. */
async function move(c:CommandCtx):Promise<void>{
  const cmd=c.cmd,id=String(cmd.id),b=bookingOf(c,id),room=String(cmd.room),departure=String(cmd.departure);
  if(b.status==='Confirmed'||b.status==='Held'){
    const roomId=await roomIdOf(c,room,b.arrival,departure);
    await c.api.command('AmendReservation',{reservationId:serverId(id,'Booking'),arrival:b.arrival,departure,roomId,priceDecision:'keep'},{expectedVersion:versionOf(c,'booking',id,'Booking')});
    return;
  }
  if(b.status!=='In house')throw new HccClientError('VALIDATION','Only a confirmed, held or in-house stay can be changed here.');
  const stayId=stayIdOf(c,id);let ver=versionOf(c,'stay',id,'Stay');
  const reason=String(cmd.reason??'').trim();
  if(room!==b.room){
    const toRoomId=await roomIdOf(c,room,c.state.date,departure);
    const r=await c.api.command<{stayVersion:string}>('MoveRoom',{stayId,toRoomId,reason:reason||'Room move',rateDecision:'keep'},{expectedVersion:ver,step:'room'});
    ver=r.stayVersion||ver;
  }
  if(departure!==b.departure){
    const longer=departure>b.departure;
    await c.api.command(longer?'ExtendStay':'ShortenStay',
      longer?{stayId,newDeparture:departure,...(reason?{reason}:{}),rateDecision:'keep'}:{stayId,newDeparture:departure,reason:reason||'Stay shortened'},{expectedVersion:ver,step:'depart'});
  }
}

export const frontdesk:SyncArea={
  id:'frontdesk',
  loaders:[{slice:'guests',requires:['reservations','checkin','checkout','billing'],reads:['GET /guests'],load:loadGuests}],
  commands:[{
    // LF-DESK (A5, A6): the Form C of an in-house stay, and the late check-out charge posted before the checkout
    type:'STAY_FORM_C',reload:['bookings'],
    async send(c){const id=String(c.cmd.id);bookingOf(c,id);await c.api.command('SaveStayFormC',{stayId:stayIdOf(c,id),formC:c.cmd.formC});},
  },{
    type:'STAY_LATE_CHARGE',reload:['bookings'], // LF-int: posts a folio charge, raises no approval (keeps the frontdesk area self-contained)
    async send(c){const id=String(c.cmd.id);bookingOf(c,id);
      await c.api.command('PostLateCheckoutCharge',{stayId:stayIdOf(c,id),expectedVersion:versionOf(c,'stay',id,'Stay'),charge:String(c.cmd.charge??''),reason:c.cmd.reason?String(c.cmd.reason):undefined});},
  },{
    type:'REGISTER',reload:['bookings','guests'],
    precheck:cmd=>cmd.guest&&typeof cmd.guest==='object'&&maskedContact(cmd.guest as Record<string,unknown>)?MASK_MSG:undefined,
    async send(c){
      const cmd=c.cmd,id=String(cmd.id),b=bookingOf(c,id);
      const target=cmd.guestId?String(cmd.guestId):b.guestId;
      const body:Record<string,unknown>={reservationId:serverId(id,'Booking')};
      if(cmd.guest&&typeof cmd.guest==='object'){
        body.guest=guestDto(cmd.guest as Record<string,unknown>);
        if(target){body.guestId=serverId(target,'Guest');body.guestExpectedVersion=versionOf(c,'guest',target,'Guest profile');}
      }else if(cmd.guestId)body.guestId=serverId(cmd.guestId,'Guest');
      await c.api.command('RegisterGuest',body,{expectedVersion:versionOf(c,'booking',id,'Booking')});
    },
  },{
    type:'CHECKIN',reload:['bookings','guests'],
    async send(c){
      const id=String(c.cmd.id);bookingOf(c,id);
      await c.api.command('CheckIn',{reservationId:serverId(id,'Booking'),...deskCheckInFields(c.cmd)},{expectedVersion:versionOf(c,'booking',id,'Booking')});
      return {reload:['rooms','tasks']};
    },
  },{
    type:'CHECKOUT',reload:['bookings'],
    // PAP FIX1 3: a split stay takes no paper number: refused before any request (the server refuses too: PAPER_SPLIT_V1)
    precheck:(cmd:Command,s:State)=>{if(!(cmd.paper||cmd.paperNeeded))return undefined;const b=s.bookings.find(x=>x.id===String(cmd.id??''));return b&&sfIsSplit(b)?PAPER_TEXT.PAPER_SPLIT_V1:undefined;},
    async send(c){
      const id=String(c.cmd.id);bookingOf(c,id);
      // Money (W4-3): the approved company credit for exactly the balance (DEC-041) unless the dialog names one; after the checkout the
      // tax invoice is issued (key <action>:invoice) and the folio slices reload.
      // ACC-2 (coordinator ruling 3): an OTA-collected stay settles its folio to the channel's receivable (receipt kind ota-credit) first;
      // no company credit then.
      const ota=c.cmd.otaCredit===true;
      if(ota){const f=c.ids.server('folio',id);if(f===undefined)throw new HccClientError('INVALID_TRANSITION','This booking has no folio on the server yet.');
        await c.api.command('SettleFolioToOta',{folioId:f,expectedVersion:c.ids.version('folio',id)??null},{step:'ota'});}
      // F8C-SYNC · CHECKOUT of a split stay (SF-CONTRACT §4/§5): the server settles every folio with the credit approval named for it
      // (CreditApprovalIds) and numbers one invoice per non-zero folio inside the checkout (InvoiceNos) — no IssueInvoice step afterwards.
      const sb=bookingOf(c,id);
      if(sfIsSplit(sb)){
        const named=!ota&&c.cmd.companyCreditApprovalId?[serverId(c.cmd.companyCreditApprovalId,'Approval')]:[];
        const credits=[...new Set([...named,...sfCheckoutCreditApprovals(c.state,sb)])];
        const res=await c.api.command<SrvCheckoutResult>('CheckoutStay',{stayId:stayIdOf(c,id),...(credits.length?{creditApprovalIds:credits}:{}),desk:true,
          ...(c.cmd.lateCharge?{lateCharge:String(c.cmd.lateCharge),lateReason:String(c.cmd.lateReason??'')}:{})},{expectedVersion:versionOf(c,'stay',id,'Stay')});
        const warning=sfInvoiceWarning(sb,res?.invoiceNos);
        return {reload:['rooms','tasks',...FOLIO_SLICES],...(warning?{warning}:{result:{invoiceNos:res?.invoiceNos??[]}})};
      }
      // F8C-SYNC end
      const given=ota?undefined:c.cmd.companyCreditApprovalId;
      const approval=ota?undefined:given?serverId(given,'Approval'):companyCreditApprovalId(c.state,id);
      await c.api.command('CheckoutStay',{stayId:stayIdOf(c,id),...(approval?{companyCreditApprovalId:approval}:{}),desk:true,...(c.cmd.paper||c.cmd.paperNeeded?{paperBill:true}:{}), // PAP FIX1 2: the server marks the stay "needs a paper invoice" in the same transaction
        ...(c.cmd.lateCharge?{lateCharge:String(c.cmd.lateCharge),lateReason:String(c.cmd.lateReason??'')}:{})},{expectedVersion:versionOf(c,'stay',id,'Stay')});
      // W4 D1: the checkout has happened on the server. An invoice refusal (e.g. no hotel GSTIN yet) must not report the checkout as
      // failed: the slices still reload (the stay shows Departed) and the screen shows the warning; "Issue invoice" retries later.
      const reload:SliceKey[]=['rooms','tasks',...FOLIO_SLICES];
      // PAP lanes 1-2: a stay billed on paper takes no system number: its paper invoice is typed in (EnterPaperInvoice) or waits (paperNeeded). Never IssueInvoice.
      if(c.cmd.paper||c.cmd.paperNeeded){
        if(!c.cmd.paper)return {reload,warning:'Checked out on paper: type the paper invoice number next (Paper invoices). No system invoice number was issued.'};
        try{await c.api.command('EnterPaperInvoice',paperBody(c.ids.server('folio',id),c.cmd.paper as Record<string,unknown>),{step:'paper'});}
        catch(e){if(e instanceof HccClientError&&e.wireCode==='UNAUTHENTICATED')throw e;return {reload,warning:`Checked out on paper, but the paper invoice was not entered (the stay still needs its paper invoice; the day cannot close until it is): ${e instanceof Error?e.message:'refused'}. Enter it from the stay (Paper invoices); no system number was issued.`};}
        return {reload};
      }
      let invoice:unknown;
      try{invoice=await issueInvoiceAfterCheckout(c,id);}
      catch(e){if(e instanceof HccClientError&&e.wireCode==='UNAUTHENTICATED')throw e;return {reload,warning:invoiceStepWarning(e)};}
      return {reload,...(invoice!==undefined?{result:{invoice}}:{})};
    },
  },{
    type:'MOVE',reload:['bookings'],
    precheck:(cmd:Command,s:State)=>{
      const b=s.bookings.find(x=>x.id===String(cmd.id));
      if(!cmd.room)return 'Select a room.';
      if(!isIsoDate(cmd.departure))return 'Departure must be a date (YYYY-MM-DD).';
      return b&&b.room===cmd.room&&b.departure===cmd.departure?'Nothing changed. Choose a different room or departure date.':undefined;
    },
    async send(c){await move(c);return {reload:['rooms','tasks']};},
  },{
    type:'STAY_EARLY_DEPARTURE',reload:['bookings'],
    precheck:(cmd:Command,s:State)=>{
      const b=s.bookings.find(x=>x.id===String(cmd.id));
      if(b&&b.status!=='In house')return 'Only an in-house guest can leave early.';
      return String(cmd.reason??'').trim().length<3?'Enter the reason the guest leaves early.':undefined;
    },
    async send(c){
      const id=String(c.cmd.id),b=bookingOf(c,id);
      if(b.status!=='In house')throw new HccClientError('VALIDATION','Only an in-house guest can leave early.');
      await c.api.command('EarlyDeparture',{stayId:stayIdOf(c,id),reason:String(c.cmd.reason).trim()},{expectedVersion:versionOf(c,'stay',id,'Stay')});
      return {reload:['rooms','tasks']};
    },
  },{
    type:'GUEST_SAVE',reload:['guests','bookings'],
    precheck:cmd=>!cmd.guest||typeof cmd.guest!=='object'?'Enter the guest details.':maskedContact(cmd.guest as Record<string,unknown>)?MASK_MSG:undefined,
    async send(c){
      const cmd=c.cmd,draft=guestDto(cmd.guest as Record<string,unknown>),verified=!!cmd.verified;
      const gid=cmd.id?String(cmd.id):undefined;
      if(cmd.booking&&verified){
        // Linking a profile to a booking is registration on the server (RegisterGuest verifies it).
        const bid=String(cmd.booking),b=bookingOf(c,bid),target=gid??b.guestId;
        const body:Record<string,unknown>={reservationId:serverId(bid,'Booking'),guest:draft};
        if(target){body.guestId=serverId(target,'Guest');body.guestExpectedVersion=versionOf(c,'guest',target,'Guest profile');}
        await c.api.command('RegisterGuest',body,{expectedVersion:versionOf(c,'booking',bid,'Booking')});
        return;
      }
      const body:Record<string,unknown>={guest:draft,verified};
      if(gid){body.guestId=serverId(gid,'Guest');body.guestExpectedVersion=versionOf(c,'guest',gid,'Guest profile');}
      await c.api.command('SaveGuestProfile',body);
    },
  }],
  unmapped:{
    GUEST_ID_VIEW:'deliberately not a mapper: run() returns no result and the number must never enter state. Production uses guestid.ts / guestid-ui.tsx (GuestIdRevealButton calls RevealGuestId: PERM-GST-003, transient dialog, nothing stored)',
  },
};
