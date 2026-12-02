# SF2A lane meassmall - DONE

Branch `claude/sf2a-meassmall` (base a5f35b70). Owner answers of 2 Dec 2026, MEAS answers 15, 19, 20. No migration used (4945-4946 untouched), no SCHEMA / APK bump.

## What changed
1. **FF&E reserve 5 %** (answer 20): default only. Prototype `03 Prototype/src/domain/streams/measure.ts` (setting default + help), `src/domain/reports/meas-hk/asset-life.ts` (`FFE_DEFAULT_PCT`); server `08 Production/src/Hcc.Application/Configuration/MeasurementCatalogue.cs` (`ffe.reservePct` default 5), `src/Hcc.Reporting/Reports/MeasHk/MeasHkRules.cs` (`DefaultFfePct`), comment in `AssetLifeReport.cs`. A stored Owner value is read first on both sides and untouched.
2. **Default meters = electricity main + DG hours** (answer 19): `03 Prototype/src/domain/streams/maintenance.ts` (`MEAS_HK_DEFAULT_METERS` now 2 entries; kinds water / lpg / diesel stay in `MEAS_METER_KINDS`, Manager adds them with MEAS_METER_SAVE), `src/fixtures/ext/meas-hk.ts` (demo readings only for meters in the set), `src/features/maintenance/MetersModal.tsx` (intro text). "Reading due" (`measMetersDue`) and the utilities report only look at meters in the set, so water / LPG are never flagged missing. **Server:** no default meter list exists (meas.meter rows are created by MeterSave, migration 4815 seeds none), so nothing to change there; the report reads only the meters present. F-1 month divisor untouched.
3. **On-the-books / pickup / pace incl. GST** (answer 15): `rpt.revenue.pickup-pace` on both sides (`03 Prototype/src/domain/reports/meas-revenue/pickup-pace.ts`, `08 Production/src/Hcc.Reporting/Reports/MeasRevenue/PickupPaceReport.cs`). Per room-night: rate + tax, tax = room slab of that unit on that night from the dated GST master (`gstForRoomNight` / `GstMaster.RoomNight`), half away from zero (`gstLineTax` / `GstMath.LineTax`). Columns now "Revenue on books (incl. GST)" and "Last year revenue (incl. GST)" (keys unchanged); basis text says ADR / RevPAR stay before GST. Both years use the same per-night basis. Server takes an optional `GstRateResolver` ctor argument (falls back to `new GstRateResolver(new SqlGstMasterStore(...))`, so every existing construction still compiles).
4. Docs: `02 Planning/agents/MEAS-CONTRACT.md` M-4 / M-5 rows, `02 Planning/HCC_Report_Catalogue_v1.md` pickup-pace columns and revenue basis (owner 2 Dec 2026).

## Tests changed to the new rule (answer in brackets)
- `tests/stream-meas-rpt-hk.mjs` FF&E boundary now 5 % (50,000 / 50,001), plus stored 3 % kept, stored 4 % honoured [20]; utilities LPG test adds the LPG / water meters explicitly [19].
- `tests/stream-meas2-e-asset-life.mjs`: reserve 15,000, no longer red (capex 12,000) [20].
- `tests/stream-meas-hk.mjs`: default meter set, meters-due lists, MEAS_METER_SAVE count, monotonic test uses DG [19].
- `tests/stream-meas-rpt-revenue.mjs`: revenue 210,000 per Rs 2,000 night; two new tests (5 % night incl. half-paisa 333,330 -> 349,997; Rs 7,500.00 at 5 %; Rs 7,500.75 -> 885,089 at 18 %; Rs 8,000 -> 944,000; both years same basis; 12 % before 22 Sep 2025) [15].
- Golden `tests/rpt-golden/goldens/rpt.revenue.pickup-pace.json` regenerated (7,050,000 -> 7,402,500, only change; accept.mjs rewrote 124 files, only this one differed).
- Server: `AssetLifeSqlTests.cs` (15,000, not red), `MeasReportSqlTests.cs` (asset-life 82,500, not red; pickup 4,557,000 and 1,260,000), new `MeasRevenueTests.SF2A_pickup_pace_revenue_is_incl_GST_per_night_from_the_dated_master`.

## Tests run (all through the lock, label sf2a-meassmall)
- `npx tsc --noEmit`: clean.
- Prototype `npm test` filtered (meas-hk, meas-rpt-hk, meas-rpt-revenue, meas2-e, meas-settings, meas-forecast, meas-digest): **167 / 167 pass**.
- Prototype `stream-rpt-engine` (goldens): **71 / 71 pass**. `[FIT] no phone-layout file changed since the wave base`: PASS (no allow-list line needed).
- `dotnet test tests/Hcc.Reporting.Tests`: **258 / 258**. `dotnet test tests/Hcc.Meas.Tests`: **188 / 188**.

## NOT verified
- Full `npm test` and the full server suite were not run (rule 6). A combined run with `stream-features|catalogue|stream-rpt` was stopped after it appeared hung; stream-rpt-engine was then run alone and passed.
- The `GstRateResolver` DI path of the pickup report in the running API (SQL smoke uses the fallback resolver).
- Phone / device rendering of the Meters modal text.

## Defaults used
- A stored OTB snapshot still supplies the last-year / 7-day **room counts**; its stored revenue is net and per-night rates are not recoverable, so revenue is always derived from the bookings (same basis both years). No snapshot-gross column / migration added.
- Existing server `meas.meter` rows are not touched (no migration); only fresh prototype state gets the 2-meter default.
- Two old tests asserted "red" with capex above a 3 % reserve; at 5 % those fixtures are no longer red, so expectations were changed to not red (red boundary pinned in stream-meas-rpt-hk).

## Open questions
- Should existing hotels' stored water / LPG meters be switched off? Left as is.
- Digest / other places quoting the old revenue label: none found.

## Shared files touched
None of the marked-block shared files (no slnx, migrations lock, navmap, v22-fixes.css, FIT allow-list).
