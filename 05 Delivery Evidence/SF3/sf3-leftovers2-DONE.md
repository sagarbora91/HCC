# SF3 leftovers 2: report (branch `claude/leftovers2`, from `515c4f32`, 24 December 2026)

Five items closed and pushed; item 6 measured and listed, not changed.

| # | Item | State | Commit |
|---|---|---|---|
| 1 | Survey QR daily cap counts the hotel's day | fixed | `48c1f492` |
| 2 | Company-credit check on a split stay (tn2 audit 3) | not reachable; test added | `3e8a8130` |
| 3 | React test harness clean-up and time limit (tn2 7) | fixed | `1bb82aa4` |
| 4 | Comp night memo after a move (tn2 1) | already fixed by DEC-328; tests added | `84ddd257` |
| 5 | Paper round-off line found by its words (fix7 R7-5) | fixed; migration 4991 | `d6f9cb01` |
| 6 | Paper page at 360 px, text 1.3 | **not fixed**; screens listed below | none |

## 1. Survey QR daily cap
- **Wrong:** the cap per card counted the UTC day, so it reset at 05:30 local, not at midnight.
- **Changed:** `QrSurveyService` counts and lists by the IST day, using the server's existing fixed +05:30 convention. No new time-zone method. The migration 4989 comment still says "UTC day" (locked file, left as is).
- **Tests:** theory in `Sf3QrSurveyServiceTests` around 18:30 UTC (00:00 local) and 00:00 UTC (05:30 local). 22/22 pass; with the fix removed, 2 fail.

## 2. Company-credit check on a split stay
- **Found:** `companyCreditCheck` is only reached by stays with one folio. A split stay goes through `sfCompanyCreditCheck`, which subtracts exactly what `grpExposure` counted for that folio. No app code change.
- **Tests:** `tests/stream-leftovers2-credit.mjs` (split stay plus other company business; accepted at the exact limit, refused at one paisa less). 57/57; it fails when the subtraction is changed to the whole stay's exposure.

## 3. React test harness
- **Wrong:** a bundle import that threw could leave fake globals behind; no per-test time limit.
- **Changed:** `tests/_harness-guard.mjs` restores the globals and gives each test 120 s, failing by name. No test weakened or skipped.
- **Tests:** `tests/stream-leftovers2-harness.mjs`; with a throw appended to the entry file nothing was left behind.
- **Limit:** a synchronous endless loop cannot be interrupted this way.

## 4. Comp night memo after a move
- **Found:** DEC-328 already copies `bill.charge_memo` on a move.
- **Tests:** flash "Comps" asserted before and after the move (`Sf3CompStayTests` SRV1_C; `tests/stream-leftovers2-comps.mjs`). They pass; they were **not** run against the code before DEC-328.

## 5. Paper round-off line
- **Wrong:** the server and sync mode recognised the line by its label, so a typed charge with the same words was treated as round-off.
- **Changed:** no stable mark existed, so migration `4991_charge_round_off.sql` adds `bill.charge_round_off` (append-only, existing rows back-filled by kind, amount within Rs 0.50, no tax, and label). Posting marks the line; reversals are derived when read.
- **For the merge:** 4991 is below the 5010-5016 paper range, so the lock entry was added with `--accept-out-of-order` (lock now 265). Check this before merging with other branches.
- **Tests:** two new SQL tests in `Fix7PaperRoundOffSqlTests` (typed words stay an ordinary charge; mark and back-fill, run twice). They use the new field, so they cannot compile against the old code.

## 6. Paper page at 360 px, text 1.3: screens still scrolling
Stopped here: each needs its screen cut into more sub-screens (and the page's tests changed), which is more than about an hour. Nothing lost: nothing on the page was edited.

Measured on this branch's build in the desktop app's browser, 360 x 734, text 1.3, demo data, Owner. Height of content / height of the box, in px:

| Screen | Content / box |
|---|---|
| Outage > Declare | 542 / 335 |
| Outage > Restoration | 373 / 335 |
| Outage > Day totals (open) | 439 / 335 |
| Outage > Day totals (restored) | 491 / 335 |
| Outage > Close | 406 / 335 |
| Invoices > Waiting (a list) | 373 / 271 |
| Receipts and shifts > Shift > Shift, Cash, Receipts | 172 / 149 |
| Receipts and shifts > Shift > Paid-outs | 218 / 149 |

Fitting there: Invoices > To confirm and Confirmed (empty in the demo), Receipt > Stay and Payment, Numbers > Bill books, Cancelled and Gaps (little data), Log (one outage).

Not measured: the invoice entry screens (no stay was waiting for a paper number). The earlier round (`Paper/pap-apk30-FIX.md`) also lists invoice Totals. No emulator or device run.

## Checks
- `npx tsc --noEmit` clean; `npm run build` done (on the head with all five items).
- `dotnet build Hcc.slnx -warnaserror`: 0 warnings (run at item 5; no code changed after).
- Server test classes: QR survey 22/22; paper round-off and checkout 12/12; migration lock 9/9; complimentary stay 9/9; cap readers 3/3; room-wise and P2A 9/9; billing readers 1/1.
- Prototype: touched and near files pass (`sync-zz-pap`, `sync-f8c`, leftovers2: 140/140; item files as above).
- No phone-layout file changed, so `stream-fit.mjs` needed no entry. No full test run (the gate does it).

## Deployment
- Update the server before the apps.
- If an old server build ever runs again on a database that already has 4991, run the back-fill `INSERT` of `4991_charge_round_off.sql` again after the next upgrade (lines that the old build posted carry no mark).

## Audit notes (Opus: PASS WITH NOTES at `1bb2454a`), done
- Room-wise report in the app left the round-off line in "Other room charges"; it is now in no column, as on the server. Tests on both sides (`stream-leftovers2-roundoff.mjs`; `P2ARoundOffSqlTests`).
- Sync mapping test `sync-leftovers2-roundoff.mjs`: the mark comes through; the words alone do not flag a line (`wire.ts` not edited).
- 4991 back-fill test: a typed Rs 0.40 service charge with the same first words stays unmarked (migration not edited).
- `reservations.ts`: the credit refusal on a split stay subtracted the whole stay; it now subtracts what `grpExposure` counted, so only the figures in the message change. Test in `stream-leftovers2-credit.mjs` (at the limit accepted, one paisa below refused; fails without the fix).

## Where the paper round-off line shows (DEC-332), every reader of bill lines

| Report or figure | Before | After |
|---|---|---|
| Room-wise and room-type revenue | app: "Other room charges" | in no column, app and server |
| Guest tariff detail, "Extra charges" | counted, app and server | left out, app and server |
| Allowances and voids | server listed the line as a correction; both listed its reversal as a void | neither listed, app and server |
| Cancelled lines | app listed the reversal | not listed (server was right already) |
| Revenue by category | "Corrections" column | right already (not a revenue type; net and gross tie to the bills) |
| Day close, daily pack, ledger reconciliation | "Adjustments" line of its own | right already |
| Dashboard "revenue" today, repeat / loyalty value, customer total spent | part of the billed total | right already |
| Business from company | in "Other charges (discounts and corrections included)" | right already (billed amount; not the tariff column) |
| Flash, occupancy, ADR, management pack, digest, asset life, upsell, service lines, discount log, average rate | read room, service or discount lines only | right already |
| Folio and invoice prints, GSTR-1, invoice register, SAC summary, paper reports | own line or not an invoice line | right already (not touched) |
| Ledger mapping (4910) | adjustment ledger | not touched (CA question open) |
| **Study reports** (legacy workbook ports and the eight "beyond" ones), app `legacy-input.ts` / `beyond-lib.ts`, server `SqlAnalyticsInputSource` | counted in "Other revenue" | **not changed, needs a decision** |

**Study reports, why not changed:** they share one input per bill (room, food, other, discount, GST, total). Taking the round-off out of "other" keeps the billed total right, but the monthly table then shows parts that do not add up to its total by that paise amount, with no round-off column to show it. Choose: a round-off column in those tables, or leave it in "Other revenue".

