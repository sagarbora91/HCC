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
