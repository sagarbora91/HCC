# TN2 — older open notes that need no owner ruling — DONE

Lane `tn2` / Sonnet / branch `claude/tn2` (cut from `claude/sf3` `31fe57a2`, merged with `origin/claude/tn1` after its `tn1-DONE.md`). 20 Dec 2026. No SCHEMA bump, no migration, no new npm package, no change to `CLAUDE.md`, `HANDOFF.md`, the decision register or `inventory.md`.

## 1. One row per item

| Item | State before | What changed | Files | Tests added | Result |
|---|---|---|---|---|---|
| **1** estimate under-count (note 4) | `grpBookingExposure` (prototype) and the plan query of `SqlCompanyCreditStore` (server, `s.folio_id IS NOT NULL`) skipped single-folio company stays: no plan line in the credit estimate | Single-folio stay counts every unposted night's plan: separate plan = own line at the food slab; bundled plan rides with the night, both at the slab of (rate + add-on) — the rule SF2B uses for split company folios. Group-ledger member estimate unchanged (`withPlan=false`) | `domain/streams/groups.ts`, `SqlCompanyCreditStore.cs` | prototype `[TN2-EST]` x3: stay 2 nights Rs 3,000, 1 guest: no plan 630000; MAP (Rs 750 separate, food 5 %) 2 x (3,150 + 750 + 37.50) = **787500**; CP (Rs 300 bundled, 5 %) 2 x (3,150 + 300 + 15) = **693000**; posted night + plan not double counted. Server `TN2_ESTIMATE_*` x2 (golden 3 x 3,360 = 10,080 bundled; 9,450 + 630 separate, 2 guests 1,260) | **fixed**. Red checks run: prototype 3 of 3 fail on old source; server both fail (Expected 1,008,000, Actual 945,000) |
| **2a** company-credit counter-bill test | already closed | — | — | `stream-cu-f8e-open.mjs`, `CuF8eOpenCounterCompanyCreditTests.cs` (commit `b11e59e3`, CU wave) | **closed already** |
| **2b** sales-by-item cashier filter | already closed, both sides | — | `p2-c/sales-by-item.ts`, `P2CReports.cs` (`b11e59e3`) | test "sales by item: cashier filter" in `stream-cu-f8e-open.mjs`, `F8ESqlGapTests` | **closed already** |
| **2c** P2-B statement opening balance | already closed: server reads the approved opening entry (`CompanyCreditReport.OpeningOf`, `b11e59e3`) | — | — | `CuF8eOpenCompanyOpeningTests.cs`, prototype test in `stream-cu-f8e-open.mjs` | **closed already** (the CLAUDE.md "Open" sentence is stale; I did not edit it) |
| **3** flash "Comps (pending DEC-266)" | prototype label still "pending"; comps also counted the untyped `complimentary` marker | label `Comps` (server already used it); basis text says what a comp is (both sides); a stay counts only once a posted Rs 0 night with its memo exists, the untyped marker no longer counts; golden JSON updated | `meas-daily/flash.ts`, `MeasDailyReportsA.cs`, `rpt.guests.manager-flash.json` | `[TN2-EST]` flash test: exact label, 0 before the night posts, 0 for the marker alone, 1 after the night | **fixed** (red check: fails on old source) |
| **4** React harness + component tests (note 12) | static-markup harness only | `tests/react-harness-dom.ts` (fake DOM) + `react-harness-entry.tsx` (react-dom/client, `act`, change select / type / click / submit by calling the handler React stored on the node, a `Host` provider wired to the real command engine). Merged `origin/claude/tn1` first | those two files + `stream-tn2-components.mjs` | `[TN2-UI]` x5: phone card (select change, credit hint, Save sends one `SF_FOLIO_OPEN`; cap Rs 2,500 -> 250000, bad cap shows refusal and disables Save; Cancel; no billing permission = no card); desktop Open folio (company + cap submit, bad cap sends nothing, guest payer name) | **built, passing** |

## 2. Counts actually run (through `Invoke-Serialized.ps1`, label `tn2`, head after item 4)

- `npx tsc --noEmit` exit 0; `npm run build` exit 0.
- `npm test`: **3764/3764** in 4 processes (3755 after the tn1 merge + 4 `[TN2-EST]` + 5 `[TN2-UI]`).
- `dotnet build Hcc.slnx -warnaserror`: 0 warnings, 0 errors.
- `Hcc.Billing.Tests` 181/181; `Hcc.Groups.Tests` 59/59; `Hcc.Reporting.Tests` 267/267; `Hcc.Meas.Tests` 229/229; `Hcc.Closing.Tests` 120/120; `Hcc.Integration.Tests` (whole project) 132/132 (includes the 12 of `Sf2bEstimateTests`: 10 old, 2 new).

## 3. Not run / limits

- The component harness is not a browser: no layout, CSS, native events or focus. It proves state and the command sent. No screen was viewed in a browser or on a phone.
- The prototype Comps count and the server count differ in mechanism (prototype: posted Rs 0 room line with memo; server: any live charge memo that date), same on the cases tested.
- I did not run the emulator or the Android build.

## 4. Process note

One of my first runs of the new component suite hung (node kept alive by open MessagePorts from the React scheduler) and held the shared lock about 51 minutes before I killed my own node process. Fixed: the harness replaces `MessageChannel` with a timer stand-in while installed and removes its fake `document` / `window` after its last test; a later full `npm test` ended normally.

## 5. Left / questions

- Nothing left of items 1-4. Stale text: CLAUDE.md F8 paragraph "Open" still lists 2a-2c (closed by `b11e59e3`) — for the orchestrator to correct.
- `inventory.md` note 4 and the note-12 sentence about the component harness can be marked closed by the orchestrator.
- Owner / CA: none from this lane.
