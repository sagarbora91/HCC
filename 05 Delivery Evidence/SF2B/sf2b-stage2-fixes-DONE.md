# SF2B stage-2 fix round — DONE (Sonnet, 5 Dec 2026)

Branch `claude/sf2b`, base 59dea2a9 (holds the estimate lane c7cef191). Answers the 8 findings of `sf2b-stage2-fixes-AUDIT.md`. No migration. Not pushed. The auditor's uncommitted `sf2b-estimate-AUDIT.md` (if present) was not touched.

| # | Sev. | Result | Files and functions | Tests |
|---|---|---|---|---|
| 1 | Medium | **Fixed**, both sides, new reason `SF_MOVE_DISCOUNT_EXCEEDS` (INVALID_TRANSITION), one sentence on both sides: "The discounts moved with this charge are more than the charge, so the target folio would go below zero. Move a smaller discount, or correct it first." Checked at the request and at the approval (the same function runs in both: prototype `sfMoveCheck` ← `sfMoveRun`; server `PlanAsync` ← request and approval) | Prototype `folio-split.ts` `sfMoveDiscountExceeds`, `SF_MOVE_DISCOUNT_EXCEEDS_TEXT`, `SF_REASONS`; `handlers/folio-split.ts` `sfMoveCheck`. Server `SplitFolioRules.EnsureCanMove` (new last check, `MovableLine.AmountPaise`, `MoveDiscountExceeds(Text)`), `SplitFolioService.PlanAsync` passes the amount. SF-CONTRACT §4 lists the reason | Prototype `stream-sf2b-fixes2` (2 tests): the audit probe (two Rs 300 laundries at 18 %, an unlinked Rs 500 discount) refused; Rs 200 on a Rs 300 laundry passes and B gains net 10,000 + tax 1,800; Reception's request refused too. Server `SplitFolioMoveTests` (1 test): 30,000 charge + 50,000 discount refused with the same words; 30,000 and 20,000 pass |
| 2 | Medium | **Fixed.** The D7 exemption now needs a plan line that is not a moved line (`!l.movedFrom`) | Prototype `handlers/folio-split.ts` `sfAfterCommand` | `stream-sf2b-fixes2`: MAP plan line on A moved to company folio B at limit Rs 1 refused with "Credit limit exceeded"; the same move within the limit passes (new line on B). The night run's plan line is still never refused (existing meals20 tests, unchanged) |
| 3 | Low | **Fixed** | `08 Production/Hcc.slnx`: `4957_sf_one_folio_per_company.sql` in an `SF2B-TWOCO` block between 4953 and 4961 | `migrations-lock` unchanged (no migration added) |
| 4 | Low | **Recorded, not built.** Making the prototype take each unnamed credit's per-line share from its own credit lines needs a per-line allocation stored on every credit line (a change to `Line`, `creditParts`, the reversal and the credit-note document), which is not contained. Written into SF-CONTRACT §6 as a known difference; comment in `gstLineRemaining` corrected (the old "never above the server" was wrong) | `gst.ts` comment; SF-CONTRACT §6 paragraph "Known difference" | `stream-sf2b-fixes2`: the audit's order of events (L1, L2 Rs 500 at 18 %, unnamed credit Rs 100, named Rs 400 on L1) pins the prototype's 8,333 / 41,666 (server: 5,000 / 45,000) and the folio-level bound |
| 5 | Low | **Fixed** | `SqlCatalogueStore.PlanNightCandidatesAsync`: a night is judged "posted before the plan" by the FIRST room row of the date on any folio of the reservation (`NOT EXISTS` a room original with `posted_utc < rm.updated_utc`) | Integration `Sf2bMeals20Tests.SF2B_FIX2_5…`: night posted with no plan, plan set, night moved to C, plan-night run → 0 posted, no service line |
| 6 | Low | **Fixed** | SF-CONTRACT §4 "Errors": "a discount that names its charge (SFQ-20) is stranded exactly when that charge leaves" back in `SF_MOVE_LEAVES_DISCOUNT`, and the one-line meaning of each `SF_ADJUST_*` reason back | text only |
| 7 | Low | **Fixed** | Prototype `handlers/folio.ts` new exported `discountFolio` (named folio, else the named line's folio, else route(room)); `DISCOUNT` and `discountApprovalMeta` use it; `handlers/catalogue.ts` `CAT_DISCOUNT` computes `catReasonLimits` on `sfView(x, discountFolio)` for a split stay | `stream-sf2b-fixes2`: (a) REPEAT 10 %: 20,000 refused, 15,000 passes on folio A (150,000 net; the stay holds more); (b) `DISCOUNT` and `CAT_DISCOUNT` that name a laundry line on A without `folio` post on A, linked, at 18 % |
| 8 | Low | **Fixed** (a, b, c, d) | tests only | (a) `Sf2bMeals20Tests.SF2B_FIX2_8a…`: unnamed reasoned discount (reason GOODWILL created in the test) on A single-rate folio posts on A, none on B; (b) `Sf2bMeals20StatementTests`: moved-in line reversed by a plain correction prints with its reversal, three rows add up to the Total row (10,500); (c) `SfTwoCompaniesTests.SF2B_FIX2_high_balance…`: C over its lowered limit, the real report row names "folio C … over by" and not folio B, limit cell blank; (d) comment at SfTwoCompaniesTests l. 317 now says "the limit cell blank (two companies)" |

## Changed existing assertions
None changed or removed. (In the server unit tests `MovableLine` gained an optional last parameter `AmountPaise = 0`; every existing call keeps its meaning.)

## Choices
- Finding 1: a new reason (not `SF_MOVE_LEAVES_DISCOUNT`) because the words differ: nothing is left behind, the target would go negative. The rule is "net of the moved lines (charge + discounts) >= 0"; a linked discount can never trip it (its cap is its charge).
- Finding 5: the first-row test also covers a rate re-post (reversal + new night) after the plan was set, as the prototype never posts a plan line for a re-post either.
- Finding 7a on the server needed nothing (it already used the folio of the request).

## Counts run (all through `tools/Invoke-Serialized.ps1`)
- `dotnet build Hcc.slnx -warnaserror`: 0 warnings, 0 errors.
- Hcc.Billing.Tests 120/120 (119 + 1 new); Hcc.Invoices.Tests 63/63; Hcc.Groups.Tests 51/51; Hcc.Reporting.Tests 262/262 (261 + 1 new).
- Hcc.Integration.Tests filter `F8|Sf`: 75 tests (72 + 3 new): 74 passed in the full filter run; `F8D_H6_a_night_posted_on_A_before_the_room_was_routed…` failed once with a socket error after 2 m 53 s (machine busy, nothing of this round touches it) and passed on its own re-run (2/2). The earlier run of this filter failed once on my own test 8a (a wrong tax-rate assertion of mine and a missing discount reason fixture; both fixed in the test, no source change).
- Prototype: `npx tsc --noEmit` clean; `npm test` 3539/3539 in 4 processes (3533 + the 6 new `stream-sf2b-fixes2` tests).

## Not verified
- Full server suite and the gate (not asked).
- Finding 1 end to end over HTTP on the server (the refusal is pinned on the pure rule; `PlanAsync` only passes the amount through; the approval path runs the same function).
- A phone or theme check; UI behaviour of `discountFolio` when the picker sends a folio (unchanged path).
- Finding 5's rate-re-post variant (reasoned from the SQL, not run).

## Auditor: look hard at
- `EnsureCanMove`'s new check order (it runs before the locked-period check on the server and after it in the prototype; both refuse the same cases, only the reason shown differs when several apply).
- `PlanNightCandidatesAsync` `NOT EXISTS` (reservation-wide, any folio, reversed originals included).
- `discountFolio`: a `lineId` that is not on the stay falls back to route(room), then `adjustLine` refuses it as before.

## Estimate audit (`sf2b-estimate-AUDIT.md`, PASS WITH NOTES): finding 1 and the cheap tests of finding 3

| Finding | Result | Where | Tests |
|---|---|---|---|
| 1 (Low) a night posted by hand, or a close interrupted before the plan step, dropped its plan line from the estimate | **Fixed.** In the `SF2B-ESTIMATE` block of `FactsSql` the plan rows are now (a) unposted nights as before, or (b) a posted night that will still get its plan line: stay `InHouse`, night = the business date, a live room original with `posted_utc >= rm.updated_utc`, no room row of the date before the plan was chosen, no `bill.meal_plan_night` row — the same conditions as `PlanNightCandidatesAsync` (incl. stage-2 fix 5). A separate plan counts on the folio of the current `extras` route; a bundled plan on the folio of the live room line. The posted night is not in the agreed nights, so its own tax is never re-slabbed (`WithPlanAsync` replaces a slab only for an agreed night) | `SqlCompanyCreditStore.FactsSql` | `Sf2bEstimateTests`: separate plan, `PostRoomNight` 24 Oct, estimate before `PostMealPlanNights` 1,008,000 (no service line posted yet), after 1,008,000; bundled CP variant 3 × 336,000 before and after |
| 3 (Low) test gaps | **Added** the window (above), a **moved night** (night 24 posted on B, moved to guest folio C: its plan line still counts on the extras folio B: 2 × 315,000 + 3 × 21,000 = 693,000) and a **price gap** (plan priced from 1 Nov: no plan line, 630,000) | `Sf2bEstimateTests` | 3 new tests |
| 2 | Not built, as instructed (single-folio company stay, both sides, pre-existing) | | |
| 6 | Read: the plan-night run posts only for the business date, so (b) is limited to the business date and the stage-2 fix 5 test posts, sets the plan and moves on the same business day | | |

Assumption: for a posted bundled night the add-on's slab basis is the agreed night rate (`inv.reservation_night`), where the poster uses the posted night's amount; they differ only after a rate re-post.
Not done (audit notes, no change asked): finding 4 (reversed night), 5 (resolver reads per night: not cached).

Counts for this addition (after a power cut; the lock was free, no dotnet process was running): `dotnet build Hcc.slnx -warnaserror` 0 warnings, 0 errors; Hcc.Groups.Tests 51/51; Hcc.Reporting.Tests 262/262; Hcc.Billing.Tests 120/120; Hcc.Integration.Tests filter `F8|Sf` 78 tests (75 + 3 new): 77 passed, 1 failed with a socket error after 2 m 40 s (`F8D_B1_per_folio_print…`, unrelated, the same kind of flake as `F8D_H6` earlier) and passed on its own re-run (2/2 in its filter, 15 s). The 3 new estimate tests passed in that run.
