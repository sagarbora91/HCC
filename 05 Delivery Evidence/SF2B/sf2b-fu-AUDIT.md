PASS WITH NOTES

# Audit: SF2B lane `fu` (cap screen, missing cap tests, `SF_FOLIO_INVOICED` on the server)

- Auditor: Opus, read-only (no npm, dotnet, fit tool or test run; nothing written in the worktree). Date 17 Dec 2026.
- Range: `git diff 68f8b9e5..1b82d6bf` in `E:\Projects\HCC\worktrees\sf2b-fu` (commits 2cf240c4 "cap screen… SF_FOLIO_INVOICED on the server (untested yet)" and 1b82d6bf "WIP from earlier run").
- Measured against `02 Planning/agents/SF2B-CONTRACT.md` §4.7, and §4.5 / §4.6 where 4.7 leans on them.
- The builder is still running checks, so no DONE file exists yet. Its claims (test counts, mutation checks, fit tool output) could not be checked. See the last section.

## Summary

| Area | Result |
|---|---|
| Scope | Within the lane. Files changed: `Split.tsx`, `SplitLogic.ts`, `BillRouting.tsx`, `routing.ts`, `v22-fixes.css` (`/* SF2B-FU */` block only), one `throw` in `BillingService.cs`, SF-CONTRACT §3 row, new tests, and 13 evidence PNGs. No migration, permission, SCHEMA, golden, handler or sync change. `SplitFolioRules.cs` is not changed: the SQL route of point 3 was used, which the brief prefers. |
| Line endings | No flips. Every changed file is CRLF before and after, line for line (the CR count equals the line count for all 12 text files). `git diff --stat` = `--stat --ignore-cr-at-eol` (761 / 22). `BillingService.cs` is 862/862 CRLF, a one-line change. |
| Who may set the cap | Prototype `sfCanSetCap` = `permission('billing')`. The server commands already require `BillingPermissions.ChargePost`. Both follow DEC-303, with no approval. |
| Input and money | `sfCapInput` accepts ASCII digits only after removing commas and spaces, then paise = rupees × 100 through `sfCapAmountOk` (safe integer, ≥ 100, multiple of 100). Zero, signs, decimals, words, `1e3`, `₹2000` and values above `MAX_SAFE_INTEGER` are `bad` with `SF_CAP_AMOUNT_TEXT`, the same words as the server's `CapAmountText`. A cap above the tariff gives one plain line (rule of the cap lane, unchanged). Clearing sends `null`. |
| Refusals | `SF_FOLIO_INVOICED` now carries `details.reason` on the server. The code stays `INVALID_TRANSITION`: the old `Invalid()` was already `INVALID_TRANSITION`, so the HTTP status does not change. Text and code equal the prototype's `handlers/folio.ts:402`. The order of the other refusals is unchanged by this lane: the amount is checked first on both sides (audited in the cap lane). |
| Readers | No reader code changed. The new tests cover `MeasDailyReportsA`, `RoomWiseRevenueReport`, `SqlCustomerStore` average rate and the trial balance. I read each reader's `night_rest_of_charge_id IS NULL` / flag-2 handling: each test would fail if the cap clause were removed. |
| SQL | No production SQL changed, so no new locking or scan risk. The tests use direct SQL only for set-up. |
| CSS | The block holds tokens only and its class names (`capfld*`, `mf-cap`) are used nowhere else, so nothing leaks to other screens. The phone input inherits `.mf-route-pick input` (48 px, 16 px text). |

## Findings

### 1. should-fix: the phone cannot clear a cap in the same save once the room payer changes
- **Where:** `03 Prototype/src/mobile/frontdesk/BillRouting.tsx:55-57, 74-75` and `routing.ts:56`.
- **What is wrong:** when the room currently sits on a capped company folio X and the user picks another room payer (`samePayer` false):
  - The cap field shows `''` (`samePayer?sfCapText(curCap):''`), so it looks as if there is no cap.
  - "No cap" is disabled because the shown value is `''`.
  - With the field untouched, `capSend` is `undefined`, and the give-back `SF_ROUTE_SET` of X carries no `capPerNight:null`.
  - The command then refuses with `SF_CAP_NEEDS_ROOM`.

  The only ways through are typing something and deleting it, or two separate saves. If the new payer is another company Y and the user types a cap for Y, the single `cap` argument goes to Y, X's give-back still has no `null`, and the save is always refused. The brief asks for "the user clears the cap first, **or clears it in the same save**".
- **Failing case:**
  1. Stay with room on company X, cap Rs 2,000.
  2. On the phone, change the room payer to Guest.
  3. The field is empty and "No cap" is greyed out.
  4. Save → "A per-night cap belongs on a company folio…".

  A second case: change the payer to company Y, type 1500, Save → the same refusal every time.
- **Suggested fix:** keep two separate pieces of state, the clear of the old folio and the cap of the new folio. Either:
  - always put `capPerNight:null` on the give-back of `room` from a capped folio and show one line such as "The cap on <X> ends with this change"; or
  - keep "No cap" enabled while `curCap !== undefined`, and pass `{clearOld:boolean, newCap}` to `mfRoutingPlan`.

  Add a test for X(capped)→guest and X(capped)→Y(new cap) through the real handlers.

### 2. should-fix: the desktop sends a cap from a field the user can no longer see
- **Where:** `03 Prototype/src/features/folio/Split.tsx:63`, the condition `capShown||e.cap!==undefined?cp.send:undefined`.
- **What is wrong:** the second clause only matters when the row is hidden. That happens when an uncapped company folio had a value typed and the user then unticked Room. The typed value is still sent, and the command refuses with `SF_CAP_NEEDS_ROOM`, about a field that has disappeared.
- **Failing case:**
  1. On uncapped folio B, type "1500" in the cap field.
  2. Untick Room and tick Extras.
  3. Give a reason and Save → refused, with no visible cap field.
- **Suggested fix:** send the cap only when `capShown` is true, or clear `e.cap` when Room is unticked on an uncapped folio.

### 3. should-fix: the room-move test checks ADR on a stay that was never moved
- **Where:** `03 Prototype/tests/stream-sf2b-fu.mjs:91-96`.
- **What is wrong:** the brief asks that, after the move, no night is counted twice by `isLiveNight` / `flashKpis` ADR (3 nights, ADR equal to the uncapped control). The test checks `isLiveNight` on the moved stay, which is correct. ADR, however, is compared on two fresh, unmoved stays (`c`, `ctrl`). Line 91 is dead code (`const A=…;void A;`).
- **Failing case:** a reader that double-counted only after a `MOVE` (for example one that joins on the current room) would still pass.
- **Suggested fix:** compute `flashAdr(s)` on the moved stay against a control moved the same way, and delete line 91.

### 4. note: the server early-departure test accepts any refusal
- **Where:** `08 Production/tests/Hcc.Counter.Tests/Sql/StayChangeCapTests.cs:101`.
- **What is wrong:** `Assert.ThrowsAsync<HccException>` for posting the released night passes on any error, including an unrelated one such as a stale version or a missing permission.
- **Suggested fix:** assert the code (and the reason, if there is one) that `PostRoomNight` gives for a date outside the stay.

### 5. note: the flash reader test checks ADR only
- **Where:** `08 Production/tests/Hcc.Integration.Tests/Sf2bCapReadersTests.cs:99`.
- **What is wrong:** the brief asks for "charged-night count 3 and ADR equal to the control". Only the combined ADR of the day (capped plus control = 300,000) is asserted. That does fail if the rest-line clause is removed (it would give 200,000), but the charged-night count is not asserted.
- **Suggested fix:** also assert the charged-nights or rooms-sold cell of the same report row.

### 6. note: the trial-balance test asserts the payer split on `bill.charge`, not on the party sub-ledgers
- **Where:** `08 Production/tests/Hcc.Accounting.Tests/Sql/Sf2bCapTrialBalanceTests.cs` (class comment and last three asserts).
- **What is wrong:** the brief asks that "party sub-ledgers differ only by the split". The builder explains that a charge voucher posts to `1100` whatever the payer, and that the party appears only on the settlement voucher. So the trial balance of the capped stay equals the control's (`Assert.Equal(ctl.Rows, cap.Rows)`), and the split is checked on charge rows instead.
- **Suggested fix:** if that explanation is right, it is a fair substitute. It also means the cap split is not visible in accounting until settlement. The builder must state this deviation in the DONE file. The orchestrator should confirm it with the accounting rulebook. A `RoomyGuard` stub also bypasses the D7 company exposure, which is acceptable for this test.

### 7. note: cleanup items
- `05 Delivery Evidence/SF2B/fu/probe.png` is a leftover probe. It is byte-for-byte the same size (37,271) as `phone-who-pays-collapsed-text1.0.png`. Remove it.
- Commit 1b82d6bf is titled "WIP from earlier run". Squash it or give it a proper message before the merge.
- `v22-fixes.css:80` `.capfld-wide` is never used. Remove it.
- `v22-fixes.css:85` uses the raw token `--c-9a3b2a`. The semantic `--danger-text` reads better. Both are tokens and themes map both, so this is not a rule breach.

### 8. note: wording of the contract row and the summary
- **Where:** `02 Planning/agents/SF-CONTRACT.md:101`.
- **What is wrong:** the SF2B-FU sentence is appended to the `SF_ROUTE_SET` row with no separator ("…to a company folio SF2B-FU (owner…"). The `SF_FOLIO_OPEN` row is not touched.
- **Suggested fix:** add "; " before the sentence, and a short pointer on the `SF_FOLIO_OPEN` row.
- Separately, the summary line reads "cap ₹2,000 a night" (`money()`, the project rule) while the field label reads "Rs". The brief wrote "cap Rs 2,000 a night". This is acceptable, listed for consistency only.

### 9. note: what the new tests do not cover
- The `MfBillRouting` component's `capSend` logic (`samePayer` / `curCap` / the null derivation) is untested. Only the pure `mfRoutingPlan` is tested, which is why finding 1 was not caught.
- No test covers a cap typed on the desktop "Open a folio" form and then submitted through `run()`. The payload helper and the dialog markup are tested, but not the submit path.
- `sfCapInput` has no test for very large input, such as `"99999999999999999"` (rejected by `Number.isSafeInteger`; correct, but unpinned). The server has no upper bound (`CapAmountOk` takes any `long`). Both sides refuse nothing a user could reasonably type, so this is only a pin. The flagged values (zero, signs, decimals, `1e3`, `₹`, words) are covered.

## Checked and correct
- **Desktop row:** shown only on a live, uninvoiced company folio that holds `room` in the edit state or still has a cap. It is never shown on A, a guest folio or an Udhaar folio. The test renders static markup and asserts B shown, C not, and an invoiced folio not. Nothing is offered on A, a guest folio or an Udhaar folio.
- **Open form:** the field appears only for Company with Room ticked. A bad entry blocks submit. `capPerNight` is sent only when it is a number.
- **Change without retyping:** typing the same value as the current cap sends nothing. "No cap" on an uncapped folio sends nothing.
- **Phone plan:** a cap-only change emits exactly one `SF_ROUTE_SET` with the routes unchanged. On a new folio the cap rides on `SF_FOLIO_OPEN`. `null` on a new folio is dropped. When extras change at the same time, the cap merges into that folio's single `SF_ROUTE_SET`.
- **Round trip:** set 2,000 → change 1,500 → clear produces the night lines 2,000/1,000, then 1,500/1,500, then 3,000 on B. Three `NIGHT CAP` audit lines hold the old and new values. Revenue and tax equal the uncapped control.
- **Server SQL test for `SF_FOLIO_INVOICED`:** it is reached through the services. A correction request on the rest line is raised in house, folio B is invoiced, the reservation is set back to `InHouse`, and approving refuses with `INVALID_TRANSITION` and reason `SF_FOLIO_INVOICED`, with the charge count unchanged. It would fail before the change, because there was no `details`.
- **Server room move and early departure:** after a move the pairs stay, and a repeat post adds nothing. The next night is one pair at the cap in force. Early departure leaves the posted pairs untouched and check-out works with B 4,20,000 and A 2,10,000 (2 × 2,100 and 2 × 1,050 rupees; matches 5 %).
- **Trial balance:** 2 vouchers a day capped and 1 uncapped, all balanced. CGST and SGST are 22,500 paise each (Rs 450 tax / 2). 1100 = 3 × 315,000.
- **Fit (DEC-213):** the screenshots exist at text 1.0 and 1.3 for the desktop dialog and the phone card. At 1.3 I saw no shrunk text, and the field sits next to "No cap" (two columns, which collapse to one at ≤ 360 px).

## Could not verify without running anything
1. Whether any new test passes. Commit 2cf240c4 itself says "untested yet", and no DONE file exists.
2. The mutation checks the brief requires (removing `night_rest_of_charge_id IS NULL` / `!l.nightRestOf` per reader). I confirmed only by reading that each test would fail.
3. The output of `fit-screen-check.mjs` and `[FIT]`: whether `sf-split` and the phone card report no `modal-clipped`, `content-scroll`, `page-scroll` or `touch-size` at 1.3. The desktop 1.3 screenshot shows the dialog body scrolling, with the "Open a folio" form below the fold. That layout existed before this lane, but the tool's verdict is needed.
4. Whether the dialog harness in `stream-sf2b-fu.mjs` (an esbuild bundle of `Split.tsx` with a stubbed context) builds. If it fails, that test fails with `dialogError`, so a failure would at least be visible.
5. `tsc`, `dotnet build` with 0 warnings, and the full `npm test` / server suites listed in §4.7 point 5.
6. That the server sync maps `capPerNight:null` to `ClearNightCap` for both phone paths (`clients/sync/money-split.ts`, which is outside this lane and was audited in the cap lane).

---

## Re-check 17 Dec

**Verdict: PASS WITH NOTES. Nothing must be fixed before the merge.**

Scope: `git diff 1b82d6bf..e486526c` (fix commits 81678a58 and e486526c, plus the builder's evidence commits bfc14cf2…de36afe5), `05 Delivery Evidence/SF2B/sf2b-fu-DONE.md`, the server `SplitFolioService.SetRoutingAsync`, prototype `handlers/folio-split.ts`, sync `clients/sync/money-split.ts`, `02 Planning/HCC_Accounting_Rulebook_v1.md`, `agents/SF-CONTRACT.md` (I5) and `agents/SF2B-CONTRACT.md` (4.7 item 11), and `E:\Projects\HCC\worktrees\_tools\heavy-jobs.log`. Everything was read only: no tests, builds or writes in the worktree.

### 1. Findings 1-3

**Finding 1 (phone, room payer change): fixed.**
- `routing.ts:56`: the give-back of `room` from a folio that has a cap now always carries `capPerNight:null`. The `cap` argument is now only the cap of the folio that holds the room afterwards.
- `BillRouting.tsx:55-57`: the field is shown only when the new room payer is a company. When a capped room leaves its folio, a status line says the cap ends ("The cap of Rs N a night on X ends with this change"). The old `capSend` null hack is gone.

Would the new tests fail without the fix?
- `giving the room back…`: the loop over `cap = undefined` asserts `ok[0].capPerNight === null`. The old code set null only when `cap === null`, so this fails.
- The new test `X capped -> Y` (cap Rs 1,500) asserts that the give-back of X carries null. Under the old code that assertion fails, and `apply` would have been refused with `SF_CAP_NEEDS_ROOM`.
- The builder says it ran these tests with `routing.ts` at its old version: 2 of 69 failed. The log agrees: at 13:04:59 the filtered run exited 1, and the runs before and after exited 0.

Can the automatic null clear a cap the user meant to keep? No valid state is lost:
- Under the rule (SF2B-CONTRACT 4.5 §1, `SF_CAP_NEEDS_ROOM`), a cap can only live on a company folio that holds `room`. Once the room leaves that folio, its cap cannot be kept anyway.
- The null is sent only when `room` actually changes payer (`changed` includes `room`), never on an extras-only change, and only from the folio that held the room.
- The phone shows the line that the cap ends before Save.
- The desk dialog still refuses a give-back without the clear, as the contract says (this is tested), so the rule itself is unchanged.

Can the null reach a server that refuses it? No:
- The sync (`money-split.ts:240`) maps `capPerNight:null` to `clearNightCap:true` on `SetFolioRouting` for folios B-D. The plan's give-back is never on A.
- On the server (`SplitFolioService.cs:171-176`), `ClearNightCap` on a non-A folio skips `EnsureRoomKeepsCap`, sets the new cap to null and writes the `FOLIO_NIGHT_CAP` audit line.
- The server path is tested: `SplitFolioCapSqlTests` (cap lane, `Set(2, ["extras"], null, clear: true)`, "clearing in the same command is fine").
- The prototype handler accepts the same command (`folio-split.ts:134`, `cap!==null`).
- The sync mapping itself has no test (see R4).

**Finding 2 (desktop, hidden field): fixed for what is sent, not for the Save block. See R1.**
- `Split.tsx:63` now sends `sfCapToSend(capShown, cp.send)`, so a cap typed and then hidden by unticking Room is no longer sent.
- The test pins only the helper and `sfCapRowShown`, not the JSX wiring. The builder says so, and the static-markup harness cannot click.

**Finding 3 (room-move test): fixed.**
- ADR is now taken on the moved capped stay against an uncapped control moved the same way. The test also checks `isLiveNight` (3 live nights) right after the move.
- The dead line 91 is removed, and the duplicate control block after the extend is reduced to "4 live nights".

### 2. Notes 4, 5, 7, 8, 9

- **4:** fixed. `StayChangeCapTests.cs:102-104` asserts `INVALID_TRANSITION` and "outside the stay".
- **5:** acceptable. The flash report has no charged-night cell. The test pins the day's room revenue (`SUM(amount_paise)` = Rs 6,000, rest lines included) next to ADR Rs 3,000, so the report must count 2 nights.
  - A reader that counted each rest line as a night would give ADR Rs 2,000 and fail. Mutation 1 in the log shows exactly that (200000).
  - A weak spot: the revenue is read from `bill.charge`, not from the report. A reader that doubled both revenue and nights would pass. No such reader exists, and no mutation produces it.
- **7:** fixed:
  - `.capfld-wide` is gone.
  - `--c-9a3b2a` is now `--danger-text`.
  - `probe.png` is deleted (bfc14cf2).
  - The commit named "WIP from earlier run" stays. Rewriting pushed history is not worth it; give the merge commit a proper message instead.
- **8:** fixed. The `SF_ROUTE_SET` row now has the "; " separator.
  - No pointer was added on the `SF_FOLIO_OPEN` row. This is acceptable: the `SF_ROUTE_SET` row says the cap is "also on `SF_FOLIO_OPEN`", and the field is described in full in SF2B-CONTRACT 4.5 §1 and 4.7.
- **9:** partly done. The huge-input pin was added: `'99999999999999999'` is bad.
  - There is still no test of the `MfBillRouting` component state or of the desktop open-form submit. This is acceptable for the merge: the money decisions now live in the pure `mfRoutingPlan` / `sfCapPayload` / `sfCapToSend`, and those are tested against the real handlers.
  - It is the reason R1 was missed, though, so keep it as an open item for the next phone-UI lane: a small React test harness that can change a select.

### 3. Note 6 (trial balance substitute): correct, and the substitute is fair

The accounting rulebook says:
- **A1** (`HCC_Accounting_Rulebook_v1.md:183`): a room night posted to a folio is `Dr 1100 Guest ledger · Cr 4000 · Cr 2110 · Cr 2120`.
- **A8** (line 192): a folio settled by company credit is `Dr 1110/[company] · Cr 1100`.
- Line 73: 1100 is "Open folio balances; zero after check-out".
- SF-CONTRACT **I5**: "Accounting unchanged… a company-credit receipt goes to `1110/<company of that folio's payer>`".

So while the stay is open, every charge posts to 1100 whatever the payer, and the party (`1110/<company>`) appears only on the settlement voucher. The builder's statement is right.

SF2B-CONTRACT 4.7 item 11 asked for "party sub-ledgers differ only by the split" over three days of posting with no check-out. Under these rules that cannot show, so the contract text was wrong, not the test. The substitute checks:
- the trial balance equals the control (revenue, CGST, SGST, 1100);
- the payer split on `bill.charge`: B = 3 × (cap + 5 %), A = 3 × (rest + 5 %).

That is the strongest check possible before settlement.

*Optional strengthening (note):* extend the test through check-out:
- settle B by company credit and pay A;
- assert `1110/<company>` Dr Rs 6,300 (3 × 2,100);
- assert the guest receipts are Rs 3,150 (3 × 1,050);
- assert 1100 nets to 0.

This would pin the only place where the cap split reaches the ledgers.

### 4. New problems and line endings

**R1 (should-fix, small): a bad cap left in a field that is then hidden still blocks Save.**
- **Desktop:** `Split.tsx:55` computes `cp = sfCapPayload(f.capPerNight, e.cap)` whether or not the row is shown, and `Split.tsx:63` disables Save on `!!cp.problem`. The problem text sits inside the hidden `capfld` block (lines 58-60).
  - Failing case: an uncapped company folio B holds room. Type `12.5`; the SF_CAP_AMOUNT text shows and Save is disabled. Untick Room. The field and its text disappear, and **Save stays disabled with no visible reason** (Reason filled in, routes changed).
  - Fix: `cp = capShown ? sfCapPayload(…) : {send: undefined, problem: ''}`, or `disabled={…||(capShown&&!!cp.problem)}`.
- **Phone:** `BillRouting.tsx:56-58` computes `capP` whether or not `showCap` is true, and `problem` includes `capP.problem`. Save is disabled on `!!problem` (line 80).
  - Failing case: choose company Y for the room and type `12.5`, then switch the room payer to Guest. The red alert keeps the cap-amount text, there is no field to correct it, and Save is disabled. The user must switch back or press Cancel.
  - Fix: `capP = showCap ? sfCapPayload(…) : {send: undefined, problem: ''}`.
- Both cases are leftovers of finding 2. Neither loses money or sends anything wrong. It is a usability trap, so fix it before the merge if convenient, or right after it.

**R2 (note): a phone save that fails halfway leaves the old cap cleared.** The phone runs the plan command by command (`BillRouting.tsx:59-63`): give-back from X (cap cleared) first, then open or route on Y.
- Failing case: if Y's step is refused (company inactive, D7 estimate, `SF_COMPANY_TWICE`), the room is back on folio A and X's cap is gone. The message says "Nothing after this step was changed; check the choices below and save again", so after a retry the user must type X's cap again.
- This is the same as the existing non-atomic routing plan. Only the cap is new.
- Fix (later): when the plan fails after a cap-clearing give-back, name the cleared cap in the message, or check Y's refusals before sending.

**R3 (note): the DONE says the fit tool was not re-run, but `heavy-jobs.log` shows two `capfit.mjs phone` runs at 13:38:21 and 13:38:46, each exiting 1 after 1 s.**
- The new "cap ends" hint line on the phone card was therefore never measured.
- It is one wrapped status line in a card that scrolls naturally (phone), so the risk is low. Record the failed attempt in the DONE file, or re-run once at text 1.3.

**R4 (note): no test pins the sync mapping `capPerNight: null` → `clearNightCap: true`** (`money-split.ts:240`).
- The code is right by reading. A one-line case in `sync-f8c-split.mjs` would pin it.

**R5 (note, evidence):** `sf2b-fu-DONE.md` has mixed line endings (6 CRLF lines of 85). It is an evidence file, harmless; normalise when next edited.

**Line endings (fix commits):** no flips. Measured by counting CR bytes per committed blob (`git cat-file -p <rev>:<file> | tr -cd '\r' | wc -c` against the line count) at 68f8b9e5, 1b82d6bf, 81678a58 and e486526c:
- Every file keeps its original ending. LF: `SF-CONTRACT.md`, `Split.tsx`, `v22-fixes.css`, `stream-sf2b-fu.mjs`, `BillCorrectionCapTests.cs`, `StayChangeCapTests.cs`, `Sf2bCapReadersTests.cs`. CRLF: `SplitLogic.ts`, `BillRouting.tsx`, `routing.ts`, `BillingService.cs`, `Sf2bCapTrialBalanceTests.cs`.
- `StayChangeCapTests.cs` had 2 CRLF lines in 81678a58, and they are back to 0 in e486526c, as the DONE says.
- `git diff --stat` equals `--ignore-cr-at-eol` (3,883 / 26).
- **Correction to my first report:** it said "all 12 text files are CRLF". That was wrong: the shell check I used matched every line. The conclusion, no flips, was right, because it also rested on the stat equality.

### 5. Mutation results: credible

`E:\Projects\HCC\worktrees\_tools\heavy-jobs.log` (17 Dec) matches the DONE note's story exactly.
- **First attempt, 12:48-12:52:** `--filter "Name~SF2B_FU_…"` (three pairs) and `HCC_TEST_ONLY='SF2B-FU'` (one pair).
  - Every run exited 0, both mutated and restored.
  - The server runs after the first build took 8-9 s each and the prototype runs 5-6 s: consistent with a filter that matched nothing.
- **Second attempt, 12:53-12:58:** `FullyQualifiedName~…` and lower-case `sf2b-fu`.
  - Each of the four mutations is a pair: exit 1 (mutated), then exit 0 (restored).
  - The server runs took 19-23 s each, which is a real test run.
- Limit: the log keeps only exit codes, not the assertion text, so the "expected / actual" values in the DONE table are the builder's word. An exit 1 could also be a compile error, but none of the four mutations can cause one: three edit SQL text inside C# strings and one edits a TypeScript boolean.
- The later runs agree with the DONE note too:
  - 13:04:59: exit 1, the fix reverted to show the failure.
  - 13:05:34: full `npm test` passed, after 730 s.
  - 13:18:04: the Counter project exited 1, the missing `using`.
  - 13:28:44: Counter passed.
  - 13:19:06: the Integration `Sf2b|Sf` filter passed.
  - 13:36:03: the filtered prototype run passed after the large-input pin.
- One run at 13:27:53 has no END line; it was probably superseded by the 13:28:44 run.
- No mutation output files are kept in the evidence folder. Keep the test logs next to the DONE file in future lanes.

### Must fix before the merge

None. Should-fix: R1, a bad cap in a hidden field blocks Save on desktop with no visible reason, and on the phone with no field to correct it. Notes: R2-R5, plus the optional settlement leg of the trial-balance test.

### Could not verify (re-check)

- That the tests pass now. I ran none; the log shows exit 0 for full `npm test` at 13:05, Counter at 13:28 and Integration `Sf2b|Sf` at 13:19. The line-ending fix and the large-input pin came after some of those runs, but neither changes behaviour.
- The assertion values of the mutation runs: only exit codes are logged.
- The phone layout with the new "cap ends" line: the re-run attempts failed.
- The JSON property binding `clearNightCap` → `ClearNightCap`. It follows the same camelCase pattern as `nightCapPaise`, which the cap lane's integration tests exercise.
