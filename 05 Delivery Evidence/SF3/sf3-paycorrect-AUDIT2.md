PASS WITH NOTES

# SF3 lane B1 `paycorrect` — Opus re-check of fix round 1

Branch `claude/sf3-paycorrect`, fix round audited `a4ff04bf..5adfc6a5` (22 files, +578 / −28; lane base `8e3e957b`). Second auditor: Opus session, 19 Dec 2026. No product code or test was changed; this file is the only output.

**Verdict: PASS WITH NOTES.** The blocker (server mode) is closed and the sync tests do fail without the mapping. Findings 3, 4, 5 and 7 are closed, and finding 2 is closed on the server. The money rules the first audit passed are not disturbed. One new should-fix (finding 13) is left: the prototype's approver check reads the coarse `approve` grant, not the PERM-APR-001 cell. So a Manager-based custom role whose cell the Owner set to Request or Deny still corrects in one step in the prototype, while the server refuses. The production server is right, so nothing blocks the merge. Finding 13 is a one-line change plus a test, best done before the stage-B gate.

## How I checked

- Read `CLAUDE.md`, the first audit, DONE section 14, `SF3-CONTRACT.md` row B1 and the whole fix diff. Read the surrounding code too: `SqlAccessPolicy`, `AccessEvaluator`, `BillingService` (refund request, decision and execution), `LfApprovalDecisions`, prototype `can` / `authorize` / `rolEffectiveGrants` / `ROL_GRANT_SET` / `rolSodBlock`, `TaxSql`, and the `_runner.mjs` and `_one.mjs` test runners.
- Ran these myself, one at a time, through `tools\Invoke-Serialized.ps1`:
  - `dotnet test tests/Hcc.Billing.Tests --filter FullyQualifiedName~PaymentCorrection`: **10 / 10 passed**.
  - Prototype lane files through the real runner (`HCC_TEST_ONLY=sf3-paycorrect node tests/run.mjs`): **77 / 77 passed** (the base tests of `run.mjs` and `m1`, plus the two lane files: 15 + 6 lane tests).
  - `[HIST-A] budgets` alone (`HCC_TEST_ONLY=stream-history-a`): **passed**, generation 348 ms against a 1.5 s budget, JSON 8.52 MB. The builder's 1.83 s failure came from load.
- Prototype mutations (scratch edits, each file restored with `git checkout --`, `git status` clean afterwards): see the table under finding 5.
- A scratch probe (`node`, outside the repo) against the built mock bundle for finding 13.
- Line endings: `git diff --stat a4ff04bf HEAD` and the same with `--ignore-cr-at-eol` give the same result, 22 files, +578 / −28.
- Migrations: the fix round touches nothing under `08 Production/database` (empty `git diff --stat a4ff04bf HEAD -- "08 Production/database"`). So 4972 / 4973 and their `migrations.lock.json` hashes are as the first audit recomputed them.

## State of the first audit's findings

| # | First audit finding | State | How confirmed |
|---|---|---|---|
| 1 | Blocker: no server-mode mapping | **Closed** | `clients/sync/money.ts:415` maps `PAYMENT_TYPE_CORRECT` to `CorrectPaymentType {receiptId, tender, reason, reference, tillId}`. The till is the desk till only when the new method is drawer cash and the old one is not; going away from cash the server uses the receipt's own till. `wire.ts` maps `CorrectedFrom` and turns approval action `payment-type` into kind `payment-type`. The request goes through `CorrectPaymentType`. Approve and reject both go through the generic `APPROVAL`, then `DecideApproval`, then `LfApprovalDecisions`, then `PaymentTypeCorrectionService.DecideAsync` (approve and reject branches read). `pcCorrectedFrom` feeds the marker on desktop (`features/folio/modals.tsx`) and phone (`mobile/money/Folio.tsx`). Mutations under the real runner: mapping removed → 3 sync tests fail; `correctedFrom` not mapped → 1 fails; to-cash till not named → 1 fails. |
| 2 | Approver rule differs between server and prototype | **Server closed; prototype partly closed** (new finding 13) | Server `ApprovesAsync` (`PaymentTypeCorrectionService.cs:64`) calls `RequireAsync(PERM-APR-001, scope null, amount 0)`. In the **real** `AccessEvaluator` (read, not run): Allow → allow; Limit with amount 0 ≤ limit → "Within limit" → allow; Request → `ApprovalRequired`, which throws `APPROVAL_REQUIRED` → false; Deny or explicit deny → `FORBIDDEN` → false. So the real policy gives exactly the builder's rule. The fake used in the test (`BillingHarness`) models request-only the same way, and if `ApprovesAsync` were reverted to `HasAsync` the request-only role would correct in one step and the test (expects `PendingApproval`) would fail. Same words both sides (`ApproverText` = `PC_APPROVER_TEXT`, pinned on both sides). **On the widening question:** DEC-219 (`rolSodBlock`, `ROL_SOD_PERMS`) lets a custom role hold PERM-APR-001 only as narrow as its base or narrower. Only a Manager-based role can hold it at all, and its limit can only go down from Rs 1,000. So "a role with a small-discount limit approves a correction of any amount" means only a narrowed Manager copy can do what the Manager can do. I judge that **acceptable**, not a fault. The Owner still cannot set a correction-specific limit (first audit 2(b)): an owner decision, unchanged. Prototype: `can(s,uid,'approve')` reads the coarse grant, which a Request or Deny cell does not remove → finding 13. |
| 3 | To-cash request without a till could never be approved | **Closed** | Server `PlanAsync` (`:118-123`): when `request` and exactly one leg is drawer cash, the till must be known (named, or the receipt's own till) or the request is refused with `TillText` ("Choose the till that takes the cash."); then `CashDesk.RequireOpenShiftAsync` runs on that till. Both refusals happen inside the command transaction before `InsertApprovalAsync`, so nothing is filed (the test counts `bill.approval` rows = 0). The approval-time check in `ApplyAsync` (`:138-139`) is still there. Prototype: refused at the request with the shift words (`shiftClosedText`, the same words as the server's `ShiftClosedText`). Sync precheck does the same; mutation removing it → a sync test fails. The "Choose the till" words exist only on the server (single drawer in the prototype); the first audit's twin difference 3 stands as a known difference. |
| 4 | Refund of a corrected receipt defaulted to the entered method | **Closed** | Server execution (`BillingService.cs:598-603`) reads `CurrentReceiptMethodAsync` for both the default tender and the retired-method allowance. Prototype `REFUND_EXECUTE` (`handlers/folio.ts:286`) reads `pcMethodOf`; mutation → the fix1·4 test fails. Sync: in server mode the folio read's `Tender` is the current method (asserted in the server test `fix1_finding4`: `("UPI","Cash")` = tender, corrected-from), so the sync default follows without a code change; a sync test pins it. |
| 5 | Lock rules and cash-to-cash untested | **Closed** | See the mutation table below. Server: `fix1_finding5_the_approval_day_is_locked…` uses a receipt dated the day before and a fake hook locking only the approval day; with the approval-day check removed the request would pass and the test, which expects `PC_LOCKED_PERIOD`, fails. `Sf3PaymentCorrectionLocksTests` runs the **real** hooks (`acc.period_lock`, `acc.fiscal_year`, real `SqlAccessPolicy`) with an open receipt day and a locked approval day, and a locked FY with an open-year control. The FY approval-day half on the server is also caught by `YearLockedCommandRunner`, so it is not separately mutation-proof there (the builder says so; it is on the prototype). Cash to cash: server `Petty cash` and prototype `Bar cash` tests assert no movement, no till or shift on the books pair, and the by-method books move. **`TaxSql`:** the paid-in-cash / other columns read `COALESCE(latest change with business_date <= @to, entered method)`. `@to` is the same parameter as the invoice-date filter (`:95`, `:105`). A range that ends before the approval day reads the entered method, so the figure of a range already over does not move; a range ending on or after it reads the corrected method. `Sf3PayCorrectTaxSqlTests` asserts both, with an uncorrected control. Reverting the `COALESCE` fails the first assertion; dropping `<= @to` fails the third (reasoned, not run). |
| 6 | Cashier shown over after the original shift closed | **Open (owner decision, left as asked)** | Unchanged. |
| 7 | Lock order differs from refund execution | **Closed** | Correction request: folio (read without lock via `ReceiptFolioAsync`, then `LockFolioAsync`) → receipt → insert approval. Decision: `DecideApproval` peeks the approval **without** a lock, then the handler locks folio → approval → receipt. Refund request: folio → receipt. Refund decision: folio → approval → receipt. Refund execution: folio → approval → receipt. Every path that takes these locks takes the folio first, and a receipt belongs to one folio (no `UPDATE pay.receipt` anywhere in `src` or `database`, so `folio_id` read without a lock cannot change). The orders match, so these paths cannot deadlock on each other. No deadlock test (none asked). |
| 8 | Twin differences | **Unchanged (notes)** | Item 1 (approver) is closed on the server; see finding 13 for the prototype. Others as listed in the first audit. |
| 9 | "Approved at" in UTC on the server report | **Open (note)** | Unchanged. |
| 10 | Report total counts each step | **Open (note)** | Unchanged. |
| 11 | Readers still on the entered method | **`TaxSql` closed**; others unchanged (notes) | `TaxSql` as in row 5. The DONE file now withdraws the `rpt-revcat` claim. |
| 12 | Passed checks | **Still pass** | Receipt row never edited (no `UPDATE pay.receipt` in the diff or the code base); the server golden (Rs 5,000.00 Cash → UPI: 1000 net 0, 1010 +500,000, totals unchanged) and the prototype golden pass; the signed pair on the approval day and "the original day is never edited" tests pass; append-only triggers untouched; no migration change. |

### Mutation checks (prototype, mine)

| Change (scratch, restored) | Result |
|---|---|
| Lock check on the receipt day only (`new Set([r.date])`) | fix1·5 fails (was 10 / 10 green in the first audit) |
| Lock check on the approval day only (`new Set([s.date])`) | the locked-day test and fix1·5 fail |
| Refund execution back to `r.method` | fix1·4 fails |
| Sync mapping renamed away | 3 sync tests fail (real runner) |
| Sync precheck shift rule removed | the sync precheck test fails |
| `correctedFrom` not mapped in `wire.ts` | the "corrected from" sync test fails |
| Sync to-cash till not named | the till sync test fails |
| `pcDecide` approver check made always true | **nothing fails** (finding 18) |

## New findings

### 13. Should fix: the prototype's approver check reads the coarse `approve` grant, not the PERM-APR-001 cell

- **Where:** `03 Prototype/src/services/mock/handlers/payment-correction.ts:61` (`pcDecide`) and `:75` (same-step). Both use `can(s,uid,'approve')`.
- **Confirmed by:** a scratch probe on the mock bundle at `5adfc6a5`. The Owner creates a Manager-based custom role (`ROL_CREATE`), sets its PERM-APR-001 cell to `request` (and, in a second run, `deny`) with `ROL_GRANT_SET`, which `rolSodBlock` allows because it is narrower, then a user of that role corrects a receipt:
  - Request cell: `can(approve)` = **true**, `authorize(...,'PERM-APR-001',{amount:0})` = `approval`, correction status **Executed** (one step).
  - Deny cell: `can(approve)` = **true**, `authorize` = `deny`, correction **Executed**.
  - On the server the same role is refused by `ApprovesAsync` (request-only → `APPROVAL_REQUIRED`, deny → `FORBIDDEN`), so its correction only files a request.
  - `ROL_GRANT_SET` edits only `template`, never the coarse `grants`, so `can` never sees the narrowed cell. A user exception that denies PERM-APR-001 is ignored the same way.
- **Why it matters:** fix round 1 stated "one rule on both sides; a request-only or denied role does not decide", and the prototype test pins only built-in roles. Server mode is safe (the server decides), but the prototype and demo let a narrowed approver correct alone, against the separation-of-duty intent of DEC-219.
- **Fix expected:** in both places use `authorize(s,uid,'PERM-APR-001',{amount:0}).decision==='allow'`. Checked: Owner and Manager get `allow`; Reception, Cashier and Accountant get `deny`; a Request cell gets `approval`; a Deny cell gets `deny`. That is the same rule as the server's `ApprovesAsync`. Add one prototype test with a Manager-based custom role whose cell is Request: it files a request and cannot decide one, with `PC_APPROVER_TEXT`. Add the same with a Deny cell. A matching server test with the **real** `SqlAccessPolicy` and a request-only custom role would close the builder's own "not run against the real policy" gap. I traced the real evaluator by reading it and it gives the right answer.

### 14. Note: the approval-day lock refusal names the approval day as "the receipt dated …" (both sides)

- **Where:** server `PaymentTypeCorrectionService.cs:102-103` with `PaymentTypeCorrectionRules.cs:37`; prototype `handlers/payment-correction.ts:41-43` with `domain/streams/payment-correction.ts:23`. Both loop over {receipt day, approval day} and pass the locked day to "The receipt dated {date} is in a locked …".
- **Confirmed by:** `Sf3PaymentCorrectionLocksTests` pins the message "The receipt dated 2026-10-25 is in a locked accounting day or GST month…" for a receipt dated 2026-10-24 whose **approval** day 2026-10-25 is locked.
- **Fix expected:** when the locked day is the approval day, say so, for example "Today's business date {date} is in a locked {what}: the correction would be booked on it. Unlock it first (Owner)…". Keep `PC_LOCKED_PERIOD` and the same words on both sides.

### 15. Note (owner decision): cash to cash between methods that settle to **different** tills moves nothing in either drawer

- **Where:** server `ApplyAsync` (`FromCash && ToCash` branch); prototype as well. The prototype test uses `Bar cash` settling to `TILL-2` while `Cash` settles to the front-desk till.
- **Effect:** if the cash really sits in the other till, the front-desk shift still expects it and the bar till does not, so one counts short and the other over. The books (ledger 1000 vs the other method's ledger) do move. That is right when both methods share one drawer, and arguable when they do not.
- **Expected:** the owner decides whether a correction between two tills should post a pair of cash movements (−amount in the receipt's till, +amount in the other till's open shift), or whether such a correction should be refused.

### 16. Note (tooling, pre-existing): `tests/_one.mjs` does not await async tests

- **Where:** `03 Prototype/tests/_one.mjs:11` calls `fn()` without awaiting, so a rejected promise from an `async` test is counted as PASS. `tests/_runner.mjs` (used by `npm test` and `run.mjs`) awaits correctly.
- **Effect:** running `sync-sf3-paycorrect.mjs` with `_one.mjs` and the mapping removed reported 20 / 21 passed. Only the one synchronous precheck test failed; the async mapping test "passed". Mutation claims for sync suites are valid only through `run.mjs` (`HCC_TEST_ONLY=<file>`), which is how I confirmed them. Not this lane's code.
- **Expected:** make `_one.mjs` await (`Promise.resolve(fn()).then(...)`), or point dev notes to `HCC_TEST_ONLY` for async suites.

### 17. Note: the server approver now needs a property-wide PERM-APR-001 grant

- **Where:** `ApprovesAsync` passes `scope: null`, which `SqlAccessPolicy` reads as `ScopeMatch.None`: only property-scoped (P) grants apply. Before, `HasAsync` in capability mode counted a scoped grant too.
- **Effect:** a custom role whose PERM-APR-001 cell is scoped S / A / O cannot approve a correction on the server. The prototype ignores scope. This is narrower and harmless (the seed and every base hold it at P), but it is a twin difference. Fix 13 with `authorize(...)` would apply the scope rule on the prototype as well, though with `ctx` empty it allows scoped grants. List it beside the first audit's twin differences.

### 18. Note: `pcDecide`'s own approver check is still not reached by any test

- Making it always true leaves 21 / 21 passing (the first audit saw the same): the generic `APPROVAL` command already needs the coarse `approve` grant. It becomes the only guard once finding 13 makes it stricter than the coarse grant, so the test asked in 13 (a Request-cell role that holds coarse `approve` tries to decide) will cover it.

## Not checked

- No screen was rendered (desktop modal, phone row action, the "corrected from" marker in server mode, approve / reject buttons for a `payment-type` request in server mode). DEC-213 fit, 48 px, 360 px unverified, as in both earlier rounds.
- No server-side mutation was run (no rebuilds); server tests judged able to fail by reading them. I ran only the `Hcc.Billing.Tests` filter. `Sf3PaymentCorrectionLocksTests` (Accounting), `Sf3PayCorrectTaxSqlTests` (Reporting) and the Integration tests were not run by me; their counts are the builder's.
- The real `SqlAccessPolicy` against a request-only custom role was **not run**, only traced in `AccessEvaluator.Evaluate`.
- No end-to-end server-mode run (the app against a live server); the sync layer is covered by its unit tests only.
- No full `npm test`, `tsc`, `npm run build`, `dotnet build` of the solution, gate, emulator or installer.
- Performance of `TaxSql` with the new correlated sub-query per receipt (one `TOP (1)` lookup on `bill.receipt_method_change` per receipt of a folio invoice). Not measured; likely small, as the table is tiny.
- Deadlocks between the correction and paths other than refund (for example a check-out that locks the folio first) were not traced; every path I read takes the folio first.

## Before merge

Nothing blocks. Recommended before the stage-B gate: finding 13 (the prototype approver reads the PERM-APR-001 cell, with a test). Findings 14–18 and the open first-audit notes 6, 9 and 10 are at the orchestrator's and owner's discretion.
