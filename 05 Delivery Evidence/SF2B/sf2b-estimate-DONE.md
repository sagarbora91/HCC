# SF2B lane `estimate` — DONE (Sonnet, 5 Dec 2026)

Branch `claude/sf2b`, base f5b5b044. Closes meals20 audit finding 3 / HANDOFF Session 21 "OPEN": the server's company-folio estimate now counts the meal-plan lines of unposted nights, so the posting guard is as strict as the prototype's `sfFolioExposure`. No migration. Not pushed.

## What changed
| File | Change |
|---|---|
| `Hcc.Infrastructure.SqlServer/Groups/SqlCompanyCreditStore.cs` | New result set (between the nights and the group ids) in `FactsSql`: one row per unposted night of a split stay's company folio whose plan line belongs to THIS folio. `ReadFactsAsync` fills `CompanyStayRow.PlanNights`. |
| `Hcc.Application/Groups/CompanyCredit.cs` | `CompanyStayRow` gains `PlanNights` (new record `CompanyPlanNight`); `CompanyCredit` gains an optional last ctor parameter `IGstRateResolver? gst`; new `WithPlanAsync` prices the rows; `ComputeAsync` passes the result on. |
| `Hcc.Domain/Groups/GroupRules.cs` | `GroupEstimate.Exposure` gains optional `planLines` (night, net, tax), added only for a stay that has not departed. |
| `tests/Hcc.Integration.Tests/Sf2bEstimateTests.cs` | 7 new SQL/HTTP tests. |

The estimate feeds `CompanyFolioCreditAsync` (`SqlSplitFolioStore`), hence `CompanyFolioPostingGuard` (Billing, Catalogue, POS port, StayRate, SplitFolio) and each company's exposure on other stays (`/groups/companies`, open / route checks). All use the one `ExposureAsync`, so one change covers them.

## The rule as built
Split stay, status not Departed, per company folio F (the folio of this company, `payer_company_id = @c`), for every `inv.reservation_night` date d with no live room line on ANY folio and no `bill.meal_plan_night` row for (reservation, d):
- plan `separate` and F holds `extras` (highest-seq `bill.folio_route`): add add-on(d) × max(1, adults + children) + tax at `GstCategory.Food` of d (`GstMath.LineTax`, half away from zero), one line per night.
- plan `bundled` and F holds `room`: add the same amount with tax at `RoomNightAsync(night rate + add-on)`, and the night's own tax takes that same slab (replaces the agreed night's Bps).
- add-on(d) = the dated `bill.meal_plan_price` (latest `effective_from <= d`), as `PostMealPlanNights` reads it; a zero price adds nothing.
- Plan set after a night was posted: a posted night is not unposted, so it is never counted; unposted nights always get the current plan (same as the prototype and as what the night run will post). The `posted_utc >= updated_utc` test only matters for already posted nights.
Single-folio stays and stays with no company folio are unchanged (the plan rows are produced only when a company folio exists).

## Choices and assumptions
1. Dates come from `inv.reservation_night` (what the existing estimate uses), not arrival..departure computed; the two agree.
2. A night whose plan line was posted and whose room line was later reversed is NOT counted again (the `meal_plan_night` row is keyed per reservation + date since 4962, so no second plan line will ever be posted). The prototype has no such case (plan line id `plan:<booking>:<date>`).
3. Route "held" = an explicit highest-seq `folio_route` row, as the existing `room_routed` test does; no row = not held.
4. A bundled night's basis for the slab is the agreed night rate in `inv.reservation_night` plus add-on × heads, the same as `PostMealPlanNights` (`RoomAmountPaise + amount`).
5. `CompanyCredit` without a GST resolver (the three test constructions that pass none) adds no plan lines. DI resolves the optional parameter, so production always has it.

## Prototype twin
Checked on this head: `sfFolioExposure` already takes the bundled add-on and the night at `catPlanNightLine(...).taxBps` (composite slab), and `stream-sf2b-meals20.mjs` FIX1 estimate test (7,700 → 18 %) already covers it. The audit's `gstForRoomNight(b.rate)` under-estimate was fixed in fix round 1. **No prototype change, no new prototype test, `npm test` not run.**

## Tests (Sf2bEstimateTests; stay 24-27 Oct, 3 × 3,000 + 5 % = 9,450; "company estimate" = `CompanyCreditView.OpenStaysPaise`)
| Test | Numbers |
|---|---|
| separate plan, company = room, guest = extras | company 945,000 (unchanged by the plan) |
| separate plan, company holds room + extras | 1 guest: 945,000 + 3 × (20,000 + 1,000) = 1,008,000; 2 guests: 3 × (40,000 + 2,000) → 1,071,000 |
| bundled CP, company = room | 3 × (315,000 + 21,000) = 1,008,000 |
| bundled, rate 7,400 + add-on 300 = 7,700 > 7,500 | 3 × (740,000 + 133,200 + 30,000 + 5,400) = 2,725,800; with add-on 100 (7,500, inclusive) 5 %: 3 × 787,500 |
| two companies (X room, Y extras, separate plan) | X 945,000, Y 3 × 21,000 = 63,000 |
| nights + plan posted one by one | estimate stays 1,008,000 after each night and plan line; fully posted folio B total = 1,008,000 = estimate; 3 service lines |
| posting guard | limit 10,100.00: laundry 100 + 18 % on folio B refused (CREDIT_LIMIT; before this change 9,450 + 118 would pass); same laundry on A passes |

## Counts run (all through `tools/Invoke-Serialized.ps1`)
- `dotnet build Hcc.slnx -warnaserror`: 0 warnings, 0 errors.
- New tests: 7/7.
- Hcc.Billing.Tests 119/119; Hcc.Groups.Tests 51/51; Hcc.Reporting.Tests 261/261; Hcc.Integration.Tests filter `F8|Sf` 72/72 (the earlier 65 + the 7 new).

## Not verified
Full server suite and the gate (not asked); prototype tests (untouched); a Departed-stay or group-member case (unchanged code paths); a plan whose price master has a gap before the first `effective_from` (no price = no line, as the night run).

## Auditor: look hard at
- The SQL block `SF2B-ESTIMATE` in `FactsSql` (route subquery by treatment, the two NOT EXISTS clauses, the `CROSS APPLY` price).
- `WithPlanAsync`: the bundled night's Bps replacement and that plan tax is per line.
- Choice 2 (reversed night + posted plan line) and the unchanged leniency for a stay with a reversed-then-reposted night.
- Per-night GST resolver calls (3 nights ≈ 3 reads per stay and company check); fine for a stay, watch a long-stay company with many stays.
