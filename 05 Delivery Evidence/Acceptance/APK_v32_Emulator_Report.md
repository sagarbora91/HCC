# APK v32 emulator report (23 Dec 2026)

Branch `claude/apk32`. Stage 1: section B run on the **v31** APK (below). Stage 2: v32 (versionCode 33, versionName "32") built from `606ce647`; sections A, C, R run on it.

## Result, stage 1 (section B, run on v31)

**21 rows: 18 PASS, 3 FAIL, 0 NOT RUN.** A row run on both devices fails if either fails. Emulators only; the real tablet was not touched.

No crash of the app and no ANR. **One wrong money figure:** D32-1, on the "Make complimentary" preview (the posted charges are correct).

## Method

Phone AVD `codex_api35_google` (412 x 842 css), then tablet AVD `hcc_tablet_api35` (1280 x 744; 1023 x 544; 600 x 904), one at a time, `-no-snapshot-save`. Demo data (fictional), demo clock from 24 Oct 2026, Owner unless a role is named. Screens were driven through the WebView DevTools port; many buttons were real taps over `adb`, including those that record, cancel and submit in S9 and P2. Prepared through app commands instead of taps: the day-close set-up of B25 (check-ins, expense approval, night audit, shift submit), the next-day step and the wake-up call of N12, the guest address setting for the QR cards, and night 24 of N16. Text fields and list choices were mostly filled by script. Screenshots: `device-v32\` (`ph-` phone, `tab-` tablet), half size.

## B. Rows v31 did not run (all "run on v31")

| # | Check | Where | Result | Notes |
|---|---|---|---|---|
| B23 | Paper register and rounding words; shift as PSH- | Tab | FAIL | register and CC-03 say "nearest rupee", show PSH-1103; the rounding report still says "5-paise band" (D32-8) |
| B25 | Owner digest complimentary line after closing the day | Ph | PASS | "Complimentary nights posted: 1 · memo value ₹4,500" = the one free night (HCC-1046) |
| S9 | Cancel a number, take back, cancel again; record a bill book | Ph | PASS | bill book M0001-M0050; DEMO/2627/M0002 |
| N5 | Action column up to 1023 | Tab | PASS | "Start check-in", arrow, "Open day", "Open" visible |
| N6 | Guests & folios 600x904, text 1.3: open arrow | Tab | PASS | arrow 48 x 48; footer "More" is clipped (D32-5) |
| N7 | "Close 24 Oct", CSV, Excel whole | Tab | PASS | |
| N8 | Banner text ≥ 11 px; tick labels 48 | Tab | PASS | see observations for other small text |
| N9 | Split-stay folio switcher | Tab | PASS | 10 px, 48 high, switches A / B |
| N10 | Status bar follows theme | Ph, Tab | PASS | phone #7a1f2b / #ae4155 / #5e1620; tablet #ffffff / #241c19 / #5e1620; see observation |
| N11 | Reception request toast | Tab | PASS | "... waits for a Manager or the Owner to approve it" |
| N12 | Payment correction, QR cards, PM calendar, report row, wake-up, merge, quotation print | Ph | FAIL | all open and read; PM calendar and wake-up controls under 48 (D32-3, D32-4). Quotation print: 2 pages, ₹17,700 with GST 18 % |
| N12 | same | Tab | PASS | 48 high throughout; wake-up Done 67x48, Snooze 105x48; month arrows 45 wide (D32-3). Quotation print 2 pages, ₹15,000 + 1,350 + 1,350 = ₹17,700 |
| N13 | Total rows and paging | Ph, Tab | PASS | tablet register 100 → 200 of 1,241 rows, total unchanged; a range over 92 days is refused; cash book opening + received - paid + over/short = closing ₹10,725 |
| N14 | Paper shift: swipe scrolls the list box, not the page | Ph, Tab | PASS | |
| N15 | Manager's flash "Comps" row | Tab | PASS | today 1, last year 0 |
| N16 | Company-credit estimate and meal plan | Tab | PASS | bundled CP: company ₹2,415; separate MAP: ₹2,100 (meal to the guest) |
| P1 | Themes on main pages (dark, high contrast) | Ph | PASS | no sideways scroll, no control under 48 |
| P2 | Paper receipt; paper shift with two paid-outs | Ph | PASS | R-0001 ₹500; wrong count refused; PSH-1110 with ₹1,350 |
| P3 | Cancelled number in log and print | Tab | PASS | |
| P4 | 600x904 paper tabs | Tab | PASS | no sideways scroll; toast close is small (D32-6) |
| P5 | Cancel dialog and phone dialogs, dark / high contrast | Ph | FAIL | contrast passes; Move / extend tabs 32 px high (D32-2) |
| P5 | Cancel dialog, light / dark / high contrast | Tab | PASS | |
| P6 | Night not covered by the complimentary stay posts at the new rate | Ph | PASS | HCC-1047 ₹2,000 → ₹2,500: night 24 reversed and re-posted at ₹2,500 |

## Defects

**D32-1 (S3, wrong money figure on an approval screen).** "Make complimentary" ignores "Applies from" in its preview.
Steps: phone, HCC-1047 (Tara Iyer, ₹2,000) > Make complimentary > Applies from "Next day onward". The dialog says "Nights covered: 2 · value not charged: ₹4,000". Approve. The folio says 1 night, ₹2,000, and tonight is posted and charged ₹2,000 + GST.
Screens: `ph-d32-1-preview.png`, `ph-d32-1-folio.png`. Likely cause (read, not fixed): `03 Prototype\src\features\folio\CompStay.tsx:19` computes the nights without looking at the chosen scope.

**D32-2 (S4, older).** Phone, Move / extend stay: the tabs "Move room / Extend / shorten / Leaves today" are 32 px high. `ph-p5-hc-oveextendstay.png`.

**D32-3 (S4).** PM calendar: phone occurrence buttons 27-46 px high; month arrows 45 px wide on phone and tablet. `ph-n12-pmcal.png`, `tab-n12-pmcal.png`.

**D32-4 (S4).** Phone wake-up banner: "Done" and "Snooze 5 min" are 29 px high. `ph-n12-wake.png`.

**D32-5 (S4).** Tablet 600x904, text 1.3, Guests & folios: the footer "More" button is cut off on the right (x 575-631 of 600). `tab-d32-more-clipped.png`.

**D32-6 (S4).** Tablet at 600 wide: the toast "Dismiss message" button measures 28 x 18. Measured only, no screenshot.

**D32-7 (S4).** Report library: the favourite stars are 44 px wide (48 high), phone width not measured. Seen on the tablet, `tab-n12-reports.png`.

**D32-8 (S4, wording).** "Paper invoice rounding" report basis still says "slab differences stay inside the 5-paise band unless the Owner accepted a reason" (`03 Prototype\src\domain\reports\tax\paper-reports.ts:41`), while DEC-330 replaced that tolerance with whole-rupee rounding. Owner or orchestrator to decide whether the slab band is still meant. `tab-b23-invoice-rounding.png`.

## Observations (not counted)

- Status bar stayed white once on the phone, after switching Appearance to Desktop layout and back and opening a quotation print view, until the app was restarted (`ph-n10-after-close.png`). Not reproduced.
- Phone "Create quotation" opens a draft with only "Close": editing is desktop-only by design, so the button leads nowhere on a phone.
- Phone quotation preview: the tables need a sideways scroll inside the preview to show the amounts.
- Some notes, pills and eyebrows are 8-10 px (split dialog hint and eyebrow, check-in info note); more at 1280 wide.
- Some screens print ISO dates ("Room night · 2026-10-24", merge screen first / last stay).
- Logcat: tablet FATAL EXCEPTION 0, ANR 0. Phone ANR 0, one FATAL EXCEPTION belonging to the `uiautomator dump` test tool (not the app). "Safe area CSS" lines seen on both (12 phone, 15 tablet).

## Stage 2: v32 build

Files in `E:\Projects\HCC\Builds\2026-12-23b\`: `HCC-32-vc33-demo-debug.apk` (sha256 `8be8066b8f7d2ba79adfaa1cfaacffde73d7fe7f130ac9beb0a281da8e92f5b0`), `HCC-32-vc33-server-debug.apk` (`baac1694e6a948c1807d6d3d758f41e445de23df7c9505053d36749a4461aaec`), throwaway test CA, `BUILDINFO.txt`, `SHA256SUMS.txt`. The server APK is built only, not installed.

Tests on `606ce647`: server 5237/5237 passed. `npm test` ran twice while another project loaded the PC: 3954/3956 (speed tests HIST-B and HIST-C over their limit) and 3955/3956 (speed test SF3-YT, second calendar 159 ms). Each of the 3956 tests has passed in at least one of the two runs. **The full gate has not passed on this commit**; the gate step is to be repeated on a quiet PC. The orchestrating session released the build in spite of that.

Smoke: install over v31 data kept the data (33 / 32); after clearing data the app starts and the main pages open; phone logcat FATAL EXCEPTION 0, ANR 0 (`ph-v32-c1-upgrade.png`, `ph-v32-smoke-home.png`).

## A. v31 defects and D32-1 (run on v32)

| # | Defect | Where | Result | Notes |
|---|---|---|---|---|
| A1 | D31-1 Split bill tick boxes | Ph 412, 360 at 1.3 | FAIL | boxes now level with their words (new folio rows 48 / 67 high); the saved folio's "Room" / "Extras" rows are 22 px high with 16 px boxes (D32-9) |
| A2 | D31-2 charged night counted free | Ph | PASS | HCC-1046: note and stop box 1 night, ₹4,500; HCC-1048: 1 night, ₹2,000 |
| A3 | D31-3 exposure counts free nights | Ph | PASS | "this folio" ₹0 before the move, ₹4,725 after "Charge the company"; the free 25 Oct adds nothing |
| A4 | D31-4 move words ignore the cap | Ph | PASS | "₹1,500 + GST ₹75 on folio B, ₹1,000 + GST ₹50 on folio A", and posted so |
| A5 | D31-5 field over the keyboard, sideways | Ph | **FAIL** | not fixed: field at 99-147 px, 127 px visible, as in v31; the form's scroll area is 12 px high so it cannot scroll into view (`ph-v32-a5-keyboard.png`) |
| A6 | D31-6 back-test link at 1.3 | Ph 412, 360 | PASS | wraps (74 px high), no sideways scroll, opens Master configuration |
| A7 | D31-7 Approvals names choice and folio | Tab | PASS | "Move a charge to folio B", choice and amount in row and executed row; posted amounts right |
| A7 | same | Ph | **FAIL** | not fixed on the phone: "Line-Move", ₹4,500 / ₹2,000 and the reason only, no keep/charge and no folio (`ph-v32-a7-approvals.png`) |
| A8 | D31-8 Move button and Comment box | Tab 1280, 800, high contrast | PASS | Move 55x48, Correct 68x48, Comment 48 high |
| D32-1 | preview follows "Applies from" | Ph | PASS | Next day onward 1 / ₹2,000, others 2 / ₹4,000; note and posting agree; stop box 1 / ₹2,000 and 2 / ₹4,000; count unchanged by the night audit |

**D31-5 (S4) stays open.** `keyboardFocus.ts` centres the field in its scroll area, but with the real keyboard that area is 12 px (app bar and tabs take the rest). The builder had checked it by simulation only.

**D31-7 (S3) stays open on the phone.** The phone Approvals page is a separate component (`mobile/admin/Approvals.tsx`) that the fix did not touch. A Manager on a phone cannot tell whether the company will be charged. Read, not checked on screen: the "Approval requests" pane of the desktop Expenses page also lists such a request as kind and amount only (`features/expenses/Expenses.tsx`).

**D32-9 (S4, introduced by fix round 9).** Phone, Split bill, saved folio row: "Room" / "Extras" boxes 16 x 16, row 22 px high (`ph-v32-a1-saved.png`).
