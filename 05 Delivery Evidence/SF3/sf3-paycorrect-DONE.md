# SF3 lane B1 `paycorrect` — DONE

Branch `claude/sf3-paycorrect` (from `claude/sf3` = `8e3e957b`), worktree `E:\Projects\HCC\worktrees\sf3-paycorrect`. Built by a Sonnet session, 18 Dec 2026. Opus audits next. The `03 Prototype\node_modules` junction is in place; nothing else was removed.

## 1. The rule now in force (plain words)

"Correct payment type" (owner answer RPQ-3). A receipt that was entered under the wrong payment method (Cash instead of UPI) is corrected like this:

1. **Who asks:** anyone who records payments (prototype coarse `payments`, server `PERM-PAY-001`). **Who approves:** a Manager or the Owner (server `PERM-APR-001`). A Manager / Owner who asks approves in the same step; anyone else files a `payment-type` approval, which only a Manager or the Owner can decide. Nobody approves their own request. Housekeeping, maintenance and supervisor cannot ask at all. Reason: 10 to 200 characters.
2. **What can be corrected:** a **payment** (advance) receipt or a **deposit** receipt, to another **active front-desk method** of the payment-method master. A refund, a deposit return, a company-credit, guest-credit (Udhaar), OTA-credit or deposit-apply receipt is not a payment type and is refused. A departed or invoiced stay may be corrected (the payment type is not an invoice field).
3. **What does not change:** the amount, the folio, the stay's totals, any invoice or tax figure. The receipt row is never edited (`pay.receipt` stays append-only). The change is **one append-only record**: old method, new method, amount, reason, who asked, who approved, request and approval times, and the business date of the approval (prototype `Booking.methodChanges`, server `bill.receipt_method_change`). A receipt may be corrected again; every step is kept and each check runs against the CURRENT method.
4. **The books follow on the business date of the approval.** The original day's closing record is never edited. Every figure that groups receipts by method and date reads the receipt at its **entered** method on its own day, plus on the approval day a signed pair: minus the amount on the old method, plus it on the new one (prototype `pcReceiptsOf`, server view `pay.receipt_books`). The pair sums to zero, so receipt totals and balances do not move. One Journal is booked on the approval day: **Dr the new method's ledger · Cr the old method's ledger** (no new ledger; 1100, revenue and GST do not move). A drawer leg (Cash) is one signed `pay.cash_movement` / prototype drawer movement of the open shift, so expected cash and the cash book move.
5. **Refusals (typed reason, same words on both sides):** `PC_REASON`, `PC_SAME_METHOD` (against the current method), `PC_METHOD_UNKNOWN` (unknown, retired or not usable at the front desk), `PC_NOT_PAYMENT`, `PC_HAS_REFUND` (a refund paid or requested against the receipt fixes its method), `PC_LOCKED_PERIOD` (the receipt's day or the approval day is in a locked accounting day, GST month or financial year), `PC_PENDING` (one request per receipt), `SF_COMPANY_FOLIO` (a company folio takes no cash). The approval checks every rule again.
6. **Screen:** a "Correct payment type" action on every payment / deposit receipt row (desktop folio and phone folio), a small form (method, reference when the method needs one, reason), the receipt row reads the current method with "corrected from X". Folio read on the server carries `CorrectedFrom`.
7. **Report** `rpt.money.payment-corrections` (money, P2, built; Owner, Manager, Accountant via `PERM-RPT-002`): Date corrected, Receipt date, Stay / folio, Guest, Entered as, Corrected to, Amount, Reason, Requested by, Approved by, Approved at; total row; both sides.

## 2. Golden (encoded in both test suites)

Day D, one stay: **Rs 5,000.00 Cash** and **Rs 2,000.00 Card**. Reception asks to correct the Cash receipt to UPI ("paid by UPI, entered as cash"); the Manager approves.

| | before | after |
|---|---|---|
| receipts total | 7,000.00 | 7,000.00 |
| stay paid / balance / total | as entered | unchanged (checked field by field) |
| by method (closing summary, approval day) | Cash 5,000.00 · UPI 0.00 · Card 2,000.00 | **Cash 0.00 · UPI 5,000.00 · Card 2,000.00** (7,000.00) |
| drawer expected cash / shift cash movements | includes the 5,000.00 | falls by **5,000.00** (net 0 for that shift: a −5,000.00 movement) |
| vouchers | — | **one** Journal: Dr UPI ledger (1010) 5,000.00 · Cr Cash ledger (1000) 5,000.00 on the approval day; every original voucher unchanged |
| guest ledger 1100 | any | unchanged |
| trial balance | balanced | balanced; **period debits +5,000.00 and credits +5,000.00**; the 1010 debits and the 1000 credits each grew by exactly 5,000.00; every other account equal; closing totals unchanged |
| report row | none | Entered as Cash, Corrected to UPI, Rs 5,000.00, requested by Reception, approved by the Manager |

A second test puts the receipt a day earlier: the earlier day's figures stay as entered, today shows Cash −5,000.00 / UPI +5,000.00, and the report files the row under the day it was corrected.

## 3. What was built — files

Prototype (`03 Prototype`): new `src/domain/streams/payment-correction.ts`, `src/services/mock/handlers/payment-correction.ts` (command `PAYMENT_TYPE_CORRECT` and `pcDecide`), `src/domain/reports/p2-c/payment-corrections.ts`, `src/features/folio/PaymentCorrect.tsx` (modal `pay-correct`), `tests/stream-sf3-paycorrect.mjs`, `tests/rpt-golden/goldens/rpt.money.payment-corrections.json`. Changed (inside `SF3-B1` blocks or one line each): `types.ts` (optional `Booking.methodChanges`, type `MethodChange`, `Receipt.methodChangeOf` on derived rows only), `handlers/folio.ts` (APPROVAL branch), `handlers/index.ts`, `domain/streams/folio.ts` (approval kind + label), `domain/streams/closing.ts` (3 readers), `domain/selectors.ts` (drawer), `domain/streams/accounting.ts` (the Journal + dates), `accounting-guards.ts` (cash limit reads the effective method), `features/folio/modals.tsx` and `register.tsx`, `mobile/money/Folio.tsx` (row action, current method, "corrected from"), `services/mock/index.ts` (export), `domain/reports/register.ts`, `catalogue.json` (generated).

Server (`08 Production`): new `Hcc.Domain/Billing/PaymentTypeCorrectionRules.cs`, `Hcc.Application/Billing/PaymentTypeCorrectionService.cs` (service + store port, also the `ILfApprovalHandler`), `Hcc.Contracts/Billing/PaymentTypeCorrectionContracts.cs`, `Hcc.Infrastructure.SqlServer/Billing/SqlReceiptMethodChangeStore.cs`, `Hcc.Reporting/Reports/P2B/PaymentCorrectionsReport.cs`, migrations `4972_receipt_method_change.sql` and `4973_receipt_books_view.sql`. Changed: `BillingRules.cs` (`AdjustmentAction.PaymentType`, code `payment-type`, LF-money), `BillingPorts.cs` / `BillingQueries.cs` / `BillingContracts.cs` / `SqlBillingStore.cs` (folio read: current method + `CorrectedFrom`), `AccountingContracts.cs` (event `ReceiptMethodChanged`), `AccountingSource.cs` + `AccountingEventMapper.cs` + `AccountingVoucherProjector.cs` (the Journal), `SqlReportSource.cs`, `SqlMoneyReportSource.cs`, `SqlFlowsStore.cs` (now read `pay.receipt_books`), `SplitFolioEndpoints.cs` (DI + route `CorrectPaymentType`), `HccComposition.cs` (report), `P2BReports.cs` (comment), `Hcc.slnx`, `migrations.lock.json`, `tests/Hcc.Reporting.Tests/catalogue.json`. Docs: `02 Planning/HCC_Report_Catalogue_v1.md` (row and the batch-B note: planned → built).

New tests: `tests/stream-sf3-paycorrect.mjs` (10 tests), `Hcc.Billing.Tests/Sql/PaymentCorrectionSqlTests.cs` (5), `Hcc.Accounting.Tests/Sql/Sf3PaymentCorrectionTrialBalanceTests.cs` (1), `Hcc.Reporting.Tests/P2B/PaymentCorrectionsReportTests.cs` (2), `Hcc.Reporting.Tests/Sql/Sf3PayCorrectReportSqlTests.cs` (1), `Hcc.Integration.Tests/Sf3PayCorrectTests.cs` (1, over HTTP with the real policy and projection).

## 4. Tests run (final head, one at a time through `Invoke-Serialized.ps1`)

| check | result |
|---|---|
| `npx tsc --noEmit` | clean |
| `npm test` (4 processes) | **3619 / 3619** (lane base 3609, +10 = my file; first run of the lane found 12 failures of mine, see 5, all fixed) |
| `npm run build` | exit 0 |
| `dotnet build Hcc.slnx` | 0 warnings, 0 errors |
| `Hcc.Billing.Tests` | 138 / 138 (+5) |
| `Hcc.Invoices.Tests` | 63 / 63 (untouched) |
| `Hcc.Accounting.Tests` | 326 / 326 (+1) |
| `Hcc.Closing.Tests` | 119 / 119 (untouched) |
| `Hcc.Reporting.Tests` | 266 / 266 (+3) |
| `Hcc.Integration.Tests` | 112 / 112 (+1) |

Start counts: prototype 3609 as given. Server start counts are **derived by subtraction** (end minus my new tests), not measured on the branch before I started: Billing 133, Accounting 325, Reporting 263, Integration 111. Not run (by instruction): full `Hcc.slnx` test run, the gate. `git diff --stat` equals `git diff --stat --ignore-cr-at-eol` for every commit (checked before each commit; one `sed -i` rewrote the mixed line endings of `register.ts` once, caught and redone byte-safe before it was committed).

## 5. Existing tests and files I had to change (and why)

- `tests/stream-rpt-p2-b.mjs`: one assertion pinned "payment-corrections is blocked and not registered" (`undefined`); now `status === 'built'` (RPQ-3 built it). Same for `Hcc.Reporting.Tests/P2B/P2BReportsTests.cs` (`Assert.False` → `Assert.True` on the catalogue key).
- `tests/stream-rbac-matrix.mjs`: one new row in the documented command table (`PAYMENT_TYPE_CORRECT` for OWN MGR REC CSH), as the test demands for every command. `Hcc.Reporting.Tests/EngineTests.cs`: one line in the explicit server catalogue list.
- The first full `npm test` failed 12 tests (the RBAC command table, 11, and the report golden drift): both fixed as above; the report golden is a **new** file (`rpt.money.payment-corrections.json`, no row in the shipped fixtures); `accept.mjs` was run and **no existing golden changed** (git showed only the new file).
- No existing golden moved. `SCHEMA`, BASE and FY26 untouched. No APK version change.

## 6. Mutation checks (disable the rule, see the test fail, restore, nothing committed)

Prototype (`HCC_TEST_ONLY=sf3-paycorrect`):

| rule disabled | result |
|---|---|
| books do not follow (`pcReceiptsOf` returns the receipts only) | 4 tests fail (golden, original-day, second correction, cash limit) |
| not-a-payment-type refusal removed | refusals test fails |
| everyone approves in the same step | golden, "who", locked-period tests fail |
| refund-fixes-method refusal removed | refusals test fails |
| same-method refusal removed | refusals + "second correction" fail |
| the Journal removed from `accLiveVouchers` | golden fails |

Server:

| rule disabled | result |
|---|---|
| signed cash movement of the drawer leg not written | 3 of 5 `PaymentCorrectionSqlTests` fail |
| accounting event not published | trial-balance test fails |
| not-a-payment-type refusal removed | refusals test fails |
| everyone approves in the same step | golden and "Manager / Reception" tests fail |
| refund-fixes-method refusal removed | refusals test fails |
| locked-period refusal removed | locked-period test fails |
| `SqlReportSource` back on `pay.receipt` (books do not follow) | `Sf3PayCorrectReportSqlTests` fails |

(Two mutations first failed to compile under warnings-as-errors; redone as compilable edits; the results above are from those.) The trial-balance test asserts the **period movements grew** by 5,000.00 on exactly the two method ledgers and the totals, and that a positive control (no correction journal before) holds.

## 7. Defaults used (the owner confirms)

1. **Deposits are correctable too** (kind payment or deposit); the brief says "payment receipt". A deposit return, refund and all credit receipts are refused.
2. A receipt with a refund **paid or requested** against it is refused (`PC_HAS_REFUND`): a refund goes back through the original method, so changing the method under it would split the pair.  Any refund row against the receipt counts, even a finished one.
3. **D-1 (books date):** the correction posts on the **business date of the approval**; the closed day is never edited; the report shows both dates; a locked period of the receipt's day **or** of the approval day refuses.
4. **Drawer legs:** a cash leg needs an **open shift**. Correcting FROM cash uses the till that took the receipt; correcting TO cash needs the till named (`TillId`; the prototype needs the cash shift open). Refusal words: "The cash shift is closed. Open a cashier shift first." / "Choose the till that takes the cash."
5. **No new permission** (migrations 4974–4975 left unused; `_role-reads.json` untouched): `PERM-PAY-001` asks, `PERM-APR-001` decides, `PERM-RPT-002` reads. The Manager's cell of `PERM-APR-001` carries a Rs 1,000 **discount** limit; it is read as a capability here (`HasAsync`), so a Manager approves a Rs 5,000 correction. Found by the real-policy trial-balance test ("Amount needed for a limited permission" with the fake policy hiding it).
6. A corrected receipt may be **corrected again**; the same-method check is against the current method.
7. A company folio takes no cash (`SF_COMPANY_FOLIO`, the prototype's words with "(DEC-076)"). The older server check in `SplitFolioRules.EnsureReceiptFolio` has shorter words; I did not touch it.
8. The ACC-2 B9 cash limit: a correction TO cash is checked against it; cash corrected away no longer counts (the guard reads `pay.receipt_books` / `pcReceiptsOf`).
9. A pending request does not touch the folio version and the decision does not check "stale version": nothing on the folio changes.
10. The server work is in a **new service** (`PaymentTypeCorrectionService`, same pattern as `FolioChargeMoveService`) and a new endpoint block, not "one method block in `BillingService.cs`" (contract section 3 B1 row says so); no line of `BillingService.cs` changed.
11. The report's "Stay / folio" shows the folio letter only when the stay is split (server: more than one folio; prototype: the receipt carries a folio). "Approved at" is UTC on the server and the simulated clock in the prototype.

## 8. Decisions proposed (DEC-312–314; the orchestrator enters them)

- **DEC-312** — Correct payment type: a billing user asks, a Manager or the Owner approves, reason 10–200 characters; the receipt is never edited; one append-only record keeps old/new method, reason, requester, approver and times; amount, folio and totals never change; refunds, deposit returns and credit receipts are not payment types; a refund against the receipt, a locked period or a company folio taking cash refuse it (owner answer RPQ-3).
- **DEC-313** — The books follow on the business date of the approval (D-1 default): one Journal Dr new method / Cr old method, a signed cash movement of the open shift for a drawer leg, and every report that groups receipts by method reads the entered method on its own day plus a signed pair on the approval day (`pay.receipt_books`). The closed day is never edited.
- **DEC-314** — No new permission: the request is `PERM-PAY-001`, the decision `PERM-APR-001` read as a capability (the Manager's discount limit does not apply), the report `PERM-RPT-002` (Owner, Manager, Accountant; never housekeeping, maintenance, supervisor).

## 9. For the CA

Nothing in GST changes (payment type is not an invoice or tax field). Point to confirm: the two ledgers a correction moves between are those of the payment-method master (defaults 1000 Cash and 1010 UPI, parties = tills / bank accounts); the cash-limit guard (Income-tax Act 2025 s.186, already flagged "verify") reads the corrected method.

## 10. NOT verified

- **No screen was rendered or looked at**: the desktop modal, the phone row action and the "corrected from" text compile and the commands are tested, but I did not open the app, take screenshots or run FIT / phone checks beyond the existing `[FIT]` test (it passes; `mobile/money/Folio.tsx` is already in its allow-list, so no `FROM_MAIN` line was added). DEC-213 / 48 px / 360 px fit of the new form are unchecked.
- **Readers that still read the entered method** (not followed by a correction): the printed receipt document (`doc.receipt`, it shows the receipt as issued), the legacy study / analytics payment mix (`legacy-input`, `SqlAnalyticsInputSource`), `rpt-revcat`, `TaxSql` cash-paid names, `P2BSource` (refunds only), the payment-method master's "records use this method" count. Tally and ledger exports follow because they read vouchers.
- `pay.receipt_books` is a `UNION ALL` view read by three readers; no performance run (`GstSpecifiedPremisesPerfTests` was not required: no term was added to a tariff lookup).
- Two drawer methods in one till (cash to cash) are handled as "nothing moves in the drawer" but have no test; the `till_id` of a receipt whose shift was closed long ago was not tried (the correction would be refused for want of an open shift).
- The server `Approved at` time zone; real-device and emulator runs; the gate; `GroupReceipt` (group master folio) receipts, which are a different table and are not covered.

## 11. Shared files touched

`Hcc.slnx` (block `SF3-PAYCORRECT`), `migrations.lock.json` (`--add`, in order), `handlers/index.ts` (`SF3-B1` blocks), `domain/types.ts` (`SF3-B1` block, optional fields), report registry (`register.ts` one line), `catalogue.json` (both copies, generated), `SplitFolioEndpoints.cs` and `HccComposition.cs` (`SF3-PAYCORRECT` blocks), `EngineTests.cs` (one line), `stream-rbac-matrix.mjs` (one row).

## 12. Contract paragraphs corrected

None. (SF3-CONTRACT section 3 B1 row names "`BillingService.cs` (one new method block)" and "`LfApprovalDecisions.cs`": I used a new service class registered as an `ILfApprovalHandler`, which is how `LfApprovalDecisions` finds its handlers; stated in default 10.)

## 13. Open questions for the owner

1. Deposits: correctable as built (default 1) — keep?
2. A refund against the receipt fixes its method (default 2) — right, or should the refund follow the corrected method?
3. Should the printed receipt show the corrected method (it shows the entered one today)?
4. D-1 as built: books on the approval day.

## 14. Fix round 1 (answers to the Opus audit `sf3-paycorrect-AUDIT.md`, 18 Dec 2026)

Every fix has a test that fails without it (I put the fix back out one at a time, saw the matching test fail, then restored it; nothing of that is committed). Money rules were not reworked.

| # | Audit finding | Result |
|---|---|---|
| 1 | Blocker: no server-mode mapping | **Fixed.** `03 Prototype/src/clients/sync/money.ts`: `PAYMENT_TYPE_CORRECT` → `CorrectPaymentType {receiptId, tender, reason, reference, tillId}` (desk till only when the new method is drawer cash; away from cash the server uses the receipt's own till); precheck with the same words (reason, method, reference, no open shift). `money/wire.ts`: `correctedFrom` mapped from `FolioReceiptView.CorrectedFrom` onto the receipt, and the server approval action `payment-type` becomes kind `payment-type`. `pcCorrectedFrom()` feeds the "corrected from" marker on desktop and phone. **Sync files were not in the contract row; touched on the orchestrator's word.** Test: `tests/sync-sf3-paycorrect.mjs` (6 tests; the mapping test fails when the mapping is removed). |
| 2 | Server approver wider than the prototype | **Fixed, one rule on both sides.** Server `ApprovesAsync`: `RequireAsync(PERM-APR-001, amount 0)`; an Allow or a Limit grant approves (the Manager's Rs 1,000 is a discount limit and does not apply), a request-only grant and a denial do not. Same-step approval and the decision both use it, with the words "A correction of a payment type is approved by a Manager or the Owner." Prototype: `can(s, uid, 'approve')` (was a role-name check). Server tests: custom request-only role (files the request, cannot decide, refused with the words), custom limited role (approves Rs 2,000.00 in one step), Manager control. Prototype test pins the same words. **Decision to confirm:** "full grant" means Allow or Limit-ignoring-the-amount, because the real Manager cell is a limited one. |
| 3 | To-cash request with no till could never be approved | **Fixed on the server.** At the request, when exactly one leg is drawer cash, a till must be known (named, or the receipt's own when going away from cash): "Choose the till that takes the cash." and an open shift on it (the existing words). Nothing is filed on a refusal. Checked again at the approval. Prototype already refused at the request (one shared drawer, no till choice, so the till words do not exist there); a prototype test now pins it, both directions, and "no approval filed". Server test covers request → refusal → request → approval later to cash. |
| 4 | Refund of a corrected receipt defaulted to the old method | **Fixed.** Server `BillingService` execution reads `IBillingStore.CurrentReceiptMethodAsync` (default method and the retired-method allowance). Prototype `REFUND_EXECUTE` reads `pcMethodOf`. Sync: no code change needed, because the server's folio read sends the current method as `tender` and the sync default reads it; pinned by a sync test (this one passes without a change). Tests: server (Cash → UPI, refund with no tender is UPI), prototype (same, and an uncorrected receipt keeps its own method). |
| 5 | Locks and cash-to-cash untested | **Added.** Approval-day lock with the receipt day open: server (`PaymentCorrectionSqlTests`, fake hook, three cases incl. receipt-day-only), real hooks (`Sf3PaymentCorrectionLocksTests`: a locked GST-month day `acc.period_lock`), prototype (day, GST month, financial year, both directions). Financial year on the server: a receipt in a locked year is refused, the open-year receipt passes. Note: the approval day in a locked year is also refused by the command runner itself (`YearLockedCommandRunner`), so that half of the FY check is not separately mutation-tested on the server (it is on the prototype). Cash to cash: server (second drawer method "Petty cash": no movement, no cash leg on the record, the view's pair carries no till or shift) and prototype (Bar cash on its own till; no shift needed). `TaxSql` paid-in-cash columns: **fixed** to read the method as corrected up to the END of the reported range (`c.business_date <= @to`). A range that ended before the approval keeps the method as entered, so no figure of a closed range moves. Test `Sf3PayCorrectTaxSqlTests` (fails with the old SQL). |
| 6 | Lock order | **Fixed.** Correction and decision now lock folio → approval → receipt, as refund execution does (the receipt's folio is read without a lock first, `ReceiptFolioAsync`). No deadlock test: timing cannot be reproduced reliably; reasoned from the code. |
| 7 | Cashier shown over after the original shift closed | **Left** (owner decision), as asked. |
| 9 | "Approved at" in UTC on the server report | **Left, listed.** Not a one-line change on both sides (the server needs the property's time zone). |
| 8, 10, 11 | Twin differences (renamed method on the server counts as the same row, report folio letter counts removed folios, total adds each step), master usage count of a method used only as a `to`, printed receipt, legacy study payment mix, `rpt-revcat` claim | **Not changed**, listed as notes. The DONE section 10 claim about `rpt-revcat` was wrong (it reads no receipt method); ignore it. |

Other changes in this round: new server rule text `TillText`; a harness helper (two custom principals in `FakeAccessPolicy`, request-only and limited) in `BillingHarness.cs`; `IBillingStore.CurrentReceiptMethodAsync` (default null) and `IReceiptMethodChangeStore.ReceiptFolioAsync`. No migration, no new permission. No existing test was changed.

### Checks at the final head (run one at a time through the lock)

- `npx tsc --noEmit` clean; `npm run build` exit 0; `dotnet build Hcc.slnx` 0 warnings, 0 errors.
- `npm test` 3629 of 3630 (base 3619, +11: 5 new tests in `stream-sf3-paycorrect.mjs`, 6 in `sync-sf3-paycorrect.mjs`). The one failure was the timing test `[HIST-A] budgets` (generation 1.83 s against 1.5 s while the machine was loaded); it passes alone (455 ms).
- Server: Billing 143 (+5), Invoices 63, Accounting 328 (+2), Closing 119, Reporting 267 (+1), Integration 112 (no new test; unchanged).
- Not verified: no screen was rendered after this round either; no lock-order deadlock test; the real policy was not run against a request-only custom role (the fake policy models it).

## 15. Fix round 2 (answers to the Opus re-check `sf3-paycorrect-AUDIT2.md`, 19 Dec 2026)

| # | Finding | Result |
|---|---|---|
| 13 | Prototype approver read the coarse `approve` grant | **Fixed.** `handlers/payment-correction.ts`: one helper `pcApproves(s,uid)` = `authorize(s,uid,'PERM-APR-001',{amount:0}).decision==='allow'`, used in `pcDecide` and in the same-step branch. Same rule and the same refusal words (`PC_APPROVER_TEXT`) as the server's `ApprovesAsync`. Test `[fix2·13·18]`: a Manager copy narrowed to Request and one narrowed to Deny each hold the coarse `approve` grant, only file a request, and are refused with `FORBIDDEN` and the approver words when they decide a pending request (nothing booked); Manager and Owner still approve in the same step and decide a request. **Mutation tried:** putting back `can(...,'approve')` in both places → that test fails ("request: only files the request"). |
| 18 | `pcDecide`'s own approver check not reached | **Closed by the same test.** **Mutation tried:** `pcDecide`'s check made always true → the test fails (the narrowed role's decision goes through). |
| 14 | Approval-day lock said "The receipt dated" | **Fixed on both sides, identical text.** When the locked day is not the receipt's own day: "The correction would be booked on {date}, which is in a locked {accounting day or GST month / financial year YYYY-YY}. Unlock it first (Owner), then correct the payment type." The receipt day (also when both days are locked, and when receipt day = approval day) keeps "The receipt dated {date} is in a locked …". Reason code `PC_LOCKED_PERIOD` unchanged. Server: `PaymentTypeCorrectionRules.LockedPeriodText(date, what, approvalDay)`, service passes `d != receipt.BusinessDate`. Pinned: prototype test `[fix2·14]` (day, financial year, receipt day, both locked, same day) and the two updated assertions in `[fix1·5]`; server `Sf3PaymentCorrectionLocksTests` (updated text) and `PaymentCorrectionSqlTests` fix1_finding5 (approval-day-only and receipt-day-only, exact text). **Mutation tried (prototype):** old wording back → both tests fail. Server: exact-text asserts, not mutated separately. |
| 16 | `_one.mjs` does not await async tests | **Fixed** (a few lines): tests are queued and awaited one after the other. Not used to judge the new tests; they ran through `tests/run.mjs`. |

Findings 15 and 17 and the older owner notes: left alone. No migration, no new permission, no existing test removed (two assertions changed to the new words).

### Checks at the final head (one at a time through the lock)
- `npx tsc --noEmit` clean; `npm run build` exit 0; `dotnet build Hcc.slnx` 0 warnings, 0 errors.
- `npm test` **3632 of 3632** (base 3630, +2: `[fix2·13·18]`, `[fix2·14]`). A first run at this head gave 3631 of 3632 with one failure whose name my output filter cut off (earlier rounds saw only the machine-load timing test `[HIST-A] budgets`); a clean rerun passed all. The focused file `stream-sf3-paycorrect` + sync file: 79 of 79 (3 async).
- Server: `Hcc.Billing.Tests` 143 of 143, `Hcc.Accounting.Tests` 328 of 328 (no new test methods; four assertions added or changed). No other project touched.
- Not verified: no screen rendered; the server wording mutation was not run (exact-text asserts only); no real-policy server test for a narrowed role (audit's optional extra in 13).
