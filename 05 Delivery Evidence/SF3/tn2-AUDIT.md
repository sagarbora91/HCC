PASS WITH NOTES

# TN2 audit (Opus, read-only), 20 Dec 2026

Lane `tn2`, branch `claude/tn2`, head `45c16cfd`. The lane's own commits: `0564ad92`, `6f831314`, `c201d332` (items 1 and 3, before the tn1 merge) and `d26681a6`, `45c16cfd` (item 4 and the report, after it). The merge `4a73f973` (lane tn1) was not re-audited. The tn2 code is correct on every case the lane names. The goldens match my hand figures. No must-fix. One should-fix: its cause is older code, not this lane's diff. The rest are notes.

## Goldens recomputed by hand (all match)

- Prototype, 2 nights at Rs 3,000, 1 guest, room slab 5 %, food 5 %:
  - no plan: 2 x (300000 + 15000) = **630000**
  - MAP, Rs 750 separate: 2 x (315000 + 75000 + 3750) = **787500**
  - CP, Rs 300 bundled, slab of 3,300 = 5 %: 2 x (315000 + 30000 + 1500) = **693000**
- Server, 3 nights at Rs 3,000, add-on Rs 200:
  - bundled: 3 x (315000 + 21000) = **1,008,000 paise** (Rs 10,080)
  - separate: 945000 + 3 x (20000 + 1000) = **1,008,000**
  - separate, 2 guests: 945000 + 3 x 42000 = 1,071,000. The test asserts `ThreeNights + 126_000`.

## Item 1: is the rule the same on both sides?

Yes, for a single-folio stay. In the prototype (`03 Prototype/src/domain/streams/groups.ts:149-160`), a separate plan is its own line at `pl.taxBps` (the food slab). A bundled plan puts the night at `pl.taxBps` (the slab of rate + add-on), and its add-on is taxed at the same slab. On the server, `SqlCompanyCreditStore.cs:96-125` returns the plan rows for `s.folio_id IS NULL`, and `CompanyCredit.WithPlanAsync` (`Hcc.Application/Groups/CompanyCredit.cs:135-157`) prices them: food slab for a separate plan, `RoomNightAsync(rate + amount)` for a bundled plan, which also re-slabs the agreed night.

Checked and found unchanged or correct:
- **Posted night or posted plan.** Neither is counted twice:
  - Prototype: a night with any room line is skipped, together with its plan.
  - Server: the agreed night is skipped by `GroupEstimate.Exposure` (`Hcc.Domain/Groups/GroupRules.cs:255-258`). The plan is skipped through `bill.meal_plan_night` and the live-room-line test (a). Branch (b) only adds the plan line that `PostMealPlanNights` will still post.
- **Split stay and capped company folio.** Unchanged: for `s.folio_id IS NOT NULL` every predicate is the same as before (`OR` short-circuits only for NULL).
- **Room move.** The nights are keyed by date. The per-night rate on the server against `b.rate` in the prototype is an older difference.
- **Group-ledger member estimate.** Unchanged in the prototype (`grpMasterFolio` passes `withPlan=false`, `groups.ts:283`). The server group ledger does not use this store.

### Findings

1. **should-fix (older cause, outside this diff): the flash "Comps" row differs for a moved complimentary night.**
   - Files: `03 Prototype/src/domain/reports/meas-daily/flash.ts:44` against `08 Production/src/Hcc.Reporting/Reports/MeasDaily/MeasDailyReportsA.cs:60-61`.
   - Case: a split stay, in house, one complimentary night posted (a Rs 0 room line with a memo) on folio A. A Manager moves that line to folio B (`MoveFolioCharge` / `SF_LINE_MOVE`). Neither side refuses it:
     - Server: `SplitFolioRules.EnsureCanMove` and `FolioChargeMoveService.PlanAsync` have no memo check.
     - Prototype: `sfMoveRun` has none either.
   - Prototype: the copy is `{...rest, movedFrom, folio}` (`services/mock/handlers/folio-split.ts:213`). It keeps `memo` and is neither a reversal nor reversed, so `isCompNight` holds and **Comps = 1**.
   - Server: the move is a reversal plus a new line (`SplitFolioService.cs:296-305`). `CopyChargeCatalogueAsync` copies only `bill.charge_catalogue` (`SqlSplitFolioStore.cs:266`), not `bill.charge_memo`. The memo row stays on the original charge, which is now reversed and excluded, and the new line has no memo. **Comps = 0** for that date.
   - The same gap hits the other server memo readers: the guest-history average rate in `SqlCustomerStore.cs:86` and the analytics "Complimentary" event in `SqlAnalyticsInputSource.cs:147`.
   - Fix, for a later lane: either refuse a move of a complimentary night on both sides, or copy the `bill.charge_memo` row to the new line.
   - No other case differs. I checked:
     - revoked complimentary: the posted nights stay, both sides count them;
     - rate re-post or reversal: both sides exclude it;
     - two memo lines on one stay and date: the server uses `COUNT(DISTINCT reservation_id)`, the prototype counts per booking, both give 1;
     - non-room memo: only `ComplimentaryNightPosting` writes `bill.charge_memo`, always on the room line;
     - a stay outside `arrival <= d < departure`: a posted night is always inside the stay.
   - The DONE sentence "same on the cases tested" is true but incomplete.

2. **note: prototype bill-to-company block members now carry their plan in `grpExposure`, but the server does not count them per stay.**
   - Files: `groups.ts:203` (`grpCompanyBookings` adds members of bill-to-company blocks), then `sfStayExposureFor`, then `grpBookingExposure(s,b)` with `withPlan=true`.
   - Server: `SqlCompanyCreditStore.cs:52-58` drops members of an open group master billed to the same company. Its `MasterExposure` counts only lines already routed, with no unposted estimate.
   - Case: an open block billed to company X, one member at Rs 3,000 on MAP Rs 750 for 2 nights, nothing posted. The prototype exposure for X includes 787500 for that member (630000 before tn2). The server includes 0.
   - The difference for the nights predates tn2. tn2 adds the plan on top. The lane's sentence "group-ledger member estimate unchanged" is true only for the master-folio screen.

3. **note: the prototype company-credit check at checkout now understates "used by other business" further on a split stay.**
   - File: `services/mock/handlers/folio.ts:27` computes `grpExposure(c) - grpBookingExposure(x)`.
   - For a split stay with a company folio, `grpExposure` counts only `sfFolioExposure` for x, while the subtrahend is the whole stay, now including its plan.
   - Case: a split stay with folio B for X and a MAP plan. `used` comes out lower by the plan of the unposted nights, so the check is more lenient than the server's.
   - The older mismatch is not tn2's. tn2 makes the gap bigger.

4. **note: an approved complimentary stay with a bundled plan is over-estimated at the wrong slab.**
   - Files: `groups.ts:155` and `CompanyCredit.cs:145`.
   - The estimate puts the bundled add-on at the room slab of (rate + add-on) and counts the night at its full rate. A complimentary night posts the room at Rs 0, and the bundled plan as a stand-alone food line at the food slab (`domain/streams/comp-stay.ts:87-94`).
   - Case: rate Rs 7,400 with CP Rs 200 on an approved complimentary stay. The estimate counts the add-on at 18 %, plus Rs 7,400 + GST for the night. The bill will charge Rs 200 at 5 % and Rs 0 for the room.
   - The over-count of the night predates tn2. It is on the safe side for a credit limit.

5. **note: a night reversed without a re-post is handled differently.**
   - Server: `GroupEstimate.Exposure` builds its "posted" date set from all room lines, reversals included (`GroupRules.cs:255`), so the night is skipped. But plan branch (a) sees no live room line, so the plan of that night is counted.
   - Prototype: `b.lines.some(l=>l.kind==='room'&&l.date===d)` skips both the night and the plan.
   - Case: a single-folio company stay on MAP whose night is reversed and not re-posted. The server adds the plan line, the prototype adds nothing. This is small and edge-only, and split stays have had the same since SF2B.

6. **note: no golden crosses the slab boundary.** Both sides are tested only at 5 %. A case such as Rs 7,400 + bundled Rs 200 (composite above 7,500, so 18 %) is not pinned on either side for a single-folio stay. The code reads the same on both sides.

## Item 3: flash label and basis

- Label and basis text are the same on both sides: `flash.ts:23,54`, `MeasDailyReportsA.cs:34,112`, golden `rpt.guests.manager-flash.json:21`.
- Dropping the untyped `complimentary` marker in the prototype matches the server, which never read it.
- The difference is finding 1.

## Item 4: React harness

7. **note: no cross-suite leak in a normal run, but two edge cases can leak or hang.**
   - Normal run: `tests/_runner.mjs:3,24` drains every suite's async tests before the next suite registers (`tests/run.mjs:57`). The fake `document` / `window` / `MessageChannel` / `IS_REACT_ACT_ENVIRONMENT` exist only between `register()` and the last `[TN2-UI]` test, which calls `uninstallDom()` (`stream-tn2-components.mjs:16`; `react-harness-dom.ts:66-67`). `HCC_TEST_ONLY` filters files, not tests, so `done===queued` is always reached. `MessageChannel` is restored from the saved original.
   - Edge 1: `installDom()` runs at module evaluation (`react-harness-dom.ts:68`). If the bundle import throws after that, for example a component module failing on load, `queued` stays 0. `uninstallDom()` never runs, and the fake globals stay for the rest of that shard. `run.mjs:57` catches the error and goes on.
   - Edge 2: the runner has no per-test timeout. A `[TN2-UI]` test whose `act()` never settles would hang the shard again (as in the 51-minute hang) and never uninstall.
   - Neither happens on the current source.
   - `tests/.generated/` is git-ignored.

8. **note: the five tests assert what they claim, with one weak spot.**
   - Covered: the select change, the credit hint, exactly one `SF_FOLIO_OPEN` with payer, routes and `capPerNight` 250000 / 300000, Save disabled, nothing sent before Save or on a bad cap, Cancel, housekeeper sees nothing, guest payer name.
   - Weak spot: the "bad cap shows its refusal" checks (`stream-tn2-components.mjs:55` and `:84`) accept any element with `role="alert"`. They do not check its text, or that there was no alert before the cap was typed.
     - `BillRouting.tsx:82` shows any `problem` there.
     - `Split.tsx:61,74` has two alert slots.
   - The send-nothing and Save-disabled assertions still pin the behaviour.

## Items 2a-2c: closed already

9. **note: the DONE row for 2a names the wrong prototype test file.**
   - `03 Prototype/tests/stream-cu-f8e-open.mjs` has four tests: statement opening (x2, lines 11 and 22), the sales-by-item cashier filter (line 33) and the folio CSS check (line 53). None is a counter-bill company-credit test.
   - The server test exists and tests the claim: `Hcc.Counter.Tests/Sql/CuF8eOpenCounterCompanyCreditTests.cs:30`, "company-credit counter bills count together against the limit and the over-limit bill writes nothing".
   - 2b is confirmed: prototype `stream-cu-f8e-open.mjs:33`, server `Hcc.Reporting.Tests/P2C/P2CReportsTests.cs:218,227-231` and `Sql/F8ESqlGapTests.cs`.
   - 2c is confirmed: `Hcc.Reporting.Tests/P2B/CuF8eOpenCompanyOpeningTests.cs:18,31,42`, `Sql/CuF8eOpenCompanyCreditSqlTests.cs:34,75`, and prototype `stream-cu-f8e-open.mjs:11,22`.
   - All come from commit `b11e59e3`.

## Line endings and hygiene

- **Line endings.** The lane's own commits show the same shortstat with and without `--ignore-cr-at-eol` (`0564ad92` 52/8, `6f831314` 58/0, `c201d332` 5/5, `d26681a6` 241/0, `45c16cfd` 37/0). All 11 lane files have LF only.
  - The range `31fe57a2..HEAD` differs (1123/412 against 752/41) because of one file: `08 Production/tests/Hcc.Meas.Tests/Reports/MeasReportSqlTests.cs` (375/375, a whole-file line-ending rewrite).
  - That file comes from tn1 commit `8904bc91`, not from tn2. It is noted here for the orchestrator.
- **No SCHEMA bump, no migration, no `package.json` change.** react / react-dom 19 were already dependencies, and esbuild was already a dev dependency.
- **Test data is fictional:**
  - "Estimate Test Guest", "Harness Guest", "Comp Flash Guest", "Deccan Agro Ltd (fictional)", "Brother (fictional)";
  - mobiles 9800000621 / 9800000622, the series the other `Sf2bEstimateTests` use;
  - GSTIN 27AAPFU0939F1ZV, the standard sample.

## Not checked, not run

- **No tests run.** I did not run `npm test`, `dotnet test`, the build or any single test file. Every finding comes from reading the code, so I did not reproduce the lane's counts (3764/3764, Integration 132/132).
- **Finding 1 is not shown by a test.** It rests on reading the move code on both sides.
- **The server side of finding 4 is not checked.** I did not read how the server posts a complimentary night's bundled plan (only the prototype, `comp-stay.ts`).
- **No browser, emulator or APK check.**
- **tn1 (merge `4a73f973`) was not re-audited.**
