// Stream B · Guests & check-in (owns REGISTER, CHECKIN, MOVE; adds GUEST_SAVE, STAY_EARLY_DEPARTURE).
// Register new or replacement command handlers here. A handler with the same name as a built-in command replaces it.
import {csFail} from './comp-stay'; // SF3-C1
import {CS_TEXT} from '../../../domain/streams/comp-stay'; // SF3-C1
import type {Handler,Kit} from '../commands';
import type {Booking} from '../../../domain/types';
import {blockedTonight,available,occupant} from '../../../domain/selectors';
import {nights,money} from '../../../domain/money';
import {strStayChangeRateRefusal} from '../../../domain/streams/stay-rate'; // af2-fix CTL-01 on a move / extension rate
import {strRecordStayChange} from './stay-rate';
import {grpRiseWatch} from '../../../domain/streams/groups'; // DEC-336
import {Guest,GuestDraft,guestValidate,guestClean,guestFieldLabels,staySegments,guestIdNumberError,guestDobCleared,guestPartyIdMessage,guestIdKind} from '../../../domain/streams/guests';
import type {GuestParty} from '../../../domain/streams/guests';
import {deskCheckin} from './desk'; // LF-DESK

/** DEC-193: an edit that does not retype a member's number keeps that member's stored ID while the member at the same seq keeps the same
 *  name and ID kind (the edit form never carries the number); otherwise the old member's ID goes with them. */
function carryParty(before:GuestParty[]|undefined,now:GuestParty[]):GuestParty[]{
  return now.map((p,i)=>{
    const o=before?.[i];
    if(p.idNumber||!o||o.name.trim().toLowerCase()!==p.name.trim().toLowerCase())return p;
    if(p.idType&&o.idType&&guestIdKind(p.idType)!==guestIdKind(o.idType))return p;
    if(p.idLast4&&o.idLast4&&p.idLast4!==o.idLast4)return p;
    return {...p,...(o.idType&&!p.idType?{idType:o.idType}:{}),...(o.idLast4?{idLast4:o.idLast4}:{}),...(o.idNumber?{idNumber:o.idNumber}:{})};
  });
}

/** Throws VALIDATION with the first message, prefixed by its field label. */
function validate(k:Kit,d:GuestDraft,registration:boolean){
  const e=guestValidate(d,registration),keys=Object.keys(e);
  if(keys.length)k.fail('VALIDATION',keys.length===1?e[keys[0]]:`${e[keys[0]]} (${keys.length-1} more: ${keys.slice(1).map(x=>guestFieldLabels[x]||x).join(', ')})`);
}
/** Create or update a profile from a draft. Returns the stored guest. */
function upsert(k:Kit,d:GuestDraft,existingId:string|undefined,verified:boolean):Guest{
  const s=k.s;s.guests=s.guests||[];
  const clean=guestClean(d);
  if(existingId){
    const g=s.guests.find(g=>g.id===existingId);k.assert(g,'Guest profile not found.','NOT_FOUND');
    if(k.cmd.version!==undefined)k.assert(g!.version===k.cmd.version,'This guest profile changed since you opened it. Reload and try again.','STALE_VERSION');
    delete g!.company;delete g!.gstin;
    // No new number typed: keep the stored one (the edit form never carries it); it must still fit a changed ID type.
    if(!clean.idNumber&&g!.idNumber){
      k.assert(!guestIdNumberError(clean.idType,g!.idNumber),'The ID type changed — enter the ID number for the new type.');
      clean.idNumber=g!.idNumber;clean.idLast4=g!.idLast4;
    }else if(!clean.idNumber&&g!.idType===clean.idType)clean.idLast4=clean.idLast4||g!.idLast4;
    clean.party=carryParty(g!.party,clean.party||[]);
    if(guestDobCleared(d))delete g!.dob;   // LG-R6: omitted dob = unchanged (Object.assign keeps it); explicit empty = cleared
    Object.assign(g!,clean,{verified:verified||(g!.verified&&!!clean.idLast4&&!!clean.address),origin:g!.origin==='auto'?'manual':g!.origin,version:(g!.version||1)+1});
    return g!;
  }
  const g:Guest={id:k.id('G'),...(clean as Required<Pick<Guest,'name'|'phone'|'email'|'address'|'nationality'|'idType'|'idLast4'|'preferences'|'notes'|'party'>>),
    ...(clean.company?{company:clean.company}:{}),...(clean.gstin?{gstin:clean.gstin}:{}),...(clean.dob?{dob:clean.dob}:{}),verified,origin:'manual',version:1};
  s.guests.push(g);return g;
}
const link=(x:Booking,g:Guest)=>{if(x.guestId!==g.id){x.guestId=g.id;x.version++;}};

import {guestAgreedRateFor} from '../../../domain/streams/stay-rate'; // LF-RATE
export const handlers:Record<string,Handler>={
  /** Create/edit a guest profile. {guest:GuestDraft, id?:guestId, booking?:bookingId to link, verified?:boolean, version?}. Intended PERM-GST-002. */
  GUEST_SAVE:k=>{
    k.req('checkin');const {cmd,s}=k;
    k.assert(cmd.guest&&typeof cmd.guest==='object','Enter the guest details.');
    if(cmd.party!==undefined)cmd.guest.party=cmd.party;
    validate(k,cmd.guest,!!cmd.verified);
    let bk:Booking|undefined;
    if(cmd.booking){bk=s.bookings.find(b=>b.id===cmd.booking);k.assert(bk,'Booking not found.','NOT_FOUND');k.mutable(bk!);}
    const before=cmd.id?s.guests?.find(x=>x.id===cmd.id)?.idNumber:undefined;
    const g=upsert(k,cmd.guest,cmd.id,!!cmd.verified);
    const idNote=g.idNumber&&g.idNumber!==before?' · ID number '+(before?'changed':'recorded'):'';
    if(bk){link(bk,g);if(bk.guest!==g.name&&bk.status==='Confirmed'){bk.guest=g.name;}}
    return `${g.id} · ${g.name}${cmd.id?' · profile updated':' · profile created'}${g.verified?' · verified':''}${idNote}${bk?' · linked to '+bk.id:''}`;
  },
  /** Deliberate "Show ID" (DEC-068): logs who/when in the audit trail — never the number. {id:guestId}. Intended PERM-GST-003 (guest.idDetails.view). */
  GUEST_ID_VIEW:k=>{
    k.req('checkin');const g=(k.s.guests||[]).find(x=>x.id===k.cmd.id);k.assert(g,'Guest profile not found.','NOT_FOUND');
    // DEC-193: {seq} reveals an accompanying guest's own ID; the audit names the seq — never the number or its last 4.
    if(k.cmd.seq!==undefined){
      const seq=Number(k.cmd.seq),p=Number.isInteger(seq)?g!.party[seq-1]:undefined;
      k.assert(p,'Party member not found.','NOT_FOUND');k.assert(p!.idNumber,'No full ID number is on file for this party member.','NOT_FOUND');
      return `${g!.id} · party member ${seq} · ID number viewed (${p!.idType||'ID'})`;
    }
    k.assert(g!.idNumber,'The full ID number is not on file for this guest.','NOT_FOUND');
    return `${g!.id} · ID number viewed (${g!.idType})`;
  },
  /** Verify registration. Backward compatible: REGISTER {id} with no details auto-creates a minimal demo-verified profile from the booking name. */
  REGISTER:k=>{
    k.req('checkin');const x=k.b();k.mutable(x);const s=k.s;s.guests=s.guests||[];
    let g:Guest|undefined=x.guestId?s.guests.find(g=>g.id===x.guestId):undefined;
    if(k.cmd.guest&&typeof k.cmd.guest==='object'){
      validate(k,k.cmd.guest,true);g=upsert(k,k.cmd.guest,k.cmd.guestId||g?.id,true);link(x,g);
    }else if(!g){
      g={id:k.id('G'),name:x.guest,phone:'',email:x.email||'',address:'Demo address (fictional)',nationality:'Indian',idType:'Demo verification',idLast4:'DEMO',
        preferences:'',notes:'Minimal demo profile created at registration from the booking name.',party:[],verified:true,origin:'auto',version:1};
      s.guests.push(g);x.guestId=g.id;
    }else{
      // Linked profile without new details: it must already satisfy the registration requirements.
      validate(k,g,true);g.verified=true;g.version=(g.version||1)+1;
    }
    x.registered=true;x.version++;return x.guest+' · fictional registration verified';
  },
  /** Check in (WF-STAY-001). Same rules and messages as M1; starts the first room segment. Intended PERM-STY-001. */
  CHECKIN:k=>{
    const {s}=k;k.req('checkin');k.open();const x=k.b(),r=s.rooms.find(r=>r.id===x.room)!;
    k.assert(x.status==='Confirmed','Only a confirmed reservation can check in.','INVALID_TRANSITION');
    k.assert(x.arrival<=s.date&&x.departure>s.date,'Check-in must fall within the booked dates.','INVALID_TRANSITION');
    k.assert(x.registered,'Verify the fictional guest registration first.');
    // DEC-193: every adult / senior of the registered party has their own ID (photo never required).
    const pg=x.guestId?(s.guests||[]).find(g=>g.id===x.guestId):undefined;
    if(pg){const m=guestPartyIdMessage(pg.party);k.assert(!m,m);}
    k.assert(!blockedTonight(s,r)&&r.hk==='Ready'&&!occupant(s,r.id),'The room must be vacant, ready and unblocked.','NOT_AVAILABLE');
    k.assert(available(s,r.id,x.arrival,x.departure,x.id),'The room allocation conflicts with another booking.','NOT_AVAILABLE');
    // LF-RATE · CHECKIN rate:'agreed' (§3)
    if(k.cmd.rate==='agreed'){
      const ag=guestAgreedRateFor(s,x.guestId,r.type,x.arrival);
      k.assert(ag,'This guest has no agreed rate for this room type on the arrival date. Use the tariff.');
      k.assert(!x.lines.some(l=>l.kind==='room'),'Room nights are already posted at the booked rate.','INVALID_TRANSITION');
      const rise=grpRiseWatch(s,x); // DEC-336: a dearer agreed rate is held to the company limit like any other rise
      x.rate=ag!.rate;x.rateSource='agreed';
      const over=rise();if(over)k.fail('INVALID_TRANSITION',over);
    }
    // LF-RATE end
    // LF-DESK · CHECKIN purpose / vehicle / Form C / checkoutBasis / checkedInAt (§8)
    const deskNote=deskCheckin(k,x);
    // LF-DESK end
    x.status='In house';x.segments=[{room:r.id,from:s.date}];x.version++;return x.guest+' → room '+r.id+deskNote;
  },
  /** Move room / extend / shorten. Confirmed bookings behave exactly as M1. In-house: target validated (reserved) before the old room
   *  is released; old segment closed, new one opened; old room Dirty + one HK task. Any failure throws before mutation (AC-009). Intended PERM-STY-002. */
  MOVE:k=>{
    const {s,cmd}=k;k.req('reservations');k.open();const x=k.b();k.mutable(x);
    const r=s.rooms.find(r=>r.id===cmd.room);k.assert(r,'Select a room.');
    const inHouse=x.status==='In house',arrival=inHouse?s.date:x.arrival;
    k.assert(cmd.departure>arrival&&nights(arrival,cmd.departure)<=30,'Departure must follow the active arrival date (maximum 30 nights).');
    k.assert(available(s,r!.id,arrival,cmd.departure,x.id),'Target room is unavailable for the requested stay.','NOT_AVAILABLE');
    const moving=inHouse&&r!.id!==x.room;
    if(moving)k.assert(r!.hk==='Ready'&&!occupant(s,r!.id),'Target room must be vacant and ready.','NOT_AVAILABLE');
    if(inHouse&&cmd.departure<x.departure)
      k.assert(!x.lines.some(l=>l.kind==='room'&&l.date>=cmd.departure),'Room nights are already posted on or after the new departure date. Reverse them before shortening.','INVALID_TRANSITION');
    // af2-fix finding 1 (server MoveRoom / ExtendStay rateDecision 'change'): an optional new rate for an in-house stay is judged like the server —
    // PERM-APR-001 for the revenue given up, then CTL-01 against the agreed rate (stricter wins); beyond either only the Owner sets it.
    const newRate=cmd.rate===undefined||cmd.rate===null?undefined:Number(cmd.rate);
    const rateReason=String(cmd.reason??'').trim();
    if(newRate!==undefined){
      k.assert(inHouse,'A new rate on a move or an extension applies to an in-house stay only. Amend the reservation instead.','INVALID_TRANSITION');
      k.assert(Number.isInteger(newRate)&&newRate>=0,'Enter the new rate in whole paise (0 or more).');
      if(newRate===0&&newRate!==x.rate)csFail('VALIDATION','COMP_USE_COMPLIMENTARY',CS_TEXT.COMP_USE_COMPLIMENTARY); // SF3-C1: a free stay is the approved complimentary stay, never a rate of ₹0
      k.assert(rateReason.length>=3,'Enter the reason for the change.');k.assert(rateReason.length<=200,'The reason is too long (maximum 200 characters).');
      const refusal=strStayChangeRateRefusal(s,k.uid,x,newRate,cmd.departure);
      if(refusal)k.fail('FORBIDDEN',refusal);
    }
    // All checks passed — the target is now reserved for [arrival, departure); release the old room.
    const rise=grpRiseWatch(s,x); // DEC-336: added nights (and a new rate) are held to the limit of every company that carries the stay; read before anything moves
    if(moving){
      const segs=staySegments(x).map(g=>({...g}));const cur=segs.find(g=>!g.to);
      if(cur)cur.to=s.date;segs.push({room:r!.id,from:s.date});x.segments=segs;
      (x.roomChanges??=[]).push({date:s.date,from:x.room,to:r!.id,by:k.uid,reason:rateReason}); // SF3-C1: a shift is a room change on the same stay, never a free night
      const old=s.rooms.find(o=>o.id===x.room)!;old.hk='Dirty';
      s.tasks.push({id:k.id('task'),room:old.id,assignee:'housekeeper',status:'To do',checked:[false,false,false]});
    }else if(inHouse&&!x.segments?.length)x.segments=staySegments(x).map(g=>({...g}));
    const from=x.room;
    x.room=cmd.room;x.departure=cmd.departure;x.version++;
    const ch=newRate!==undefined?strRecordStayChange(k,x,newRate,moving?'Room move':'Stay extended',rateReason):undefined;
    const over=rise();if(over)k.fail('INVALID_TRANSITION',over);
    return `${x.id} · room ${from} → ${cmd.room}; departure ${cmd.departure}; `+(ch?`rate ${money(ch.oldRate)} → ${money(ch.newRate)} (agreed ${money(ch.agreedRate??ch.oldRate)})`+(ch.overThreshold?' · over the agreed-rate threshold (Owner)':''):'agreed tariff preserved');
  },
  /** Early departure (A02b-02, server EarlyDeparture): the in-house guest leaves today; nights [business date, departure) are released so checkout can follow.
   *  Same rules as the server: a reason, at least one night already stayed, nothing posted on or after today. Intended PERM-STY-002. {id, reason}.
   *  DEC-082: no early-departure fee, only the nights stayed are charged (a Manager may add a charge by hand). */
  STAY_EARLY_DEPARTURE:k=>{
    const {s,cmd}=k;k.req('reservations');k.open();const x=k.b();
    k.assert(x.status==='In house','This stay is not in house.','INVALID_TRANSITION');
    const reason=String(cmd.reason??'').trim();
    k.assert(reason.length>=3,'Enter the reason for the change.');k.assert(reason.length<=200,'The reason is too long (maximum 200 characters).');
    k.assert(x.departure>s.date,'There are no remaining nights to release. Check the guest out.','INVALID_TRANSITION');
    k.assert(x.arrival<s.date,'The guest arrived today and a stay has at least one night: shorten to tomorrow, or check the guest out after the night is charged.');
    k.assert(!x.lines.some(l=>l.kind==='room'&&l.date>=s.date),'Room nights are already posted on or after the new departure date. Reverse them before shortening.','INVALID_TRANSITION');
    const was=x.departure;if(!x.segments?.length)x.segments=staySegments(x).map(g=>({...g}));
    x.departure=s.date;x.version++;
    return `${x.id} · early departure ${was} → ${s.date} (${nights(s.date,was)} night(s) released) · ${reason}`;
  },
};
