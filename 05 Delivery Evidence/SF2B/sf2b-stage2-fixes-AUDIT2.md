# SF2B stage-2 fix round - AUDIT 2 (Opus, audit only)

Branch `claude/sf2b`, commit **ddbc434d** (parent c604db60). It answers the 8 findings of `sf2b-stage2-fixes-AUDIT.md` (59dea2a9). Every file was read through git (`git show ddbc434d`, `git show ddbc434d:<path>`). The working tree holds the builder's uncommitted estimate edits (`SqlCompanyCreditStore.cs`, `Sf2bEstimateTests.cs`, `sf2b-stage2-fixes-DONE.md`), which this audit does not judge.

**What I ran (light only; no dotnet, no full suite, no gate):**
- `node tests/_one.mjs` on `stream-sf2b-fixes2` (6 / 0), `stream-sf2b-move` (19 / 0), `stream-sf2b-meals20` (26 / 0), `stream-sf2b-twoco` (13 / 0), `sync-sf2b-meals20` (5 / 0) and `sync-sf2b-move` (3 / 0). The prototype files in the working tree equal ddbc434d (only server files and the DONE file are modified), so these runs test the commit.
- Line endings: all 16 files are CRLF on every line, before and after (no mixed endings, no whole-file rewrite).
- `git show ddbc434d -- tests`: the only removed line in any test file is the comment at `SfTwoCompaniesTests` l. 317 (finding 8d).

## Verdict: **PASS WITH NOTES**

All 8 findings are closed: 7 fixed, and finding 4 recorded as a known difference with a corrected comment and a pinning test, which was one of the two options I gave. Nothing outside the findings was changed. No existing assertion was changed or weakened. No case is refused on one side and accepted on the other for the new move rule.

**Must be done before the gate:**
- The estimate finding-1 commit has **not landed**: `git log ddbc434d..claude/sf2b` is empty at the end of this audit, so it is not audited here (finding 2). It needs its own audit before the gate, and it must use the same "first room row" rule that fix 5 added to `PlanNightCandidatesAsync`.

**Can wait:** findings 1 and 3-5.

## Findings

| # | Where | What is wrong | What right looks like | Severity |
|---|---|---|---|---|
| 1 | Server `SqlCatalogueStore.PlanNightCandidatesAsync` (`c.posted_utc >= rm.updated_utc`, from meals20). Fix 5 does not change this | **The plan is changed on the business date after that night was posted by hand.** The server then posts **no** plan line for that night: not the old plan's, and not the new one's either, because the night is "posted before the plan". The prototype posted the old plan's line together with the night (`addNight`). So the server bills less than the prototype on that night. Rare: it needs a hand-posted night and a plan change on the same day. Pre-existing since meals20 | Owner rule needed: which plan applies to a night posted under plan X when the plan becomes Y later that day. Then the same rule on both sides | Low (pre-existing) |
| 2 | The estimate finding-1 fix (`SqlCompanyCreditStore.cs`, `Sf2bEstimateTests.cs`) | **Not committed when this audit ended**, so it is not audited. Both mirrors matter: the estimate must count a posted night's plan line only when `PlanNightCandidatesAsync` would post it. That means the ddbc434d first-row clause too: no room original of that date on any folio of the reservation posted before `rm.updated_utc`. Otherwise it counts a plan line for a moved or re-posted night that will never post. That error is on the strict side, but it is still not parity | Audit the commit when it lands; check the first-row clause and the `meal_plan_night` and business-date conditions | Low (blocks the gate until audited) |
| 3 | Check order of `SF_MOVE_DISCOUNT_EXCEEDS` | **Server:** the check runs inside `EnsureCanMove`, so before the locked-period check and before `EnsureNotLeavingDiscount` (`SplitFolioService.PlanAsync`). **Prototype:** it runs last in `sfMoveCheck`, after both. Every check on both sides is a pure function of the same inputs, and every one is applied on both sides. So any move that breaks a rule is refused on both sides. When several rules are broken, only the reason shown differs | Note only. Moving the server check after `EnsureNotLeavingDiscount` would make the shown reason the same too | Info |
| 4 | Tests of the move rule | `SF_MOVE_DISCOUNT_EXCEEDS` on the server is pinned only on the pure `EnsureCanMove`. No test drives `MoveFolioCharge` end to end. The amount comes from `x.Line.Amount.Value`, the same signed net that `EnsureNotLeavingDiscount` already uses (a discount is negative), so the wiring is right by reading | Add an integration test the next time the server suite runs | Info |
| 5 | Text | (a) SF-CONTRACT §6 "Known difference" says the pin is in `stream-sf2b-meals20`; it is in `stream-sf2b-fixes2` (test 4). (b) The old meals20 test title "FIX6 … never above the server" still says what the corrected comment withdrew. (c) In `handlers/catalogue.ts` l. 119 the comment `// SF2B-MEALS20: discountApprovalMeta` now sits on the `sfIsSplit,sfView` import | Fix the file name and the title, and move the comment | Info (nit) |

## Per finding of `sf2b-stage2-fixes-AUDIT.md`

| # | Result | Where and why |
|---|---|---|
| 1 Move discount larger than its charge (Medium) | **Fixed** | **Prototype:** `folio-split.ts` (domain) l. 236-239 adds `SF_MOVE_DISCOUNT_EXCEEDS_TEXT` and `sfMoveDiscountExceeds(moved)`, which refuses when the sum of the moved amounts is below 0. `handlers/folio-split.ts` l. 170-171 calls it last in `sfMoveCheck`, and `SF_REASONS` lists the reason. **Server:** `SplitFolioRules.cs` has `MoveDiscountExceeds = "SF_MOVE_DISCOUNT_EXCEEDS"` and `MoveDiscountExceedsText` (word for word the prototype text), and the check runs at `EnsureCanMove` l. 226-227 (`lines.Sum(AmountPaise) < 0`). `SplitFolioService.PlanAsync` passes `x.Line.Amount.Value`. **Code** `INVALID_TRANSITION` on both sides. **Request and approval:** the prototype `sfMoveRun` re-runs `sfMoveCheck` and the server approval re-runs `PlanAsync`, so the check runs twice on both sides. **One side refuses, the other accepts?** No (finding 3). The first line can never be a discount on either side, so the rule can only trip on an unlinked discount larger than the charge. A linked discount is capped by its charge. **Tests:** prototype fixes2 tests 1 and 2 (the probe is refused; Rs 200 on Rs 300 passes with B +10,000 net and +1,800 tax; a Reception request is refused too). Server `SplitFolioMoveTests`: 50,000 is refused with the same reason and words; 30,000 and 20,000 pass. SF-CONTRACT §4 lists the reason |
| 2 D7 exemption of a moved plan line (Medium) | **Fixed** | `handlers/folio-split.ts` l. 240: the exemption is now `l.planCode&&!l.reversalOf&&!l.movedFrom`. Only `sfMoveRun` (l. 184) writes `movedFrom`; the sync wire sets it only on lines read back from the server, and `sfAfterCommand` does not run on those. A plan line that was not moved is treated exactly as before, so **no plan line of a night is newly guarded**. Night commands still `continue` above the loop, and the late half-day exception is unchanged. The move's reversal on the source has `reversalOf` and was never exempt; it only lowers exposure. **Server:** unchanged and already right (`MoveFolioCharge` runs inside `CompanyFolioPostingGuard`; `PostMealPlanNights` is never guarded). **Test:** fixes2 test 2. A MAP line moved to B with a Rs 1 limit is refused with "Credit limit exceeded", and within the limit the same move passes. The meals20 "night plan line never refused" tests are unchanged and pass |
| 3 `Hcc.slnx` 4957 (Low) | **Fixed** | `Hcc.slnx` l. 401-403: a `SF2B-TWOCO` block with `4957_sf_one_folio_per_company.sql` between 4953 and 4961 |
| 4 Per-line cap after an unnamed credit (Low) | **Fixed by the second option (recorded, not built)** | `gst.ts` l. 214-216: the comment now says what is true (the prototype rebuilds the share today and the server stored it when the credit was issued; they agree until a named credit follows an unnamed one; the folio-level cap holds). SF-CONTRACT §6 adds a "Known difference" paragraph with the probe's example and figures (server 5,000; prototype 8,333 / 41,666). The fixes2 test 4 pins exactly those figures and the folio-level bound (8,333 + 41,666 = 49,999 ≤ 50,000). The DONE file's reason for not building it (a per-line allocation on every credit line) is sound. Nits: finding 5a/b |
| 5 First plan line after a move / re-post (Low) | **Fixed** | `SqlCatalogueStore.cs` l. 288-290 adds a `NOT EXISTS` on any room original (`reverses_charge_id IS NULL`, reversed or not) of that date on any folio of the reservation that was posted before `rm.updated_utc`. **Can it wrongly suppress a plan line that should post?** Only when an earlier room row of that date was posted before the plan's `updated_utc`, and in that case the prototype posts no plan line either: `addNight` refuses a second room line for the date, and `strApply` re-posts the room line only, never a plan line. *Rate re-post or void and re-post when the first post came after the plan:* the original's `posted_utc >= updated_utc`, so the new clause does not fire. The original itself is dropped by the reversal `NOT EXISTS`, and the new row is the single candidate, so one plan line posts. *Close interrupted between the steps and resumed:* same as above. *Move after the plan line was posted:* stopped by `meal_plan_night` as before. *Night posted before the plan, then moved or re-posted:* now suppressed, which matches the prototype. The remaining gap is a plan **change** on the same day (finding 1, pre-existing). **Test:** `Sf2bMeals20Tests.SF2B_FIX2_5…` (night posted with no plan, plan set, night moved to C → 0 posted, no service line). The normal path (plan before night) is kept by the existing meals20 SQL tests. The DONE file says the re-post variant was reasoned, not run; I agree with that reasoning |
| 6 SF-CONTRACT §4 Errors text (Low) | **Fixed** | §4 "Errors" again says "a discount that names its charge (SFQ-20) is stranded exactly when that charge leaves" under `SF_MOVE_LEAVES_DISCOUNT`, and gives each `SF_ADJUST_*` its one-line meaning. `SF_MOVE_DISCOUNT_EXCEEDS` is added with its meaning |
| 7 `catReasonLimits` on the folio view; default folio for a named line (Low) | **Fixed** | `handlers/folio.ts` l. 180-186 adds `discountFolio`: the named folio, else the folio of the named line, else route(room). `DISCOUNT` (l. 230) and `discountApprovalMeta` (l. 190) use it, and `handlers/catalogue.ts` l. 128 computes `catReasonLimits` on `sfView(x, discountFolio)` for a split stay. **Single-folio behaviour:** unchanged. `discountFolio` returns `SF_PRIMARY` (as the old `sfIsSplit ? … : SF_PRIMARY` did), and `CAT_DISCOUNT` still uses `x` when the stay is not split. **Split stays:** an unnamed discount with no folio still goes to route(room). A named line with no folio, which used to be refused (`SF_ADJUST_LINE`), now posts on its own folio, as the sync and the server do. The reason cap and the approval threshold are now per folio, as on the server. An unknown `lineId` falls back to route(room) and `adjustLine` refuses it as before. **Tests:** fixes2 tests 5 and 6 |
| 8 Test gaps (Low) | **Fixed (a-d)** | (a) `Sf2bMeals20Tests.SF2B_FIX2_8a…`: an unnamed reasoned discount on A posts on A, with none on B. (b) `Sf2bMeals20StatementTests`: a moved-in line reversed by a plain correction prints with its reversal, and the rows add up to the Total (10,500). (c) `SfTwoCompaniesTests.SF2B_FIX2_high_balance…` end to end: C is over its lowered limit, the row names "folio C … over by" and not folio B, and the limit cell is blank. (d) The comment at l. 317 is corrected |

## The DONE file, claim by claim

| Claim | Checked |
|---|---|
| Findings 1-8 as described (files, functions, tests) | **True**, see the table above. One wording difference: the DONE file says the server runs the new check "before the locked-period check"; it also runs before `EnsureNotLeavingDiscount` (finding 3) |
| "Changed existing assertions: none"; `MovableLine` gained an optional last `AmountPaise = 0` | **True.** The only removed test line is a comment. Every existing `MovableLine` call keeps its meaning: the default 0 never trips the new `< 0` check, so no existing test is weakened |
| No migration | **True** (no file under `database/migrations`, lock untouched) |
| Finding 7a on the server needed nothing | **True** (`RequestReasonedDiscountAsync` already used the folio of the request; the new test 8a pins it) |
| Counts run (build, Billing 120, Invoices 63, Groups 51, Reporting 262, Integration `F8\|Sf` 75, prototype 3539) | **Not re-run** (only the six prototype files above, all green) |
| "Not verified" list | Fair. Finding 1 end to end on the server is finding 4 here |

## Nothing outside the findings

The 16 files of ddbc434d are each accounted for: contract (6 and the finding-1 reason), `gst.ts` (4), domain `folio-split.ts` (1), `handlers/catalogue.ts` and `handlers/folio.ts` (7), `handlers/folio-split.ts` (1 and 2), `Hcc.slnx` (3), `SplitFolioService.cs` and `SplitFolioRules.cs` (1), `SqlCatalogueStore.cs` (5), and five test files plus the DONE file. No other change.

## Not verified

- The server tests (no dotnet run). Every server claim above comes from reading the code.
- The estimate finding-1 commit, which had not landed (finding 2).
- The UI path of `discountFolio` when the folio picker sends `folio` (unchanged path).
- The finding-5 re-post variant, by reasoning only (as the DONE file says).

## Summary

**Verdict: PASS WITH NOTES.** High 0, Medium 0, Low 2 (1 pre-existing; 1 is the pending estimate commit), Info 3 (one is nits).
**Before the gate:** audit the estimate finding-1 commit once it lands, including the fix-5 first-row clause (finding 2).
**Can wait:** findings 1 (owner rule for a same-day plan change), 3, 4 and 5.

---

## Addendum: commit 9213b7ae, the estimate finding-1 fix (Opus, audit only)

`claude/sf2b` 9213b7ae (parent ddbc434d). The commit closes finding 1 and part of finding 3 of `sf2b-estimate-AUDIT.md`. It changes three files: the `SF2B-ESTIMATE` block of `SqlCompanyCreditStore.FactsSql`, three new tests in `Sf2bEstimateTests.cs`, and a new section in `sf2b-stage2-fixes-DONE.md`. I read it through git only and ran no dotnet. All three files are CRLF on every line before and after, and no test line was removed. This addendum also closes finding 2 above, because the commit has now landed.

### Verdict: **PASS**

The new branch counts a posted night's plan line exactly when `PostMealPlanNights` will still post it, on the folio it will post to, at the same price, guest count and GST rate. Its conditions mirror `PlanNightCandidatesAsync`, including the ddbc434d first-row rule. It cannot count a line twice. The three new tests have correct figures, and the first one really measures the window: before the fix it would read 987,000, not 1,008,000. Nothing has to be fixed before the gate.

### Branch (b) against the poster (`PlanNightCandidatesAsync` + `PostMealPlanNightsAsync`)

| Condition | Poster | Estimate branch (b) | Same? |
|---|---|---|---|
| Stay | `r.status = 'InHouse'` | `r.status = 'InHouse'` | Yes |
| Date | the business date only (`date != business` is refused) | `n.night = inv.property.business_date` of the stay's property, the same column `BusinessDateAsync` reads | Yes |
| A live room original of the date | `c.kind = 'room'`, `reverses_charge_id IS NULL`, not reversed, on any folio of the reservation | `EXISTS` with the same conditions, on any folio of the reservation | Yes |
| Night posted after the plan was chosen | `c.posted_utc >= rm.updated_utc` | the same | Yes |
| First room row of the date not before the plan (ddbc434d fix 5) | `NOT EXISTS e … e.posted_utc < rm.updated_utc`, reversed originals included | the same `NOT EXISTS`, word for word | Yes |
| No plan line yet | `NOT EXISTS bill.meal_plan_night` (reservation + date) | the same, shared by (a) and (b) | Yes |
| Price | the latest `effective_from <= date`; no price or 0 → `amount <= 0` → skipped | `CROSS APPLY` on the same price row and `pp.amount_paise > 0`, so no row when there is no price | Yes |
| Guests | `max(1, adults + children)` | the same | Yes |
| **Separate** plan: the folio | primary folio + routing `extras` (`MealPlanLine.Separate`): the folio of the latest `extras` route, else A | counted only when the latest `extras` route is this company folio. A company folio is never A, so "no extras route" counts nothing, which is right | Yes |
| **Bundled** plan: the folio | `ExplicitFolio` = `x.FolioId`, the folio of the live room line | `cf.folio_id = s.folio_id`, on the live room line's folio | Yes |
| Bundled GST | `RoomNightAsync(date, posted room amount + add-on)` | `RoomNightAsync(night, n.rate_paise + add-on)` (`WithPlanAsync`) | See the slab basis below |
| Separate GST | food rate on the date | food rate on the night | Yes |

**No re-slab of a posted night.** `WithPlanAsync` replaces a slab only in the agreed list, i.e. the unposted nights of the F8 nights query. That query leaves out every night with a live room line, so a posted night is never in that list. Its posted tax is counted as posted, once.

**No double count:**
- **(a) and (b) cannot both match a night.** Branch (a) needs a night with no live room line, and branch (b) needs one.
- **The window closes cleanly.** Once `PostMealPlanNights` runs, the `meal_plan_night` row it inserts (same transaction as the charge) removes the row from both branches. The posted service line is then counted as a posted line, so the plan line is counted once before and once after.
- **A night on another folio adds nothing twice.** For a night moved to C, the night counts on C (not for this company), and the plan line counts once, on B, where the poster will send it.

**Slab basis after a rate re-post (the builder's assumption).** The poster takes the posted room amount; the estimate takes `inv.reservation_night.rate_paise`. By reading, they cannot differ on the business date through a rate change:
- `StayRateCommands` re-posts each night at `input.Rate` and then calls `WriteNightPricesAsync` from `max(from, business date)` at the same rate. So after a re-post that covers the business date, the night row holds the posted amount.
- With scope "next", tonight is posted at the old rate and its night row keeps the old rate.
- `PostRoomNight` posts the agreed rate.

So the assumption is safer than the DONE file says ("they differ only after a rate re-post"). I found no path that makes them differ on the business date. This is only a note: the same assumption would bite only in a path I did not read, which would post a business-date night at an amount other than its night row.

### The three tests, by hand

Stay: 3 nights 24-26 Oct at Rs 3,000, 1 guest, plan add-on Rs 200 from 24 Oct, business date 24 Oct.

| Test | Hand figures | Result |
|---|---|---|
| Separate plan, `PostRoomNight` 24 Oct, read **before** `PostMealPlanNights` | Before: 3 × (300,000 + 15,000) + 3 × (20,000 + 1,000) = 945,000 + 63,000 = **1,008,000**. Window: posted night 315,000 + plan line from branch (b) 21,000 + 2 unposted × 336,000 = **1,008,000**. Without the fix it would read 987,000. After posting: the posted plan line 21,000 replaces branch (b), still **1,008,000** | Right; it also checks that no service line exists before the plan step, so it measures the window |
| Bundled CP, hand-posted night | 3,000 + 200 = 3,200 ≤ 7,500, so 5 %. Per night 300,000 + 15,000 + 20,000 + 1,000 = 336,000, 3 × = **1,008,000** before, in the window and after | Right. It shows there is no double count of the posted night, which would add 315,000. **It cannot show "no re-slab"**: the slab is 5 % either way. A rate near the boundary (Rs 7,400 + 300) would show it. Info |
| Moved night + price gap | Night 24 posted on B and moved to guest folio C; B's original and its move reversal net 0. Unposted nights 25-26: 2 × 315,000 = 630,000. Plan lines: 24 from branch (b) (live new row on C, posted after the plan; the first row on B was also after the plan) and 25-26 from branch (a), all on the extras folio B: 3 × 21,000 = 63,000 → **693,000**. The poster posts for 24 on C's candidate and routes it to the extras folio B: the same. Price gap (all prices from 1 Nov): no plan rows → **630,000**; the poster skips it too (`AddOnPaise ?? 0`) | Right |

### Findings (9213b7ae)

| # | What | Severity |
|---|---|---|
| A1 | The bundled hand-posted test cannot show that the posted night is not re-slabbed (5 % either way). Correct by reading; a boundary rate would pin it | Info |
| A2 | Slab basis of a posted bundled night: night row vs posted amount. Equal on the business date in every path I read (rate change re-writes the night rows from the business date). A note for any future path that posts a business-date night at another amount | Info |
| A3 | The DONE section's counts (build, Groups 51, Reporting 262, Billing 120, Integration `F8\|Sf` 78 with one socket flake re-run green) were not re-run by me | Info (not verified) |

Still open from `sf2b-estimate-AUDIT.md`, as the DONE file says (not asked in this round):
- **Finding 2** (Low, pre-existing, both sides): a company stay with no split leaves out plan lines.
- **Findings 4 and 5** (Info).
- **Finding 3:** the bundled two-company case remains untested.

### Verdict and counts (9213b7ae)

**PASS.** High 0, Medium 0, Low 0, Info 3. Finding 2 of this audit file is now closed. With it, **nothing from this audit file blocks the gate**. The notes that can wait are findings 1 and 3-5 above, and A1-A3.
