PASS WITH NOTES

# PAP lanes 1-2 · Opus re-check of fix round 1 (21 Dec 2026)

Re-check of `pap-lanes12-FIX1.md` against my first audit (`pap-lanes12-AUDIT.md`, commit `395adc98`). Code head `67019bd6`, report `6bbb5558`, branch `claude/mre`. I read `git diff 395adc98 HEAD` (26 files, +469/-42) and the code around every change. Each finding below was checked in the code, not taken from the report.

**Verdict.** All three must-fix findings are closed on the server and in the sync client. The four should-fix findings (4-7) are closed, with the caveats below. No must-fix remains. Two new should-fix points: the server's ReleasePaperStay does less than its prototype twin, and the production screens cannot yet see the paper state. Neither can put a wrong figure on an invoice or a return: the server refuses in every case I traced.

## Old findings, one by one

### 1 (must-fix): IssueInvoice gave a paper stay a system number. CLOSED

- Server, `InvoiceService.cs:112-115`: `IssueCoreAsync` refuses `PAPER_NEEDS_INVOICE` when the folio has any row in `ivc.paper_invoice`. This runs after the "existing invoice" return, so a Confirmed paper stay gets its own `MAN` invoice back (`Created = false`) and never a new number. `HasRowAsync` reads under `UPDLOCK, HOLDLOCK` (`SqlPaperInvoiceStore.cs:65`). `LoadForIssueAsync` has already locked the folio, the same lock MarkNeeded, Enter and CheckoutStay take, so a mark and an issue cannot interleave.
- I looked for every other issuing path. All folio-kind invoices go through `IssueCoreAsync`:
  - `IssueInvoiceAsync` (the endpoint).
  - `IssueInTransactionAsync`: split check-out (`SplitCheckoutPort.cs:67`), counter, hall, POS. Counter, hall and POS are other source kinds with no paper rows. A split stay cannot carry a paper row: Enter and MarkNeeded refuse split, and CheckoutStay refuses it (finding 3).
  - `IssueRevisionAsync` (bill correction) skips the guard by design. Bill correction is now refused on a `MAN` invoice, at request (`BillCorrectionService.cs:102`) and at execution (`:167`). A Needed or Pending stay has no invoice, so it cannot reach a correction.
  - Group invoices are built by `GroupInvoiceSource` from member lines routed to the master. That path is older than paper bills and was not part of this fix. See "Not checked".
- DI: `InvoiceService` and `StaysCommands` are both `AddSingleton<T>()`, and `IPaperInvoiceStore` and `IPaperCheckoutPort` are registered in the same container. The optional constructor parameters are therefore filled in the API, and in the test harness (`Hotel.Get<T>`).
- Prototype: the mock has no INVOICE_ISSUE handler, and every `fdmAllocate(s,'INV')` on a stay either skips paper stays (`folio.ts:577`), is refused for them (split `folio.ts:539`, bill correction), or is the deliberate release. The sync precheck `money.ts:442` refuses, but see new finding N2: in the production build it never fires.

### 2 (must-fix): a paper check-out on the server was not one transaction. CLOSED

- `CheckoutStayRequest.PaperBill` (`StaysContracts.cs`). `StaysCommands.cs:236-241` marks the folio Needed (`IPaperCheckoutPort` → `SetNeededAsync`) inside the check-out's transaction, after Departed. A missing port throws, which rolls back the whole check-out; it never checks out silently without the mark.
- `EnterAsync` now refuses `PAPER_STATUS` unless the row is Needed (`PaperInvoiceService.cs:129`). With no row it can no longer create one, so a refused entry leaves the Needed row, and `SqlClosingStore` keeps blocking the close with no override. The sync mapper sends `paperBill:true` and no separate MarkPaperInvoiceNeeded (`frontdesk.ts`). On an entry refusal it only warns, which is now correct because the mark is already stored.
- Test `FIX1_2_CheckoutStay_with_PaperBill…`: a wrong total is refused, the Needed row is kept, the `paper` blocker is present, and IssueInvoice is refused.
- Twin difference (accepted, record it): if the paper entry is refused, the prototype undoes the whole CHECKOUT and the guest stays in house. The server keeps the stay Departed and Needed. Both are safe, but the screens behave differently.

### 3 (must-fix): a split stay checked out on paper got system numbers. CLOSED

- `StaysCommands.cs:224-225`: the refusal `PAPER_SPLIT_V1` comes after `SettleSplitAsync` but before `CheckOutStayAsync` and `IssueFolioInvoicesAsync`. The throw rolls back the settlement writes. Test `FIX1_3`: a real two-folio stay ends with no invoice, no paper row, and the stay still `InHouse`.
- The sync precheck (`frontdesk.ts`, `sfIsSplit`) refuses before any request. The server still refuses if the precheck is bypassed.
- One limit: the server refusal needs the split port. With `split == null` (only the Stays and GstIds test harnesses), a split stay would go down the single-folio path and mark folio A only. Production always wires the port, so this is a note only.

### 4 (should-fix): no way back from a cancelled number or a Needed mark. CLOSED, notes below

- **Server:**
  - `UncancelNumberAsync` (`PaperInvoiceService.cs:291`): PERM-INV-007 (Manager / Owner), reason 10-200 characters (`CleanReason`), the number lock, then delete. It refuses `PAPER_NO_NOT_CANCELLED` when the number is not cancelled and writes the audit row `PAPER_NUMBER_RESTORED`.
  - `ReleaseStayAsync` (`:308`): the same permission and reason. It locks the folio, accepts only a Needed row (a Pending one must be rejected first), deletes that row and writes the audit row `PAPER_STAY_RELEASED`.
- **Prototype:** `UNCANCEL` and `RELEASE` use the same rules through `ppConfirms` (the PERM-APR-001 cell; this is the twin note from my first audit, unchanged). The log actions are `number-restored` and `released`. `stream-rbac-matrix.mjs` lists both commands for OWN and MGR.
- **Ledgers after a release:** no change. The folio's postings already sit in the books at HCC's figures, and issuing an invoice posts nothing (nothing subscribes to `InvoiceIssued`, checked in my first audit).
- **Day close after a release:** the row is gone, so the paper block lifts. In the prototype the stay gets its system INV in the same step. On the server it does not: see new finding N1.
- **O1 default (Manager or Owner, reason, system number dated the day it is issued). My view: safe as a default until the owner answers, for three reasons.**
  1. Release works only while no paper number is attached (Needed), so no stored paper invoice is ever replaced.
  2. It takes the same people who may confirm a paper bill.
  3. It leaves an audit row with a reason.

  Two residual risks for the owner and CA question:
  - The guest may already hold a handwritten bill whose number was never typed. Release then creates a second tax invoice for the same stay, and only the reason text records why.
  - Dating the invoice on the release day is right in HCC's terms, but a release more than 30 days after check-out produces a late invoice under CGST rule 47.

  Suggested later rule: refuse a release (or make it Owner only) when `needed_date` is more than 30 days before the business date. That is for the CA to decide; it is not a defect now.
- **Un-cancel and GST month locks:** neither cancel nor un-cancel checks the GST month or year lock (see N4).

### 5 (should-fix): cancel and enter could race. CLOSED

- `LockNumberAsync` (`SqlPaperInvoiceStore.cs:73`): `sp_getapplock` exclusive on `paper-no:<property>:<normalised number>`, owned by the transaction, with a 30 s timeout. It is taken in:
  - `CheckNumberAsync` (`PaperInvoiceService.cs:78`), which serves both Enter and the confirm re-check (`:140`, `:204`);
  - Cancel (`:279`);
  - Un-cancel (`:300`).
  
  In all three the lock comes before any read that decides the number's fate (in-use, cancelled, delete).
- **Does it serialise?** Yes. The command runner uses `ReadCommitted` (`SqlCommandRunner.cs:85`) and snapshot isolation is off, so the second holder's reads, made after it gets the lock, see the first holder's committed row and give the typed refusal. The lock key uses the same `Normalise` as the stored number, so case and spacing variants collide as they should.
- **Can it deadlock with check-out?** No. CheckoutStay never takes the number lock. The lock orders are:
  - Enter and Confirm: folio lock, then number lock.
  - Cancel and Un-cancel: number lock only.
  - IssueInvoice: folio lock, then the paper key range.
  - CheckoutStay: stay and folio, then the paper insert.
  
  No path holds the number lock while waiting for a folio, so there is no cycle. The other reads under the lock are index seeks on other numbers.
- Nit: a lock timeout `THROW 52407` is not in `SqlErrorTranslator`, so it reaches the user as UNAVAILABLE "The database rejected the request." instead of its own message.
- Correction to my first audit: before the fix, the duplicate did not reach the user as a raw 2601. The runner already translated it to NOT_AVAILABLE "someone else took it first". Still not the typed `PAPER_NO_DUPLICATE`, so the finding stood.

### 6 (should-fix): 16-character limit. CLOSED

- **Server:** `CheckNumberAsync` refuses `PAPER_NO_FORMAT` when the number is longer than `NoMax = 16`, before parsing. Cancel does the same. The SQL parameters are widened to 40, so nothing is cut silently. Un-cancel has no length check, but it only deletes and finds nothing.
- **Master:** `FrontDeskMastersRules.cs:115` adds 1 for the `M` marker on a MAN row. Six letters plus `/2627/M` plus four digits is 17, refused.
- **Prototype:** the same limit (`PAPER_NO_MAX`, `ppCheckNumber`) and the same master rule (`frontdesk-master.ts:314`).
- Nit: the prototype's master message prints `sample.length` without the M, so a refused 17-character MAN number says "would be 16 characters".
- Note: with no MAN row, the paper prefix falls back to the INV prefix (`PaperPrefixAsync`). A 6-letter INV prefix is allowed for INV (16 characters), but then every paper number is 17 characters and every entry is refused `PAPER_NO_FORMAT`. That is safe, but the desk cannot enter anything, and the master gives no warning on the INV row. Add a MAN row with a shorter prefix, or a warning.

### 7 (should-fix): credit note and bill correction on a paper bill. CLOSED

- **Server:** `RequestCreditNoteAsync` refuses a `MAN` invoice (`InvoiceService.cs:208`), and BillCorrection refuses at request (`:102`) and execution (`:167`). `CreditOnSourceReversalAsync` with the folio kind is called only from BillCorrection, after that guard. A Needed or Pending stay has no invoice, so neither path can start.
- **Prototype:** `CREDIT_NOTE` (`folio.ts:353`) and `BILL_CORRECTION_REQUEST` refuse a stay with `paperInvoice` or `paperInvoiceNeeded`. `blcExecute` has no guard of its own, but its request cannot exist.
- **Tests:** server test `FIX1_7` covers RequestCreditNote only. The two BillCorrection guards have no server test (N5).

### 8 (old should-fix: the reopened-day branch could never be reached). Agreed

With finding 2 the Needed row is mandatory, so `leftOn = row.NeededDate` is the only path and the reopened-day branch can now be reached. Testing it stays a lane-4 item, as the report says.

## New findings

**N1 (should-fix): server ReleasePaperStay does not issue the invoice; the prototype does.** `PaperInvoiceService.cs:308` only deletes the Needed row. The prototype's `RELEASE` deletes the mark and allocates the INV on the business date in the same step. The sync mapper sends ReleasePaperStay only (`clients/sync/paper-invoice.ts`). So on the server a released stay is Departed, has no invoice and no close blocker, until someone presses "Issue invoice". This is the same state an ordinary stay is left in when its invoice is refused (W4 D1, an older behaviour), so nothing is wrong in the books. But the twins differ, and a released stay can go uninvoiced unnoticed. Fix one of two ways: issue the invoice inside the release transaction (`core.IssueInTransactionAsync`, with the folio's default recipient), or have the mapper send IssueInvoice next and report a refusal as a warning.

**N2 (should-fix, for lane 3): the production screens cannot see the paper state.** In server mode no sync loader puts `paperInvoice` or `paperInvoiceNeeded` on a booking (grep of `src/clients`: only `money.ts:442` reads them). Three consequences:
- the FIX1 1 precheck (`money.ts:442`) and the FIX1 7 precheck (CREDIT_NOTE) never fire in the production build;
- `IssueInvoiceAction` (`modals.tsx:33`) shows "Issue invoice" on every departed paper stay, and pressing it gets `PAPER_NEEDS_INVOICE` from the server;
- in the prototype build that button is never shown anyway, so the new hiding condition does nothing yet.

This is safe, because the server refuses, but the report's line "the Issue invoice button is not shown on a paper stay" is not true in the production build until the server read side (lane 3) carries the two fields. Add a sync test that loads a server paper stay and checks the button is hidden.

**N3 (note): the race test does not prove the race.** `FIX1_5` starts two entries with `Task.WhenAll` but does not force them to overlap. On the old code it fails only when they really collide (then NOT_AVAILABLE, not `PAPER_NO_DUPLICATE`); one after the other they both behaved correctly even before the fix. The lock itself is correct by reading (point 5). A deterministic version holds the applock in a test transaction, starts the second call, then releases it.

**N4 (should-fix before lane 5): cancel and un-cancel ignore the GST month and year locks.** Once lane 5 counts cancelled numbers in GSTR-1 table 13, cancelling or un-cancelling a number in a filed month changes a filed return. `ivc.paper_cancelled` keeps only `cancelled_utc`; the request's `Date` is used only for the prefix. Store the business date of the cancel and run `EnsureNotLockedAsync` on it, in both commands and in the prototype twins.

**N5 (note): test gaps.** No server test for the two BillCorrection guards (`BillCorrectionService.cs:102`, `:167`). None for the 52407 lock-timeout path. FIX1_4 does not check that the books are unchanged after a release (true by construction, see point 4).

**N6 (nit): no audit row for the mark at check-out.** The CheckoutStay paper path writes no `PAPER_INVOICE_NEEDED` audit row, while MarkPaperInvoiceNeeded does. The check-out's own audit row exists but does not say "paper". Also, the paper flag on CheckoutStay needs only check-out permission, not PERM-INV-002. That is acceptable: marking a stay is less than issuing an invoice.

## Tests would fail on the old code (read, not run)

| Test | On the old code |
|---|---|
| FIX1_1 | IssueInvoice numbered `INV/2627/0000001`; the assert expects `PAPER_NEEDS_INVOICE`. Fails. |
| FIX1_2 (both), FIX1_3 | `CheckoutStayRequest` had no `PaperBill` parameter: does not compile. FIX1_2 "needs the mark": the old Enter accepted a stay with no row. Fails. |
| FIX1_4 | The commands did not exist: does not compile. |
| FIX1_5 | Fails only when the two calls overlap (N3). Not a reliable proof. |
| FIX1_6 | The old code stored `INVXYZ/2627/M001`, cut to 16; the assert expects `PAPER_NO_FORMAT`. Fails. |
| FIX1_7 | The old code accepted the request; the assert expects `PAPER_CN_V1` and zero requests. Fails. |
| Prototype stream `FIX1 4a/4b/6/7`, sync `FIX1 1/3/4/7` | Commands, codes or prechecks absent before the fix. Fail. |

## Hygiene

- **Migrations:** `git diff 395adc98 HEAD -- "08 Production/database"` is empty, so 5010-5013 and the lock file are untouched. No new migration.
- **Line endings:** `--shortstat` equals `--shortstat --ignore-cr-at-eol` (26 files, +469/-42), so there are no line-ending changes. The new file `PaperCheckoutPort.cs` is CRLF.
- **SCHEMA and permissions:** no SCHEMA bump and no new permission. No hex colours or real personal data in the diff. Test data uses fictional names.

## What the fix newly broke

Nothing found that breaks an older behaviour.
- An ordinary check-out sends no `paperBill`, and a sync test asserts it.
- A Rejected entry goes back to Needed (`ResetToNeededAsync`), so IssueInvoice's "any row" guard cannot strand it.
- The existing tests were moved to `PaperStayAsync` (marked first), which matches the new rule.
- The Stays and GstIds test harnesses build `StaysCommands` without the paper port; a PaperBill check-out there would throw. They do not send one.

## Not checked

- No test run. The builder reports Invoices 87/87, Stays 116/116, Counter 114/114, prototype 3778/3778; I did not repeat them. Reading settled every point, so I did not use the job lock.
- Group billing: whether a group member checked out on paper can also have routed lines on a group invoice (`GroupInvoiceSource`). The paper code has no group rule on either side. This interplay is older than paper bills; it is worth a question before lane 5.
- The full server solution, the integration tests, the gate, the secret scan, APK and screens.
- The prototype stream tests beyond the FIX1 bodies.

## Owner / CA questions (adds to O1, O2, C1-C4)

- **O1 follow-up (owner, CA):** should a release be refused, or Owner only, when the stay checked out more than 30 days ago (a late invoice under rule 47)?
- **C5 (CA):** may a paper number cancelled in a month whose GSTR-1 is filed be un-cancelled, and if so, through which correction in the return?
