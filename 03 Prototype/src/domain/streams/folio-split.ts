// F8 SF · split folio (02 Planning/agents/SF-CONTRACT.md, DEC-152). Setup commit: types and the pure view helpers that every F8 lane may call.
// Exported names start with 'sf' / 'SF' (shared mock namespace). Lane sf-domain owns this file after the setup commit: it may ADD helpers and
// fill the commands, but never changes these signatures or the single-folio behaviour (a stay without `folios` is exactly today's stay).
// Money = integer paise; nothing here posts, rounds or changes money: a view only filters the stay's own lines and receipts.
import type {Booking,Line,Receipt,State} from '../types';
import type {GRPState} from './groups'; // F8-SF-DOMAIN (type only: no runtime import cycle)

/** Who pays a folio (SF-CONTRACT §2). 'group' is declared for the server mirror only: F8 refuses a split on a group member (§2.4, SFQ-10). */
export type SFPayerKind='guest'|'company'|'group'|'udhaar';
/** Routing categories (SF-CONTRACT §3, the groups module's own vocabulary): room = room nights and discounts; extras = the rest, incl. a meal plan posted as its own line (SF2B-MEALS20, SFQ-3). */
export type SFRouteCategory='room'|'extras';
export const SF_ROUTE_CATEGORIES:readonly SFRouteCategory[]=['room','extras'];
/** Folio letters in order; A is the primary (guest) folio and always exists. Maximum four folios per stay (SFQ-1 default). */
export const SF_FOLIO_IDS=['A','B','C','D'] as const;
export type SFFolioId=typeof SF_FOLIO_IDS[number];
export const SF_PRIMARY:SFFolioId='A';
/** The payer of a folio. company: ref = company account id (Groups & corporate › Companies), name and GSTIN copied from it at open.
 *  udhaar: ref = the guest key of an LF B2 credit guest (guest-credit account). guest: optional GSTIN for a guest who is a registered business. */
export type SFPayer={kind:SFPayerKind;name:string;ref?:string;gstin?:string};
/** One folio of a split stay (Booking.folios, SCHEMA 16). Lines and receipts name their folio in Line.folio / Receipt.folio; absent = 'A'. */
export type SFFolio={id:SFFolioId;payer:SFPayer;
  /** Categories routed to this folio. Exclusive across the stay's open folios; folio A takes every category no other folio holds. */
  routes:SFRouteCategory[];
  /** Simulated clock and user of SF_FOLIO_OPEN. */ openedAt:string;openedBy:string;
  /** This folio's tax invoice number, allocated at checkout in the hotel's one INV series (SF-CONTRACT §5). */ invoiceNo?:string;
  /** SF2B-INV (owner 2 Dec 2026, SFQ-11): the invoices this folio had before a bill correction re-issued it (as Booking.invoiceRevisions, per folio). */ invoiceRevisions?:{no:string;date:string;supersedes:string}[];
  /** Simulated clock of SF_FOLIO_REMOVE (only an empty folio is removed; the letter is not reused). */ removedAt?:string;
  /** SF2B-CAP (owner 2 Dec 2026, SFQ-2): a company folio holding `room` may pay at most this much per night (paise, net of GST, whole rupees); the rest of each night goes to folio A. */ capPerNight?:number};

/** Folios that are not removed, in letter order. */
const live=(b:Booking)=>(b.folios??[]).filter(f=>!f.removedAt).sort((x,y)=>x.id<y.id?-1:x.id>y.id?1:0);
/** True when the stay has more than one live folio. A stay with only folio A (or no `folios`) is a single-folio stay. */
export const sfIsSplit=(b:Booking):boolean=>live(b).length>1;
/** The stay's folios. Without `folios`: one implicit folio A (payer = the guest, every category routed to it). */
export function sfFolios(b:Booking):SFFolio[]{
  const l=live(b);if(l.length)return l;
  return [{id:SF_PRIMARY,payer:{kind:'guest',name:b.guest,...(b.company?.gstin?{gstin:b.company.gstin}:{})},routes:[...SF_ROUTE_CATEGORIES],openedAt:'',openedBy:''}];
}
export const sfFolio=(b:Booking,id:string):SFFolio|undefined=>sfFolios(b).find(f=>f.id===id);
/** Category of a NEW line for routing (SF-CONTRACT §3): room nights and discounts → room; a meal-plan line and any other charge → extras (SF2B-MEALS20, SFQ-3).
 *  An adjustment (reversal, credit note, correction) is never routed: it follows its original (sfLineFolio) or the folio its command names. */
export function sfRouteCategory(l:Pick<Line,'kind'|'planCode'|'planBundled'>):SFRouteCategory{return (!l.planCode||!!l.planBundled)&&(l.kind==='room'||l.kind==='discount'||!!l.planBundled)?'room':'extras';} // SF2B-MEALS20 fix round 1 (owner 2 Dec 2026, SFQ-3): a SEPARATE meal plan line is routed as extras (the guest pays it); a BUNDLED plan (CP) is one composite supply with its night and stays with the night (room)
/** The live folio a new line of category `cat` posts to (the folio whose routes include it, else A). */
export function sfRouteTarget(b:Booking,cat:SFRouteCategory):SFFolioId{return live(b).find(f=>f.id!==SF_PRIMARY&&f.routes.includes(cat))?.id??SF_PRIMARY;}
/** The folio a posted line belongs to: its own `folio`; else, for a reversal, the folio of the line it reverses; else A. */
export function sfLineFolio(b:Booking,l:Line):string{
  if(l.folio)return l.folio;
  if(l.reversalOf){const o=b.lines.find(x=>x.id===l.reversalOf);if(o&&o!==l)return sfLineFolio(b,o);}
  return SF_PRIMARY;
}
/** The folio a receipt belongs to (absent = A). */
export const sfReceiptFolio=(_b:Booking,r:Receipt):string=>r.folio??SF_PRIMARY;
/**
 * One folio of a stay as a Booking-shaped view: only that folio's lines, receipts and credit notes, its own invoice number and its payer as
 * the invoice party. Every existing per-booking rule (totals, refundable, credit-note cap, company credit check, invoice document) runs on
 * the view unchanged. A single-folio stay returns the booking itself (identity), so nothing changes for today's stays.
 */
export function sfView(b:Booking,id:string):Booking{
  if(!sfIsSplit(b))return b;
  const f=sfFolio(b,id);
  const lines=b.lines.filter(l=>sfLineFolio(b,l)===id),receipts=b.receipts.filter(r=>sfReceiptFolio(b,r)===id);
  const creditNotes=(b.creditNotes??[]).filter(c=>(c.folio??SF_PRIMARY)===id);
  const v:Booking={...b,lines,receipts};
  if(creditNotes.length)v.creditNotes=creditNotes;else delete v.creditNotes;
  if(f?.invoiceNo)v.invoiceNo=f.invoiceNo;else delete v.invoiceNo;
  if(f?.invoiceRevisions?.length)v.invoiceRevisions=f.invoiceRevisions;else delete v.invoiceRevisions; // SF2B-INV: a re-issued folio keeps its own revisions
  const p=f?.payer;
  if(p?.kind==='company')v.company={name:p.name,...(p.gstin?{gstin:p.gstin}:{}),...(p.ref?{account:p.ref}:{})};
  else if(p?.gstin)v.company={name:p.name,gstin:p.gstin};
  else delete v.company;
  return v;
}
/** Every issued tax invoice of a stay, one row per folio that has a number (single-folio stay: its one invoice). The tax reports
 *  (GSTR-1, invoice register, GST by bill, documents issued, SAC summary) enumerate invoices through this (SF-CONTRACT §5.4). */
export function sfInvoiceDocs(b:Booking):{folio:string;no:string;view:Booking}[]{
  if(!sfIsSplit(b))return b.invoiceNo?[{folio:SF_PRIMARY,no:b.invoiceNo,view:b}]:[];
  return sfFolios(b).filter(f=>!!f.invoiceNo).map(f=>({folio:f.id,no:f.invoiceNo!,view:sfView(b,f.id)}));
}

// F8-SF-DOMAIN · helpers added by lane sf-domain (SF-CONTRACT §3, §7, §8 R8). Pure; single-folio stays keep today's answers.
/** Refusal reasons (details.reason) of the SF commands and of the folio rules in existing commands (SF-CONTRACT §4). */
export const SF_REASONS=['SF_FOLIO_LIMIT','SF_ROUTE_TAKEN','SF_COMPANY_FOLIO','SF_COMPANY_MISMATCH','SF_COMPANY_TWICE','SF_COMPANY_INACTIVE','SF_GROUP_SAME_COMPANY','SF_PAYER_KIND','SF_FOLIO_NOT_EMPTY',
  'SF_FOLIO_INVOICED','SF_SPLIT_BILL_CORRECTION','SF_FOLIO_UNKNOWN','SF_FOLIO_NO_INVOICE','SF_NIL_INVOICE_CORRECTION', // SF2B-INV: SF_FOLIO_NO_INVOICE, SF_NIL_INVOICE_CORRECTION; SF_SPLIT_BILL_CORRECTION is no longer raised
  'SF_MOVE_COMP_CHOICE', // DEC-328
  'SF_MOVE_SAME_FOLIO','SF_MOVE_LINE','SF_MOVE_INVOICED','SF_MOVE_REASON','SF_MOVE_LOCKED_PERIOD','SF_MOVE_DISCOUNT_RATE','SF_MOVE_LEAVES_DISCOUNT','SF_MOVE_DISCOUNT_EXCEEDS',
  'SF_ADJUST_PICK_LINE','SF_ADJUST_LINE','SF_ADJUST_CAP','SF_ADJUST_TWICE','SF_ADJUST_SUM',
  'SF_CAP_NEEDS_ROOM','SF_CAP_AMOUNT','SF_MOVE_CAP_PAIR','SF_CAP_BILL_CORRECTION','SF_CAP_TAX_MISMATCH'] as const; // SF2B-CAP (SFQ-2) // SF2B-MOVE: SF_DEPOSIT_FOLIO removed (owner 2 Dec 2026, SFQ-12: a deposit sits on the folio of whoever paid it); SF_MOVE_* added (SFQ-5)
// SF2B-TWOCO (owner 2 Dec 2026, SFQ-14): SF_COMPANY_MISMATCH is no longer raised (the booking's company may differ from a company folio's company); SF_COMPANY_FOLIO is no longer raised for a second company folio
// (it still means: company credit on a folio that is not a company folio, cash on a company folio, or a request that does not name which of two company folios); new: SF_COMPANY_TWICE, SF_COMPANY_INACTIVE.
export type SFReason=typeof SF_REASONS[number];
/** DEC-328 (owner 22 Dec 2026, "We should have option to charge or not to charge"): moving a complimentary night to a COMPANY folio asks "Keep the night free" or "Charge the company". Server twin: SplitFolioRules.CompChoice*. */
export const SF_COMP_CHOICES=['free','charge'] as const;
export type SFCompChoice=typeof SF_COMP_CHOICES[number];
export const SF_MOVE_COMP_CHOICE_TEXT='This night is complimentary. Choose what the company folio gets: keep the night free, or charge the company the agreed rate.';
export const SF_MOVE_COMP_CHOICE_ONLY_COMPANY_TEXT='Only a complimentary night moved to a company folio can be charged to the company.';
/** Commands that post room nights: never refused by D7 (SF-CONTRACT §7.3 — it would stop the day close). */
export const SF_NIGHT_COMMANDS:readonly string[]=['POST_NIGHTS','NIGHT_POST','CLOSE_RUN','DAY_CLOSE','NEXT_DAY'];
/** The first live company folio of a split stay (in letter order), optionally only the one that names company account `companyId`. A stay may now have
 *  several (SF2B-TWOCO, owner 2 Dec 2026, SFQ-14: one per company): code that means "every company folio" uses sfCompanyFolios. */
export function sfCompanyFolio(b:Booking,companyId?:string):SFFolio|undefined{
  if(!sfIsSplit(b))return undefined;
  return live(b).find(f=>f.payer.kind==='company'&&(companyId===undefined||f.payer.ref===companyId));
}
/** Every live company folio of a split stay, in letter order (SF2B-TWOCO, SFQ-14: two different companies may each pay a part of one stay). */
export function sfCompanyFolios(b:Booking):SFFolio[]{
  if(!sfIsSplit(b))return [];
  return live(b).filter(f=>f.payer.kind==='company');
}
/** Refusal text when a company-credit request on a stay with two or more company folios does not name its folio (prototype handler and sync client use the same words). */
export const sfCompanyFolioNamedMsg=(cfs:readonly {id:string}[]):string=>`This stay has ${cfs.length} company folios (${cfs.map(f=>f.id).join(', ')}): name the folio that asks for company credit.`;
/** Refusal text of a second folio for a company that already holds one on the stay (SF_COMPANY_TWICE; prototype handler and sync client share it). */
export const sfCompanyTwiceMsg=(company:string,folio:string):string=>`${company} already pays folio ${folio} of this stay. A company holds one folio per stay.`;
/** The company account a receipt of a stay is owed by: on a split stay the payer company of the receipt's company folio, else the booking's own
 *  company account (SF2B-TWOCO: with two companies the receipt names ITS folio's company, never the booking's). */
export function sfReceiptCompany(b:Booking,r:Receipt):string|undefined{
  const f=sfIsSplit(b)?sfFolio(b,sfReceiptFolio(b,r)):undefined;
  if(f?.payer.kind==='company')return f.payer.ref;
  return b.company?.account;
}
// SF2B-GRPSPLIT (owner 2 Dec 2026, SFQ-10): a group member may be split. The prototype has no master ledger: a `billTo: 'company'` block bills folio A of its member to the block company.
/** The company account a member of a bill-to-company group block is billed to through the block (the prototype's "group master"), or undefined. */
export function sfBlockCompanyOf(s:State,b:Booking):string|undefined{
  const blocks=((s.groupsX as Partial<GRPState>|undefined)?.blocks)??[];
  return blocks.find(x=>x.billTo==='company'&&x.company&&x.members.some(m=>m.booking===b.id))?.company;
}
/** Refusal text of a company folio for the block's own company (SF_GROUP_SAME_COMPANY; server twin SplitFolioRules.GroupSameCompanyMessage). */
export const sfGroupSameCompanyMsg=(company:string):string=>`${company} is already billed for this stay through the group master. A member's company folio is for a different company.`;
/** The company account a receipt of a stay is owed by, with the group rule: a company folio's payer, else on a split member of a bill-to-company block folio A's company credit is the block company's. */
export function sfReceiptCompanyOf(s:State,b:Booking,r:Receipt):string|undefined{
  const f=sfIsSplit(b)?sfFolio(b,sfReceiptFolio(b,r)):undefined;
  if(f?.payer.kind==='company')return f.payer.ref;
  if(f&&f.id===SF_PRIMARY&&sfBlockCompanyOf(s,b))return sfBlockCompanyOf(s,b);
  return b.company?.account;
}
// /SF2B-GRPSPLIT
/** True when a non-split stay is billed to company account `companyId` (its own link or a bill-to-company block it belongs to; as grpAccountOf). */
function billedTo(s:State,b:Booking,companyId:string):boolean{
  if(b.company?.account)return b.company.account===companyId;
  const blocks=((s.groupsX as Partial<GRPState>|undefined)?.blocks)??[];
  return blocks.some(x=>x.billTo==='company'&&x.company===companyId&&x.members.some(m=>m.booking===b.id));
}
/**
 * SF-CONTRACT §8 R8: the lines of a stay that a company report attributes to company `companyId`: on a split stay with a company folio,
 * only that folio's lines (and none when the folio names another company); on any other stay, every line when the stay is billed to the
 * company, else none.
 */
export function sfCompanyLines(s:State,b:Booking,companyId:string):Line[]{
  if(sfIsSplit(b)){
    // SF2B-TWOCO (SFQ-14): each company is attributed only its own folio (a stay with two company folios is listed once per company, never twice for one)
    const blockCo=sfBlockCompanyOf(s,b); // SF2B-GRPSPLIT (SFQ-10): a split block member: folio A is the block company's, each company folio its own company's
    if(blockCo||sfCompanyFolios(b).length)return [...(blockCo===companyId?sfView(b,SF_PRIMARY).lines:[]),...sfCompanyFolios(b).filter(f=>f.payer.ref===companyId).flatMap(f=>sfView(b,f.id).lines)];
  }
  return billedTo(s,b,companyId)?b.lines:[];
}
/** Folio a NEW line (one without `folio`) belongs to (SF-CONTRACT §3): reversal → its original's folio; closed-day correction → the folio of
 *  the line it corrects; any other adjustment → A; meal-plan line → route(extras) (SF2B-MEALS20); late check-out half day → route(extras);
 *  else the route of its category. On a stay without folios: 'A'. */
export function sfNewLineFolio(b:Booking,l:Line):SFFolioId{
  if(l.folio)return l.folio as SFFolioId;
  if(!b.folios?.length)return SF_PRIMARY;
  if(l.reversalOf)return sfLineFolio(b,l) as SFFolioId;
  if(l.correctionOf){const o=b.lines.find(x=>x.id===l.correctionOf);return (o?sfLineFolio(b,o):SF_PRIMARY) as SFFolioId;}
  if(l.kind==='adjustment')return SF_PRIMARY;
  // SF2B-MEALS20 (SFQ-3): a SEPARATE plan line goes through the route of `extras` (sfRouteCategory); a BUNDLED plan line (CP, composite supply with the night) keeps the old rule: the folio of that night's room line, else route(room). A reversal / rate re-post of a plan line stays on that line's own folio (reversalOf above).
  if(l.planCode&&l.planBundled){const n=b.lines.find(x=>x.kind==='room'&&x.date===l.date&&!x.reversalOf&&!x.nightRestOf&&x.folio); /* SF2B-CAP: the bundled add-on follows the CAP line (the company's), never the rest line */if(n)return n.folio as SFFolioId;return sfRouteTarget(b,'room');}
  if(l.id===`late-half:${b.id}`)return sfRouteTarget(b,'extras');
  return sfRouteTarget(b,sfRouteCategory(l));
}
/** Folio a NEW receipt (one without `folio`) belongs to: a refund → the folio of the receipt it refunds; anything else → A. */
export function sfNewReceiptFolio(b:Booking,r:Receipt):SFFolioId{
  if(r.folio)return r.folio as SFFolioId;
  if(r.refundOf){const o=b.receipts.find(x=>x.id===r.refundOf);if(o&&o!==r)return sfReceiptFolio(b,o) as SFFolioId;}
  return SF_PRIMARY;
}
/** The folio letter a command names (`cmd.folio`), validated against the stay's live folios; undefined when absent. Throws nothing:
 *  callers refuse with SF_FOLIO_UNKNOWN when the result is `false`. */
export function sfCmdFolio(b:Booking,folio:unknown):SFFolioId|undefined|false{
  if(folio===undefined||folio===null||folio==='')return undefined;
  const f=String(folio);
  if(!sfIsSplit(b))return f===SF_PRIMARY?SF_PRIMARY:false;
  return live(b).some(x=>x.id===f)?f as SFFolioId:false;
}
// F8-SF-DOMAIN end
// SF2A-INVORDER · invoice order of a split stay (owner 2 Dec 2026, SFQ-15; SF-CONTRACT §5.2). Mirrors server SplitFolioRules.InvoiceRank.
/** Rank of a payer kind in the invoice order: company folios take the lowest numbers, then Udhaar, then guest-payer folios (folio A is a
 *  guest folio, so it comes after every company and Udhaar folio). 'group' is not built (SF_PAYER_KIND); it would rank after Udhaar. */
export const SF_INVOICE_RANK:Readonly<Record<SFPayerKind,number>>={company:0,udhaar:1,group:2,guest:3};
/** Folios in the order their tax invoices are numbered: by payer rank, then letter order within a rank (A B C D). Pure; a new array. */
export function sfInvoiceOrder<T extends Pick<SFFolio,'id'|'payer'>>(folios:readonly T[]):T[]{
  const rank=(f:T)=>SF_INVOICE_RANK[f.payer.kind]??SF_INVOICE_RANK.guest;
  return [...folios].sort((x,y)=>rank(x)-rank(y)||(x.id<y.id?-1:x.id>y.id?1:0));
}
/** Booking.invoiceNo of a split stay (back-compat single number, SF-CONTRACT §2.1): folio A's (the guest's) invoice; when A has none (a ₹0
 *  folio, or not issued yet) the first number in invoice order. Prototype CHECKOUT and the sync loader both use this. */
export function sfStayInvoiceNo(folios:readonly SFFolio[]):string|undefined{
  const l=folios.filter(f=>!f.removedAt);
  return l.find(f=>f.id===SF_PRIMARY)?.invoiceNo??sfInvoiceOrder(l).find(f=>!!f.invoiceNo)?.invoiceNo;
}
// SF2A-INVORDER end
// SF2B-INV · Rs 0 invoice, per-folio invoice number, "Issue invoice" visibility (owner 2 Dec 2026, SFQ-8; SF-CONTRACT §5.2). Mirrors the server SplitCheckoutPort.
/** True when the folio has at least one live posted line (a plain reversal or credit line counts; a charge moved away to another folio, original + move reversal, does not): there is a supply to document. A folio with no such line gets no invoice. */
export const sfFolioHasLines=(b:Booking,id:string):boolean=>sfFolioHasLiveLine(b,id); // SF2B merge: a charge moved away to another folio (SFQ-5) is not a supply of this folio, so a folio emptied by moves gets no Rs 0 invoice
/** Folios of a split stay that still need a tax invoice: live, no number, at least one posted line (SFQ-8: a folio ending at Rs 0 is invoiced too), in invoice order. */
export const sfFoliosToInvoice=(b:Booking):SFFolio[]=>sfIsSplit(b)?sfInvoiceOrder(sfFolios(b)).filter(f=>!f.invoiceNo&&sfFolioHasLines(b,f.id)):[];
/** The tax invoice number of one folio: its own on a split stay, the stay's on a single-folio stay. Reports that list a row per folio use this, never Booking.invoiceNo. */
export const sfFolioInvoiceNo=(b:Booking,id:string):string|undefined=>sfIsSplit(b)?sfFolio(b,id)?.invoiceNo:b.invoiceNo;
/** Whether the "Issue invoice" button shows on a departed stay: a split stay while any folio with lines has no number, a single-folio stay while it has none. */
export const sfIssueInvoiceDue=(b:{status:string;invoiceNo?:string;folios?:SFFolio[];lines?:Line[]}):boolean=>{
  if(b.status!=='Departed')return false;
  const x=b as Booking;
  return sfIsSplit(x)?sfFoliosToInvoice(x).length>0:!b.invoiceNo;
};
/** A folio named by letter (`folio`) or by sequence 1..4 (`folioSeq`, as the server counts): the letter, or the raw value when it is neither. */
export const sfFolioLetter=(folio:unknown,folioSeq?:unknown):unknown=>{const raw=folio??folioSeq;return typeof raw==='number'?(SF_FOLIO_IDS[raw-1]??raw):raw;};
// SF2B-INV end
// SF2B-MOVE · move a posted charge to another folio (owner 2 Dec 2026, SFQ-5; SF-CONTRACT deviation 6 rewritten). Pure helpers; the command is SF_LINE_MOVE.
/** A line that was moved: either the reversal on the source folio (`movedTo`) or the new line on the target folio (`movedFrom`). Reports that count
 *  corrections, voids, cancelled lines or allowances skip these; stay-level reports see original + reversal + new line net to one line. */
export const sfIsMoveLine=(l:Pick<Line,'movedTo'|'movedFrom'>):boolean=>!!l.movedTo||!!l.movedFrom;
/** The kinds a move may start from: a live room, service, food or meal-plan line. A discount moves only with its room line (companion), never alone. */
export const SF_MOVABLE_KINDS:readonly Line['kind'][]=['room','service','food'];
/** Why `l` cannot be moved (null = it can): a reversal, an already reversed line, an adjustment (credit note / correction), a discount on its own,
 *  or a line that is itself the new half of an earlier move is fine again (a charge may be moved back). */
export function sfMoveRefusal(b:Booking,l:Line,companion=false):string|null{
  if(l.reversalOf)return 'A reversal line cannot be moved.';
  if(b.lines.some(r=>r.reversalOf===l.id))return 'This line is already reversed or moved.';
  if(l.kind==='adjustment'||l.correctionOf)return 'A credit note or correction line follows its original: it cannot be moved on its own.';
  if(l.kind==='discount'&&!companion)return 'A discount moves with the line it reduces: name it when you move that line.';
  if(l.kind!=='discount'&&!SF_MOVABLE_KINDS.includes(l.kind))return 'Only a room, service, food or meal-plan line can be moved.';
  return null;
}
/** What the statement says about a line of a stay: 'Moved to folio B' on an original whose reversal moved it, 'Moved from folio A' on the new line,
 *  'Reversal of a move to folio B' on the reversal itself, each with the id of the user who approved the move (the move's approval). Undefined
 *  when the line was never part of a move. */
export function sfMoveNote(s:State,b:Booking,l:Line):{text:string;approver?:string}|undefined{
  const folioOf=(id:string|undefined)=>{const x=id?b.lines.find(y=>y.id===id):undefined;return x?sfLineFolio(b,x):'?';};
  const approver=(rev:Line|undefined)=>rev?.moveApprover??(rev?.approvalId?s.approvals.find(a=>a.id===rev.approvalId)?.approver:undefined);
  if(l.movedTo)return {text:`Reversal of the move to folio ${folioOf(l.movedTo)}`,approver:approver(l)};
  const away=b.lines.find(r=>r.reversalOf===l.id&&r.movedTo);
  if(away)return {text:`Moved to folio ${folioOf(away.movedTo)}`,approver:approver(away)};
  if(l.movedFrom){const rev=b.lines.find(r=>r.reversalOf===l.movedFrom&&r.movedTo===l.id);return {text:`Moved from folio ${folioOf(l.movedFrom)}`,approver:approver(rev)};}
  return undefined;
}
// SF3-A1 (moveview): the words a printed statement / invoice adds to a moved charge, one wording on every printed surface (the server's DocumentBuilders.Folio, its tax invoice
// and this): `Label (Moved to folio B · approved by X)`, `Label (Moved from folio A · approved by X)` and the reversal `Moved to folio B · Label (Reversal of the move to folio B · approved by X)`.
// An approver who is not a known user prints the words alone, as on the server.
export function sfMoveDocSuffix(s:State,b:Booking,l:Line):string{
  const n=sfMoveNote(s,b,l);if(!n)return '';
  const who=n.approver?s.users.find(u=>u.id===n.approver)?.name.split(' · ')[0]:undefined;
  return ` (${n.text}${who?` · approved by ${who}`:''})`;
}
// /SF3-A1
/** Does this folio hold a live posted line, ignoring moved-away pairs? A charge that was moved to another folio (the original that has a move reversal, and the
 *  move reversal itself) counts as nothing posted; every other line (live, a plain reversal, a credit line) counts. Receipts are not lines. A folio emptied
 *  by moves has no live line. */
export function sfFolioHasLiveLine(b:Booking,id:string):boolean{
  return b.lines.filter(l=>sfLineFolio(b,l)===id).some(l=>!((!!l.reversalOf&&!!l.movedTo)||b.lines.some(r=>r.reversalOf===l.id&&!!r.movedTo)));
}
/** The one refusal of a move that would strand a discount (SFQ-5 with SFQ-8): after `moved` leave the source folio, it must not hold a live discount without a live
 *  charge line at that discount's taxBps, and its live net must stay >= 0. Null = fine. Server twin: SplitFolioRules.EnsureNotLeavingDiscount. */
export const SF_MOVE_LEAVES_DISCOUNT_TEXT='This charge has a discount on the same folio. Move the discount with it (name it), or the folio would be left with a discount and nothing to reduce.';
export function sfMoveLeavesDiscount(b:Booking,from:string,moved:Line[]):string|null{
  const gone=new Set(moved.map(l=>l.id));
  const live=b.lines.filter(l=>sfLineFolio(b,l)===from&&!l.reversalOf&&!gone.has(l.id)&&!b.lines.some(r=>r.reversalOf===l.id));
  if(live.reduce((a,l)=>a+l.amount,0)<0)return SF_MOVE_LEAVES_DISCOUNT_TEXT;
  // SF2B-MEALS20 (SFQ-20): a discount that names its charge (`adjusts`) is stranded exactly when that charge is not live on the folio; a discount without a link keeps the stage-1 rule (any live charge at its rate)
  const stranded=live.some(d=>d.kind==='discount'&&(d.adjusts?!live.some(c=>c.id===d.adjusts):!live.some(c=>c.kind!=='discount'&&c.kind!=='adjustment'&&c.taxBps===d.taxBps)));
  return stranded?SF_MOVE_LEAVES_DISCOUNT_TEXT:null;
}
/** SF2B stage-2 fix 1: the lines that move together land on the TARGET folio; their net must not be negative (an unlinked discount can be larger than the charge it travels with).
 *  Server twin: SplitFolioRules.EnsureCanMove (SF_MOVE_DISCOUNT_EXCEEDS). Null = fine. */
export const SF_MOVE_DISCOUNT_EXCEEDS_TEXT='The discounts moved with this charge are more than the charge, so the target folio would go below zero. Move a smaller discount, or correct it first.';
export function sfMoveDiscountExceeds(moved:Line[]):string|null{return moved.reduce((a,l)=>a+l.amount,0)<0?SF_MOVE_DISCOUNT_EXCEEDS_TEXT:null;}
/** True when a folio holds nothing: no receipt and no live line (a moved-away pair counts as nothing posted). Used by SF_FOLIO_REMOVE (SFQ-17 with SFQ-5). */
export function sfFolioEmpty(b:Booking,id:string):boolean{
  return !b.receipts.some(r=>(r.folio??SF_PRIMARY)===id)&&!sfFolioHasLiveLine(b,id);
}
// /SF2B-MOVE
