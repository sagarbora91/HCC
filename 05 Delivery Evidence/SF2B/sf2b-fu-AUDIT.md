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
