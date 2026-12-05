# SF2B `estimate` - AUDIT (Opus, audit only)

Commit c7cef191 on `claude/sf2b` (parent f5b5b044). I read it through git only (`git show c7cef191`, `git show c7cef191:<path>`), never from the working tree: the builder's uncommitted fix round there was not looked at.

The commit was judged against:
- the rule in finding 3 of `sf2b-meals20-AUDIT.md`;
- the prototype's `sfFolioExposure` (`groups.ts` l. 157-170 at c7cef191), taken as the reference answer;
- what the server will actually post later: `PostMealPlanNightsAsync` (`CatalogueCommands.cs` l. 388-420), `PlanNightCandidatesAsync` (`SqlCatalogueStore.cs`) and `SqlRoomNightBundle.BundledAddOnAsync`;
- the night step of the day close, `ClosingService.NightsStepAsync`;
- the builder's report, `sf2b-estimate-DONE.md`.

**What I ran:** nothing heavy, and no dotnet. Every server claim below is by reading. The test figures were checked by hand.

## Verdict: **PASS WITH NOTES**

Within the rule of finding 3, the estimate now counts exactly the plan lines that the night run will post later, at the same price, heads, GST rate and per-line rounding, on the same company folio, and only once. Every production caller goes through the changed path. No production construction lacks the GST resolver.

One narrow window remains in which the server is more lenient than the prototype (finding 1). The rest are notes.

## Findings

| # | Where | What is wrong | What right looks like | Severity |
|---|---|---|---|---|
| 1 | `SqlCompanyCreditStore.cs` `FactsSql`, `SF2B-ESTIMATE` block (c7cef191 l. 93-108): the first `NOT EXISTS` (a live room line on any folio) | The block drops a night's plan line as soon as the **room night** is posted, but the server posts the plan line later and separately: `PostMealPlanNights` runs after the nights in the day close, and only for the business date. **The window:** a night posted by hand during the day (`PostRoomNight`; the close's night step says nights may be "posted earlier by hand") has no plan line until the close's plan step. A close attempt interrupted between the night step and the plan step leaves the same gap. **Effect:** during the window that night's plan line is in neither the posted lines nor the estimate. A posting onto the company folio can then pass the server's guard while the prototype refuses it, because the prototype posts the plan line inside `addNight` together with the night, so it has no window. Test 6 checks the estimate only after both posts, so it does not see this | For a night that **is** posted but has no `bill.meal_plan_night` row and will still get one (stay `InHouse`, night `posted_utc >= rm.updated_utc`, date = the business date), add its plan line on the folio it will land on. A separate plan goes to the folio of the current `extras` route. A bundled plan goes to the folio of the live room line, as `x.FolioId` is in the poster, with the add-on at the composite slab; the night's own tax is already posted and must not be re-slabbed. Test: `PostRoomNight` for 24 Oct, read the estimate **before** `PostMealPlanNights` → still 1,008,000 | Low |
| 2 | Both sides, a company stay with **no** split (single folio billed to the company): prototype `grpBookingExposure` (`groups.ts` l. 148-152); server: plan rows only `WHERE s.folio_id IS NOT NULL` | For a single-folio company stay with a meal plan, neither side counts the plan lines of unposted nights. Neither side counts a bundled night's composite slab either: the server uses the agreed snapshot bps, the prototype `gstForRoomNight(b.rate)`. So on both sides the estimate is below what will be posted, for both separate and bundled plans. The two sides agree, so this is not a parity defect. It predates this commit and is outside finding 3, which covered split stays only | Follow-up: the same plan rule for the whole stay when `folio_id IS NULL`, on both sides (prototype `grpBookingExposure` with `catPlanNightLine`). Tests on both sides | Low (pre-existing, both sides) |
| 3 | Tests (`Sf2bEstimateTests.cs`) and test harnesses | Not covered: the window of finding 1; a moved night (the night is live on C, so it and its plan are excluded; the logic is right by reading); a price gap before the first `effective_from`; a Departed stay; a bundled plan with two company folios. Test 3 (3,000 + 200) cannot show the slab replacement (5 % either way); test 4 does. `GroupWorld` and the report tests build `CompanyCredit` without a resolver, so those suites never see plan lines (choice 5) | Add the finding-1 test, and the moved-night and price-gap cases if cheap | Low |
| 4 | Both sides, a night **reversed** by a correction and not re-posted | The server treats the night as unposted again: the existing F8 nights query counts it. It does not count the night's plan line when that line was posted (choice 2, `meal_plan_night` exists). The prototype treats any room line on the date, reversed or not, as posted, so it counts neither. The night half predates this commit. The plan half follows the poster correctly: no second plan line will ever be posted | Note only. If the night half is ever aligned, use one "live night" test on both sides | Info |
| 5 | `CompanyCredit.WithPlanAsync` | One resolver read (room slab or food rate) per unposted plan night per stay. The estimate is computed twice per guarded posting (before and after) per company folio, and over all of the company's open stays | Note only. Cache the rate per (date, category / slab) inside one `ComputeAsync` if a large company ever slows the desk | Info |
| 6 | My earlier audit (`sf2b-stage2-fixes-AUDIT.md`), finding 5 | `PostMealPlanNights` posts only for the **business date** (`date != business` is refused). So the "plan line for a moved night" case needs the night to be posted, the plan set, and the night moved all on the same business day before the close. It is narrower than written there | Note for the fix round | Info |

## Answers to the points asked

**The `SF2B-ESTIMATE` SQL block**
- **Route subquery by treatment.** The latest `bill.folio_route` row of category `room` (bundled) or `extras` (separate) must equal this company's folio. This is the same "max seq per category" that `SqlSplitFolioStore` (l. 53-54) uses to build the routing snapshot the poster routes by, and the same pattern as the existing `room_routed`. No route row means the line goes to the primary, folio A, which is never a company folio, so not counted (choice 3). Right.
- **First `NOT EXISTS`** (a live room line on any folio): identical to the existing unposted-nights test, so a moved night (live on C) and a re-posted night are excluded. Right for unposted nights; see finding 1 for posted nights without a plan line yet.
- **Second `NOT EXISTS`** (`meal_plan_night` by reservation + date, after 4962): the poster's own idempotency key, so a plan line already posted is never counted again. Right.
- **Price `CROSS APPLY`:** the latest `effective_from <= night`, exactly as the poster and `SqlRoomNightBundle`. A gap has no row, so nothing is counted, and the poster posts nothing (`AddOnPaise ?? 0`, skipped when 0). A zero price is excluded by `pp.amount_paise > 0`. Right.
- **Two company folios:** `@s` holds this company's own folio only (twoco), so a separate plan counts only on the extras holder and a bundled plan only on the room holder, never on both. Right; tested for separate.
- **Plan changed mid-stay:** the current `reservation_meal_plan` prices every unposted night. The poster uses the current plan for nights posted after `updated_utc`. Nights posted before have no plan line ever and are excluded as posted. Right, and the same as the prototype.
- **Departed:** excluded in SQL, and again in `Exposure` (the block inside `status != "Departed"`).

**`WithPlanAsync` and `GroupEstimate.Exposure`**
- **Amount and tax.** amount = add-on × heads, `checked`. Heads = max(1, adults + children), the same CASE as the poster and `SqlRoomNightBundle`; prototype `catPlanGuests`. Tax uses `GstMath.LineTax(amount, bps)` per line, half away from zero. **Separate plan:** `ChargeAsync(Food)` of the night, as the poster (specified premises included). **Bundled plan:** `RoomNightAsync(night rate + amount)`, the poster's `RoomAmountPaise + amount`.
- **Bundled night's own slab.** The night's own bps is replaced by that slab, as `SqlRoomNightBundle` posts the night itself. It is replaced only where the night is in `agreed`, and that happens under the same condition (room routed here, night unposted) as the bundled plan row. So no night is re-slabbed that this folio does not hold.
- **Rs 7,500 boundary.** `RoomNightAsync` is the posting resolver itself, so it is identical by construction. Test 4 shows 7,700 → 18 % and 7,500 → 5 % (inclusive, as CLAUDE.md says).
- **No double count.** A posted night drops out of both lists, and a posted plan line drops out through `meal_plan_night`.
- **Departed:** adds nothing.
- **Prototype twin** (`sfFolioExposure` after eaee8d48): the same rules, the same rounding, the same folios.

**Choice 5 (no GST resolver means no plan lines).** The only production construction is `services.AddSingleton<CompanyCredit>()` (`GroupsEndpoints.cs` l. 25). `IGstRateResolver` is registered by `AddTaxModule()` (`HccComposition.cs` l. 33, `BillingEndpoints.cs` l. 18). Microsoft DI fills an optional constructor parameter when the service is registered. The constructions without a resolver are test-only: `GroupWorld`, two Groups SQL tests, and `CuF8eOpenCompanyCreditSqlTests`. **No production path lacks the resolver.** The integration tests run the real composition (`HccServer`).

**Every caller goes through the changed path.** `ICompanyCreditGuard` is the DI `CompanyCredit` (`GroupsEndpoints.cs` l. 26). It is used by:
- `SqlSplitFolioStore` (`CompanyFolioCreditAsync` → `CompanyFolioPostingGuard` in BillingService, CatalogueCommands, the POS folio port, StayRateCommands, SplitFolioService / move; open / route checks, `SplitFolioService` l. 191);
- `BillingService`, `CounterBillService`, `GroupCommands`, `ReservationService`;
- `PictureAsync` (`/groups/companies`, `rpt.money.company-credit` through `CompanyCreditReport`).

All of these reach `ExposureAsync` / `ComputeAsync`, the only caller of `GroupEstimate.Exposure` for company stays. `GroupLedger` (l. 111) calls it for group members, which have no split folio, so that path is not affected.

**The 7 tests.** By hand, the stay has 3 nights at Rs 3,000 + 5 %, i.e. 945,000.

| Test | Hand check | Proves its name |
|---|---|---|
| 1 | Separate plan, extras on A: 945,000 | Yes |
| 2 | 3 × (20,000 + 1,000) = 63,000; with 2 guests 3 × (40,000 + 2,000) = 126,000 | Yes |
| 3 | 3 × (300,000 + 15,000 + 20,000 + 1,000) = 1,008,000 | The slab replacement is not visible at 3,200 (finding 3) |
| 4 | 3 × (740,000 + 133,200 + 30,000 + 5,400) = 2,725,800; with add-on 100: 3 × (740,000 + 37,000 + 10,000 + 500) = 2,362,500 | Yes |
| 5 | X 945,000, Y 63,000 | Yes |
| 6 | The estimate stays at 1,008,000 after each night **and** its plan line; folio B posted total 1,008,000 = the estimate; 3 service lines | Yes, the estimate equals the posting to the paisa. It does not look between the two posts (finding 1) |
| 7 | Limit 1,010,000. 1,008,000 + 11,800 = 1,019,800 > limit, so refused with `CREDIT_LIMIT` and nothing posted. Before this commit: 945,000 + 11,800 = 956,800, so it would have passed. The same laundry on A passes | Yes |

All the expected figures are right.

**Where the server and the prototype can still differ on a company folio**
- Finding 1: the window between a night posted by hand and its plan line (the server is more lenient).
- Finding 4: a reversed night that is not re-posted (pre-existing; nights only).
- Two older, unchanged differences: the server prices each night at `inv.reservation_night.rate_paise` and its stored bps, where the prototype uses `b.rate` and the current master. They differ only when nightly rates differ, or when the GST master changed after booking.
- Single-folio company stays: both sides agree but both under-estimate (finding 2).

## Not verified

- No dotnet build or test was run by me. The DONE file reports `dotnet build` with 0 warnings, the 7 new tests 7/7, Billing 119, Groups 51, Reporting 261, and Integration `F8|Sf` 72. I did not re-run them.
- That `StayRate` changes keep `inv.reservation_night.rate_paise` equal to the amount the night run will post. Choice 4 relies on it; I did not trace it.
- Microsoft DI's optional-parameter fill was taken from how the framework behaves. Production behaviour was not observed directly, though the integration tests (which use the real composition) pass per the DONE file, which supports it.
- No prototype change was needed or made; the prototype tests were run in my earlier audit (`stream-sf2b-meals20` 26 / 0), not again.

## Summary

**Verdict: PASS WITH NOTES.** 6 findings: **High 0, Medium 0, Low 3** (1 the plan line of a night posted by hand is missing from the estimate until the close's plan step; 2 single-folio company stays leave plan lines out on both sides, pre-existing; 3 test gaps), **Info 3** (4 a reversed night that is not re-posted; 5 resolver reads per night; 6 my earlier finding 5 is narrower than written). Meals20 audit finding 3 is closed.
