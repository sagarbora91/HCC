# PAP lanes 3-4 · DONE report (21 Dec 2026)

Branch `claude/mre`. Design `02 Planning/HCC_Paper_Bills_Reentry_Design_v1.md` sections 2.7 (money taken on paper) and 2.9 (the outage, CC-01 / CC-03). Rulings DEC-326 / 327. Built by Sonnet; **an Opus audit comes next; lane 5 not started.** Nothing on `main`.

## What was built

| Design / audit point | Built | Where |
|---|---|---|
| 2.9 outage record (CC-01) | Declare (`PAPER_OUTAGE_OPEN`: start date and time, cause, first invoice / receipt / GRC numbers), restore (`PAPER_OUTAGE_RESTORE`), FO-23 day figures typed per day (`PAPER_OUTAGE_DAY`), close (`PAPER_OUTAGE_CLOSE`), Owner countersign (`PAPER_OUTAGE_COUNTERSIGN`; an Owner who closes countersigns in the same step). One outage that is not closed at a time. Server: `OpenPaperOutage`, `RestorePaperOutage`, `RecordPaperOutageDay`, `ClosePaperOutage`, `CountersignPaperOutage` | prototype `domain/streams/paper-invoice.ts`, `handlers/paper-invoice.ts`; server `PaperReentryService.cs`, `PaperReentryRules.cs`, `SqlPaperReentryStore.cs`, migration 5014 |
| 2.9 re-entry log (CC-03) | `ppOutageLog` (invoices, receipts, cancelled numbers with status, manual total against HCC total, gap list) on the prototype; on the server `GET /api/v1/invoices/paper/outages` returns each outage with its FO-23 days, gaps and blockers | same |
| 2.9 close rules | Closing is refused (`PAPER_OUTAGE_OPEN_ITEMS`, with the items) while: a paper invoice is Needed or Pending; a number between the first number and the last used is neither entered nor cancelled; a paper **cash** receipt is on no paper shift; an FO-23 day of the outage is not typed. FO-23 figures that differ from HCC (invoice count / total, collections) are closed only by the **Owner, with a reason** (recorded). Deadline clock: restoration + 24 h, `ppOverdue` (prototype), never blocks an entry | same |
| 4.2 `PAPER_NOT_OUTAGE` | Once the property has recorded any outage, a paper invoice, receipt or shift needs an outage that is not closed and covers its date. With no outage on record nothing changes (so the lanes 1-2 behaviour and tests stand) | `needOutage` / `PaperOutageGuard` |
| 2.7 paper receipt (FO-09) | `PAPER_RECEIPT_ENTER` / `RecordPaperReceipt`: number `R-` + 4 to 6 digits (case / spaces normalised, unique per property, number lock), paper date (today or the Owner's reopened day), method from the payment-method master (reference when it asks), kind payment or deposit, on a confirmed or in-house stay. It is an ordinary receipt (the folio, ledgers and reports follow) with **no till and no shift**: **paper cash never reaches the live drawer** (prototype `drawer()` skips receipts with a paper number; server: no `pay.cash_movement`, `till_id` and `shift_id` empty) | `handlers/paper-invoice.ts` + `selectors.ts`; server `RecordReceiptAsync`, migration 5015 |
| 2.7 paper shift (FO-10) | `PAPER_SHIFT_ENTER` / `EnterPaperShift`: a closed shift of its own (date, Morning / Evening / Night, times, cashier, opening, paid-outs, handover, counted); expected = opening + cash receipts listed - paid-outs - handover; only cash paper receipts of that date, each on one shift only; a difference needs a reason (10-200 characters) and above Rs 200 the Owner | same |
| audit N2 (read side) | Server `GET /invoices/paper` (per stay: Needed / Pending / Confirmed, number, date, total) and `GET /invoices/paper/outages`; sync loader fills `paperX` (`stays` by booking id, `outages`); `ppStayState` is the one reader, used by the `INVOICE_ISSUE` and `CREDIT_NOTE` prechecks and the "Issue invoice" button, so in the production build the button is **hidden** on a paper stay and the client checks fire. Read gates (`reads.ts`) and the role-read matrix (`_role-reads.json`, regenerated) include the two routes | `clients/sync/paper-invoice.ts`, `reads.ts`, `money.ts`, `features/folio/modals.tsx`, `InvoicesEndpoints.cs` |
| audit N1 | **Chosen: issue in the same step.** `ReleasePaperStay` deletes the Needed row and issues the system invoice in the same transaction (`IssueInTransactionAsync`, dated the business date), exactly like the prototype. If the invoice cannot be issued (no hotel GSTIN, folio not settled) the whole release is refused with the invoice's own message and the stay stays marked, so the day close stays blocked. Result carries `InvoiceNo` | `PaperInvoiceService.ReleaseStayAsync` |
| small issues | lock timeout has its own message ("…being entered or cancelled by someone else; try again in a moment") instead of "database rejected"; the prototype master message counts the `M` marker (17 characters); a number longer than 16 says what to fix ("add a manual-series row with a shorter prefix, or shorten the tax-invoice prefix") on both sides; server tests for the bill-correction refusal (request side) and a **deterministic overlap** race test | `SqlPaperInvoiceStore.cs`, `frontdesk-master.ts`, `PaperInvoiceService.cs`, `PaperInvoiceSqlTests.cs`, `PaperReentrySqlTests.cs` |
| N4 | **Not built, for lane 5** (as instructed): cancel and un-cancel of a paper number must store the business date and respect the GST month / year lock once table 13 counts cancelled numbers | note |

Migrations: **5014** `ivc.paper_outage`, `ivc.paper_outage_day`; **5015** `ivc.paper_receipt`, `ivc.paper_shift`, `ivc.paper_shift_receipt`; 5010-5013 untouched; 5016 free. Both appended with `node tools/migrations-lock.mjs --add` and in `Hcc.slnx`. No SCHEMA bump (new fields optional: `Receipt.paperNo` / `paperDate`, `paperX.outages` / `shifts` / `stays`). No new permission (outage open / restore / close = `PERM-INV-007`, FO-23 day = `PERM-INV-002`, countersign and a big shift difference = `PERM-INV-003` Owner, receipt and shift = `PERM-PAY-001`). `_role-reads.json` regenerated once (only the two new routes).

## Tests (exact counts)

| Suite | New | Result |
|---|---|---|
| prototype full `npm test` (4 processes) | 12 (8 stream `[PAP34]`, 4 sync `[PAP34-SYNC]`) | **3790/3790** (3778 + 12) |
| `Hcc.Invoices.Tests` | 7 (`PaperReentrySqlTests`) | **94/94** |
| `Hcc.Closing.Tests` | 0 | 120/120 |
| `Hcc.Billing.Tests` | 0 | 181/181 |
| `Hcc.Access.Tests` | 0 | 113/113 |
| `Hcc.Stays.Tests` | 0 | 116/116 |
| `Hcc.FrontDeskMasters.Tests` | 0 | 20/20 |
| `Hcc.Counter.Tests` | 0 | 114/114 |
| `Hcc.Platform.Tests` (whole, migration lock) | 0 | 84/84 |
| Integration `RoleReadMatrix` | 0 | regenerated once, then verified 1/1 |
| `tsc`, `npm run build`, `dotnet build Hcc.slnx -warnaserror` | | clean, 0 warnings |

What they prove: the **golden day** on both sides (outage declared with first numbers, receipts R-0021 / R-0034, check-out on paper, invoice M0012 confirmed, paper shift expected 5,000.00 / difference 0, FO-23 agrees, restore, blockers empty, Manager closes, Owner countersigns, a closed outage takes no more documents); every receipt and shift rule; each close blocker with its text; the Owner-only close over a differing FO-23 with a reason; the 24-hour clock; paper cash absent from the live drawer (prototype `drawer()` unchanged, server: zero cash movements, receipts without till or shift); the read side and the client prechecks (N2); `ReleasePaperStay` issuing `INV/2627/0000001`; the bill-correction refusal on a paper invoice; the lock overlap (a separate connection holds the number's application lock, both entries queue behind it, then exactly one succeeds and one gets `PAPER_NO_DUPLICATE`).

## Not run

Full `dotnet test Hcc.slnx`; `Hcc.Integration.Tests` beyond RoleReadMatrix; Hall, Pos, Reporting, Ota projects; the gate; secret scan; emulator / APK; any rendering (no screen exists yet). The lock-timeout message itself (30 s wait) has no test. The accounting side of a paper receipt (the `ReceiptRecorded` event for a cash tender with no till) was not run against the accounting consumers: only the receipt, the folio and the reports were checked.

## Deviations

1. **The handover of a paper shift is recorded on the shift only; no ledger entry moves the cash to the owner or the bank.** The cash receipt posts Dr cash / Cr guest as any receipt; without a handover entry "cash in hand" in the books stays overstated by the handed-over amount until the Owner / CA decides the entry (question O3). The shift's own figures (expected, counted, difference) are exact.
2. **`PAPER_NOT_OUTAGE` applies only once an outage is on record** (like the book ranges): so lanes 1-2 documents keep working with no outage record. A property that never records an outage keeps the lanes 1-2 behaviour.
3. **The outage window is `start date` to `restoration date` (today while not restored);** documents are tied to an outage by date, not by a stored link. The re-entry log lists everything dated in the window.
4. **A shift is entered once per date and name; a `Needed` / `Pending` paper invoice anywhere blocks closing any outage** (not only those of the outage's days), as the day close already does.
5. **Server `OutagesAsync` computes gaps / blockers with the prefix of the first typed number** (no transaction for a read): with no first number it uses the prefix of the first used number.
6. **Deposits** are entered as receipts of kind `deposit` (same rules); a paper refund / deposit return is not entered (a paper credit note is lane `papcn`).
7. **The `FO-23` collections figure** is the sum of the paper receipts dated that day (payments and deposits); cash and non-cash together.
8. Server paper receipts do not run the cash guards (AF-PAY08 duplicate guard, the Rs 2,00,000 cash-per-day guard of ACC-2): the paper number's uniqueness takes the duplicate role; the cash cap is a question (O4).

## Owner / CA questions

- **O3 (owner, CA).** The ledger entry for a paper shift's handover to the owner / bank (AC-02): which accounts, and posted on the paper date? Until then books show the cash in hand until the cash is entered the usual way.
- **O4 (owner).** Does the cash-per-day cap (Rs 2,00,000 per guest / day) apply to paper receipts too?
- **O5 (owner).** The Rs 200 Manager limit on a paper shift difference (the prototype's `SHIFT_MANAGER_DIFF_LIMIT`): keep?
- **C5 (CA, audit-2).** May a paper number cancelled in a month whose GSTR-1 is filed be un-cancelled, and through which correction? (lane 5)
- **O1 follow-up (audit-2).** Refuse a release, or Owner only, when the stay checked out more than 30 days ago (late invoice, rule 47)? Not built.
- The auditor's open questions O1, O2, C1-C4 stand unchanged (`pap-lanes12-FIX1.md`).
