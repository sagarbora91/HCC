# Fix round 9 (APK v31 defects D31-1 … D31-8): done

Branch `claude/fix9`, cut from `claude/sf3` = `27b102eb` (APK v31 merged). Builder: Sonnet 5.5, 23 Dec 2026. Fictional data. **No migration, no new permission, no SCHEMA change.** Nothing merged; `claude/sf3` and `main` untouched. Temp files on E:. Source of the defects: `05 Delivery Evidence/Acceptance/APK_v31_Emulator_Report.md`.

## Item 1 · D31-3 (money rule): a night that will post free adds no room money to the exposure

**Wrong:** `grpBookingExposure` and `sfFolioExposure` (`03 Prototype/src/domain/streams/groups.ts`) added `b.rate` + GST for every night not yet posted, also for a night that will post free (Rs 0 on folio A). The figure feeds the company limit, so a free stay could get a valid charge refused (probe: limit Rs 1,000, free stay of 3 nights: "this split folio needs ₹9,450").

**Changed (prototype):** `groups.ts` decides "is this night free" with `csNightOn(b,d)`, the very function `addNight` in `services/mock/commands.ts` uses (scope and from-date included). A free night adds no room money; its meal plan is still counted exactly as `csPlanNight` posts it: a bundled plan becomes its own food line at `gstForFood` (counted with the extras route), a separate plan is the line as it is. `grpBookingExposure(withPlan=false)` (the group ledger's member estimate) skips the room money too.
**Changed (server):** `SqlCompanyCreditStore.cs` (unposted nights query: skip a night whose last complimentary record with `from_date <= night` is `set`, the rule of `InForceRecordAsync`; plan query: a bundled plan on a free night is counted as a separate (extras-route, food-rate) plan). `SqlGroupStore.cs` (group ledger nights: rate 0 for a free night, so the member estimate never falls back to the nightly rate). The server's single-stay and group estimates both went through these two queries, so both are covered. `GroupEstimate.Exposure` itself is unchanged.

Exposure of the company folio / stay, prototype, rate Rs 3,000 a night, 3 nights (figures in rupees; **before = 27b102eb, after = this branch, same test run with the old `groups.ts`**):

| Case | Before the fix | After the fix (before posting) | After the nights post |
|---|---|---|---|
| free, no plan, company folio B | 9,450.00 | 0.00 | 0.00 |
| free, separate plan MAP | 11,812.50 | 2,362.50 | 2,362.50 |
| free, bundled plan CP | 10,395.00 | 945.00 | 945.00 |
| free, capped folio B (cap 2,000) | 6,300.00 | 0.00 | 0.00 |
| free from night 2, folio B (tonight posted on A at check-in) | 6,300.00 | 0.00 | 0.00 |
| free, single folio (account link) | 9,450.00 | 0.00 | 0.00 |
| ordinary stay, folio B (control) | 9,450.00 | 9,450.00 | 9,450.00 |
| ordinary, MAP / CP / capped (control) | 11,812.50 / 10,395.00 / 6,300.00 | same | same |

(The two "free" rows with a plan: the plan money is the meals, charged on a free night, equal before and after posting.) Free from night 2 on a single folio: Rs 3,150 (tonight, posted), before = after. **Server** (`Fix9FreeNightEstimateTests`, over HTTP on SQL Server, stay of 3 × 3,000 + 5 %): ordinary 945,000 paise unchanged; free 0 (the old SQL counted 945,000); free with a separate plan on B `extras` 63,000; a bundled plan with only `room` on B 0 and with `extras` on B 63,000; capped free folio 0 and a Rs 590 laundry charge fits a Rs 1,000 limit. I did not run the server tests against the old SQL; the "before" for the server is the old query read as written.
**Tests:** prototype `tests/sync-zz-fix9.mjs` (D31-3 block, 8 tests: the figure before posting equals the figure after, for each case, plus an ordinary stay to the paisa, plus "a charge that fits the limit is accepted" where the old code refused it); the 77 existing tests of meals20, cap, f8e-r8 and twoco still pass. Server: the three tests above.

## Item 2 · D31-2 `csCoveredNights`

**Wrong:** with no posted free night it fell back to every night the record covers, so a night already charged to the company was counted free (HCC-1046 "2 · ₹9,000", true 1 night).
**Changed:** `comp-stay.ts` `csCoveredNights`: a night with a live charged room line (not reversed, not a rest line, amount above 0) is not covered. The folio note and the Stop dialog both read it. The server has no such count (grep of Groups, Billing, Reporting: none).
**Tests:** the HCC-1046 (Rs 4,500) and HCC-1048 (Rs 3,000) cases (1 night, charged: 0 nights and ₹0, was 1), the case with another posted free night (count = posted free nights, a charged night never adds), and the whole-stay fallback before any night posts (3 nights, ₹9,000).

## Items 3 and 4 · D31-7 and D31-4: one wording of a charge move

**Wrong:** the Approvals page showed "line-move", the amount and the reason; Rs 3,000 next to "Keep the night free" read as a charge. The Move dialog said the whole memo goes to the company although a cap applies.
**Changed:** new `src/domain/streams/folio-move-text.ts`: `sfCompChargeSplit` (company share = `sfCapShare(sfCapOn(...), rate)`, rest on folio A, tax by `gstLineTax` at the slab of the full night: the functions that post it, no new arithmetic), `sfCompChargeWords`, `sfKeepFreeWords`, `sfMoveRequestText`. Used by `features/admin/ApprovalsAudit.tsx` (row and detail: request name, charge and target folio, choice, amount), `features/folio/modals.tsx` (the folio's own list; the old inline wording is gone) and `features/folio/SplitMove.tsx` (the choice and the info note). A kept-free move shows "value not charged ₹3,000"; "Charge the company" shows "₹1,500 + GST ₹75 on folio B, ₹1,000 + GST ₹50 on folio A (GST at the 5 % slab of the full night)". Server approvals work too: the helper reads only `target`, `meta.toFolio`, `meta.compChoice` that `wire.ts` already maps.
**Tests:** the cap case Rs 1,500 on B / Rs 1,000 on A with the real move posting the same amounts; free and charge approval texts; a server-shaped approval gives the same text; an ordinary line keeps its amount; a source test that all three screens use the helper.

## Items 5 to 8 · phone and tablet screens

- **D31-1:** `mobile.css:62` and `m-accounting2.css:55` gave every `.form input` (tick boxes too) 48 px of height; `hall.css:52` also did for `.inline`. `hall.css` now excludes checkboxes and radios; `y-scrfix.css` makes a tick box 24 px inside its `checkbox-line` label (the 48 px tap area). Measured in the browser at 360 px: boxes 24 × 24, labels 297 × 51 and 297 × 48, no sideways scroll. Hall sheets: their own rule is only narrowed to non-tick-box inputs (a hall tick box inside a `.form` is now 24 px in its label too, as Split bill's; I did not open the hall sheets).
- **D31-5:** new `src/app/keyboardFocus.ts` (installed in `main.tsx`): while the visible area is 420 px or less, a focused field is centred (`scrollIntoView block:center`), once on focus and again when the visual viewport resizes. Browser check (simulated: a 127 px scroll area in a 412 px high window): the 48 px field ends at 40 to 88 inside 0 to 127, fully visible. Not run on a phone with a real keyboard.
- **D31-6:** `.cfg-hublink` wraps (`white-space:normal`, `max-width:100%`). Measured at text 1.3: 360 px link 16 to 344, 74 px high (two lines); 412 px link 16 to 397; no sideways scroll. (Before: ends at 453 px of 412.)
- **D31-8:** under `@media (pointer:coarse)`: `.modal table td .text-btn` 48 × 48 minimum, `.fbk-sheet textarea` 48 px. The browser here has no touch pointer, so the rule was injected without the media query: the Correct button in the folio modal measured 48 × 48 and the modal did not scroll sideways at 800 px; a Move button (split stay only) was not opened. The textarea was not measured.

**Tests:** `sync-zz-fix9.mjs` source tests for the four rules (no hex colour in the new CSS) and the pure `shouldCentre`.

## Checks

Run through the lock (label fix9), temp on E:, pushed before the long runs:

| Check | Result |
|---|---|
| `npx tsc --noEmit` | clean |
| `npm run build` | OK (5,283 KB) |
| `npm test` (8 processes) | **3937/3937** (the new file `sync-zz-fix9.mjs` holds 18 of them) |
| themes check / catalogue check | up to date / up to date (128 reports) |
| `dotnet build Hcc.slnx -warnaserror` | 0 warnings, 0 errors |
| `node tools/migrations-lock.mjs` | in step, 264 migrations (none added) |
| Integration: Fix9FreeNight 3, Sf2bEstimate 12, Sf3CompStay 9, F8Tests2Split 9, F8dSplitMoney 6 | 39/39 |
| Groups (whole project; the SQL change reaches `SqlGroupStore`) | 59/59 |
| `git diff --shortstat 27b102eb HEAD` and `--ignore-cr-at-eol` | equal |

Server projects not run: Billing, Stays, Invoices, Reporting (no code of theirs changed).

## Not verified / found, not fixed
- No emulator or tablet. Screens measured in the browser at 360, 412 and 800 px (text 1.0 and 1.3 for the link only); 915 × 412 only for the keyboard simulation, not the paper entry itself.
- Server D31-3: tests run only against the new SQL.
- Found, not fixed: the server's `GroupEstimate.Exposure` counts nothing for plan money on free nights of group members (the member estimate never counted plans: unchanged); the hall sheets' tick boxes inside a `.form` were 48 px high like Split bill's and are now 24 px (not opened).

---

## Audit corrections A, B, C and D32-1 (second part of round 9)

### A (HIGH): stopping a free stay is checked against the company limit
**Wrong:** after D31-3 a free stay adds 0 to the company folio, so opening the folio passes; stopping the free stay then raised the exposure to the full rate with no refusal. Server: `StayComplimentaryService.ApplyAsync` took the guard's "before" figure after inserting the revoke record, so before = after. App: `sfAfterCommand` skipped the check because a revoke with no posted free night adds no line on B.
**Changed:** server: `d7` (the guard's "before") is taken at the top of `ApplyAsync`, before `InsertRecordAsync`, for a revoke only (a set can only lower the exposure). App: `handlers/folio-split.ts` `sfAfterCommand` runs the company-limit check when the stay's complimentary log gained a `revoke` record (direct, or through its approval), `revoked` in the skip condition. Same rule as today: refused, no override, nothing saved (the transaction / the draft state is dropped), an approval stays pending, a change that does not raise the exposure passes.
**Tests (both sides):** limit Rs 1,000, 3 free nights not posted: the revoke is refused by Manager and Owner with "this split folio needs ₹9,450", no record added; the same with one free night already posted; a revoke within the limit passes; a revoke through an approval is refused when the approver decides it and the approval stays Pending (server: status Pending, app: the state passed in is untouched). Server: `Fix9FreeNightEstimateTests.AuditA_*` (3, over HTTP on SQL Server).
**Unsplit company stay (corrected after the re-check):** my first answer left it unchecked, but D31-3 itself had opened the gap (linking a free stay to the company passes at exposure 0). Now a revoke of a free stay that belongs to a company WITHOUT a company folio is checked with the company-credit check that already guards a company booking: server `StayComplimentaryService.ApplyAsync` (the 'before' exposure is read ahead of the record, then `CompanyCreditCheck.ChangeAsync` after; `CompReservationRow` carries the company id, `ICompanyCreditGuard` is an optional constructor parameter); app `handlers/comp-stay.ts` `csApply` (`grpExposure` before, the `creditCheck` rule of `reservations.ts` after). A stay with a company folio is checked only by the folio guard, never twice. Refused: no override, nothing saved, an approval stays pending; within the limit it passes; a stay without a company is untouched. Tests both sides: refused directly (Manager, Owner) and through an approval, within the limit passes, no company untouched. The in-house RATE INCREASE on an unsplit company stay stays unchecked (older, to the owner); a test documents it.

### B (MEDIUM): the choice survives the execution of the move
**Wrong:** `sfMoveRequestText` needed `isCompNight`, but executing the move reverses that line, so an executed "Keep the night free" read "Move a charge to folio B · ₹2,500" with no choice.
**Changed:** `folio-move-text.ts`: a free-night move is recognised by `meta.compChoice`, or by a Rs 0 line with a memo (a reversed line keeps its memo); the value comes from that memo, or from the approval's own amount when no line is loaded (a free night's approval carries its memo). An executed "charge" is worded from what was really posted (the line that names the original, plus its rest line), so a cap lowered later does not change the words; a pending or rejected one from the cap in force now. With no booking loaded the choice is still shown.
**Tests:** both choices × with and without a cap × pending, executed, rejected (the same words in all three states, the executed charge matches the posted amounts); the cap lowered after execution leaves the words unchanged; no booking loaded.

### C: two missing tests
- Server group estimate (`SqlGroupStore`) with a free member night: `GroupsSqlTests.Member_estimate_counts_no_room_money_for_a_night_that_will_post_free` (an approved record inserted for HCC-1044's stay: its estimate falls, its posted net and the other member's estimate are unchanged to the paisa).
- D31-2 with one night charged to the company and the later nights not posted yet: covered = the 2 later nights (₹6,000), the charged night not counted.

### D32-1: the "Make complimentary" box and the stop dialog
**Wrong:** the box counted every night from today to departure whatever "Applies from" said (HCC-1047, "Next day onward": box 2 nights / ₹4,000; after the approval the folio says 1 night). "Stop complimentary stay" showed the covered count and ignored "Applies from" too.
**Changed:** new `domain/streams/comp-window.ts` (no import circle: it needs `stay-rate.ts`, which imports `comp-stay.ts`): `csWindow` (a stay that has not arrived starts at its arrival whatever the scope says; nights on a closed day do not count), `csSetPlanOf`, `csRevokePlanOf`. `csCheck` (`handlers/comp-stay.ts`, so the command and its approval) and the dialog (`features/folio/CompStay.tsx`) both call it. The stop dialog now says "Nights charged again: N · ₹X plus GST at the agreed rate": the nights of the chosen window that are free now (a posted Rs 0 night, or a night the record still covers that has no charged line). `csCoveredNights` has ONE meaning now: every night that is posted free (at its memo) or covered by the record and not posted yet (at the agreed rate), never a charged night; the old "posted free nights only once one is posted" switch is gone (it gave 2, 1, 2 across the first night audit). No existing test or decision wanted the posted-only count: the one test of it (`stream-sf3-compstay` screens F1) asserts the "nothing posted" case, which is unchanged. The note's suffix "posted by the night audit" now shows while any covered night is still unposted.
**Tests:** for each of the three "Applies from" choices, in house (tonight posted and not posted; fixture stay HCC-1047) and not yet arrived: the box's number and value before saving equal the folio note after the approval; for stopping: the nights announced equal the drop in the covered count (the nights charged again); the HCC-1047 "Next day onward" case (1 night, tonight charged at the agreed rate); the 2, 2, 2 case; a source test that the dialog and the command use the shared helper. Not run: HCC-1046 on the real fixture with a company-charged night (covered by the D31-2 tests).

### Checks (this part)
Through the lock, temp on E:, pushed before the runs (the full `npm test` was not repeated, as agreed: the gate runs it):

| Check | Result |
|---|---|
| `npx tsc --noEmit` | clean |
| `npm run build` | OK (5,284 KB) |
| prototype test files touched or near them (fix9, fix6-8 paper files, sf3-compstay x2, sf2b move / cap / meals20 / twoco / grpsplit, f8e-r8, fit-folios-appr, mobile-admin) | 220/220 |
| `dotnet build Hcc.slnx -warnaserror` | 0 warnings |
| `node tools/migrations-lock.mjs` | in step (no migration) |
| Stays | 116/116 |
| Billing | 181/181 (incl. StayComplimentary 23) |
| Integration: Fix9FreeNight 6, Sf3CompStay 9, Sf2bEstimate 12, F8Tests2Split 9 | 36/36 |
| Groups (whole project, 1 new) | 60/60 |

### Open (listed, not changed, as asked)
- A move with a discount shows the approver the sum of the absolute amounts (Rs 1,000 with Rs 100 off shows Rs 1,100; net is Rs 900). Older than this round.
- "Charge the company" beyond the limit: the app refuses it, the server skips the check. Older than this round.
- Unsplit company stay: only the in-house RATE INCREASE is unchecked, on both sides (a Confirmed booking is checked; a revoke is checked since the re-check).
- Make / Stop complimentary value with two rates: the app re-posts a stopped night at the agreed rate (app 5,000 in the example), the server at the night's memo (server 4,500). Older difference, not changed.

### Re-check corrections (after the second part)
1. **Unsplit company stay: a revoke is checked** (see A above): server `StayComplimentaryService`, `SqlStayComplimentaryStore` (company id), app `handlers/comp-stay.ts`.
2. **Value in the Make complimentary box with different rates:** `comp-window.ts` `csSetPlanOf` now values a posted night at its posted amount (with the rest line of a capped pair) and the others at the agreed rate (tonight posted at 2,000, new rate 2,500 from tomorrow: 4,500, as the folio note and the server memo say; it said 5,000). The Stop box keeps what the app really charges (the agreed rate for every night). Nothing posted is changed; `csCheck` still records `rate x nights` as before. Test with two rates (box = note after approval, stop = nights x the new rate).

### Checks (re-check corrections)
Through the lock, temp on E:, pushed before the runs (no full `npm test`, as agreed):

| Check | Result |
|---|---|
| `npx tsc --noEmit` / `npm run build` | clean / OK (5,284 KB) |
| prototype test files touched or near them (fix9, fix8 paper, sf3-compstay x2, sf2b move / cap / meals20 / twoco, f8e-r8, company-credit, fit-folios-appr) | 183/183 |
| `dotnet build Hcc.slnx -warnaserror` | 0 warnings |
| Stays | 116/116 |
| Billing StayComplimentary | 23/23 |
| Integration: Fix9FreeNight (8, incl. 2 new for the unsplit stay), Sf3CompStay 9 | 17/17 |

---

## Phone gaps found by the v32 emulator test (app only; `claude/fix9` fast-forwarded to `claude/sf3` 606ce647 first)

### 1. D31-7 on the phone (S3)
**Wrong:** the phone has its own Approvals page (`mobile/admin/Approvals.tsx`, `MaApprovals`); its card showed only the raw kind ("line-move"), the amount and the reason.
**Changed:** `RequestCard` uses `sfMoveRequestText`: the title is the request's name ("Move a charge to folio B"), the right-hand figure is the words ("value not charged ₹2,500" / "charged ₹1,500 + GST to folio B"), and the card gets two rows, "Charge" (line and folios) and "Choice" (the choice with its meaning in money). `.ma-card-top .ma-amt` may wrap (it was `nowrap`).
**Other lists of approvals, searched:** the phone folio's Requests tab and the phone Folios list already use the shared `FolioApprovalRow` (fixed in the first part of this round). Read-only lists that still show the raw kind capitalised ("Line-move"): the day-closing blockers and the assistant's pending list (`approvalKindLabel`, `closing.ts` line 205) and the Owner digest count ("line-move 1", `digest.ts`). None of them lets a person approve (they only name the request and link or count), so I did not touch them. Overview shows only a count.
**Tests:** `renderPhoneApprovals` renders the real `MaApprovals` for a Reception request (free and charge, with a cap): the card names the move, the folio, the choice and the money, and no longer contains "line-move" (it did before).
**Measured (browser, injected card with the real texts and CSS):** 360 px: amount 168 to 345 inside the card 0 to 360, two lines, no overflow; 412 px: 192 to 398 inside 0 to 413.

### 2. D31-5 on the phone, real keyboard (S4)
**Wrong:** sideways with the keyboard open (127 px visible) the paper page's own layout (FIX5 D30-2, `y-paper.css`) kept the app bar fixed and every panel at a fixed height: the form's scroll area was 12 px, so `scrollIntoView` had nothing to scroll.
**Changed:** `y-paper.css` new block `@media (orientation:landscape) and (max-height:200px)`: the shell stops being one fixed screen, the app bar scrolls with the page, and the sub-screen rail, panel, form and its action bar take their natural height; the whole page scrolls and `keyboardFocus.ts` centres the focused field. `y-scrfix.css`: `@media (max-height:200px)` the sticky action bar of every phone sheet (`.modal.m-sheet .modal-actions`) and of fit forms is static, so it never covers the focused field.
**Measured (browser, phone shell forced at 915 px, visible height 127 px):** Paper re-entry, Outage tab form (the same `fit-form` frame as the invoice entry): no inner scroller left, the document scrolls (506 px); all six fields end fully visible (40 to 88 or 79 to 127) when focused. Split bill sheet (a `.m-sheet`): the four fields end at 46 to 94, `elementFromPoint` at their centre is the field itself (before, the sticky action bar at top 54 covered them), action bar `position:static`.
**Not measured:** the real "Number on the paper" entry form (it needs a stay checked out on paper, which I could not set up in the demo state without a long script) and a real keyboard; the page is the same frame as the Outage form.

### 3. D31-1 follow-up: Room / Extras rows of a saved folio (S4)
**Wrong:** `.sf-folio-edit .sf-routes label.checkbox-line` (folio.css) is `white-space:nowrap` with no height: 22 px.
**Changed:** `y-scrfix.css`: on a phone sheet the row is a 48 px flex label with the 24 px tick box beside its words.
**Measured (browser, 360 px, saved company folio created in the demo):** Room label 68 × 48, box 24 × 24 on the same row; Extras the same; no sideways scroll. 412 px not re-measured (same rule, no width dependence).
**Tests:** source tests pin the rules (saved-folio rows, short-height frame, wrapping amount).

### Checks (this part)
`tsc` clean, `npm run build` OK, `themes --check` up to date; test files `sync-zz-fix9` (39), mobile-admin, mobile-money, paper fix4 / 6 / 8, fit-folios-appr and the three css-tokens, themes and sf3-themefix files: 185/185. No server change, no emulator started, nothing heavy outside the lock.

---

## D32-10: stopping a free stay of a block member (S3)

**Wrong (app):** `csApply` took the company only from `x.company.account`; a member of a bill-to-company group block has none, so the stop of its free stay was never checked (HCC-1044, block GB-1, company CO-1, limit ₹67,000: ₹66,400 before, ₹70,600 after, accepted).
**Changed (app):** `handlers/comp-stay.ts` finds the companies the way `grpExposure` counts the stay: every company for which `grpCompanyBookings` lists the booking (its own account AND the bill-to-company block it belongs to), minus a company that has its own company FOLIO on the stay (that one is checked by `sfAfterCommand`, so each company is checked once). So a split block member is covered too: folio A reaches the block's company and is checked here; a second company's folio is checked by its own limit in `sfAfterCommand`. `before` is taken ahead of the record, `after` read after, the subject is `sfStayExposureFor` (the same figure `grpExposure` uses): refused only when the stop raises that company's exposure beyond its limit, no override, nothing saved, an approval stays pending.
**Tests (app, `sync-zz-fix9.mjs`, 4):** HCC-1044 with the figures (the stop raises the exposure before → after; a limit one rupee under it refuses for Manager and Owner, nothing saved); exactly at the limit passes; within passes; a block billed to the guests (no company) untouched; through an approval refused and pending; a split member with a second company (block company too small: refused naming it once; second company's folio too small: refused naming it; both fine: passes).
**Server (checked, no code change):** the server's company exposure (`CompanyCredit` estimate) leaves a member of an OPEN group master out of the company's open stays and counts the group only through its MASTER (routed lines); the reservation's own `company_id` is empty for a member. Stopping the free stay re-posts the nights on the member's own folio and does not move the company's figure; the figure moves when those lines are routed to the master (`ApplyGroupRouting`), which the credit guard already refuses beyond the limit (`CompanyCreditSqlTests`). So on the server the exposure is the same before and after the stop (measured 0 → 0 on the Groups world with a ₹10 limit) and a refusal at the revoke would be wrong. I wrote a first version of a group-company check in `StayComplimentaryService` and removed it again when the measurement showed no change to check. **Difference to know:** the app counts an unrouted member stay in the company's exposure (so it checks at the stop), the server counts it at routing: older difference between the two models, not changed here.
**Tests (server, `Fix9BlockMemberRevokeSqlTests`, 3):** the stop of a free block member passes at a ₹10 limit and the company figure is unchanged (documenting the model); through an approval it passes the same way and the approval executes; a group not billed to a company account is untouched.

### Checks (D32-10)
Through the lock, temp on E:, pushed before the runs:

| Check | Result |
|---|---|
| `npx tsc --noEmit` / `npm run build` | clean / OK (5,287 KB) |
| prototype test files touched or near them (fix9 44, sf3-compstay x2, sf2b grpsplit / twoco, company-credit, mobile-admin, css-tokens a-c) | 160/160 |
| `dotnet build Hcc.slnx -warnaserror` | 0 warnings |
| Groups `Fix9BlockMemberRevokeSqlTests` | 3/3 |

### D32-10 follow-up (second request after the restart)
1. **False refusal for a split block member (app).** `csApply` checked the exposure before `sfAfterCommand` stamped the folio on the re-posted night, so with `room` routed to the second company's folio B (no cap) the night counted on folio A for the block's company and was refused although the true figure did not rise. `comp-stay.ts` now stamps the folio on the new lines first with `sfNewLineFolio`, the function `sfAfterCommand` uses (only for a split stay with companies to check). Tests: room on B: not refused, block company's figure unchanged, re-posted nights on B (this test FAILS with the stamping line switched off: "limit ₹66,400, already used ₹66,300, this booking needs ₹4,300"); room on folio A and the limit at the current figure: refused.
2. **Server test with routed charges.** `Server_with_routed_charges_...`: the member's posted night is routed to the master (baseline 4,200 above 0); the revoke leaves it unchanged; after the revoke a laundry line re-routed to the master at a limit equal to the baseline is refused and nothing is routed. No server code change.
3. **Phone Approvals title** is shown as written (the `ma-cap` capitalising class applies only to the raw kind fallback).
4. **`groups.ts` comment** corrected: the figure is the prototype's; the server does not count a block member's unposted nights before routing.

### Difference to know
The app counts the unposted nights of a member of an open group master in the company's exposure (`grpExposure`); the server counts such a member only through the master (lines routed to it). So the app checks a stop at the revoke; the server checks at routing.

### Open (added)
- The server does not count unposted nights of group members in the company's exposure (DEC-076), the app does: the owner decides which model is right.
- With a capped folio B, the rest of an unposted night may not count for the block's company in the app (suspected, older, not checked).
