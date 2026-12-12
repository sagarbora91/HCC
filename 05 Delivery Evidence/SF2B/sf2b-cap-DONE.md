# SF2B lane `cap` — DONE (SFQ-2: a company pays up to a fixed amount per night)

Branch `claude/sf2b-cap` (worktree `E:\Projects\HCC\worktrees\sf2b-cap`), cut from `claude/sf2b` 8ff5a54c. Builder: Sonnet. Contract: `02 Planning/agents/SF2B-CONTRACT.md` §4.5.

## What changed (files)

**Prototype** (`03 Prototype`)
- `src/domain/streams/folio-cap.ts` (new): pure helpers `sfNightCapFolio`, `sfCapOn`, `sfCapShare`, `sfNightLines` (builds the single line or the cap line + rest line, asserts pair tax = whole-night tax, else `SF_CAP_TAX_MISMATCH`), `sfIsRest`, `sfIsPairLine`, `sfPairPartner`, `sfCapAmountOk`, the refusal texts. Exported through `services/mock/index.ts`.
- `domain/types.ts`: `Line.nightRestOf?`. `domain/streams/folio-split.ts`: `SFFolio.capPerNight?`, five new `SF_REASONS`, `sfNewLineFolio` bundled add-on follows the cap line (never the rest line).
- `services/mock/commands.ts` `addNight`: posts the pair; `domain/streams/catalogue.ts` `catPlanNight`: the composite slab of a bundled plan goes on BOTH lines (cap line found by id, not "last line pushed").
- `services/mock/handlers/folio-split.ts`: `capPerNight` on `SF_FOLIO_OPEN` / `SF_ROUTE_SET` (number = set, `null` = clear), refusals, audit line `NIGHT CAP` with old and new value, `SF_MOVE_CAP_PAIR` in the move check (request and approval).
- `services/mock/handlers/stay-rate.ts` + `domain/streams/stay-rate.ts` (`strPlan`): a rate re-post plans a capped night once, reverses both lines (each on its own folio) and re-posts cut by the cap in force on the cap line's folio.
- `services/mock/handlers/folio.ts` (correction approval): reverses BOTH lines of a pair. `handlers/bill-correction.ts`: `SF_CAP_BILL_CORRECTION` for a room-rate change on a capped night.
- `domain/streams/groups.ts` `sfFolioExposure`: an unposted night counts min(rate, cap) + tax at the full-night slab on the capped company folio.
- Night readers (count skips the rest line, sums keep it): `reports/meas-daily/flash.ts`, `reports/p2-a/common.ts` `isLiveNight` (company business, room-wise revenue), `analytics/legacy-input.ts`, `reports/study-pack/management-pack.ts`, `streams/catalogue.ts` `catPlanReport`, `features/guests/InHouse.tsx`.
- `clients/sync/money-split.ts`: `capPerNight` → `nightCapPaise` / `clearNightCap` on `OpenFolio` / `SetFolioRouting`.
- Tests: `tests/stream-sf2b-cap.mjs` (16 tests).

**Server** (`08 Production`)
- Migration `database/migrations/4964_night_cap.sql` (+ lock entry): `bill.folio.night_cap_paise` (check: whole rupees, ≥ Rs 1), `bill.charge.night_rest_of_charge_id` (self FK + filtered index), append-only trigger rebuilt with the new column in both lists. Idempotent.
- Domain: `FolioRef.NightCapPaise`, `PostedLine.NightRestOfChargeId`, `SplitFolioRules` (`EnsureCap`, `EnsureRoomKeepsCap`, `CutNight`, texts, `MovableLine.CapPair` → `SF_MOVE_CAP_PAIR`).
- Contracts: `OpenFolioRequest.NightCapPaise`, `SetFolioRoutingRequest.NightCapPaise` + `ClearNightCap`.
- Application: `SplitFolioService` (open / route with the cap, audit `FOLIO_NIGHT_CAP`), `ISplitFolioStore.NightCapAsync` / `SetNightCapAsync`, `BillingService.PostRoomNightAsync` + `PostCappedNightAsync` (both lines, GST snapshot and `ChargePosted` event for each, one transaction), correction approval reverses both lines (`IBillingStore.FindNightPartnerAsync`), `StayRateCommands.ApplyAsync` (re-post of a pair), `BillCorrectionService.PlanAsync` (`SF_CAP_BILL_CORRECTION`), `SplitFolioService` move plan (`CapPair`).
- Infrastructure: `SqlBillingStore` (insert / read the new column; `FindRoomNightAsync` returns the cap line only), `SqlSplitFolioStore`, `SqlCatalogueStore.PlanNightCandidatesAsync` (one candidate per night: the cap line's folio, room amount = cap + live rest), `SqlCompanyCreditStore.FactsSql` (agreed nights = min(rate, cap)).
- Night readers: `MeasDailyReportsA` (charged-night count), `SqlAnalyticsInputSource` (charged nights), `SqlStudyPackFacts` (one night = cap + rest), `RoomWiseRevenueReport` + `CompanyBusinessReport` (night flag), `SqlCustomerStore` (average rate per night), `SqlGstMasterStore.MaxUnitTariffSql` (unit tariff = sum of the pair).
- Tests: `tests/Hcc.Billing.Tests/Sql/SplitFolioCapSqlTests.cs` (7 tests).

**Docs**: `02 Planning/agents/SF-CONTRACT.md` §3 (room night row), §4 (reasons), §7.2 (exposure), §8 R5 rewritten (owner 2 Dec 2026, SFQ-2).

## The rule now in force
A live company folio that holds `room` may carry a per-night cap (whole rupees, net of GST; Owner / anyone who may open a folio, no approval; audited with old and new value). A night whose rate R is above the cap C posts as two `room` lines in one transaction: the cap line (C) on the company folio, the rest line (R − C) on folio A, both at the GST slab of the full night; tax per line half away from zero and the pair's tax equals the whole night's tax or nothing posts. R ≤ C or no cap: today's single line, so an uncapped stay is unchanged. A cap change never re-cuts posted nights; a rate change re-posts the night cut by the cap in force. A correction of either line reverses both; a pair cannot be moved; a room-rate bill correction on a pair is refused (use a credit note). A rest line adds money but is not a night: every reader counts the night once and sums both lines. An unposted night is company exposure of min(R, C) + tax at the full-night slab.

## Tests run
- Prototype: `npx tsc --noEmit` clean. `HCC_TEST_ONLY=sf2b-cap npm test`: 73/73 (the 16 cap tests + the shared base tests). Full `npm test`: 3556/3556 in 4 processes (incl. the FIT guard).
- Server: `dotnet build Hcc.slnx`: 0 warnings, 0 errors. `Hcc.Billing.Tests` 127/127 (120 + 7 new). `Hcc.Invoices.Tests` 63/63, `Hcc.Stays.Tests` 110/110, `Hcc.Catalogue.Tests` 15/15, `Hcc.Reporting.Tests` 262/262, `Hcc.Meas.Tests` 189/189, `Hcc.Groups.Tests` 51/51, `Hcc.Architecture.Tests` 3/3; `Hcc.Counter.Tests` `StayRateCapTests` 1/1 (rate re-post up and down through the real `StayRateCommands`); Billing cap tests re-run 7/7 after the refusal change.

## NOT verified / NOT built (honest list)
- Server SQL tests do NOT exist for: a bundled CP plan on a capped night, the bill-correction refusal, exposure (`FactsSql` / `GroupEstimate`), room move / extend / shorten with a pair, and the changed night readers (`MeasDailyReportsA`, `SqlAnalyticsInputSource`, `SqlStudyPackFacts`, room-wise / company reports, customer average, `MaxUnitTariffSql`). Those server edits compile and the unchanged suites pass, but the new behaviour is covered only on the prototype side. The auditor should read them line by line.
- Prototype: the same rules are tested for a stay-rate change, a void, a move, exposure and the night counters (`catPlanReport`), not for every reader of point 8 (flash, legacy-input, management pack, isLiveNight users were edited by reading, only `catPlanReport` is asserted).
- No screen sets the cap yet (command and sync mapping only; the Split bill form and the phone routing editor do not show a cap field). The server folio summary (`FolioSummaryDto`) and the prototype sync loader do not carry `NightCapPaise` / `nightRestOf` back to the prototype, so a prototype connected to a server does not see the cap or the rest link.
- `DailyPackCalculator` GST rows count lines (two lines for a capped night): left as is, it is a count of taxed supply lines, not a night counter. `SqlAccountingStore` revenue sums, `RoomsOccupancyReport` revenue by date, `AssetLifeReport` revenue: sums only, pair included, correct.
- Routing `room` to folio A while a capped company folio holds it now gives `SF_CAP_NEEDS_ROOM` on both sides (contract code; the server checks the cap rule before route exclusivity).
- Not run: the gate, the phone / FIT checks (no phone-layout file was knowingly changed besides the one line of text in `features/guests/InHouse.tsx`; FIT allow-list: see final counts), accounting trial-balance proof of a capped stay (the two vouchers per night follow the `ChargePosted` events, asserted only as event rows).

## Defaults used (owner confirms)
The rest always goes to folio A; the cap is whole rupees and net of GST; a cap is allowed on a company folio only (not Udhaar); no approval to set it; the bundled add-on (CP) follows the cap line's folio and is outside the cap (the company pays C + the add-on); a cap change is not retroactive; a rate re-post is cut by the cap in force when it runs.

## For the CA
One room night on two tax invoices, both at the GST slab of the full tariff, also when a part alone would fall under Rs 7,500.

## Open questions
None blocking. Whether the cap field should appear on the Split bill form / phone routing editor (not built).

## Shared files touched
`08 Production/database/migrations.lock.json` (4964), `03 Prototype/src/services/mock/index.ts` (one export line), `03 Prototype/src/domain/types.ts` (one optional field). No `v22-fixes.css`, `navmap.ts`, `Hcc.slnx` or goldens touched. SCHEMA, BASE, FY26 and the APK version unchanged (SCHEMA bump not needed: `Booking.folios[].capPerNight` and `Line.nightRestOf` are optional).

## SF-CONTRACT paragraphs corrected
§3 room-night row, §4 error list, §7.2 exposure, §8 R5.
