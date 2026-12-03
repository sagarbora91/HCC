# SF2B lane `move` — DONE (3 Dec 2026)

Branch `claude/sf2b-move` from `claude/sf2b` 341b99e7. Owner answers: SFQ-5 (move a posted charge to another folio, Manager / Owner approval), SFQ-12 (a deposit sits on the folio of whoever paid it). Prototype and server end with the same rule.

## The rule now in force (plain words)
1. **Move a charge (SFQ-5).** While the guest is in house and no folio of the stay has a tax invoice, a posted room, service, food or meal-plan line can be moved to another live folio of the same stay (not the folio it is on). The reason has at least 10 characters. A discount that reduces the charge is named in the same command and moves with it. A reversal, an already reversed or moved line, a credit-note or correction line, or a discount on its own cannot be moved. The move is **one atomic command**: a reversal on the source folio plus an identical new line on the target (same kind, label, date of supply, net, GST rate snapshot and tax to the paisa; the reversal is the exact negative), linked. A Manager or Owner who asks approves in the same step; anyone else files an approval request that only a Manager or the Owner can decide (never the requester); Reception alone cannot complete it. A company folio as target is bound by the D7 posting guard (refused over the limit, no override); as source its exposure falls. The pair is not a correction or a void in any report. A folio emptied by moves may be removed (the moved-away pair counts as nothing posted). The moved line can be moved again (back).
2. **Deposit (SFQ-12).** Deposit, deposit-return and deposit-apply take a folio (default A): returned from the folio that holds it, applied to that folio's own balance only (never across folios); a company folio takes no cash deposit (DEC-076); an opening-balance advance applies to A only; OTA credit stays on A. Check-out needs each folio's own deposit returned or applied (the message names the folio). "Advances held" has one row per folio that holds money; `rpt.money.high-balance` tests a company folio against the limit plus that folio's own deposit and its Deposit column sums every folio.

## What changed (files)
Prototype `03 Prototype`: `src/domain/types.ts` (`Line.movedTo`, `Line.movedFrom`, optional), `domain/streams/folio-split.ts` (reasons, `sfMoveRefusal`, `sfMoveNote`, `sfFolioEmpty`, `sfIsMoveLine`), `domain/streams/folio.ts` (approval kind `line-move`), `services/mock/handlers/folio-split.ts` (`SF_LINE_MOVE`, `sfMoveRun`, folio removal rule), `handlers/folio.ts` (APPROVAL branch, deposit-return per folio, per-folio deposit at check-out), `handlers/accounting-flows.ts` (`DEPOSIT_APPLY {folio}`), `domain/streams/advances.ts`, `domain/reports/meas-daily/high-balance.ts`, report exclusions (`allowances-voids.ts`, `p2-c/cancelled-lines.ts`, `p2-a/common.ts`, `streams/closing.ts` exceptions list, `streams/assistant.ts` discount alert), UI (`features/folio/SplitMove.tsx` new, `Split.tsx`, `SplitLogic.ts`, `SplitRegister.tsx`, `deposit.tsx`, `modals.tsx`, `mobile/money/Folio.tsx`, `mobile/money/Checkout.tsx`, `features/cashier/AdvancesHeld.tsx`, `features/guests/InHouse.tsx` live-night count), sync (`clients/sync/money-split.ts` SF_LINE_MOVE → MoveFolioCharge, `money.ts` precheck, `accounting-flows.ts` folio of DEPOSIT_APPLY). Tests: `tests/stream-sf2b-move.mjs` (new), `stream-split-folio.mjs`, `stream-rbac-matrix.mjs`, `sync-f8c-split.mjs`.
Server `08 Production`: migration `4953_charge_move.sql` (`bill.charge_move`, `bill.charge_move_request`, approval action `line-move`; locked, in `Hcc.slnx` block `SF2B-MOVE`), `BillingRules.cs` (`AdjustmentAction.LineMove`), `SplitFolioRules.cs` (`EnsureCanMove`, receipt table), `SplitFolioContracts.cs`, `SplitFolioService.cs` (`FolioChargeMoveService`, store port members), `SqlSplitFolioStore.cs`, `SplitFolioEndpoints.cs` (`POST /commands/MoveFolioCharge`, DI + approval handler), reports `MeasDailyReportsB.cs` (allowances), `P2A/ServiceLinesReport.cs`, `MeasDailyReportsA.cs` + `MeasDailySupport.cs` (high-balance). Tests: `SplitFolioMoveTests.cs`, `Sql/SplitFolioMoveSqlTests.cs`, `Hcc.Reporting.Tests/Sql/Sf2bMoveReportSqlTests.cs` (new); `SplitFolioTests.cs`, `Hcc.Integration.Tests/F8IntSplitGoldenTests.cs` changed (see below).
Docs: `SF-CONTRACT.md` and the report catalogue (status block at the end).

## Reports checked for "must not look like a correction or a void"
Prototype: allowances-voids (excluded), cancelled-lines (excluded), day-close exceptions list (excluded), large-discount alert (excluded), service-lines (reversal row guarded), discount-log (moved discount listed once; same approver), manager flash / ADR over charged nights, room-wise revenue, company business, guest tariff, upsell, asset life, bill-correction (departed stays only), revenue by category, closing revenue and accounting reconciliation, analytics inputs, GSTR-1 / invoice docs (original and reversal both on the folio's invoice, net 0). The test compares allowances-voids, cancelled-lines, service-lines, room-wise revenue, company business, manager flash and discount-log before and after two moves: identical.
Server: AllowancesVoids (SQL excludes the pair), cancelled lines (joins approval action `correction`: a move's approval is `line-move`, so excluded by construction), service lines (reversal row excluded), flash / ADR SQL, room-wise, company business, guest tariff, upsell, asset life, study pack, analytics input (kind-natural, keyed by the stay's primary folio: R1 / R9), catalogue links, closing (corrections list reads kind `correction` only, so a move is never listed), daily pack and revenue-by-category calculators, accounting (ChargePosted carries the original's kind so ledgers net; operational figures reconcile), GST master, customers, company credit and group stores, discount log (new discount counted once).

## Tests run (exact counts)
All through the lock, on head of this branch before the DONE commit (no test failed, none skipped):
- `npx tsc --noEmit`: clean. `node tools/migrations-lock.mjs` (from `08 Production`): in step, 242 migrations.
- `npm test` (four processes, summary line printed): **3457 passed / 0 failed** (860 + 838 + 881 + 878). New file `tests/stream-sf2b-move.mjs`: 9 passed / 0 failed (run alone with `tests/_one.mjs`); `tests/sync-f8c-split.mjs`: 17 / 0 (run alone).
- `dotnet build Hcc.slnx`: 0 warnings, 0 errors.
- `dotnet test tests/Hcc.Billing.Tests -maxcpucount:1`: **96 passed / 0 failed** (includes the new `SplitFolioMoveTests` 4 and `SplitFolioMoveSqlTests` 6 against SQL Server Express).
- `dotnet test tests/Hcc.Invoices.Tests -maxcpucount:1`: **58 passed / 0 failed**.
- `dotnet test tests/Hcc.Reporting.Tests -maxcpucount:1`: **260 passed / 0 failed** (includes `Sf2bMoveReportSqlTests` 1).
- `dotnet test tests/Hcc.Integration.Tests --filter FullyQualifiedName~F8`: **34 passed / 0 failed** (split-folio golden and sync wire tests).
- Not run: the full `Hcc.Integration.Tests`, the other server test projects, `dotnet test Hcc.slnx` (forbidden by the contract), the FIT test alone (it ran inside `npm test`; no phone file outside the allow-list was touched).

## Defaults used
- A reversal and its new line carry the **original's kind** (not a `correction` / `adjustment` row) and the original's date of supply, so revenue by kind and by date, GST, ADR and the ledgers are unchanged. Gross debit / credit movement of a day grows by the pair; closing balances of every ledger are identical (tested).
- No line names its discount today, so the caller names the discount lines to move with a charge (`alsoMove` / `AlsoMoveChargeIds`); a discount is never moved alone.
- A Manager / Owner who requests approves in the same step. On the server the approval row keeps `decided_by` empty (the table forbids deciding one's own request) and `bill.charge_move.approved_by` names the approver.
- A company folio refuses a **cash** deposit (DEC-076, existing rule); a bank / UPI / card deposit by the company is allowed.
- A move is refused for a stay that is not in house. **Corrected in fix round 1:** both sides refuse when the CURRENT business day is closed (server `IBusinessDayGuard`, prototype `open()`); a past business day that is closed but not locked stays allowed (the pair nets to 0 there and keeps the date of supply); a locked accounting day, GST month or financial year is refused (`SF_MOVE_LOCKED_PERIOD`).
- A folio that nets to nothing after moves may be removed; any live line, receipt or credit line keeps it.
- Opening-balance advance applies to folio A only.

## For the CA
A move posts a reversal and a new line on the same service date: GST by date and by invoice is unchanged. The folio A invoice of a stay shows the original and its reversal (net 0) when the charge was moved; the target folio's invoice shows the line once. The Rs 0 and re-issue questions belong to lane `inv`.

## Not verified
- No emulator, no APK, no production sync run against a real server: the sync mapping of `SF_LINE_MOVE` is tested with the mock server only. The server folio read does not yet send `movedTo` / `movedFrom`, so in production mode the statement shows the pair as a reversal and a line (no "Moved to folio B" text, and the Move button logic cannot tell a moved line): the move links are in `bill.charge_move` but not in the folio DTO. Reports are unaffected (they read the table).
- Server statement documents (DocumentSql) do not print "Moved to folio" beyond the reversal label.
- No fit-check or screenshot of the new dialog and phone button; no dark / high-contrast check (no CSS added).
- `dotnet build` was run once by mistake outside the lock (about 20 s, one project) before I started using the lock.

## Open questions
None blocking. Owner may want a "Moved from folio A" text and an approver column in the folio DTO.

## Shared files touched
`Hcc.slnx` (block `SF2B-MOVE`), `migrations.lock.json` (4953), `SF-CONTRACT.md`, report catalogue (end block), `services/mock/handlers/folio.ts`, `modals.tsx`, `mobile/money/Folio.tsx`, `Checkout.tsx`, `SplitFolioEndpoints.cs`, `ServiceLinesReport.cs`. No golden, SCHEMA, BASE / FY26 fixture or APK version changed; no new permission.

## SF-CONTRACT paragraphs corrected
Deviation 6, section 2.2 (payer table row and limits), section 3 receipt table, section 4 (new command row, error list, CHECKOUT row), section 8 R6 and R7, section 13 qw-advances.

## Existing tests changed (rule 14, owner answer in brackets)
`stream-split-folio.mjs` (SFQ-12: deposit on B allowed, cash deposit on company folio refused), `sync-f8c-split.mjs` (SFQ-12), `SplitFolioTests.Receipt_table_...` (SFQ-12), `F8IntSplitGoldenTests` ("a deposit is held on A only" refusal removed; SFQ-12), `stream-rbac-matrix.mjs` (new command row).

## Fix round 1 (audit `sf2b-move-AUDIT.md`, verdict FIX; orchestrator rulings)
1. **High, approval kind in sync.** `approvalFromServer` maps action `line-move` to `kind:'line-move'` with its charge as target (it was a discount). Test `tests/sync-sf2b-move.mjs`.
2. **Move links and statement on the server.** Folio line DTO gains `MovedToChargeId`, `MovedFromChargeId`, `MoveNote`, `MoveApprovedBy` from `bill.charge_move` (store port `ChargeMovesAsync`); the sync maps `movedTo` / `movedFrom` / `Line.moveApprover` (new optional field); the server folio statement document (`DocumentBuilders.Folio`) shows the pair with "Moved to folio B · approved by X" / "Reversal of the move to folio B" / "Moved from folio A". SQL test `SF2B_MOVE_the_folio_read_carries_...`, sync test above.
3. **Locked period, closed day.** Both sides refuse with ONE reason `SF_MOVE_LOCKED_PERIOD` when a moved line's date is in a locked accounting day, a locked GST month (prototype `accLockOf` / `accMonthLocked` / `accYearLockedOn`; server `IAccountingDayHooks.IsLockedAsync`, which covers every day of a locked month, and `IYearLockGuard`, registered in `AddSplitFolioModule`) and the server now checks the current business day is open. A closed but unlocked day stays allowed (stated in SF-CONTRACT R7). Tests on both sides (the server uses stub lock ports: the real lock tables are not exercised here).
4. **Opening advance.** `ApplyDeposit {source:'opening'}` on a folio other than A of a split stay is refused (VALIDATION, as the prototype). SQL test (the fake policy's Owner now holds PERM-ACC-008).
5. **Charged nights.** `legacy-input.ts` and the admin preview count live room lines above zero. No golden moved (`npm test` below).
6. **Catalogue link.** The new line gets the original's `bill.charge_catalogue` row (item, plan, quantity); SQL test.
7. **Discount rate.** A discount rides with a charge only at the same `taxBps` (`SF_MOVE_DISCOUNT_RATE`), both sides, unit + SQL + prototype tests.
8. **Lock order.** `DecideAsync` locks the stay first (then folio, then approval), as `MoveAsync`.
9. **Late check-out expression.** `LateChargeExpr` now also requires `reversed_by_charge_id IS NULL`.
10. **Tests.** Server: ledger-event proof (the stay's `ChargePosted` sums of amount and tax per kind, which the projector books by kind, are identical before and after two moves; I did not run the projector itself, so this is event-level, not a trial-balance run); prototype D7 test asserts the reason text; `F8IntSplitGoldenTests` gets a positive wire check (a UPI deposit on B accepted and returned in full, nothing in the golden moves); tests for #3 on both sides; analytics input in the prototype report-equality set.
- **Helpers for lane `inv`:** prototype `sfFolioHasLiveLine(b, folioId)` (`domain/streams/folio-split.ts`, also used by `sfFolioEmpty`), server `SplitFolioRules.FolioHasLiveLine(folioChargeIds, movePairChargeIds)`: a folio emptied by moves has no live line. The invoice code is untouched.
- Process: every heavy job, including single-project builds, went through the lock this round.

### Fix round 1 test counts (all through the lock)
`npx tsc --noEmit` clean; migrations lock in step (242). `npm test` **3462 / 3462** (860 + 846 + 882 + 874; no golden moved). Alone: `stream-sf2b-move.mjs` 12 / 0, `sync-f8c-split.mjs` 17 / 0, `sync-sf2b-move.mjs` 2 / 0. `dotnet build Hcc.slnx` 0 warnings, 0 errors. `Hcc.Billing.Tests` **104 / 0**, `Hcc.Invoices.Tests` **58 / 0**, `Hcc.Reporting.Tests` **260 / 0**, `Hcc.Integration.Tests` filter `F8` **34 / 0**.

## Stage 1 merge-audit fixes (audit `sf2b-stage1-merge-AUDIT.md`, verdict FIX; orchestrator rulings)
1. **Medium, a charge moved without its discount.** One typed reason `SF_MOVE_LEAVES_DISCOUNT` (`INVALID_TRANSITION`), the same words on both sides ("This charge has a discount on the same folio. Move the discount with it (name it), or the folio would be left with a discount and nothing to reduce."). Rule: after the move the source folio must not hold a live discount without a live charge line (not a discount, not a credit line) at that discount's `taxBps`, and its live net must stay at or above 0. Server `SplitFolioRules.EnsureNotLeavingDiscount` (fed by `FolioChargeMoveService.PlanAsync` with the source folio's live lines, so it runs at the request and again at the approval); prototype `sfMoveLeavesDiscount`, called in `sfMoveCheck` (request and `sfMoveRun`). Tests: server unit (stays behind refused with reason and words; named passes; same-rate charge stays passes; other-rate charge does not cover; net below zero refused; no discount never refused) and SQL (refused, then food at 5 % stays and the night moves alone, then a fresh stay moves night + named discount); prototype (refused when the last same-rate charge would leave, passes while another stays, passes when named, and the re-check inside the approval).
2. **Low, move links by role.** `BillingQueries.GetFolioAsync` finds the link by role: original (moved away, "Moved to folio X") first, then reversal, then new line ("Moved from folio X"); `MovedToChargeId` from the reversal role and `MovedFromChargeId` from the new-line role independently, so a line moved and moved back keeps `movedFrom`. `SqlBillingStore.ChargeMovesAsync` has `ORDER BY m.move_id`. Statement (`DocumentBuilders.Folio`): a plain reversal of a line that carries a move note prints with it, so the rows add up to the Total row. SQL test of the move-and-back case on the server DTO (both folios). The statement print rule has no test of its own (see not verified).
3. **Low, lock order.** `DepositFlows.ApplyDepositAsync` (opening advance): unlocked folio peek, lock the stay, then the folio (same as the move).
4. **Low, one sentence.** The prototype's `SF_MOVE_LOCKED_PERIOD` text now uses the server's: "...that day is in a locked accounting day or GST month..." and "...locked financial year 2026-27...".
5. **Low, tests.** The prototype lock test is split into five honest tests (locked accounting day with the shared words; locked GST month; locked year, names the year; a past closed-but-unlocked day moves and keeps its date; today's day not open gives `DAY_CLOSED`), and the discount-rate case is its own test. The server opening-balance test asserts `SF_FOLIO_UNKNOWN` and the words.
6. **Low, docs.** SF-CONTRACT section 4 Errors line lists `SF_MOVE_LOCKED_PERIOD`, `SF_MOVE_DISCOUNT_RATE`, `SF_MOVE_LEAVES_DISCOUNT`; the `sfFolioHasLines` comment now says a moved-away pair does not count.
- **Audit note N1 (target folio).** `ApprovalView` gains optional `ToFolioLetter`, read from `bill.charge_move_request` (store method `MoveRequestTargetsAsync`, default empty); `approvalFromServer` puts it in `meta.toFolio` for a `line-move`; the approvals list reads "Move charge to folio B". Sync test (carried, absent on an older row, only for line-move).

### Test counts (all heavy jobs through the lock)
`dotnet build Hcc.slnx` 0 warnings, 0 errors. `Hcc.Billing.Tests` **107 / 107** (14 SF2B_MOVE SQL tests incl. 2 new, pure unit 1 new). `Hcc.Invoices.Tests` **58 / 58**. `Hcc.Integration.Tests` filter `F8|Sf` **42 / 42**. `npx tsc --noEmit` clean. `npm test` **3484 / 3484 passed (38 async) in 4 processes** (was 3462). No golden touched.

### Not verified
- The statement print rule for a moved-in line reversed by a plain correction (item 2b) is not covered by a test: no builder-level test of `DocumentBuilders.Folio`. Checked by reading only.
- On the server, the approval-time re-check of `SF_MOVE_LEAVES_DISCOUNT` shares `PlanAsync` with the request, but no server test drives it: a change on the folio makes the approval stale first. The prototype test refreshes the request's version to reach it.
- `MoveRequestTargetsAsync` assumes `bill.approval.folio_id` of a move request is the source folio (the pending-approval SQL test confirms it for a Reception request).

### Defaults taken
- A "live charge" that covers a discount is any live line that is not a discount and not a credit/correction line, at equal `taxBps`; credit lines count in the net only.
- When both a lock reason and the leaves-discount reason apply, the lock is reported first (both sides).
