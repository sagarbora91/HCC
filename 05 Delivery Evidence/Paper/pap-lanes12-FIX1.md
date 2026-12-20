# PAP lanes 1-2 · fix round 1 (21 Dec 2026)

Answers `pap-lanes12-AUDIT.md` (verdict FIX, audited head `3b88b737`). Code commit `67019bd6` on `claude/mre`. Sonnet. Nothing on `main`; lanes 3-4 not started; waits for the Opus re-check.

## Per finding

| # | What changed | Files | Test (fails on the old code because) | Result |
|---|---|---|---|---|
| 1 must | `IssueInvoice` refuses a folio that has a paper row (Needed / Pending): `PAPER_NEEDS_INVOICE`. A Confirmed paper stay returns its paper invoice (as every repeat issue does), never a system number. Prototype / sync: `INVOICE_ISSUE` precheck refuses and the "Issue invoice" button is not shown on a paper stay. | server `InvoiceService.cs` (new optional `IPaperInvoiceStore`), `PaperInvoicePorts.cs`, `SqlPaperInvoiceStore.HasRowAsync`; `clients/sync/money.ts`, `features/folio/modals.tsx` | `FIX1_1_…` (Needed and Pending refused, Confirmed returns `INV/2627/M0012` with `Created=false`, zero `INV` invoices and series rows; old code numbered `INV/2627/0000001`); sync `FIX1 1` (precheck) | pass |
| 2 must | **Chosen: one server command.** `CheckoutStay` takes `PaperBill`; it marks the stay `Needed` in the SAME transaction (`IPaperCheckoutPort`). `EnterPaperInvoice` now requires the `Needed` row (no row = `PAPER_STATUS`). The mapper sends `paperBill:true` on the check-out and no separate mark; a refused entry leaves the stay marked and blocking the close. | `StaysContracts.cs`, `StaysCommands.cs`, new `Stays/PaperCheckoutPort.cs`, `PaperInvoiceService.EnterAsync`, `InvoicesEndpoints.cs`, `clients/sync/frontdesk.ts` | `FIX1_2_CheckoutStay_with_PaperBill…` (refused total leaves 1 `Needed` row, `paper` blocker present, IssueInvoice refused; old code: no row), `FIX1_2_EnterPaperInvoice_needs_the_mark…`; sync test asserts `paperBill:true` and no `MarkPaperInvoiceNeeded` | pass |
| 3 must | split stay + paper: refused `PAPER_SPLIT_V1` inside `CheckoutStay` before invoices are issued (the transaction rolls back: stay In house, no invoice, no row); the mapper refuses before any request, in the prototype's words | `StaysCommands.cs`, `clients/sync/frontdesk.ts` (precheck) | `FIX1_3_…` (real two-folio stay; old code numbered both folios); sync `FIX1 3` | pass |
| 4 should | **Un-cancel** a paper number and **release** a stay from "checked out on paper" to an ordinary system invoice, Manager / Owner (`PERM-INV-007`), reason 10-200, audit-logged; a Pending entry must be rejected first. New commands `UncancelPaperNumber`, `ReleasePaperStay` (prototype `PAPER_NO_UNCANCEL`, `PAPER_STAY_RELEASE`, mapped in sync; the prototype's release allocates the system INV on the business date) | `PaperInvoiceService.cs`, contracts, `InvoicesEndpoints.cs`, `handlers/paper-invoice.ts`, `clients/sync/paper-invoice.ts`, `stream-rbac-matrix.mjs` | `FIX1_4_…` (server), stream `FIX1 4a`, `FIX1 4b`, sync `FIX1 4` (no such command existed) | pass |
| 5 should | `sp_getapplock` on `paper-no:<property>:<number>` in enter, cancel and un-cancel: the second of two concurrent actions on one number sees the first's committed result and gets the typed refusal; no raw SQL error | `SqlPaperInvoiceStore.LockNumberAsync`, `PaperInvoiceService.CheckNumberAsync` / `CancelNumberAsync` | `FIX1_5_…` (two entries of one number at once: one ok, one `PAPER_NO_DUPLICATE`; cancel racing enter: exactly one wins, no number both cancelled and used) | pass |
| 6 should | a number longer than 16 characters is refused `PAPER_NO_FORMAT` on both sides (enter and cancel); the SQL parameters are widened so nothing can be cut silently; the master counts the `M` marker for `MAN` | `PaperInvoiceService.cs`, `SqlPaperInvoiceStore.cs`, `FrontDeskMastersRules.cs`, `handlers/paper-invoice.ts`, `domain/streams/frontdesk-master.ts` | `FIX1_6_…` (`INVXYZ/2627/M0012` refused, `HPEXYZ` MAN row refused, `HPE` accepted; old code stored `INVXYZ/2627/M001`), stream `FIX1 6` | pass |
| 7 should | credit note and bill correction on a paper stay / `MAN` invoice refused `PAPER_CN_V1` on both sides (request and execution); listed for lane 5 / `papcn` | `InvoiceService.RequestCreditNoteAsync`, `BillCorrectionService.cs`, `handlers/folio.ts` (CREDIT_NOTE), `handlers/bill-correction.ts`, sync `CREDIT_NOTE` precheck | `FIX1_7_…` (server, request refused), stream `FIX1 7`, sync `FIX1 7` | pass |
| 8 should | no change needed: with finding 2 the `Needed` row is mandatory, so the date rule `date = NeededDate` is now the only path and the reopened-day branch is reachable for lane 4 (test of case B stays a lane-4 item) | `PaperInvoiceService.EnterAsync` | (covered by `FIX1_2_…`) | pass |

No new migration (5010-5013 untouched, 5014-5016 free); no SCHEMA bump; no new permission.

## Counts and runs

- Prototype full `npm test` (4 processes): **3778/3778** (3770 before + 8 new: 4 stream, 4 sync); `tsc --noEmit`, `npm run build` clean. The full run the audit asked for is this one.
- `dotnet build Hcc.slnx -warnaserror`: 0 warnings, 0 errors.
- `Hcc.Invoices.Tests` **87/87** (79 + 8 new), `Hcc.Closing.Tests` 120/120, `Hcc.Billing.Tests` 181/181, `Hcc.Access.Tests` 113/113, `Hcc.Platform.Tests` (whole) 84/84, Integration `RoleReadMatrix` 1/1 (no role-read change: no new permission), plus because their code was touched: `Hcc.Stays.Tests` 116/116 (`CheckoutStay`), `Hcc.FrontDeskMasters.Tests` 20/20, `Hcc.Counter.Tests` 114/114 (bill correction).
- "Fails on the old code" is by construction of each assertion (see the table); the tests were not run against the old code.

## Not run

Full `dotnet test Hcc.slnx`; `Hcc.Integration.Tests` beyond RoleReadMatrix; Hall, Pos, Reporting, Ota projects; the gate; secret scan; emulator / APK; any rendering. Not built (unchanged from the DONE report): the server read side, GSTR-1 / register paper figures (lane 5), the outage record (lane 4).

## Owner / CA questions (the auditor's, unchanged)

- **O1 (owner).** A stay marked "checked out on paper" or a paper number marked cancelled by mistake: may the Owner undo it with a reason (and the stay then get a system number dated the re-entry day), or must the desk always find and type a paper number? *(Built as: yes, Manager or Owner, with a reason, the system number dated the day it is issued; reverse if the owner says otherwise.)*
- **O2 (owner).** A Rs 0 complimentary stay with no paper FO-08: still not built; the stay can only leave "needs an invoice" through a typed paper number or the release above.
- **C1 (CA).** Is the 5-paise band per slab per component, and a round-off up to 5 paise per slab (10 paise on a two-slab bill), acceptable?
- **C2 (CA).** Correcting a paper bill: credit note in HCC's `CRN` series from HCC's figures and a new system `INV`, or only a paper credit note (`HPE/2627/CN…`, lane `papcn`)? *(Refused `PAPER_CN_V1` until answered.)*
- **C3 (CA).** A paper invoice whose lines are all nil-rated (complimentary Rs 0): tax invoice in the manual series, or does it need to show as a bill of supply?
- **C4 (CA).** A slab variance beyond the band confirmed by the Owner: GSTR-1 will carry the paper tax and the books HCC's tax; is a rounding entry per invoice enough, or should such bills be refused until the folio is corrected?
