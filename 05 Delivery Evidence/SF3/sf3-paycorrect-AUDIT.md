FIX

# SF3 lane B1 `paycorrect` — Opus audit

Branch `claude/sf3-paycorrect`, head audited `44670972` (base `8e3e957b`, 56 files, +1905 / −29). Auditor: Opus session, 18 Dec 2026. No product code or test was changed; this file is the only output.

**Verdict: FIX.** The money core is right: the receipt row is never edited, totals do not move, the books move on the approval day by a signed pair and one Journal (Dr new · Cr old), closed days keep their figures, and the golden case works out to the paisa on both sides. But the production app (server mode) cannot reach the new server command at all (finding 1), and four should-fix points follow: who may approve on the server (2), a to-cash request that can never be approved (3), refunds of a corrected receipt default to the old method (4), and untested lock rules (5).

## How I checked

- Read `SF3-CONTRACT.md` (B1 row, reserved 4972–4975, DEC-312–314), brief B1 and the audit template in `SF3_Briefs.md`, the DONE file, and the whole diff.
- Read every new and changed server file (`PaymentTypeCorrectionService.cs`, `PaymentTypeCorrectionRules.cs`, `SqlReceiptMethodChangeStore.cs`, migrations 4972 / 4973, `AccountingEventMapper.cs`, `AccountingSource.cs`, `AccountingVoucherProjector.cs`, the readers) and the prototype twins (`payment-correction.ts` stream and handler, `folio.ts` APPROVAL, `closing.ts`, `accounting.ts`, `selectors.ts`, `accounting-guards.ts`, the report, the modal).
- Followed the readers of the new view `pay.receipt_books` into `DailyPackCalculator`, `ReceiptsDepositsReport`, `SqlFlowsStore`, `SqlMoneyReportSource`, and every remaining `pay.receipt` reader (grep of `src`).
- Worked the golden case by hand (below).
- Mutation checks on the prototype suite with `node tests/_one.mjs tests/stream-sf3-paycorrect.mjs` (no lock needed): 4 mutations, file restored from a scratch copy after each, `git status` clean afterwards.
- `migrations.lock.json` hashes recomputed with `sha256sum`; `git diff --stat 8e3e957b HEAD` against `--ignore-cr-at-eol`.

## Golden case worked by hand (Rs 5,000.00 Cash → UPI, Rs 2,000.00 Card untouched)

| figure | before | after | check |
|---|---|---|---|
| receipts (sum of rows) | 500,000 + 200,000 = 700,000 | same rows, same 700,000 | `pay.receipt` unchanged; view adds −500,000 Cash and +500,000 UPI on the approval day, net 0 |
| by method, approval day | Cash 500,000 · UPI 0 · Card 200,000 | Cash 500,000 − 500,000 = 0 · UPI 0 + 500,000 = 500,000 · Card 200,000 | total 700,000 both times |
| drawer expected | includes +500,000 | one `pay.cash_movement` of −500,000 in the open shift → falls by 500,000 | the drawer reads movements only, the view's shift_id rows are not added again (no double count; `DailyPackCalculator.Drawer`) |
| vouchers | original Receipt voucher Dr 1000 · Cr 1100 500,000 | + one Journal Dr 1010 500,000 · Cr 1000 500,000 | 1000 net 0, 1010 +500,000, 1100 unchanged |
| trial balance | balanced | period Dr +500,000, Cr +500,000; closing totals equal | both test suites assert the movements on 1000 / 1010 and every other account equal |

Both the server tests (`PaymentCorrectionSqlTests`, `Sf3PaymentCorrectionTrialBalanceTests`, `Sf3PayCorrectReportSqlTests`) and the prototype golden assert these numbers, including movements, not only balance.

## Findings

### 1. Blocker — the production app cannot run "Correct payment type": no server-mode mapping

- **Where:** `03 Prototype/src/clients/sync/` (no area maps `PAYMENT_TYPE_CORRECT`); refusal comes from `src/clients/sync/runtime.ts:364` (`Not available on the server yet: PAYMENT_TYPE_CORRECT`).
- **Confirmed by:** grep of `src/clients` for `PAYMENT_TYPE_CORRECT`, `CorrectPaymentType`, `CorrectedFrom`: no hit outside the mock handlers. The SF2B move lane wired its command in `money-split.ts:254` (`SF_LINE_MOVE → MoveFolioCharge`); this lane did not. The folio read of the sync layer does not map the new `FolioReceiptView.CorrectedFrom` either, so in server mode the "corrected from X" marker never shows (the screens read `pcMethodOf`, which needs `methodChanges`, which the server never sends). The decision of a pending request goes through the generic `DecideApproval`, so a request made by API could be approved, but no screen can make one.
- **Why it matters:** the brief's goal is the action on the folio row, desktop and phone, "prototype and server both". On the hotel's server-backed app the button answers "Not available on the server yet". All server tests call the service directly or over HTTP, so nothing caught it. (The contract B1 row did not list the sync files; the orchestrator should add them to the fix round.)
- **Fix expected:** a sync mapper `PAYMENT_TYPE_CORRECT → CorrectPaymentType {receiptId, tender, reason, reference, tillId}` (till = the desk till when the new method is drawer cash, as `PAYMENT` does) reloading the folio slices; map `CorrectedFrom` onto the synced receipt (for example a display-only field) so the marker shows; one sync test in the style of the existing money sync tests.

### 2. Should fix — server approver check accepts any non-denied `PERM-APR-001` grant, the prototype accepts only Manager / Owner

- **Where:** `08 Production/src/Hcc.Application/Billing/PaymentTypeCorrectionService.cs:151` (same-step) and `:194` (decision) use `policy.HasAsync(..., ApprovalDecide)`. `SqlAccessPolicy.HasAsync` evaluates as a capability and returns `decision.Holds`, and `AccessDecision.Holds => Outcome != Deny` (`Hcc.Domain/Access/AccessModel.cs:92`). Prototype: `pcDecide` asserts `role === 'Owner' || role === 'Manager'` (`handlers/payment-correction.ts:60`), same-step uses the role too (`:74`).
- **Confirmed by:** reading `AccessModel.cs:160-190`: a request-only grant (outcome `ApprovalRequired`, reason `REQUEST_ONLY`) and any limited grant both "hold". The seed (`0101_access_rbac_seed.sql:187-188`) gives `PERM-APR-001` only to OWN (A) and MGR (L, Rs 1,000), so today's roles behave the same on both sides; but the Administration panel lets the Owner grant `PERM-APR-001` to another role (custom roles, ADM-2) with a limit or as request-only, and then the server lets that role correct any amount in one step while the prototype refuses.
- **On the builder's choice (brief point 4):** reading the Manager's limited cell as a capability is sound for the Manager: the Rs 1,000 is a discount limit and a payment type moves no money between parties. It widens two things: (a) request-only and custom-role grants become full approvers of corrections of any amount (above); (b) the Owner has no way to give a Manager a limit on corrections, because no permission of its own exists. The SF2B move service has the same pattern (`SplitFolioService.cs:336`, pre-existing, not this lane).
- **Fix expected:** accept only an Allow grant or a Limit grant (ignore the amount) and refuse request-only; or check the same thing on both sides (role Owner / Manager, or the prototype's `approve` grant with the same exclusion). Add one server test with a principal holding `PERM-APR-001` as request-only (refused) and one with a limited custom grant (decide what it should do, and pin it on both sides).

### 3. Should fix — a to-cash request without a till is accepted and can then never be approved

- **Where:** `PaymentTypeCorrectionService.cs:99` fills the till only for a from-cash correction; for a to-cash request the till stays null and is stored in `bill.receipt_method_change_request`; `ApplyAsync` (`:114`) then throws "Choose the till that takes the cash." at the decision, and `DecideApproval` has no till input.
- **Confirmed by:** reading the code paths. The server test of UPI → Cash (`PaymentCorrectionSqlTests.cs:216-228`) uses the Manager's same-step path only, where the caller names the till; the request path to cash is untested.
- **Effect:** a Reception request UPI → Cash with no till sits pending; every approval fails and rolls back; a new request is refused `PC_PENDING` until someone rejects it or 24 hours pass.
- **Fix expected:** at the request, when the new method settles to a till and no till is named, refuse with the same words ("Choose the till that takes the cash."), or default to the desk till as the PAYMENT path does in server mode. Test the request → approval path to cash.

### 4. Should fix — a refund of a corrected receipt defaults to the method as entered, both sides

- **Where:** server `BillingService.cs:597-600` (`req.Tender ?? parent.Receipt.Tender`; the MA-11 "original method may be retired" allowance compares with the entered method); prototype `handlers/folio.ts:286` (`cmd.method || r.method`); sync `clients/sync/money.ts:203-206` (`refundReceiptMethod` reads the entered method).
- **Confirmed by:** reading the three paths. The lane refuses a correction after a refund (`PC_HAS_REFUND`) on the reasoning that a refund goes back through the original method, but the other order (correct, then refund) still pays back by the old method by default: a guest who paid Rs 5,000 by UPI, entered as Cash and corrected, is offered a cash refund.
- **Fix expected:** the default tender and the retired-method allowance read the current method (`CurrentMethodAsync` on the server, `pcMethodOf` in the prototype and the sync default). One test each side: correct Cash → UPI, refund with no tender named, refund is UPI.

### 5. Should fix — the approval-day lock, the FY / GST-month locks and cash-to-cash have no test

- **Where:** prototype `handlers/payment-correction.ts:40` (`new Set([r.date, s.date])`); server `PaymentTypeCorrectionService.cs:82-86`.
- **Confirmed by mutation (prototype):** checking only the receipt day (`new Set([r.date])`) → **10 / 10 tests still pass**. Checking only the approval day → the locked-period test fails (the receipt-day half is covered). Server: `PaymentCorrectionSqlTests.cs:202` puts the receipt and the approval on the same day, so it cannot tell the two dates apart either; no test locks a financial year or a GST month. The server test named "...and cash to cash moves nothing in the drawer" (`:216`) has no cash-to-cash step (the DONE file says so in section 10).
- **Fix expected:** a test where the receipt day is open and the approval day falls in a locked GST month or financial year (refused), one FY-lock test on the server, and one cash-to-cash test (two drawer methods: no cash movement, the view's pair carries no till / shift).

### 6. Note (owner decision) — correcting away from cash after the original shift closed lands on the current cashier

- **Where:** `PaymentTypeCorrectionService.cs:99, 115-128`. The −amount movement goes into the **current** open shift of the till that took the receipt.
- **Effect:** if the original shift closed short by Rs 5,000 (the cash was never there), that shortage stays on the closed shift and the current shift's expected cash falls by Rs 5,000 while its drawer is unchanged, so the current cashier counts Rs 5,000 over. Over two days it nets to zero in the books, but it is attributed to the wrong person. Also: if the till has no open shift, the correction is refused until someone opens one on that till (DONE section 10 mentions it).
- **Expected:** the owner decides; at least the narration of the movement already names the receipt; the cash-shift report could show "payment-type correction" movements as their own line so the over is explained. Same in the prototype (single shift).

### 7. Note — lock order differs from refund execution (deadlock possible, safe failure)

- **Where:** correction locks receipt → folio → approval (`PaymentTypeCorrectionService.cs:155-156, 185-187`); refund execution locks folio → approval → receipt (`BillingService.cs:569-585`).
- **Effect:** a refund execution and a correction approval on the same receipt at the same moment can deadlock; SQL Server rolls one back, so no money is half-written, but the user gets a technical error. Two approvals of the same correction are serialised by the receipt lock and the second sees "no longer pending" (fine).
- **Fix expected:** read the receipt's folio without a lock, lock the folio first, then the receipt, then the approval.

### 8. Note — twin differences (prototype vs server), complete list

1. Approver: role Owner / Manager (prototype) vs `PERM-APR-001` capability (server) — finding 2.
2. Same method: prototype compares names (`to === from`); server `PaymentMethodBook.SameRow` (renamed method / code counts as the same). A receipt entered under a method that was renamed since: the prototype lets "Cash" be corrected to its own new name, the server refuses `PC_SAME_METHOD`.
3. Drawer leg: prototype needs the one global `s.shiftOpen`; server needs an open shift on the receipt's till (from cash) or the named till (to cash), and refuses with "Choose the till that takes the cash." which the prototype never says.
4. Outstanding refund: prototype `Pending | Approved` and not expired; server `ApprovalRules.IsOutstanding` — same intent, not compared by a shared test.
5. Order of refusals when two rules fail: the server raises the closed-shift / till refusal only at apply time, after `PC_PENDING`; the prototype checks the shift before the pending rule.
6. Report: server shows the folio letter when the stay has more than one folio row **including removed folios** (`COUNT(*) FROM bill.folio z` has no `removed_utc IS NULL`); prototype when the correction carries a folio. "Approved at" is UTC on the server, the simulated local clock in the prototype (finding 9). Prototype caps the range with `cap92`; I did not find the same cap in the server class (the engine may apply one; not checked).
7. Reference length: modal `maxLength=60`, server 120 (harmless).
Reason codes and texts of the eight `PC_*` / `SF_COMPANY_FOLIO` refusals are identical word for word (compared the constants).

### 9. Note — "Approved at" in UTC on the server report

- **Where:** `PaymentCorrectionsReport.cs` row builder (`f.ApprovedUtc.ToString("yyyy-MM-dd HH:mm")`).
- **Expected:** show it in the property's time (IST), as other server reports show times, or label the column "(UTC)".

### 10. Note — report total counts each step

- A receipt corrected twice (Cash → UPI → Card) gives two rows and the total adds the amount twice. Right as "amount of corrections made", but the label "Total" invites reading it as money; consider "Total of corrections (steps)" or a count column.

### 11. Readers that still read the entered method (brief point 5) — judgement

| reader | judgement |
|---|---|
| Printed receipt (`doc.receipt`) | Right to print as issued; a reprint could add "payment type corrected to X on D" (owner question 3 in the DONE file). Note. |
| Legacy study / analytics payment mix (`legacy-input`, `beyond-lib`, `SqlAnalyticsInputSource`) | Acceptable for a study, but its FY payment mix will no longer match the closing pack by method. Note; follow the current method when the study is next touched. |
| `rpt-revcat` | Not affected: `RevenueByCategoryQueries` uses no receipt methods and `SqlRevenueCategorySource` reads method-free balances. The DONE file's claim is harmless but inaccurate. |
| `TaxSql` invoice "paid in cash / other" columns (`Reports/Tax/TaxSql.cs:75-84`) | **Fault (should fix, low):** a corrected Cash → UPI receipt still counts as cash paid on the invoice row. This column describes how the invoice was actually paid, not a dated book figure, so it should read the current method (the closing pack of past days is not involved). |
| Payment-method master usage count (`SqlMoneyMastersStore.cs:171`, prototype `money-master.ts:195`) | Note: a method used only as the `to` of a correction counts zero uses, so its kind / settles-to can be changed or retired while corrections reference it. Count `bill.receipt_method_change.to_method` too. |
| Group master folio receipts (`GroupReceipt`) | Out of scope (other table); correct that it is listed as not covered. |
| Method-free readers of `pay.receipt` (deposits held, operational figures, receipts total) | Unaffected: the pair nets to zero by kind. Checked `SqlAccountingStore.cs:365`, `SqlClosingStore.cs:259`, `ReceiptsDepositsReport` held block, `MeasDailyReportsA`. |

**Closed days do not move.** The pair is dated `inv.property.business_date` at the approval (FolioColumns read `p.business_date`), which is the open day and is lock-checked; readers filter by `business_date`, so a closed day's figures read the same before and after. The day pack shows the signed movement as "cash out" +5,000.00 rather than "cash in" −5,000.00 (presentation only).

### 12. Passed checks (no finding)

- Receipt row never edited: no `UPDATE pay.receipt` in the diff; the server golden asserts method, amount and folio of the row; the prototype asserts `deepEqual` of the row.
- Append-only: `bill.receipt_method_change` and its request table have update / delete triggers; the golden test tries both and expects failure.
- Chain: the from-method is `CurrentMethodAsync` / `pcMethodOf` (the latest `to`), both sides; the same-method check runs against it; tests cover a second correction.
- Two pending requests: refused `PC_PENDING`; a Manager same-step correction while a request is pending is refused too. Concurrency of two requests / approvals is serialised by `UPDLOCK, HOLDLOCK` on the receipt.
- Requester approving their own: refused by the generic SoD check (server `:192`, prototype `APPROVAL` line 359); rejection path writes nothing (tested both sides).
- Not-a-payment kinds refused both sides (refund, deposit-return, company / guest / OTA credit; deposit-apply in the prototype; the server's `HasPaymentType` refuses it too). There is no void of a receipt in either code base; reversal = refund, covered by `PC_HAS_REFUND`.
- Deposits: correctable by default 1 of the DONE file; the pair keeps kind `deposit`, so "deposits in" nets to zero and deposits held is unchanged. Sound.
- Accounting: one Journal, source key `receipt-method:<change>`, the tender party of each side read by the same `TenderPartyAsync` as the original receipt, so the party sub-ledgers match; no new ledger.
- Cash limit: the flows store and the prototype guard read the view, so cash corrected away frees the limit and cash corrected to is checked (tested in the prototype).
- Migrations: 4972 / 4973 only; idempotent (guarded `CREATE TABLE`, guarded constraint swap, `CREATE OR ALTER` triggers and view); the new `CK_approval_action` list is the 4953 list plus `payment-type` (later lanes that change it must keep it); `migrations.lock.json` hashes match the files (recomputed); both files in `Hcc.slnx` inside `SF3-PAYCORRECT`; no older migration edited; no permission seed; `_role-reads.json` untouched.
- Existing tests changed for a sound reason: `stream-rpt-p2-b.mjs` and `P2BReportsTests.cs` pinned "payment-corrections is blocked / not registered"; flipping that one assertion is the minimal change; `stream-rbac-matrix.mjs` gains the documented row; `EngineTests.cs` one catalogue line.
- Fixtures differ from the happy case: refusals use inserted refund / credit rows, an earlier receipt day, a company folio, a cash-limit stay; positive controls present.
- Mutation checks (mine, prototype): removing the requested-refund half of `PC_HAS_REFUND` → refusals test fails; checking only the approval day → locked test fails; checking only the receipt day → nothing fails (finding 5); removing the role check in `pcDecide` → nothing fails (the coarse `approve` grant of the seed already limits it to Owner / Manager; becomes live with finding 2).
- Line endings: `git diff --stat 8e3e957b HEAD` and the same with `--ignore-cr-at-eol` both give 56 files, +1905 / −29.
- Scope: no edits to HANDOFF, CLAUDE.md, the register or other lanes' files; shared files inside marked blocks; the only planning edit is the report catalogue row, which the brief names.

## Not checked

- I ran **no** `dotnet build`, `dotnet test` or full `npm test`; the server test counts in the DONE file are taken as reported. No server-side mutation was run (reasoned from test code only).
- No screen was rendered: DEC-213 fit, 48 px targets, 360 px phone width of the new modal and row action are unverified (as in the DONE file).
- Performance of the `UNION ALL` view `pay.receipt_books` under the three readers.
- Whether the server report engine caps the date range like the prototype's `cap92`.
- The outbox timing case where the approval day becomes locked before the accounting projector books the Journal.
- Real devices, emulator, the gate.

## For the fix round (in order)

1. Server-mode mapping of the command and of `CorrectedFrom` (finding 1).
2. Approver rule the same on both sides, request-only refused (finding 2).
3. To-cash request needs a till at request time (finding 3).
4. Refund default and retired allowance use the current method (finding 4); `TaxSql` cash columns use the current method (finding 11).
5. Tests: approval-day lock, FY / GST-month lock, cash-to-cash, request → approval to cash (finding 5).
6. Notes 6–10 at the orchestrator's / owner's discretion.
