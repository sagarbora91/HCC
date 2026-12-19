# SF3 lane C1 `compstay` — DONE (Part 1)

Branch `claude/sf3-compstay` (cut from `claude/sf3` `7ae003ff`). Design: `sf3-compstay-DESIGN.md` (same folder). Owner answered "use defaults" to the five open questions on 19 Dec 2026; the build follows them.

## Part 1

Part 1 = everything that does not touch lane B2 `lcoupg` files (B2 head `d5b1d773`, not merged when this was built). No user can reach a half-wired command: the server has **no HTTP route** for the two commands and the prototype's opening button is not shown; the prototype mock (`STAY_COMPLIMENTARY`, `STAY_COMPLIMENTARY_REVOKE`) works end to end for a Manager / Owner and refuses everyone else with `COMP_APPROVER` until part 2.

### Defaults used (owner, 19 Dec 2026)
1. A stay rate of exactly Rs 0 is refused (`COMP_USE_COMPLIMENTARY`) on a rate change, a room move and an extension.
2. Only the room is free; meal plan and extras are charged (a bundled plan posts as a food line at the restaurant slab).
3. A paid late check-out / upgrade on a complimentary stay is charged with the existing waiver (part 2, B2 files).
4. A mid-stay mark covers tonight and later (`today-next`, default); closed-day nights are never touched.
5. The company folio shows nothing for free nights; they go to guest folio A.
D-3: request by billing permission, approval through the `PERM-APR-001` cell (a Manager / Owner who requests approves in the same step), no limit, memo value, no GST on Rs 0 lines, CA points listed (design 12.3).

### What is built
**Prototype (`03 Prototype`)**
- Types `Booking.complimentary / complimentaryLog / roomChanges`, `Line.memo`, `CompRecord`, `RoomChange` (`domain/types.ts`).
- Pure rules and the literal words: `domain/streams/comp-stay.ts` (codes COMP_REASON, COMP_STATUS, COMP_ALREADY, COMP_NOT_MARKED, COMP_PENDING, COMP_APPROVER, COMP_INVOICED, COMP_NO_NIGHTS, COMP_USE_COMPLIMENTARY, COMP_BILL_CORRECTION, COMP_LOCKED_PERIOD; night line, memo, plan night, `stayRoomChanges` = the named read of room changes).
- Handlers `STAY_COMPLIMENTARY`, `STAY_COMPLIMENTARY_REVOKE` (`handlers/comp-stay.ts`); `addNight` posts the Rs 0 line for a complimentary night; rate-0 refusal in `STAY_RATE_CHANGE` and the live MOVE / extension handler (`handlers/guests.ts`), which also records a `roomChanges` row.
- Readers: zero-rate study (`legacy-input.ts`, `legacy-zero.ts`, `types.ts`), inventory exceptions (new columns `nights`, `memo`), room-wise revenue (new column `compNights`), manager flash "Comps", agent scorecard, GSTR-1 (Rs 0 / 0 % lines make no rate row and no SAC row; the INV document is still counted).
- Report catalogue regenerated (`src/domain/reports/catalogue.json`, and the server's cross-check copy is byte-equal after normalising line endings).
- Sync (`clients/sync/comp-stay.ts`, registered in `registry.ts`): `STAY_COMPLIMENTARY` → `MarkStayComplimentary`, `STAY_COMPLIMENTARY_REVOKE` → `RevokeStayComplimentary`, body `{reservationId, reason, scope}` (`scope` default `today-next`); the server keys the request by reservation. Read side (`clients/sync/money/wire.ts`): `FolioLineView.MemoPaise` → `Line.memo`; `FolioView.Complimentary` → `Booking.complimentary / complimentaryLog`; approval action `stay-complimentary` keeps its own kind.
- Screens: `features/folio/CompStay.tsx` (modal `comp-stay`, note on the booking modal and the phone folio; the opening button is NOT shown yet).
- Tests: `tests/stream-sf3-compstay.mjs` (13), `tests/sync-sf3-compstay.mjs` (6); `tests/stream-rbac-matrix.mjs` gets the two commands.

**Server (`08 Production`)**
- Migrations **4982–4985** (+ `migrations.lock.json`, `Hcc.slnx`): 4982 widens `bill.approval.action` to VARCHAR(24), adds the `stay-complimentary` action and `gst.stay_complimentary_request`; 4983 `gst.stay_complimentary` (append-only, trigger; `stay_id` nullable so a Confirmed booking can be marked); 4984 `bill.charge_memo` (append-only, trigger); 4985 view `gst.v_stay_complimentary_now`. 4986 / 4987 unused.
- `StayComplimentaryRules` (codes and words), `StayComplimentaryService` (`MarkAsync`, `RevokeAsync`, `DecideAsync`; also the approval handler), `ComplimentaryNightPosting` (the helper that writes a free night), `IStayComplimentaryStore` / `SqlStayComplimentaryStore`, `AdjustmentAction.StayComplimentary`; DTOs `MarkStayComplimentaryRequest(ReservationId, Reason, Scope?)`, `RevokeStayComplimentaryRequest`, `StayComplimentaryResult`, `StayComplimentaryView`, `FolioLineView.MemoPaise`, `FolioView.Complimentary`. DI registered in `SplitFolioEndpoints.cs` (no route).
- Rate 0 refused with `COMP_USE_COMPLIMENTARY` in `StayRateRules` / `StayRateCommands` (the only edit to that file: the typed refusal at its two call sites), move and extension; `BillCorrectionService` refuses a room-rate correction on a free night (`COMP_BILL_CORRECTION`).
- Readers: zero-rate study, inventory exceptions (`nights`, `memo`), flash Comps (label now "Comps"), room-wise revenue (`compNights`), customer average rate (free nights excluded), accounting (no voucher for a Rs 0 night, proven by period movement).

### Seams left for part 2 (each marked in code)
1. **`BillingService.PostRoomNightAsync`** (`08 Production/src/Hcc.Application/Billing/BillingService.cs`, B2 file): after the repeat check and the negative-rate check call `ComplimentaryNightPosting.TryPostNightAsync` (its comment says where); `BillingService` takes an optional `ComplimentaryNightPosting?` constructor parameter. Until then a night of a complimentary server stay still posts at the normal rate.
2. **HTTP routes** for `MarkStayComplimentary` / `RevokeStayComplimentary` (where the registration block in `SplitFolioEndpoints.cs` sits; the sync mapping already sends them).
3. **`03 Prototype/src/services/mock/handlers/folio.ts`** (B2 file): the pending-approval branch for non-approvers (`CS_PENDING_WIRED=false` in `streams/comp-stay.ts`; today they are refused `COMP_APPROVER`) and the execute-on-decision path.
4. **Button** that opens the `comp-stay` modal (`CompStay.tsx`, hidden) on the booking modal / phone folio (`modals.tsx`, `Folio.tsx` already show the note).
5. **B2 slab lookup** for an upgrade / late check-out on a free night (must read the memo / agreed rate, not the Rs 0 line; test #18 of the design). Files: `BillingPorts.cs`, `MeasCaptureService.cs`, `config.ts`, `turnaway.ts`, `UpsellModal.tsx`, `meas-desk.ts`.
6. Exposure readers owned by lane `cap` (company-credit / group estimate count a free night as 0).
7. Owner digest memo line (not built: the digest carries red rows only; the memo is on the inventory-exceptions row; would extend `MeasurementDigest.Compose`).

### Not verified / judgement calls
- Flash KPI label in the **prototype** is still "Comps (pending DEC-266)" because golden `rpt.guests.manager-flash.json` pins it; the server already says "Comps". Renaming needs the golden regenerated: orchestrator's call.
- Daily pack GST breakdown on the server shows a "room 0 %" row with zero amounts for a free night (harmless; `DailyPackCalculator` not touched). `SqlStudyPackFacts` counts a free night as an occupied night (left).
- The nil-invoice rule `SF_NIL_INVOICE_CORRECTION` answers before `COMP_BILL_CORRECTION` for an all-free stay.
- Nothing was run against a real SQL Server beyond the project test suites; no emulator, no gate.

### Mutation checks (each reverted; nothing mutated is committed)
Prototype: comp line taxBps 500 (3 fail); approver check off (1); rate-0 refusal off (1); `addNight` comp branch off (5); reason check off (1); invoiced check off (1); closed-night protection off (1); GSTR-1 `nil` skip off (1); room-wise `compNights` off (1); wire `memo` mapping off (1).
Server: M1 slab rate instead of 0 % · M2 no memo row · M3 `PERM-APR-001` cell not asked · M4 closed-day nights changed · M5 invoice check · M6 rate-0 refusal · M7 customer average counts free nights · M8 rest line of a capped pair not reversed · M9 bill-correction guard · M10 flash Comps · M11 cap line cut at the wrong rate — each made its targeted test fail.

### Counts
Prototype: `npm test` **3651/3651** (base 3632 + 19 new: 13 in `stream-sf3-compstay.mjs`, 6 in `sync-sf3-compstay.mjs`), `npx tsc --noEmit` clean, `npm run build` OK. Two report goldens accepted (`rpt.rooms.inventory-exceptions`, `rpt.rooms.room-wise-revenue`: new columns only) and the P2-A column-count pin 7 to 8.
Server: `dotnet build Hcc.slnx` 0 warnings, 0 errors. Full runs of the touched projects (before to after): Stays 110 to 116, Billing 143 to 157, Accounting 328 to 329, Invoices 63 to 64, Meas 197, Platform 84, Customers 136, Reporting 267 (re-run after the catalogue copy was regenerated: 267/267), Closing 119, Groups 59, Architecture 3 (new server tests: 22). `Hcc.Configuration.Tests` (unrelated CRM route failure), Integration and Access projects were not run.

### Proposed register wording (not entered; the orchestrator does)
DEC-320 to DEC-323: see `sf3-compstay-DESIGN.md` section 12.1 (unchanged). CA points: design 12.3.

### Contract corrections for the orchestrator
- Migrations are 4982–4985 (4986–4987 unused); the "4980–4985" in the contract table is a slip (section 5 governs).
- The live MOVE handler is `handlers/guests.ts` (it overrides `commands.ts case 'MOVE'`); there is no `STAY_ROOM_SHIFT` command: C1 adds the named read `stayRoomChanges` plus tests.
- The field is `complimentary` (not `stayKind`).
- Server requests are keyed by reservation (`ReservationId`), not stay.


## Part 2 (B2 merged: `claude/sf3` ff652311 merged into this branch)

Merge notes: conflicts only in `migrations.lock.json` (kept 4976, 4982-4985, 4988, 4989 in version order) and `v22-fixes.css` (both blocks kept). Migrations used: 4982-4985 only (4986-4987 unused).

### What part 2 built (every part 1 seam closed except the owner-digest line and the lane `cap` readers)
1. **Night posting (server):** `BillingService.PostRoomNightAsync` calls `ComplimentaryNightPosting.TryPostNightAsync` right after the negative-rate check (optional constructor parameter `complimentary`, DI already registered). A night covered by the record posts Rs 0.00 / 0 % with its memo on folio A, before the bundle, the slab lookup and the cap cut; a repeat run returns the same line.
2. **Routes:** `POST /commands/MarkStayComplimentary` and `/commands/RevokeStayComplimentary` in `SplitFolioEndpoints.cs`; approvals decided through the existing `DecideApproval` (`stay-complimentary`).
3. **Pending approval (prototype):** a requester without the `PERM-APR-001` cell files a 'stay-complimentary' approval (24 simulated hours); the APPROVAL branch in `handlers/folio.ts` calls `csDecide`, which checks the approval cell, runs every rule again and applies. Rejecting changes nothing. Kind and label registered in `domain/streams/folio.ts`. `CS_PENDING_WIRED=true`. RBAC matrix: Owner, Manager, Reception and Cashier may request (billing permission), as the server does.
4. **Action visible:** the note under the stay header (desktop booking modal and phone folio) shows "Make complimentary" / "Stop complimentary stay" for anyone with the billing permission on an in-house or confirmed stay; hidden while a request waits (a line says so). The dialog now lets a non-approver send the request.
5. **Sync:** both commands map to the server (body `{reservationId, reason, scope}`); the `stay-complimentary` approval keeps its kind in `approvalFromServer`; `APPROVAL` goes through `DecideApproval`.

### Decision: slab of a paid late check-out / upgrade on a complimentary night
The night's own posted line is Rs 0 / 0 %, so B2's rule (slab of the night's posted line) would charge the service at 0 %. Done (as suggested): the charge takes the slab of the night's **agreed rate before it was made complimentary** (the night's memo): Rs 8,000.00 agreed gives 18 %, Rs 3,000.00 gives 5 %, through the same dated GST master. The charge itself is real money (posted as a normal service line with no memo); the existing waiver still applies. Prototype: `mdNightSlab` in `domain/streams/turnaway.ts`; server: `ComplimentaryNightPosting.MemoOfNightAsync` used by `BillingService.PostUpsellChargeAsync`. A night is "complimentary" only when every live room line of that night is Rs 0 with a memo; a mixed night keeps B2's rule.

### New tests (part 2)
Prototype: authority part 2 (pending / cannot decide / Manager decides / reject / rules again / stop flow), narrowed-role test (request or deny cell cannot decide), slab on a free night with an ordinary-stay control; sync read tests from part 1 unchanged. Server: `PostRoomNightAsync` itself posts the free night once and an ordinary stay is untouched; paid upsell on a free night at 18 % and 5 % (theory) with a control; HTTP test `Sf3CompStayTests` (Housekeeping refused, short reason refused with `COMP_REASON`, Reception request pending, cannot self-decide, Owner approves, folio read carries the record and memo, `COMP_ALREADY`, revoke).

### Mutation checks (part 2; each reverted)
Server: posting hook off in `PostRoomNightAsync` (3 tests fail); memo slab off (`MemoOfNightAsync` returns null: 2 fail). Prototype: comp slab branch off (1 fails); everyone approves with no pending (1); one-pending rule not excluding the decided request (1); decision-time approver check off (1 fails in the narrowed-role test; it passed before that test existed, so the check had no test).

### Counts actually run (part 2, after merging `claude/sf3` ff652311)
- Prototype: `npx tsc --noEmit` clean; `npm test` **3728/3728** in four processes; `npm run build` OK.
- Server: `dotnet build Hcc.slnx` 0 warnings, 0 errors. Full runs: Billing 176/176, Meas 227/227, Stays 116/116, Invoices 64/64, Closing 119/119. Integration: full run 129/130; the one failure was my own new HTTP test (it used a stay whose nights were all on closed days, then a room that is not in the seed, then an HTTP status I guessed); fixed and re-run alone: `Sf3CompStayTests` 1/1. The rest of Integration (129 tests) ran before that fix and passed; it was not re-run in full after the fix (only the test file changed).
- Accounting: 330/331. The failure is **B2's own test** `LcoUpgLedgerTests.SF3_LCOUPG_the_upgrade_on_an_18_percent_night_books_CGST_SGST_of_9000_each_and_so_does_the_late_checkout_on_the_night_departed` (file untouched by this lane): its stay runs 23 to 26 Oct, a late check-out belongs to the last night (25 Oct), the test posts only nights 23 and 24, and the stay has no agreed rate for 25 Oct, so `PostUpsellChargeAsync` throws "This stay has no agreed rate for that night". The branch it throws from is B2's code, unchanged by C1 (my block only runs first and is skipped when the night has no memo). It fails the same way on its own. Needs a fixture fix (post night 25 Oct, or give the stay a departure of 25 Oct) by lane B2 / the orchestrator.
- Not run: Reporting (not touched in part 2; part 1 run was 267/267, catalogue copies re-generated and equal), Configuration, Access, Platform, Customers, Groups, Architecture and the other projects, any real SQL Server beyond the test projects, any emulator or gate.

### Not verified / left
- Owner digest memo line (still not built); lane `cap` exposure readers (company-credit / group estimates counting a free night as 0) belong to lane `cap`.
- The "Make complimentary" button was only checked through the unit/integration tests and the FIT guard, not looked at on a screen in a browser; the phone note shares the same component.
- Flash KPI label in the prototype stays "Comps (pending DEC-266)" (golden-pinned); the server already says "Comps".
- A decision for the owner / CA: a paid late check-out on a free night is taxed at the agreed rate's slab (see above); if the owner prefers 0 %, the change is two lines (`mdNightSlab`, `MemoOfNightAsync`).


## Fix round 1 (Opus audit `sf3-compstay-AUDIT.md`: FIX, 1 blocker, 6 should-fix, 10 notes)

Merged `origin/claude/sf3` `bff8295a` first (one B2 test-file fix; no conflict). Migrations 4982-4985 only (4985 edited in place, see N9).

**B1 (blocker): which record decides a night.** Fixed on both sides to ONE rule: the last APPROVED record (`record_id` order) whose from-date is on or before the night decides. Server `SqlStayComplimentaryStore.InForceRecordAsync` now `ORDER BY record_id DESC` (it was `from_date DESC, record_id DESC`); `StayComplimentaryRules.NightOn` and the prototype `csNightOn` already did this. Tests, each side, both sequences ("free from tomorrow, then stop from tonight": tomorrow charged; "free, stop from tomorrow, free again from tonight": tomorrow free): prototype `[B1]` test; server `SF3_COMPSTAY_fix_B1_...` (nights posted through the real `PostRoomNightAsync`). Mutations: prototype csNightOn back to the latest-from rule: 1 fails; server ORDER BY back to `from_date DESC`: 1 fails.

**S1: GSTR-1.** Server `Gstr1Summary` skips a nil line (Rs 0, 0 %, no tax) in the rate rows, the SAC rows and the Table 12 document count; the invoice stays in the INV series (as the prototype's `nil()`). New test `Sf3CompStayGstr1Tests` (nil invoice, mixed invoice, ordinary control). Mutation (skip off): fails.

**S2: bundled plan on a free night.** One behaviour on both twins: a bundled plan on a complimentary night posts as a stand-alone food line at the restaurant slab (category food, separate plan line on the primary folio's extras route), as the design's CA point 3 and the owner's "only the room is free". Server: `CatalogueCommands.PostMealPlanNightsAsync` treats a night with a complimentary record in force as not bundled (new optional `IStayComplimentaryStore` parameter, DI registered); `BillingService.PostUpsellChargeAsync` adds no bundled add-on to the slab of an unposted free night (note N1's gap), and so does the prototype `mdNightSlab`. Server test `SF3_COMPSTAY_fix_S2_...` (free night 5 % food; control night stays bundled at 18 %, room category). Mutation (free flag off): fails.

**S3: bill correction of a free night.** The prototype now refuses a room-rate change on a complimentary night with `COMP_BILL_CORRECTION`, `INVALID_TRANSITION` and the server's words (`handlers/bill-correction.ts`, before `blcPreview`). Prototype test with an ordinary-night control; mutation (guard off): fails.

**S4: tests for the unprotected rules.**
- Server decision-time approver check: new test where a Cashier and a request-only approver (neither filed the request) try to approve and to reject Reception's request: `COMP_APPROVER`, status stays Pending, nothing written; the Manager then decides (control). Mutation (check removed): fails (it passed before).
- Prototype locked-period refusal (accounting day and financial year, with the words, unlocked control). Mutation (check off): fails.
- Prototype capped-pair mark: both halves of both posted nights reversed (2 on folio B), one live Rs 0 line per night on folio A, folios A and B net Rs 0. Mutation (rest line not reversed): fails.
- Contract section 7 room-shift golden by numbers: prototype (MOVE after night 1, three nights charged: Rs 9,000.00, tax Rs 450.00, no free night, no zero-rate event); server (the room change applied to the reservation between the three nights: net 900,000, tax 45,000, no record, not complimentary in the study input). `MoveRoom` itself stays covered by `Hcc.Stays.Tests`.

**S5: readers, one source.** Chosen: the POSTED free nights (live Rs 0 room lines with a memo row), with the approver and reason of the last approved 'set' record. Why: it is what the server readers already read, it is the money-true figure (no reader shows a free night the books do not hold), and a request pending or a mark before the night run changes nothing in the figures until the night posts. The prototype Flash Comps, inventory exceptions (row only with a posted free night, last 'set' record for approver / reason) and zero-rate study (memo = the posted nights' memo; nights column stays the stay's nights) now follow it. Twin tests of the arrival-day case: prototype (marked, not posted: Comps 0, no exceptions row, no study row; posted: all three) and server `StayComplimentaryArrivalDayReadersSqlTests` (Comps +1 only after the night posts). Mutation (flash reads the record): fails.

**S6: Owner digest memo line: NOT built.** The Owner digest's Measurement block carries only red exception rows by contract (prototype `registerMeasRedRows` severity 'red', server `MeasurementDigest.Compose`); a memo line is a new informational row kind that needs its own twin on both sides and the digest goldens regenerated, which is not small. The memo value is on the folio, the inventory-exceptions report and the zero-rate study. Orchestrator: record that the owner accepts the report as the place, or give the digest line a lane.

**Notes.**
- N1: LCO/upgrade slab left as built (CA point); the one gap named (bundled add-on on an unposted free night) is closed with S2.
- N2: test added: no booking path takes a typed Rs 0 rate (`BOOK` with rate 0 is priced from the tariff; Rs 0 refused on rate change, move and extension).
- N3 (plan valued at `nightly_rate_paise`, may show the approver a rough figure for a per-night-priced stay; the posted lines and reports use each night's own agreed rate): not changed, noted for the owner / a later wave.
- N4 / N5 (prototype reject path of a request-only role; dialog text by role name): not changed (UI wording / minor); listed.
- N6 (company / group exposure counts a free night's unposted rate): lane `cap` is closed; listed for stage D.
- N7 (prototype flash label "Comps (pending DEC-266)", golden-pinned): unchanged, orchestrator's call.
- N8 (server daily pack shows a "room 0 %" row for a free night): not changed; decide with S1 if the daily pack should skip nil lines too.
- N9: view `gst.v_stay_complimentary_now` kept (unused) and repaired: it now picks the last approved record per reservation (`record_id`), correlated on `reservation_id` (a record made before check-in has no `stay_id`). `CREATE OR ALTER`, idempotent; the 4985 entry in `migrations.lock.json` has the new hash (`node tools/migrations-lock.mjs` reports in step, 256 migrations). 4985 is not on `main` yet, so editing it before release is safe.
- N10: noted, not changed (server folio read has no request time / approval id; revoke runs the D7 guard on the server only, as the stay-rate re-post does).

### Counts actually run (fix round 1)
- Prototype: `npx tsc --noEmit` clean; `npm test` **3734/3734** in four processes (part 2 was 3728; +6: B1, locked period, capped pair, bill correction, room-shift golden, typed-Rs-0 note); `npm run build` OK.
- Server: `dotnet build Hcc.slnx` 0 warnings, 0 errors. Whole projects, all green: Billing 180/180, Meas 227/227, Stays 116/116, Invoices 66/66, Accounting 331/331 (B2's ledger test is green after `bff8295a`), Closing 119/119, Reporting 267/267, Catalogue 16/16 (touched: the S2 test and the optional constructor parameter), Integration 130/130 (including the HTTP test of part 2).
- Mutation checks of this round (each reverted): server B1 (ORDER BY back to `from_date DESC`: 1 fails), S1 (GSTR-1 nil skip off: 2 fail), S2 (free flag off: 1 fails), S4 (decision-time approver check off: 1 fails); prototype B1, locked period, capped-pair rest line, bill-correction guard, flash reading the record (each 1 fails).
- Not run: Configuration, Access, Platform, Customers, Groups, Architecture and the other server projects (Platform holds `MigrationLockTests`; the lock was checked with `node tools/migrations-lock.mjs`: in step, 256 migrations), any real browser or emulator look at the button and note, a gate. `GstSpecifiedPremisesPerfTests` (the audit's open point on the posting hook's one indexed lookup per night) was not measured.


## Fix round 2 (Opus re-check `sf3-compstay-AUDIT2.md`: PASS WITH NOTES; R1 and S6)

**R1: the second half of S2, tests on both twins.** A bundled meal plan must not raise the GST slab of a paid late check-out / upgrade on a free night that is not posted yet. Fixture on each side: room Rs 7,450.00 (under Rs 7,500.00: 5 %), bundled plan add-on (Rs 300.00 on the server, the CP plan on the prototype) so that room + plan would be 18 %; the night is the stay's last night, not posted.
- Prototype test `[R1]`: free night 5 %, ordinary night (control) 18 %. Mutation (the free-night condition removed from `mdNightSlab`): fails.
- Server test `SF3_COMPSTAY_fix_R1_...`: free night 5 % with tariff Rs 7,450.00, ordinary night 18 % (slab judged on room + add-on). Mutation (`|| freeNight` removed in `PostUpsellChargeAsync`): fails.

**S6: the Owner digest memo line, built** (D-3: the digest shows the memo value). One informational line for the business day: the complimentary nights POSTED that day (live Rs 0 room lines with a memo row, the source of the reports) and their memo value; nothing when there are none or when the stay is only marked and not yet posted.
- Literal words, both sides: `Complimentary nights posted: {N} · memo value {Rs}` (money as the digest prints it: ₹3,000, ₹6,500; ₹3,000.50 when there are paise). Example: `Complimentary nights posted: 1 · memo value ₹3,000`.
- Where it sits: on the inventory-exceptions item (`meas.daily.inventory`, drill target `rpt.rooms.inventory-exceptions`), so the existing item switch and the Owner's line subscription control it; no new switch, no new setting, no migration.
- New severity `info`: it is not an exception. The e-mail header counts exceptions only ("Measurement exceptions: N"), the line follows the exceptions as `  [rpt.rooms.inventory-exceptions] Complimentary nights posted: ...`; the WhatsApp line is the exception count only (no money). Rows are still red first.
- Prototype: `measure-digest.ts` (`measCompMemoText`, `measCompMemoRows`, `MEAS_COMP_KEY`, `info` severity). Server: `MeasurementDigest.CompMemoText` / `Info` (Hcc.Domain) and `MeasReportDigestSource.CompMemoRowAsync` (one SQL over `bill.charge_memo`, called when the inventory item is evaluated).
- Tests that can fail: prototype `[S6]` (no line without a posted night, none for a control stay, one line with the literal words, two stays add up, the info line is not counted as an exception, WhatsApp has no money); server `MeasurementDigestTests` (literal words, count, e-mail, WhatsApp, info-only block) and the arrival-day SQL test (null before the night posts and for the day before; the line with the literal words after). Mutations (each fails): prototype line not appended; prototype info counted as an exception; prototype counting a marked-not-posted night; server info counted as an exception; server day filter `=` changed to `>=`.
- Digest goldens: none changed (no fixture has a complimentary night); `npm test` passes with no golden regenerated this round.
- Nothing outside the lane's files was needed and no migration beyond 4985 (4986-4987 unused).

**N11 added to the CA / owner list.** Meal-plan lines are never re-posted when a stay is marked or revoked (neither twin does it): only the room line is reversed and re-posted, and only for a night on the open business day. Case 1: a bundled plan line already posted for that night before the mark stays bundled at the room slab. Case 2: a free night's food line stays at 5 % after a revoke, even when the agreed rate is in the 18 % slab. On the server the plan lines post at the close-night step, so the open day rarely has one; in the prototype `addNight` can post both together. Narrow and the same on both twins: for the CA / owner with CA points 3 and 5.

### Counts actually run (fix round 2)
- Prototype: `npx tsc --noEmit` clean; `npm test` **3736/3736** (round 1 was 3734: +2, the R1 and S6 tests); `npm run build` OK.
- Server: `dotnet build Hcc.slnx` 0 warnings, 0 errors. Whole projects, all green: Billing 181/181, Meas 227/227, Reporting 267/267, Closing 120/120, Integration 130/130.
- Not run: Invoices, Accounting, Stays, Catalogue and the other projects (untouched this round; they were green in round 1 and nothing they cover changed), any browser or emulator look, a gate.

---

# C1 fix round 3 (screens pass `sf3-screens-pass.md`, 20 Dec 2026)

Branch `claude/sf3-compstay`, after merging `origin/claude/sf3` (`267ee1d7`). Prototype only; no server file, no migration, no new permission.

**S2 (F1) fixed.** The "Make complimentary" / "Stop complimentary stay" dialog (`CompStayModal`) never closed on success, so it turned into the stop dialog with the reason still filled. It now closes (`run(..., {close:true})`) and the toast shows. The note under the stay header and the stop dialog counted only POSTED nights ("Nights covered: 0 · value not charged: ₹0" until the night audit). New `csCoveredNights(b)` (`domain/streams/comp-stay.ts`): the posted free nights when there are any, otherwise every night of the stay the record in force covers (`csNightOn`) at the agreed rate; the note adds "posted by the night audit" when none is posted yet. Desktop and phone share the component. Test `[SF3-COMPSTAY] [screens F1] a fresh approval on a stay whose nights are not posted yet shows the covered nights and the memo value…` (3 nights at Rs 3,000.00 → "Nights covered: 3 · value not charged: ₹9,000"; nothing covered after a stop). The dialog-close fix has no unit test (the test set-up has no renderer); it was checked in the browser (below). Mutation: `csCoveredNights` returning the posted figure only fails the new test.

**S3 / S4 (F4) fixed for C1's own buttons.** "Make complimentary" / "Stop complimentary stay" now use `btn small-btn` (as "Record payment"). **Not changed, reported:** "Split bill" is the older `SfFolioBar` / `SfSwitcher` code (`features/folio`'s split-folio bar, not `CompStay.tsx`) and is still a bare `text-btn`; restyling it touches the F8 split-folio component, so it is left for the orchestrator.

**F11 (Owner digest on the phone): not from C1.** The 550 px table is the "Digest figures" table in `features/digest/OwnerDigest.tsx`; C1's memo line is a list row in the Measurement block (`overview/DigestMeasurement.tsx`), not in that table, and `git diff 8e3e957b HEAD` shows no C1 change to either file. Left as is.

**Browser walk** (built page from this branch, `serve.mjs` on a spare port, the app's built-in browser; demo data, fictional): 1) Owner, desktop: Make complimentary on a Confirmed stay → dialog closes, toast "Complimentary stay approved", folio note "Nights covered: 2 · value not charged: ₹6,000 · posted by the night audit"; Stop complimentary click-through: the stop dialog shows the covered nights, submit closes with "Complimentary stay stopped", the note goes away. 2) In-house stay marked: same note (₹4,000). 3) Phone width 360: same flow, dialog closes, note shows the covered nights. 4) Housekeeper (Ravi): no folio, reservations or cashier page in the search palette; Guests & Services shows only guest requests, no money, no complimentary action. Screenshots `05 Delivery Evidence/SF3/screens/c1r3-*.jpg` (8 files).

**Not seen:** the Owner digest memo line "Complimentary nights posted: N · memo value ₹X" in a browser. It needs a CLOSED business day with free nights posted on it; the demo day cannot close without clearing arrivals, an expense, two POS checks and the cash count, so I only posted tonight's nights (8 of 8) and did not close the day. The line is covered by the `[S6]` test on both twins. A real-device or APK check was not done. Stop-complimentary on a stay with posted free nights (the reversal and re-post of tonight) was not clicked.

**Counts** (through `Invoke-Serialized.ps1`): `npx tsc --noEmit` exit 0; `npm run build` exit 0; `npm test` **3737/3737** (3736 + the new test), 0 failed; `stream-sf3-compstay` 24/24 alone. No server project run (no server change).
