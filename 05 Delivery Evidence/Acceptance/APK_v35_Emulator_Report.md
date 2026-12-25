# APK v35 emulator report (25 Dec 2026)

Build: `claude/apk35` at `689f91d7` (app source `claude/sf3` `e23197c1`, tag `wave/sf3g`), versionCode 36, versionName 35. Tested file: `E:\Projects\HCC\Builds\2026-12-25\HCC-35-vc36-demo-debug.apk`; SHA-256 `1b0193f813fa844724ed6852024495530f5e5b94ea1e0c7bf6ee90a5a7a2e84c` matches `SHA256SUMS-v35.txt`. The server APK was not installed. Nothing was rebuilt and no app or server code was changed.

Method: AVDs `codex_api35_google` (412 and 360 wide) and `hcc_tablet_api35`, one at a time, serial `emulator-5560`, headless, driven by `adb` and the WebView DevTools socket. WebView 124. Fictional demo data. Screenshots in `device-v35\`.

Window sizes: "360" is the device's 360 x 800 (inside the app 360 x 734); "412" is 412 x 915 (inside 412 x 842); sideways 866 x 364; tablet 1280 x 800, 600 x 904 and 800 x 1280.

## What was prepared by script, not by taps

- Test data, written into the app's saved state with the app's own command code (bundled from this worktree): the data mark for row a; the paper checkouts of HCC-1041 / 1042 / 1044 (a long guest name on 1044 for rows e and f); the restored and the no-outage states for row f; company billing of HCC-1046 to CO-3 with plan CP, and every company limit (row g); the split folio B on HCC-1042 (row i); the outage and the paper bill with its round-off (row h).
- Page navigation, the demo user switch, the text size setting, and most values in ordinary dialogs (rows g, h, i).
- Taps were real screen taps for the action under test. In rows b, c and d the fields were tapped with the real on-screen keyboard and text was typed through it (`adb input`).

## Rows

| # | Check | Result | Notes |
|---|---|---|---|
| a | Install v34, data mark, v35 over it: version 36, data kept, main pages | PASS | Phone and tablet: versionCode 35 to 36, first install time unchanged, mark and record counts identical (1279 bookings, 1156 guests, 260 audit rows, 494 expenses), signed-in user kept. 15 pages open at 412, 360 and tablet 1280; none sideways or crashed |
| b | Paper page upright, real keyboard (closes D34-1, D34-2) | PASS | 26 of 26 text fields (invoice 14, receipt 3, shift and paid-out 9) at 412 text 1.0, at 360 text 1.0 and at 360 text 1.3: field and label whole, Cancel / Enter (or Enter receipt / shift) on screen, ring clear of the label. Bars came back after Back on every screen, after moving field to field, and after the keyboard's own hide button (one field, 412). See the note on "Done" |
| c | Declare an outage (360) | PASS | Enter and "Next: first paper numbers" both open the numbers screen with nothing declared; "12ab" refused, named as the paper invoice number and kept; declared with blanks (start time and all three numbers) |
| d | Paid-outs (412) | PASS | One voucher at a time; values survive previous / next. "Courier" without amount named "Paid-out 2: amount", "3oo" named "Paid-out 3: amount", nothing saved either time; then saved with 3 vouchers, the empty fourth ignored |
| e | Invoice heading, long name, 360 text 1.3 | PASS | "Room 201" whole; only the name is cut with "…" |
| f | All task screens at 360 text 1.3: nothing scrolls inside its box | **FAIL** | 17 task screens fit; the shift's Paid-outs screen with a voucher scrolls (D35-1). Lists that scroll as allowed: "Waiting for a paper number", and the blocker list on Close (with two long blockers the Close button is below the fold) |
| g | Company limit (DEC-336) | PASS | See the table below |
| h | Round-off apart in the study reports; D34-3 | PASS | Paper bill DEMO/2627/M0001 with round-off ₹0.06 (tablet). Monthly revenue: own "Round-off" column, Oct 2026 ₹0.06; Other ₹18,318; net billed ₹11,34,688 + GST ₹57,244.39 + ₹0.06 = ₹11,91,932.45. USALI P&L: "Round-off (not revenue) ₹0.06" below gross operating profit, Other revenue ₹49,888 without it; GST reconciliation Oct has its own Round-off column and adds up. Rounding report basis ends "by the Owner only." with one full stop. Revenue-report figures were read from the page text |
| i | Regression | PASS | Phone: HCC-1049 checked in through all six steps; HCC-1047 laundry ₹500 + 18 %, cash ₹690, "Leaves today", check-out with outstanding ₹0 (sample invoice DEMO/2026-27/1156); HCC-1045 moved 202 to 105; HCC-1042 room night moved folio A to B: requested by Reception, approved by Manager, lines agree. Paper page sideways 866 x 364: tabs, five invoice sections, receipt and shift open, none sideways; one field with the keyboard whole with its label. Tablet: 15 pages at 1280, 600 x 904 text 1.3 and 800 text 1.0, no page scrolls sideways; paper page (10 screens) at all three, nothing sideways or scrolling in a box |
| j | Logcat | PASS | 0 `FATAL EXCEPTION` and 0 ANR from the app. Four logs saved (before the data reset, before the v34 comparison, before each shutdown). The logs hold 3 `FATAL EXCEPTION: UiAutomation` lines from the test's own `uiautomator dump` tool (PIDs 3821, 3501, 3876), none from the app |

Row i, "room move with approval": a physical room move needs no approval in the app, so both were done: the plain room move, and the move of a room night to another folio, which needs approval.

### Row g

| Change | Stay | Just below (limit) | Exactly at |
|---|---|---|---|
| Child added ("Rate / guests") | HCC-1046, company's own stay (CO-3, plan CP) | ₹11,564.99 refused, "needs ₹11,565", nothing changed | ₹11,565 accepted |
| One night more, same rate ("Move / extend stay") | HCC-1044, group GB-1 / CO-1 | ₹76,699.99 refused, "needs ₹8,400", nothing changed | ₹76,700 accepted |
| Meal plan CP to MAP | HCC-1046, company's own stay | ₹14,399.99 refused, "needs ₹14,400", nothing changed | ₹14,400 accepted |
| MAP to CP (figure falls), limit ₹100 | HCC-1046 | over the limit | accepted |
| Meal plan CP for a group member (nothing rises for CO-1), limit ₹100 | HCC-1048 | over the limit | accepted, Used unchanged ₹76,700 |

CO-1 "Used" on fresh demo data: ₹74,600, as expected.

## Note on "Done"

The keyboard (Gboard) showed no tick "Done" key on any paper field, only "→" / "→|". That key closed the keyboard on receipt Payment (bars came back). On Bill to / GSTIN, Amounts and Cash it did not close it, and Back was used.

## Defects

**D35-1 (S3, not new, smaller than in v34).** Phone 360 x 800, in-app text 1.3: Receipts > Shift > Paid-outs with a voucher scrolls inside its box (content 224 px in 200 px); the bottom 18 px of the "Purpose (not a till expense)" field are hidden until scrolled. Steps: Settings text 1.3; Paper re-entry > Receipts > Shift (FO-10) > Paid-outs > Add a paid-out. Seen twice. At text 1.0 it fits (290 of 290). The "Receipt / Shift" buttons wrap to two rows at this size, which the browser figures in `sf3-fix11c-DONE.md` (251 px box) did not have. v34 on the same steps: 218 px in 101 px. Typing with the keyboard open is not affected (row b). `ph360-f-paidout-text13.png`, `ph360-f-v34-paidout-text13.png`.

**D35-2 (S4, wording, not new).** The refusal of a wrong paper invoice number gives the example "HPE/2627/M0012" (the real hotel prefix, fixed text in `domain/streams/paper-invoice.ts`), while the screen beside it shows the series DEMO/2627/M. `ph360-c-bad-number.png`.

## Seen, not investigated

On the tablet, the month totals of "Monthly revenue and cash" and of the GST reconciliation in the USALI report differ in some months (April ₹11,83,885.65 and ₹11,76,220.65). Both include no round-off in April, so it is not the round-off. Not part of this test and not compared with v34.

## Not run

- Real tablet: `adb devices` never listed `747db86e`. Server APK.
- Row b with a hardware keyboard, split screen or rotation while typing.
- Row e at sizes other than 360 text 1.3; row f at other sizes.
- The dark and high-contrast themes.
- Keyboard fields on the tablet.

## Totals

10 rows: 9 PASS, 1 FAIL (f). Defects: D35-1 (S3), D35-2 (S4). D34-1, D34-2 and D34-3 are confirmed fixed on the emulator.
