# APK v29 real-tablet report (21 Dec 2026)

**Device:** Samsung SM-T385, Android 9, adb `747db86e`, 800 x 1280 px at 213 dpi (landscape window 961 x 577 css px, portrait 601 x 937).
**APK:** `E:\Projects\HCC\Builds\2026-12-21\HCC-29-vc30-demo-debug.apk`, SHA-256 `f8e1a76a...0a00c92` equals `SHA256SUMS.txt`. Installed with `adb install -r` over v28 (versionCode 29): **Success, no signature problem, no uninstall**, data kept. `dumpsys`: versionCode 30, versionName 29.
**Tester only:** no code, build or gate; nothing touched in `worktrees\mre`. Screenshots: `device-v29-tablet\t-*.png` (55 files).
**Method:** real touch (`adb input tap` / `swipe` / `text`, native time picker, keyboard, print and share sheets) for navigation, keyboard, rotation and Back; the WebView debugger (`adb forward`, forward removed at the end) for DOM reads (contrast, sizes), and DOM field fills for long forms. Staying "on paper" has no screen (D29-1), so as on the emulator I ran `POST_NIGHTS`, `PAYMENT` and `CHECKOUT {paperNeeded:true}` through the app's own command runner for four demo stays (HCC-1043, 1044, 1045, 1046; fictional guests). Roles by "Preview as" (`switchUser`).
**Text 1.3** = the app's own text size "Extra large (130 %)" (root 18.2 px). Android `font_scale` was **not** touched (1.0), unlike the emulator run, which used `font_scale`.
**Not touched / restored:** tablet came with in-app text 130 %, light theme, rotation locked at 90 degrees (`accelerometer_rotation 0`, `user_rotation 1`). I switched the Android rotation setting to test portrait and **put it back to exactly those values**; text size is back at 130 %, theme Light. Demo data changed on the tablet (two outages, paper invoices, receipts, shifts, cancelled numbers, HCC-1050 registration saved but not checked in, four stays departed). Nothing outside the HCC app was changed.

## Counts
**Rows: PASS 33, FAIL 8, NOT RUN 13 (54 rows).** Phone-only rows are NOT RUN (the phone is not connected). New defects: 5 (D29-T1 to D29-T5; one S2, one S3, three S4). Logcat: FATAL EXCEPTION 0, ANR 0.

## 1. Rows the emulator did not run
| # | Check | Result | Notes |
|---|---|---|---|
| R1 | Hash of the APK equals SHA256SUMS | PASS | |
| R2 | Install over v28 on the real tablet | PASS | versionCode 30 / 29, starts, Modules home, Owner |
| T2 | Status bar colour per theme (screencap pixels, landscape) | PASS | light (255,252,248) dark icons; dark (36,28,25) light icons; high contrast (94,22,32) light icons. Identical to emulator values. t-07-theme-* |
| T9 | Console error "Error injecting safe area CSS" gone at first start | NOT RUN | needs a first start (`pm clear`, not allowed). Update-start logcat has no such line |
| T4d | Check-in tariff tick-box label height | PASS | "The guest has confirmed the tariff" label 529 x 48, box 18 x 18 (t-46-tariff). Check-in itself not completed |
| H3 | Owner digest, Rate back-test, Reports, Kitchen display, Day closing, Cash book in light / dark / high contrast (landscape) | PASS | 0 text below AA, document 961/961 on all 18 runs; widths see D29-T2 |
| H5 | Split bill, payment correction, QR cards, move charge, PM calendar, report-library row in dark / hc | NOT RUN | not repeated |
| N2 | Company-credit estimate counts a meal plan | NOT RUN | no company stay with a limit and a meal plan was set up |
| P21 | Accountant and Cashier on the paper page | PASS | no menu entry, search finds nothing, a direct `go('paper')` returns to Modules home; the "No access" panel is therefore not reachable (t-41-noaccess-*) |
| S1 | Version read on the device | PASS | 30 / 29 |
| S7 | No "Invalid Date" / "NaN" on Arrivals, Reservations, Cash book, Day closing, Cashier, Folios, Customers, Kitchen display (portrait, text 1.3) | PASS | 0 hits |
| S8 | Report library total rows | NOT RUN | |
| S9 | Split-bill dialog, folio switcher | NOT RUN | |
| S2-S6, S10 | Phone folio bottom bar, Split bill button, digest / back-test cards, 48 px sweep, bottom tab bar at 1.3 | NOT RUN | phone rows; no phone connected |
| S11, S12 | Phone dialogs, print dialog, Reports paging on the phone | NOT RUN | phone |
| P-phone | All "Phone" columns of P1-P22 (13 rows) counted as one | NOT RUN | phone |

## 2. Rows that failed on the emulator
| # | Emulator | Tablet | Notes |
|---|---|---|---|
| T1b | NOT RUN | PASS | portrait, text 1.3: user chip 459-588 of 601, 47 high, whole. The bar wraps to **two rows** (96 px) here; the emulator saw one row. t-37, t-38 |
| T3c | NOT RUN | PASS | Guests & folios, portrait text 1.3: list fits (601/601), the open arrow of each row is visible, 47 high. The chip row "All / In house / ... / Confirm..." scrolls sideways by design. t-43 |
| D29-1 (P5) | FAIL | **same** | Invoices: "Nothing waits for a paper number"; no screen checks a stay out on paper; command used. FAIL |
| D29-2 (P6) | FAIL | **same** | Owner, GST field left at 500: refused "Type one to eight invoice lines..."; typed 5 it works. FAIL |
| D29-3 | S3 phone | NOT RUN | phone only (on the tablet see D29-5 and D29-T1) |
| D29-4 | S3 | **same** | after saving day totals that differ, the blocker reads "paper collections 2305000 paise, HCC 100000 paise" (Manager, landscape). FAIL |
| D29-5 (P15 tablet) | FAIL | **different, worse** | portrait: every panel is 133 css px high, the entry form shows two fields. **Landscape: the form body is 40 css px (53 device px) of a 984 px form**, see D29-T1. FAIL |
| D29-6, D29-7 | S4 phone | NOT RUN | phone only |
| D29-8 | S4 phone | **same** | tablet portrait (601 px) also shows the Log as cards with no field names (t-38) |
| D29-9 | S4 | **same** | header "Series HPE/2627/M" and example `HPE/2627/M0012` while the demo accepts `DEMO/2627/M....`; I typed DEMO numbers, so the HPE refusal itself was not repeated |
| T1a / T3a / T3b / T4a..T8 other tablet rows | PASS | not repeated | except the sweeps in section 1 and D29-T2 |

## 3. Paper re-entry flow on the real screen
Landscape 1.0: Owner (declare, invoice), Reception (invoice, receipt, shift, numbers, log, print), Manager (confirm, own invoice, bill book, cancel, restore, totals, close). Portrait 1.0: Owner (second outage, invoice, receipt, shift, restore, close). Text 1.3: all five tabs in portrait, Receipts tab in landscape.

| # | Check | Result | Notes |
|---|---|---|---|
| P1 | Page opens for Owner | PASS | five tabs |
| P2 | Manager | PASS | restore, countersign, bill book, cancel forms present |
| P3 | Reception | PASS | no bill book / cancel form ("A Manager or the Owner records the bill books"), own invoice "A Manager or the Owner confirms" |
| P4 | Declare an outage (landscape and portrait, Owner) | PASS | native time picker works (SET button of the system dialog sits at the very edge, t-13) |
| P7a | Paper invoice, GST 5, Owner (landscape and portrait) | PASS | "Paper invoice entered", confirmed at once; also needs a number inside a recorded bill book |
| P7b | Reception enters, waits, Manager confirms | PASS | "Paper invoice confirmed" |
| P7c | Manager enters | PASS | confirmed at once |
| P8 | Paper receipt (Reception landscape, Owner portrait) | PASS | |
| P9 | Paper shift (Reception landscape, Owner portrait Evening) | PASS | a count that differs from the book is refused with the figures; exact count accepted; the "already entered" refusal for the same shift works |
| P10a | Mark a number cancelled (and 10 more) | PASS | |
| P10b | Record a bill book | PASS | only after typing plain digits (101 / 150); see D29-T4 |
| P10c | Take a cancelled number back, cancel again | NOT RUN | |
| P11 | Restore, blockers named, FO-23 totals, close (Manager landscape, Owner portrait) | PASS | blockers listed per number; a collections difference blocks the Manager; closes once the totals agree |
| P12 | Log (CC-03) lists invoice, cancelled number, receipt, shift | **FAIL** | the shift sheet is entered (log entry PSH-1147 exists in the data) but is never listed on screen; D29-T3 |
| P14 | No sideways scroll | PASS | 961/961 landscape, 601/601 portrait, at 1.0 and 1.3 |
| P15 | Entry form fits the screen (DEC-213) | FAIL | D29-5 and D29-T1 |
| P17 | Shift form grows with each paid-out | NOT RUN | |
| P19 | Text 1.3: tabs, forms, no sideways scroll | PASS | tab strip folds into "More" (Numbers, Log inside); 0 below AA |
| P20 | Dark and high-contrast themes on the paper page | NOT RUN | only the six other pages were swept (H3) |
| P22 | Owner countersigns an outage a Manager closed | PASS | "Countersigned" |
| P23 | Log "Print" opens the Android print sheet | PASS | preview shows, Back closes it, app intact; content see D29-T5 |
| P24 | Paper pages need no real keyboard: "Server stopped" typed in the soft keyboard | PASS | see section 4 |

## 4. Only a real device shows
| # | Check | Result | Notes |
|---|---|---|---|
| V17-1 | Rotation keeps the window insets (landscape, portrait, landscape, portrait, text 1.3) | PASS | status bar clock and content inset right after each turn; New-reservation modal footer (Cancel, Hold 2 hours, Confirm) whole inside the window at 1.3 portrait (t-40) |
| K1 | Soft keyboard does not hide the field typed in: landscape "What failed" (t-11), portrait "Opening cash" with number pad (t-34), guided check-in name (t-44) | PASS | the window shrinks, field and dialog footer stay above the keyboard. The landscape field sits right at the keyboard edge |
| B1 | Hardware Back closes an open dialog first | PASS | |
| B2 | Hardware Back otherwise | PASS with note | steps back through the visited pages; at Modules home it does not leave the app, it keeps stepping through older pages (Cash book, Day closing...). Not rated a defect (O29-T1) |
| PR | Print sheet | PASS | see P23 |
| SH | Share sheet | PASS | Cash book "CSV" opens "Save or share cash-book-2026-10-11_2026-10-24.csv" with Gmail, Bluetooth, Quick Share, WhatsApp Business (t-47) |

## New defects
| ID | Sev | Screen / role / orientation / text | What | Screenshot |
|---|---|---|---|---|
| D29-T1 | S2 | Paper re-entry > Invoices and Receipts and shifts; Owner, Manager, Reception; **landscape**, text 1.0 | The page is cut into equal fixed-height panels. In landscape the "Paper invoice for ..." panel body is 40 css px (53 device px) high for a 984 px form: only "Number on the paper" is half visible; the waiting-list row and its "Enter the paper invoice" button are cut in half; the receipt and shift forms show two rows. A real swipe does scroll the tiny window (42 px), so the invoice can be entered, but not realistically. Portrait panels are 133 px (D29-5). | t-16-invoice-entry-land, t-20-receipts-land |
| D29-T2 | S4 | Several pages; Owner; portrait 1.0 / 1.3 and landscape 1.0 | Controls narrower than 48 px (height 48): top-bar Search icon 41 x 48 (text 1.3, every page); breadcrumb buttons 16 x 48 and 25 x 48 and truncated to "M... F... P..." (portrait 1.0, t-31); filter chip "All" 45 x 48 (Reservations, Folios, text 1.3); Reports "More" 45 x 48 and Day closing "Open" 45-46 x 48 (landscape 1.0); toast "Dismiss message" 28 x 18 | t-31-portrait-paper, t-42-folios-p13 |
| D29-T3 | S3 | Paper re-entry > Log (CC-03); Owner, Reception; landscape and portrait | A paper shift sheet that was entered is missing from the log (types seen: invoice, cancelled, receipt only), so CC-03 is incomplete and the printout too | t-22-log, t-35-portrait-log |
| D29-T4 | S4 | Numbers > "Record a bill book"; Manager; landscape | The fields "First number" / "Last number" take plain numbers (101, 150); a full number such as `DEMO/2627/M0101` or `DEMO/2627/B0001` gives only "A bill book is a range of numbers on the printed bill-book series..." and the fields have no placeholder or hint | t-26-numbers-mgr |
| D29-T5 | S4 | Log > Print; Reception; landscape | The print preview contains the app bar breadcrumb ("> > Paper re-entry > Log (CC-03)", business date) and each row stacked as five unlabelled lines, so a one-page log is long and has no field names | t-23-print |

Observations: **O29-T1** Back at Modules home does not leave the app (see B2). **O29-T2** the Android time picker's SET button sits at the dialog's right edge (system dialog, not HCC). **O29-T3** the Reports and Day closing probes at text 1.0 found no other control under 48 px in landscape.

## Not checked
Phone width and every "Phone" row; server APK; first-start (T9); company-credit estimate (N2); H5 dialogs; S8, S9; paper page in dark / high contrast; take-back of a cancelled number; Owner's own receipts / shift / numbers (done as Reception and Manager forms, same components); the HPE-prefix refusal; completing a check-in.

## Can the tablet be unplugged?
Yes. No program of mine is running on it (CDP forward removed, no test activity left in the foreground), rotation and text size are back as I found them, and no emulator was started.
