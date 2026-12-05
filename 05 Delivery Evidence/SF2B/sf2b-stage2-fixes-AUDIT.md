# SF2B stage 2 - fix rounds + merges - AUDIT (Opus, audit only)

Branch `claude/sf2b`, committed head f5b5b044. Every file was read through git (`git show <commit>`, `git show f5b5b044:<path>`), never from the working tree. The working tree holds the estimate builder's uncommitted server edits (`CompanyCredit.cs`, `GroupRules.cs`, `SqlCompanyCreditStore.cs`, `Sf2bEstimateTests.cs`), which this audit does not judge.
Commits audited:
(1) eaee8d48, meals20 fix round 1, against `sf2b-meals20-AUDIT.md` findings 1, 2, 4, 5 and 6. Finding 3 (the server estimate) is out of scope.
(2) d857255c, twoco note fixes, against `sf2b-twoco-AUDIT.md` notes 1-7.
(3) 357aca08, the merge of meals20 into the head that held twoco. Parents: b793e0d8 and eaee8d48.
(4) b1b6681d, stage 1 merge-audit fixes, against `sf2b-stage1-merge-AUDIT.md` findings 1-6 and N1.
Rules used: CLAUDE.md money and GST rules, SF2B-CONTRACT, SF-CONTRACT §3, §4 and §7, and owner answers SFQ-3, SFQ-5, SFQ-8, SFQ-14 and SFQ-20.

**What I ran (light only; no dotnet, no npm test, no gate):**
- `node tests/_one.mjs` on `stream-sf2b-meals20` (26 / 0), `sync-sf2b-meals20` (5 / 0), `stream-sf2b-twoco` (13 / 0), `stream-sf2b-move` (19 / 0) and `sync-sf2b-move` (3 / 0).
- `node "08 Production/tools/migrations-lock.mjs"`: in step, 245 migrations. The sha256 of 4957, 4961 and 4962 equals their lock entries.
- `git merge-tree --write-tree 357aca08^1 357aca08^2`, then `git diff <that tree> 357aca08`. Only the five conflicted files differ from the clean auto-merge. Every other file of the merge, all server code included, is exactly the automatic three-way result.
- Two scratch probes outside the repo (`node tests/_one.mjs <scratchpad file>`) for findings 1, 2 and 4. Their outputs are quoted in the findings.

## Verdict: **FIX**

All four commits close what they were asked to close. The merge dropped nothing in code and duplicated nothing, and the posting guard is right on both sides. Two Medium gaps remain where these fixes meet older rules, and in both the prototype and the server give different answers on money:
- an `alsoMove` discount can leave the **target** folio below zero (finding 1);
- the prototype's meal-plan D7 exemption also lets a **moved** plan line onto a company folio over its limit (finding 2).

The rest is Low.

## Findings

| # | Where | What is wrong | What right looks like | Severity |
|---|---|---|---|---|
| 1 | Prototype `src/domain/streams/folio-split.ts` `sfMoveLeavesDiscount` (l. 228-235) and `handlers/folio-split.ts` `sfMoveCheck`. Server `Hcc.Domain/Billing/SplitFolioRules.cs` `EnsureNotLeavingDiscount` (l. 170) and `EnsureCanMove`. All at f5b5b044 | b1b6681d checks only the **source** folio. Nothing caps an `alsoMove` discount by what moves with it. A discount without a link may be larger than the one charge it travels with, so the **target** folio ends below zero. **Probe (prototype, run):** A holds Laundry 1 Rs 300 and Laundry 2 Rs 300 (18 %) and an unlinked Rs 500 discount. Moving Laundry 1 with `alsoMove:[discount]` to B is accepted, leaving B at net -20,000, tax -3,600 and A at +30,000. **Server, by reading:** the same move passes `EnsureCanMove` and `EnsureNotLeavingDiscount`. At check-out, `InvoiceService.IssueCoreAsync` refuses B's negative total inside `CheckoutStay`, so the whole check-out rolls back. The prototype CHECKOUT has no such guard and numbers a negative invoice. This is the mirror image of stage-1 finding 1 | Apply the same rule to the target, on both sides, with the same reason (`SF_MOVE_LEAVES_DISCOUNT` or a new `SF_MOVE_DISCOUNT_EXCEEDS`, one sentence): refuse a move whose discounts add up to more than the moved charge, i.e. target net of the moved lines < 0. A linked discount cannot hit this, because its cap is the charge. Tests on both sides: the probe case is refused, and a discount no larger than the charge passes | **Medium** |
| 2 | Prototype `src/services/mock/handlers/folio-split.ts` `sfAfterCommand`, the per-company-folio exemption `!(l.planCode&&!l.reversalOf)` (meals20, kept by the 357aca08 merge). Copy in `sfMoveRun` (`...rest` keeps `planCode`). Server: `MoveFolioCharge` is guarded by `CompanyFolioPostingGuard` with no plan exemption | The D7 exemption is meant for "the plan line of a **night** posting" (SF-CONTRACT §7.3). It is keyed on `planCode` alone, so the new line of a **move** (which copies `planCode`) is exempt too. **Probe (prototype, run):** company limit Rs 1, a MAP plan line on guest folio A is moved to company folio B, and the move is **accepted**. A laundry line moved the same way is refused ("Credit limit exceeded … needs Rs 4,318"). **Server, by reading:** the move runs inside `CompanyFolioPostingGuard.BeforeAsync` / `AfterAsync` over every company folio, so it is refused. The prototype is the more lenient side on a no-override limit (DEC-076) | Exempt only plan lines posted by a night command: test `SF_NIGHT_COMMANDS.includes(cmd.type)` (or exclude `l.movedFrom`) in the exemption. Prototype test: a plan line moved onto an over-limit company folio is refused with the D7 text, the same as on the server | **Medium** |
| 3 | `08 Production/Hcc.slnx` (f5b5b044 l. 398-404) | `4957_sf_one_folio_per_company.sql` is not listed. It is the only one of the 245 migration files missing from the solution, and it has been missing since the twoco lane (8ae35a59 → b793e0d8 → 357aca08 → f5b5b044). 4961 and 4962 are listed. No test enforces the list (`MigrationLockTests` only uses `Hcc.slnx` to find the root), so nothing breaks | Add `<File Path="database/migrations/4957_sf_one_folio_per_company.sql" />` in an `SF2B-TWOCO` block between 4953 and 4961 | Low |
| 4 | Prototype `src/domain/gst.ts` `gstLineRemaining` (fix 6, l. 205-221) vs server `CreditNoteRules.Spread` + `CreditableLine.RemainingTaxable` | The prototype rebuilds an earlier unnamed credit's share **now**, in proportion to what each line has left today. The server stored the share per invoice line **when the credit was issued**. The two agree only if no named credit came in between. **Probe (prototype, run):** L1 Rs 500 and L2 Rs 500 at 18 %, an unnamed credit of Rs 100, then a named Rs 400 credit on L1. The prototype says L1 has 8,333 left and L2 41,666. The server (by reading: the Rs 100 was spread 5,000 / 5,000) says 5,000 and 45,000. So the prototype is more lenient on L1 and stricter on L2. The comment "never above the server" is not true. The folio-level cap still holds on both sides | Either take each unnamed credit's per-line share from the credit lines the prototype posted (the per-rate parts of `creditParts`), or write the difference into SF-CONTRACT §6 as a known difference (the audit's first option). Correct the comment. Add a test with the probe's order | Low |
| 5 | Server `SqlCatalogueStore.PlanNightCandidatesAsync` (f5b5b044, `c.posted_utc >= rm.updated_utc`) | This is what remains of meals20 finding 4. Keying by reservation + date stops a **second** plan line, but not a **first** plan line for a night that never had one. A night posted **before** the plan was chosen gets no plan line, by design. If that night is later moved (stage 1: new room row, `posted_utc` = now) or re-posted, the new row passes `posted_utc >= updated_utc` and no `meal_plan_night` row exists for the date. If the plan-night run then covers that date, it posts a plan line. The prototype never does: a move does not call `addNight`. Found by reading, not run | Test the reservation's first (or earliest live) room row of the date, or the `charge_move` origin: `COALESCE(original posted_utc of the move chain)`. Integration test: post a night, set the plan, move the night, run the plan nights for that date → nothing posted | Low |
| 6 | `02 Planning/agents/SF-CONTRACT.md` §4 "Errors" paragraph (357aca08 conflict resolution) | The merge kept twoco's sentence and appended "SF2B-MEALS20 (SFQ-20) adds `SF_ADJUST_*`". It dropped meals20's words "a discount that names its charge (SFQ-20) is stranded exactly when that charge leaves" from `SF_MOVE_LEAVES_DISCOUNT`, and meals20's one-line meaning of each `SF_ADJUST_*` reason. The code and the §3 table are right; only the contract text lost them | Put the two meals20 explanations back into the merged sentence | Low |
| 7 | Prototype `handlers/catalogue.ts` `CAT_DISCOUNT` (`catReasonLimits(r!,x)`, `totals(x).net` on the whole stay) and `handlers/folio.ts` `DISCOUNT` (`cmdFolio(k,x,sfRouteTarget(x,'room'))`) vs sync `catalogue.ts` / `money.ts` (named line → that line's folio) and server `RequestReasonedDiscountAsync` (folio of the request) | Fix 2 aligns the **folio** of an unnamed reasoned discount: it is right, with `ExplicitFolio: true` on the folio whose lines were checked, as BillingService's DISCOUNT does. Two older differences remain. (a) The reason's max % and "approval above %" are computed on the whole stay in the prototype and on the folio on the server (F8). (b) A command that names a line on a folio other than route(room) **without** `folio` is refused by the prototype (`SF_ADJUST_LINE`: the line is not on B), but the sync sends that line's folio and the server accepts. The UI normally sends `folio` (not verified) | Prototype: compute `catReasonLimits` on `sfView(x,fol)`, and default `fol` to the named line's folio when `lineId` is given and `folio` is not (as the sync does). One test each | Low |
| 8 | Tests | (a) There is no server test for fix 2, i.e. an unnamed reasoned discount posted on the requested folio A and not routed to B; only the sync test moved to B. (b) There is no server test for stage-1 finding 2(b), a moved-in line reversed by a plain correction printing with its reversal (`DocumentBuilders.cs`). (c) The two-company over-limit wording of high-balance is pinned only on the pure function (`MeasDailyRulesTests`) and in the prototype, not end-to-end on the server. (d) The `SfTwoCompaniesTests` comment at l. 317 still says "limits added" | Add (a)-(c) when the server suite next runs and fix the comment | Low |

## Answers per commit

### 1. eaee8d48 - meals20 fix round 1

| Audit finding | Result | Where |
|---|---|---|
| 1 Bundled CP plan stays with its night; separate plan routes as extras (High) | **Fixed** | **Prototype:** `Line.planBundled` (`types.ts` l. 75) is set by `catPlanNightLine` only for `gst==='bundled'` (`catalogue.ts` l. 179). `sfRouteCategory` sends bundled → room and separate → extras (`folio-split.ts` l. 41). `sfNewLineFolio` puts a bundled line on the folio of that night's room line, else route(room) (l. 133). `sfFolioExposure` adds the unposted nights' bundled add-on, with the night at the composite slab, on the room folio only; a separate add-on goes on the extras folio only (`groups.ts` l. 159-168). **Server:** enum `MealPlanLine {None, Separate, Bundled}` (`FolioRouting.cs` l. 34). `CategoryOf` maps Bundled → Room. `PostMealPlanNights` posts a bundled line with `ExplicitFolio: true` on `x.FolioId` (the night's folio) and a separate line through primary + routing (`CatalogueCommands.cs` l. 413-416). The composite slab is unchanged (`RoomNightAsync(rate + add-on)`). **Tests on both sides:** CP at Rs 7,400 + 300 (18 %) and Rs 7,000 (5 %) puts the night and the add-on on B and nothing on A, and the stay's tax equals the unsplit control to the paisa (prototype FIX1 a-c; server FIX1 CP, 3,000 + 5,000 → 54,000 + 90,000 tax on B). A separate plan at the same figures goes to A at the food rate. SF-CONTRACT §1, §3 and §7.2 are corrected. Bundled exposure on the **server** is still the open finding 3 (out of scope). |
| 2 Reasoned discount checked and posted on the folio it lands on, both sides (Medium) | **Fixed** | **Sync:** `catalogue.ts` l. 142 uses `sfLetter(b, c.cmd.folio, sfRouteTarget(b,'room'))`, i.e. folio B when none is named, as the prototype does. **Server:** `CatalogueCommands.cs` l. 478-479 posts with `ExplicitFolio: true` on the folio whose lines `CheckDiscount` and the caps were run on. The sync test was turned 7201 → 7202 (B). Older leftovers: finding 7; server test gap: finding 8a. |
| 4 Plan night keyed by reservation + date, migration 4962 (Low) | **Fixed for a second line**; finding 5 is the residual | `SqlCatalogueStore.cs` candidate `NOT EXISTS` and `InsertPlanNightAsync` look up `(reservation_id, service_date)` under `UPDLOCK, HOLDLOCK`; the insert writes `reservation_id`. The PK `(folio_id, service_date)` cannot be hit by a new row: same folio and date implies same reservation, which the lookup finds first. Migration 4962: `COL_LENGTH` guard, backfill `WHERE reservation_id IS NULL`, index-exists guard; idempotent. Lock entry and sha are right; listed in `Hcc.slnx` l. 403. Server integration test FIX4 (move the night, run again → 0 posted, one plan line). |
| 5 Mixed-rate test ignores reversed originals (Low) | **Fixed** | `gstAdjustmentMixed` (`gst.ts` l. 186-190) now excludes a reversed original from both the room-night test and the rate set, exactly as `NeedsLine` does. Tests on both sides, including "a reversed room night is not a room night". |
| 6 Per-line cap after an unnamed credit (Low) | **Partly** | `gstLineRemaining` now subtracts a share of unnamed credits, but by today's weights, not the server's stored spread. See finding 4. |

### 2. d857255c - twoco notes

| Note | Result |
|---|---|
| 1 Limit cell | **Fixed.** With two or more company folios the Limit cell is blank (`null`) on both sides. Each over-limit folio gets "folio C Name: balance X, limit Y, over by Z" in the exception text. `rupeesText` and `Rupees` use the same format (en-IN, no decimals on whole rupees, else 2). The limit printed is the company's limit and "over by" is balance − (limit + own deposit) on both sides. |
| 2 Guests total | **Fixed.** Distinct guests over the rows shown (`Set` / `HashSet.UnionWith`), on both sides, with a test on each side. |
| 3 `CompanyFolioCreditAsync` ignores `folioId` | **Fixed** (comment naming `UX_folio_one_per_company`). |
| 4 `SF_COMPANY_TWICE` wording | **Fixed.** The server reads the company's current account name before `EnsureCanOpen`. The lock order is unchanged (stay first, then company). |
| 5 Unused helpers | **Fixed.** `HighBalanceSplitReasons` / `HighBalanceSplitOverBy` are removed, and a repo grep at f5b5b044 finds no caller. |
| 6, 7 | Info, nothing to fix. The lock JSON is in version order after the merge (4953, 4957, 4961, 4962). |

**The `SfTwoCompaniesTests` correction (f5b5b044).** d857255c added `Assert.Contains("folio C ", exception)` to `SF2B_TWOCO_R6_R8_reports…`. In that test both companies have a Rs 5,00,000 limit (`OpenTwoAsync(limitX: 50_000_000, limitY: 50_000_000)`), and B holds Rs 9,450 and C Rs 1,260. Neither folio is over its limit, so the exception text carries no per-folio line and the assertion could never pass. The orchestrator's `DoesNotContain("over by", …)` states exactly that. **The correction is right.** The over-limit wording itself is pinned in `MeasDailyRulesTests` and the prototype twoco test (end-to-end server gap: finding 8c). It also shows the lane did not run that integration test before committing.

### 3. 357aca08 - merge of meals20 into twoco

- **Server code is an exact auto-merge.** Conflicts were only in SF-CONTRACT.md, the prototype `folio-split.ts` (domain), `groups.ts`, `handlers/folio-split.ts` and `migrations.lock.json`. `FolioRouting.cs` and `CatalogueCommands.cs` equal parent 2 (meals20). `CompanyFolioPostingGuard.cs` equals parent 1 (twoco). `BillingService.cs`, `money.ts` and `handlers/folio.ts` auto-merged; I read the merged discount and company-credit paths, and nothing overlaps.
- **Posting guard, prototype.** `sfAfterCommand` keeps twoco's loop over `sfCompanyFolios(b)`, and meals20's plan-line exemption is inside the loop, so it applies on every company folio. The night-command `continue` is above the loop. Right, apart from the over-wide exemption key (finding 2, which came in with meals20).
- **Posting guard, server.** `BeforeAsync` returns one watch per live company folio, in company-id lock order. The plan line's exemption on the server is structural: `PostMealPlanNights` never calls the guard. So the exemption holds for every company folio by construction. A bundled plan line follows its night to whichever company folio holds it, unguarded, like the night. The server routing does not depend on the number of company folios (routes are exclusive).
- **groups.ts:** both imports are kept; meals20's `sfFolioExposure` body sits under twoco's per-company `sfStayExposureFor`, which calls it per folio. Right.
- **folio-split.ts:** `SF_REASONS` is the union of both lanes' reasons; twoco's comment is kept. Nothing is duplicated.
- **Lock:** 4957, 4961 and 4962 are in version order; the tool says "in step"; hashes match.
- **SF-CONTRACT:** finding 6 (explanations dropped from the Errors line). §3 and §7 are a correct union.
- **Nothing resolved to one side wrongly in code.**

### 4. b1b6681d - stage 1 merge-audit fixes

| Stage-1 finding | Result |
|---|---|
| 1 Charge moved without its discount (Medium) | **Fixed for the source folio.** `sfMoveLeavesDiscount` and `EnsureNotLeavingDiscount` compute the same thing: live lines of the source after the move must not net below 0, and no live discount may be left without a live charge at its rate. The meals20 merge adds "a linked discount is stranded when its own charge leaves", on both sides. Both run at the request and at the approval (prototype `sfMoveCheck` in `sfMoveRun`; server `PlanAsync`). One reason, the same words, tests on both sides. **Target folio not covered:** finding 1. |
| 2 Move link by role, statement rows (Low) | **Fixed.** `BillingQueries` takes `asOriginal ?? asReversal ?? asNew` for the note; `movedFrom` comes from `asNew` and `movedTo` from `asReversal`. `ChargeMovesAsync` has `ORDER BY m.move_id`. A plain reversal of a moved-in line now prints with it (`DocumentBuilders.cs`). An SQL test covers move and move back; 2(b) has no test (finding 8b). |
| 3 Lock order in `ApplyDepositAsync` (Low) | **Fixed.** An unlocked peek finds the stay, then the stay is locked before `FolioAsync` locks the folio. |
| 4 Wording of `SF_MOVE_LOCKED_PERIOD` (Low) | **Fixed.** The prototype now uses the server's words, including `financial year 2026-27` (`accFyOfDate` gives the same `yyyy-yy` shape as `LockedFyAsync`). |
| 5 Tests (Low) | **Fixed.** Separate prototype tests for a locked day, a locked GST month, a locked year (named), a past closed-but-unlocked day that moves, and today's closed day (`DAY_CLOSED`). The server asserts `details.reason` `SF_FOLIO_UNKNOWN`. |
| 6 Contract Errors list, `sfFolioHasLines` doc (Low) | **Fixed.** |
| N1 `toFolio` on the synced approval | **Fixed.** `ApprovalView.ToFolioLetter` from `bill.charge_move_request`; the sync maps it to `meta.toFolio`; the approval row shows "Move charge to folio B". Server and sync tests. |
| Folio emptied by moves gets no Rs 0 invoice | **Holds.** Prototype `sfFolioHasLiveLine` (a reversal with `movedTo`, or an original that has one, is not live) and server `FolioHasLiveLine` (charges in no `charge_move` pair) give the same answer, including move and move back. b1b6681d only corrected the `sfFolioHasLines` doc comment. |

## Cross checks

- **Same answer on both sides.**
  - The refusal codes and words of every fix match.
  - The exceptions are findings 1 and 2 (target net, and the moved plan line under D7), findings 4 and 7 (prototype caps) and finding 5 (server-only extra plan line).
- **GST per line, own snapshot.**
  - Bundled lines carry the composite slab.
  - Separate lines carry the food rate.
  - A named discount or credit carries the named charge's `taxBps`.
  - Moves copy `taxBps` and tax exactly.
  - Tax is computed per line, half away from zero, symmetric for negative amounts.
  - No posted snapshot is recomputed anywhere in the four commits.
- **Stay tax = unsplit control.**
  - Asserted for CP on both sides (prototype FIX1: stay tax and total equal to a no-split control; server: one composite supply on B at 18 %).
  - Moves are reversal + identical line, so the stay total is unchanged.
  - Finding 1 does not change the stay total, only how it is split between folios.
- **Changed existing assertions, all right:**
  - eaee8d48, `SplitFolioTests` and `SplitFolioMeals20Tests`: `bool` → `MealPlanLine` (true → Separate, false → None), mechanical.
  - eaee8d48, `stream-sf2b-move` approval re-check: the discount now names `lastLine`. This is a consequence of fix 5: moved-away room originals no longer count as a room night, so the folio is mixed and an unnamed discount is refused. The test now exercises the linked path of the same re-check. The unlinked stage-1 rule is still covered by the request-time test and by `SplitFolioMoveTests`.
  - eaee8d48, `sync-sf2b-meals20` 7201 → 7202: this is fix 2 itself.
  - d857255c, `stream-sf2b-twoco` and `MeasDailyRulesTests` strings and limit: note 1.
  - d857255c, `SfTwoCompaniesTests` limit → `Null`: note 1. Its added `Contains` was wrong and was corrected (see above).
  - b1b6681d, `stream-sf2b-move`: one test split into five, and the `DAY_CLOSED` assertion moved into its own test.
  - **No test was weakened or deleted to make a fix pass.**
- **Migrations.**
  - 4957: guarded DROP / CREATE.
  - 4961: `COL_LENGTH`, index guard, `CREATE OR ALTER TRIGGER`.
  - 4962: `COL_LENGTH`, `WHERE … IS NULL` backfill, index guard.
  - All three are idempotent and in the lock with correct sha256.
  - 4961 and 4962 are in `Hcc.slnx`; **4957 is not** (finding 3).

## Not verified

- No server build or test was run. Every server claim is by reading, including the server half of findings 1, 2, 4 and 5 (that the move is refused by the guard, that check-out rolls back on a negative folio, the stored spread of an amount credit, and the plan-night candidate after a move). HANDOFF's merged-head counts (Billing 119, Invoices 63, Groups 51, Integration F8 + Sf 65) were not re-run.
- Whether the prototype UI always sends `folio` with `lineId` (finding 7b).
- Whether the server's plan-night run ever covers a past date after a move or re-post (finding 5 needs it).
- No phone, theme or document-render check of the blank Limit cell (null in xlsx / pdf exports).
- The meals20 finding 3 estimate is being built in the working tree and was not looked at.

## Summary

**Verdict: FIX.** 8 findings: **High 0, Medium 2** (1 target folio below zero after an `alsoMove` discount; 2 prototype D7 exemption also covers a moved plan line), **Low 6** (3 `Hcc.slnx` missing 4957; 4 per-line cap after an unnamed credit; 5 server plan line for a moved night posted before the plan; 6 contract text lost in the merge; 7 prototype reasoned-discount caps and default folio; 8 test gaps). The commits close everything they were asked to close, except meals20 finding 6, which is partly fixed (finding 4). The `SfTwoCompaniesTests` correction is right.
