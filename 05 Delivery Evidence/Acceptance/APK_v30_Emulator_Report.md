# APK v30 emulator report (22 Dec 2026, versionCode 31, versionName 30)

Branch `claude/apk30`, source = gated commit `3667c89e` (GitHub `main`, contains fix round 4 of the paper-bill screens, `pap-apk29-FIX.md`) plus the version bump in `04 Android\android\app\build.gradle` (versionCode 31, versionName "30", commit `846f3b98`, CRLF kept). **No product code was changed by this run; defects are only reported.** Phone AVD `codex_api35_google` first, then tablet AVD `hcc_tablet_api35`, one at a time, every adb call with `-s emulator-5554`. Both AVDs were started with `-no-snapshot-save`, are shut down (`adb emu kill`, no emulator / qemu process left). Logcat read before each shutdown: `FATAL EXCEPTION` 0, `ANR in` 0 (phone and tablet).

## Builds
Folder `E:\Projects\HCC\Builds\2026-12-22\` (outside the repo; `SHA256SUMS.txt`, `BUILDINFO.txt`).

| File | SHA-256 | Manifest (`aapt dump badging`) |
|---|---|---|
| HCC-30-vc31-demo-debug.apk | 740afc0749a75b355d1b3bde757bf1c2d864f7035d4f528b598deeb4075a0c9d | in.hcc.prototype, versionCode 31, versionName 30 |
| HCC-30-vc31-server-debug.apk | 8fc955f2982c6253feed1158691389b469c42978f4090fa6289e600899022cfd | in.hcc.prototype.server, versionCode 31, versionName 30-server |
| HCC-Test-CA-throwaway.cer | da467d0f5226af75ce7998ddc61acfbd79e5b5d9f96d2e24a2a0b03d3d2bed04 | the throwaway test CA used for the server APK (same file as v24 to v29) |

Pipeline: one job through `tools\Invoke-Serialized.ps1` (label apk30, JDK 21 set first, Node 25.9, no trust store): `npx tsc --noEmit`, `npm run build`, `copy-web.mjs`, `cap sync android`, `gradlew assembleDebug` (BUILD SUCCESSFUL 1m 1s), `npm run build:production`, `copy-web.mjs`, `cap sync android`, `build-production.mjs --ca <throwaway CA> --assemble` (BUILD SUCCESSFUL 9s). All exit 0, no `PKIX path building failed`. The `04 Android\node_modules` junction points at the `sf3` worktree's copy (same `package-lock.json` as v29), so `cap sync` rewrote `capacitor.settings.gradle`; that generated change was reverted (`git checkout`) after the build and is not committed. The server APK is **build-only**: no hotel server, not installed.

## Method
- UI driven through real `adb input tap` for the check-out tick box and buttons (both dialogs), the WebView DevTools socket (`adb forward` to `webview_devtools_remote_<pid>`, a small CDP client in the scratch folder, deleted afterwards) for DOM clicks, field fills through the native value setter, `getBoundingClientRect` sizes (css px), a contrast probe over all visible text nodes (4.5:1, 3:1 large), an "inner scroller" probe (any element whose scrollHeight exceeds its height), and `adb screencap` (shrunk to half size) for screenshots in `05 Delivery Evidence/Acceptance/device-v30/` (`ph-*` phone, `tab-*` tablet). A fact read from the DOM is "DOM".
- Setup commands used only to get a stay ready (as in v29): `POST_NIGHTS`, `PAYMENT`, `SF_FOLIO_OPEN` (split stay HCC-1044 on the phone), `DISCOUNT` (phone only, not needed in the end), `CHARGE`, run through the app's command runner. **The check-out on paper itself, the outage, every paper form, restore, day totals and close were done through the real screens.** Fictional guests only.
- Themes were switched with the app's own preferences (`prefs.save`). **Text size 1.3** = Android `font_scale 1.3` (root 18.2 px); both AVDs are back at font scale 1.0, rotation automatic, `wm size` reset.
- **Phone AVD:** 412 x 842 css (1080x2400, 420 dpi, text 1.0 / 1.3); **360 px** run with `wm size 945x2100` (360 x 734 css, reset afterwards); **phone landscape** with `user_rotation 1` (866 x 364). **Tablet AVD:** 1280 x 744 landscape, 800 x 1224 portrait, 600 x 904 portrait (`wm size 1200x1920`), 1023 x 544 landscape (`wm size 2046x1200`); `pointer: coarse` is true on both.
- The phone AVD kept the data of earlier runs (a closed outage 1 to 3 from the v29 run was open for the first time on this build). **The tablet AVD's demo data was reset with the app's own "reset scenario" before the paper flow**, because the earlier run had left the day's cash shift counted (no payment can be posted then); after the reset the demo clock reads 24 Oct 2026, shift open, nothing on paper. The demo hotel's invoice prefix is `DEMO`; paper numbers were typed as `DEMO/2627/M....`.

## Counts
Phone and tablet results are counted separately where a row has both columns (paper table), as in the v29 report. The tally is at the end of section G.

## A. Build
| # | Check | Result | Notes |
|---|---|---|---|
| B1 | `npx tsc --noEmit` | PASS | exit 0 |
| B2 | `npm run build` and `npm run build:production` | PASS | exit 0 |
| B3 | Demo APK `assembleDebug` | PASS | 7,059,344 bytes |
| B4 | Server APK `assembleProductionDebug` with the throwaway CA | PASS | 7,173,163 bytes, build-only |
| B5 | Manifests read with aapt | PASS | demo 31 / 30, server 31 / 30-server |
| B6 | Demo APK installed over the old data, phone AVD | PASS | `adb install -r` Success; `dumpsys`: versionCode=31, versionName=30; starts, Modules home, Owner |
| B7 | Demo APK installed, tablet AVD | PASS | `dumpsys`: versionCode=31, versionName=30 |
| B8 | Server APK installed / started | NOT RUN | needs a hotel server and CA flow; no deployment script may be run here |

## B. Tablet fixes T1 to T9 (v28 `tabfix`), smoke
| # | Check | Result | Notes |
|---|---|---|---|
| T1a | Top bar: user chip whole, inside the window (portrait 800, text 1.0) | PASS | chip 689-788 of 800, 48 high, bar 48 |
| T1b | Same at text 1.3 (portrait 800 and 600 px wide) | PASS | 800: chip 659-788, whole; 600: chip 459-588 whole, the bar wraps to two rows (97 px); tab-16 |
| T2 | Status bar colour per theme | NOT RUN | not repeated |
| T3a | Action column sticky: Arrivals, Reservations, Cash book (portrait 800) | NOT RUN | not repeated |
| T3b | Cash book "Open day" visible up to 1023 px | NOT RUN | not repeated |
| T3c | Guests & folios list at 601 px, text 1.3 | NOT RUN | not repeated |
| T4a | Controls under 48 px on Arrivals, Reservations, Cash book, Day closing, Cashier, Guests (portrait) | NOT RUN | portrait list not swept; landscape see T4e |
| T4b | Day closing banner text 11 px | NOT RUN | not repeated |
| T4c | Tick-box / radio label heights (split dialog, Owner digest) | NOT RUN | not repeated |
| T4d | Tick-box label height: check-in tariff tick | NOT RUN | not repeated |
| T4e | Landscape 1280 x 744: controls at least 48 px on the paper page and the pages swept (Reservations, Folios, Reports, Day closing, Arrivals, Cash book) | FAIL | the desktop shell is 44 px high in landscape (tabs, chips, inputs, buttons): D30-4 |
| T5 | Day closing "Close 24 Oct" whole | NOT RUN | not repeated |
| T6 | Reception's complimentary request toast | NOT RUN | not repeated |
| T7 | Cash book header CSV / Excel | NOT RUN | not repeated |
| T8 | Folio tab buttons 10 px, 48 high | NOT RUN | not repeated |
| T9 | Console error "Error injecting safe area CSS" gone at first start | NOT RUN | needs `pm clear` |

## C. Themes (light, dark, high contrast)
| # | Check | Result | Notes |
|---|---|---|---|
| H1 | Phone: Owner digest, Rate back-test, Reports, Kitchen display, Maintenance in light / dark / hc | NOT RUN | only the paper page and dialogs were swept in dark / hc |
| H2 | Phone: folio dialog (booking dialog) in dark / hc | PASS | 0 text below AA, no sideways scroll, no control under 48 (412) |
| H3 | Tablet: Owner digest, Back-test, Reports, Kitchen display, Day closing, Cash book in dark / hc | NOT RUN | not repeated |
| H4 | Phone: Owner digest at text 1.0 and 1.3 | PASS | table 379 of 412, no sideways scroll, no control under 48 |
| H4b | Phone: Rate back-test at text 1.3 | NOT RUN | page not located in this run |
| H5a | Dialogs in dark and hc, phone **and** tablet: check-out (with the paper box), split bill, move charge, charge, payment, discount, cancel, make complimentary, folio | PASS | contrast 0 below AA on all 18 runs; on the phone `sf-split` has an input 380 x 22 (D30-3) |
| H5b | Payment-correction dialog, QR cards sheet, PM calendar, report-library row in dark / hc | NOT RUN | not repeated |

## D. Technical notes round 2
| # | Check | Result | Notes |
|---|---|---|---|
| N1 | Manager's flash shows the row "Comps" | NOT RUN | not repeated |
| N2 | Company-credit estimate counts a meal plan | NOT RUN | tried: the tablet's company stay HCC-1044 (Deccan Pharma, limit Rs 1,50,000, Rs 83,700 left) accepted a Rs 100 request and the approval row shows only the amount; no stay with a meal plan and a limit tight enough to produce the refusal text was set up |

## E. Paper re-entry (fix round 4), phone 412 px and tablet
Roles by `switchUser`. "Phone" = 412 px (and 360 px where stated); "Tablet" = 1280 landscape, 800 and 600 portrait, 1023 landscape.

| # | Check | Phone | Tablet | Notes |
|---|---|---|---|---|
| P1 | Page opens as Owner, five tabs (Outage, Invoices, Receipts, Numbers, Log) | PASS | PASS | opened by the app router (`go('paper')`), the menu path and search were not driven this time; tabs now short ("Receipts", "Log") |
| P2 | Same as Manager | PASS | NOT RUN | phone: five tabs, invoices list; forms not all opened |
| P3 | Same as Reception | PASS | NOT RUN | phone: five tabs, invoices list |
| P4 | Outage: declare (Owner) | PASS | PASS | "Manual mode declared"; header and examples say `DEMO/2627/M...` |
| P5 | A stay checked out on paper appears under "Waiting" (real check-out dialog) | PASS | PASS | phone HCC-1047 and HCC-1043 (text 1.3), tablet HCC-1041 and HCC-1043; the Invoices tab shows the count |
| P6 | Paper invoice, GST % field left at its start value | PASS | PASS | the field starts at 5 and the invoice is entered ("Paper invoice entered"); date starts at the check-out day |
| P6b | GST % typed as 500: refusal names line and field | PASS | NOT RUN | "Line 1, GST %: type the rate as a percent between 0 and 28 (for example 5)." |
| P7 | Paper invoice entered and confirmed (Owner, one line) | PASS | PASS | two-line invoice, Reception entry waiting for confirmation and Manager confirm were not run |
| P8 | Paper receipt (FO-09) | PASS | NOT RUN | "Paper receipt entered" |
| P9 | Paper shift (FO-10) with two paid-outs, book difference named | PASS | NOT RUN | "Book Rs 4,500, counted Rs 5,000" refused; exact count accepted; tablet entered a shift without paid-outs (PASS, listed in P12) |
| P10 | Cancel a number, take it back, cancel again; record a bill book | PASS | PASS | tablet: bill book 101-150 only |
| P11 | Restore, blockers named, FO-23 totals, close with a reason, countersign | PASS | NOT RUN | phone Owner: close disabled until M0020 is entered or cancelled and R-0041 sits on a shift sheet; Owner closes over the collection difference with a reason |
| P12 | Log (CC-03) lists invoice, cancelled number, receipt, **shift** | PASS | PASS | phone: all four types; tablet: invoice and shift (the types entered there) |
| P13 | Phone: every control 48 px on all five tabs and all sub-screens, 412 px, text 1.0 and 1.3 | PASS | n/a | 0 controls under 48; at 360 px only the demo-only "Open demo controls" 34 x 48 |
| P14 | No sideways scroll (document width = window) | PASS | PASS | phone 412 / 360, landscape 866; tablet 1280, 800, 600, 1023; text 1.0 and 1.3 |
| P15 | Entry takes the whole height; page is one screen, only a list scrolls (DEC-213) | PASS | PASS | phone portrait: document 842 of 842 on every tab and sub-screen. Tablet: entry body 450 px at 1280 x 744, 856 at 800 x 1224, 477 at 600 (1.3); 231 at 1023 x 544 (1.3) |
| P15L | Phone **landscape** (866 x 364): forms usable | FAIL | n/a | D30-2 |
| P16 | Phone: nested touch scrolling (real swipe) | NOT RUN | n/a | not repeated |
| P17 | Phone: shift form with paid-outs stays one screen; the paid-out list scrolls in its own box | PASS | NOT RUN | 1.0: list box 232 of 222; 1.3: 495 of 131 |
| P18 | Phone: Log is cards below 900 px, every value labelled | PASS | n/a | `data-label` "Type / Number / Date / Who / Amount / Status" shown as "Type: invoice" |
| P19 | Text 1.3: tabs, forms, nothing clipped | PASS | PASS | phone 412: all five tabs fit (no "More" menu), no screen scrolls except lists; 360: tabs fold into "More" (items 48 high) and several screens scroll, see section F; tablet 800 / 600 fit |
| P20 | Dark and high-contrast themes on the paper page, all five tabs and the entry screens | PASS | PASS | 0 text below AA, 0 controls under 48 (phone) |
| P21 | Accountant, Cashier, Housekeeper cannot reach the page | PASS | NOT RUN | no menu entry; `go('paper')` returns to Modules home; the "No access" panel stays unreachable (as in v29) |
| P22 | Owner countersign of a Manager's close | NOT RUN | NOT RUN | the Owner closed and countersigned in one step; Manager-closed outage not repeated |
| P23 | Log "Print" opens the Android print sheet | PASS | PASS | phone and tablet: preview shows only the log with labels, Back closes it, app intact |
| P24 | Soft keyboard on paper forms | NOT RUN | NOT RUN | no keyboard test on an emulator |

## F. Fix round 4 on the emulator: v29 defect to v30 result
| v29 ID | Sev | v30 result | Evidence |
|---|---|---|---|
| D29-1 check-out on paper | S2 | **FIXED (function)**, new layout defect D30-1 on the phone | phone and desktop dialog: the box "The guest was given a paper bill" is absent with no outage (ph-02, tab-06); present only with an open outage, for Owner, Manager and Reception; absent for Cashier, Accountant; absent on a split stay (HCC-1044 on the phone, HCC-1042 on the tablet); ticking changes the button to "Check out on paper" and the note to "issues no invoice number"; real taps on both dialogs put the stay under Waiting (ph-04..06, tab-08..10). Desktop button is enabled while blockers are listed and the command refuses with a plain message (O30-3). |
| D29-2 GST % | S2 | **FIXED** | field "GST %" starts at 5; 500 refused naming "Line 1, GST %"; 5 enters (ph-09, ph-10) |
| D29-3 phone page scrolls | S3 | **FIXED at 412 portrait; NOT FIXED in landscape and partly at 360** | portrait 412: document = window on every tab / sub-screen (text 1.0 and 1.3). Landscape: D30-2. 360 x 734: see "Known leftovers" |
| D29-4 paise in blockers | S3 | **FIXED** | "2026-10-24: paper collections Rs 7,300, HCC Rs 0" (ph-12) |
| D29-5 tablet portrait entry panel | S3 | **FIXED** | 800 x 1224 body 856 px, nothing scrolls (tab-14); also 600 px at 1.3 (477) |
| D29-6 "Approva" at text 1.3 | S4 | **FIXED** | label "Approve", whole, five tabs 82 px each (ph-27) |
| D29-7 controls under 48 on the paper page | S4 | **FIXED on the phone; NOT FIXED on the tablet in landscape** | phone: 0 under 48 on all screens at 412 (1.0, 1.3); "Cancel" 63 x 48. Tablet landscape 1280: 44 px high (D30-4) |
| D29-8 field names on log cards | S4 | **FIXED** | "Type: invoice", "Number: ...", "Date", "Who", "Amount", "Status" (ph-22) |
| D29-9 `DEMO/...` series | S4 | **FIXED** | header "Series DEMO/2627/M", placeholders and first-number hints `DEMO/2627/M....`; `DEMO/2627/M0021` accepted. A hotel whose series row says HPE was not run |
| D29-T1 landscape entry shows a sliver | S2 | **FIXED on the tablet; NOT FIXED on a phone in landscape** | 1280 x 744: entry body 450 px (tab-11); 1023 x 544 at 1.3: 231 px (6 px scroll on Line / Amounts); phone 866 x 364: D30-2 |
| D29-T2 narrow controls outside the paper page | S4 | **NOT FIXED (as announced); measured** | see "Known leftovers" |
| D29-T3 shift sheet missing from the log | S3 | **FIXED** | shift row `PSH-....` in the log on phone and tablet, and on the printout |
| D29-T4 digits hint on bill-book fields | S4 | **FIXED** | labels "First number (digits, e.g. 101)", hint "Digits only: DEMO/2627/M0101 -> 101." (tab-07). Typing the full number is still refused with the older generic sentence |
| D29-T5 log printout | S4 | **FIXED** | print sheet shows the log alone with labels, no app bar or breadcrumb (ph-23, tab-13) |

### Known leftovers, measured (not fixed, as asked)
- **Screens that still scroll at 360 x 734 css and text 1.3** (the window here is 46 px lower than the browser run of the fix report): Outage > Restoration 672 of 381 and Day totals 731 of 381 (panel body), invoice Totals 259 of 208, paper shift Shift / Cash 167 of 139, Receipts 185 of 139, Paid-outs 218 of 139, Numbers > Bill books 351 of 313 and Cancelled 678 of 313, Invoices > Confirmed list 538 of 313, Log (a list). At **360 x 734 and text 1.0**: Outage 544 of 391 and Day totals 576 of 391, Paid-outs 206 of 199 (7 px), Confirmed list 398 of 319; every other form fits. The fix report listed five screens; at 360 / 1.3 on this window height eleven scroll.
- **412 px, text 1.3**: Outage > Restoration 642 of 489 and Day totals 679 of 489 scroll inside the panel; all invoice, receipt and shift sub-screens fit.
- **Controls under 48 px outside the paper page**: tablet 800 portrait: top-bar Search icon 42 x 48 (text 1.0 and 1.3), breadcrumb "Front Desk" 25-32 x 48 at 1.3; tablet 1280 landscape: filter chip "All" 50 x 44 (Reservations, Folios), Day closing "Open" 73 x 44, Reports favourite stars 44 x 44, Cash book "Open day" 76 x 44; phone 412: see D30-3. Reports "More" was not found as a separate control in this run.
- **User chip at the 600 px tablet width, text 1.3**: whole (459-588 of 600, 48 high); the top bar wraps to two rows (97 px). Not a defect on this AVD.

## G. Smoke of the main v28 / v29 rows
| # | Check | Result | Notes |
|---|---|---|---|
| S1 | Version read on the device | PASS | `dumpsys` 31 / 30 on phone and tablet |
| S2 | Phone folio bottom bar shows "Record payment" whole (1.0 and 1.3) | PASS | 177 x 48 at 1.0; 224 x 48, Add charge 146 x 48, More 380 x 48 at 1.3 |
| S3 | "Split bill" is a button, 48 high | PASS | 87 x 48 at 1.0, 104 x 51 at 1.3 |
| S4 | Owner digest as cards, no sideways scroll (phone, 1.0 and 1.3) | PASS | table 379 of 412 |
| S5 | Rate back-test cards on the phone | NOT RUN | page not located |
| S6 | Phone controls under 48 px on the pages swept | FAIL | 412 px: D30-3 |
| S7 | Tablet: no "Invalid Date" / "NaN" on the main pages | NOT RUN | not read |
| S8 | Report library total rows | NOT RUN | not repeated |
| S9 | Split-bill dialog, two folios, folio switcher (tablet) | NOT RUN | the dialog opened for the contrast sweep only |
| S10 | Phone text 1.3: bottom tab bar | PASS | "Approve" (see D29-6) |
| S11 | Phone dialogs: complimentary, QR cards sheet, payment correction, wake-up alert, merge screen, hall quotation print | NOT RUN | complimentary only in the theme sweep |
| S12 | Phone: Reports with Daily operations paging and Cash book totals | NOT RUN | not repeated |

### Tally
Counting every PASS / FAIL / NOT RUN cell of sections A to E and G (the paper table has a phone and a tablet cell per row, "n/a" cells are not counted; the fix table F is not counted again): **93 results: PASS 51, FAIL 3, NOT RUN 39.** The three FAILs are T4e (tablet landscape controls 44 px, D30-4), P15L (phone landscape forms unusable, D30-2) and S6 (phone controls under 48 px outside the paper page, D30-3); D30-1 (check-out tick-box text overflow) is a layout defect found inside rows that otherwise passed (D29-1 in table F). Defects: 4 new (D30-1 to D30-4; none S1, one S2, one S3, two S4), observations O30-1 to O30-5. Of the 14 v29 defects (D29-1 to D29-9, D29-T1 to D29-T5): 10 fixed, 2 fixed on the phone / tablet portrait but not everywhere (D29-3, D29-7), D29-T1 fixed on tablets but not on a phone in landscape, D29-T2 left open by design.

## New defects (not fixed; report only)
Severity: S1 blocks use, S2 a feature cannot be used as intended, S3 a rule or readability is broken, S4 cosmetic or minor.

| ID | Sev | Where | What | Steps | Screenshot |
|---|---|---|---|---|---|
| D30-1 | S3 | Phone check-out dialog, tick box "The guest was given a paper bill" | The label is a fixed 48 px box but its text needs 92 px at text 1.0 and 150 px at 1.3: the sentence runs out of the beige box and over the next note ("All clear..." at 1.0, the red "Confirm is available when every item shows Done" at 1.3, and the blocker text in the high-contrast theme), so two texts overlap. The box itself still ticks. The desktop dialog is fine (label 63 px at 1.0, 94 px at 1.3, no overflow) | open a check-out on the phone with an outage open; scroll to the box; repeat at font scale 1.3 and in dark / high contrast | ph-04, ph-26, ph-28, ph-35-hc |
| D30-2 | S2 | Paper re-entry, **phone landscape** (866 x 364 css) | Every panel is 12 to 40 px high (Outage 513 of 40, Invoices 133 of 24, forms 158 of 16, Log 2,864 of 12): the entry and receipt / shift forms show one sliver of a field, so nothing can be entered. This is D29-T1 again on a phone; the tablet landscape sizes (1280 x 744, 1023 x 544) are fine | phone AVD, `user_rotation 1`, Paper re-entry > Invoices > Enter the paper invoice | ph-36, ph-37 |
| D30-3 | S4 | Phone 412 px, outside the paper page | Controls under 48 px: cash book "Payment methods..." 158 x 44 and "Bank accounts..." 134 x 44; Rooms "Manage list... Floors" 168 x 44; Housekeeping "Manage list... task type / zones" 351 x 44; Customers search field 324 x 21; split-bill dialog input "Reason for the change" 380 x 22 | read the controls on those pages | none (DOM only) |
| D30-4 | S4 | Tablet landscape 1280 x 744 (desktop shell, `pointer: coarse`) | Paper page tabs and sub-tabs, inputs, "Record book", "Cancel", "Print" and the list filter chips on the other pages are 44 px high, not 48 (D29-7 was fixed for the phone and the 800 px portrait only) | Paper re-entry > any tab, 1280 landscape | tab-10, tab-12 |

Observations (not defects): **O30-1** after "Check out on paper" the phone opens a folio preview that says "Not yet issued · Number allocated once at checkout" (ph-30): wording for a stay that was checked out and will never get a system number; the desktop opens the normal guest folio (tab-09). **O30-2** in phone landscape a white strip about 38 px wide stays left of the app (ph-37). **O30-3** the desktop check-out button "Check out on paper" is enabled while the dialog lists blockers; the command then refuses ("Settle the folio exactly before checkout...", tab-04), the phone button is disabled with an explanation. **O30-4** the example in the invoice number field (`DEMO/2627/M0012`) is outside a freshly recorded bill book (101-150); it is only an example. **O30-5** the date field of the invoice entry starts at the day recorded at check-out (24 Oct) as intended by the fix.

## What was not run, and why
- **Server APK** (`in.hcc.prototype.server`): built and manifest read only, never installed: no hotel server, no certificate flow, no deployment script may run here. The paper page through the server (production sync), the server's close-blocker wording (still "paise" in `08 Production`, see the fix report) and check-out on paper against a server are not covered.
- **Real devices**: none connected; touch behaviour was tested with `adb input tap` on the AVDs only, no swipe test (P16), no soft keyboard (P24).
- **Tablet rows from `tabfix` (T2 to T9, T3, T4a to T4d) and the tablet smoke rows S7 to S9**: not repeated, the run was spent on the failed and never-run paper rows.
- **Paper flow on the tablet**: only the Owner was used there; Manager / Reception tablet forms, the two-line invoice, Reception entry with Manager confirmation, receipts, paid-outs, cancel / take back, restore / close / countersign (P22) were done on the phone only (Owner) or not at all.
- **Manager-closed outage countersigned by the Owner** (P22), the HPE-prefix refusal (D29-9 with a hotel whose series row says HPE), two-line paper invoice.
- **Themes**: dark / high contrast on the main pages (H1, H3), QR cards sheet, payment-correction dialog, PM calendar, report-library row (H5b); Rate back-test page (H4b, S5); status bar colours per theme (T2).
- **N1** (Comps row), **N2** (company-credit estimate with a meal plan: no suitable stay, see section D), **T9** (needs `pm clear`).
- **Phone**: S11 dialogs other than complimentary, S12 Reports paging; the phone status bar per theme.
- **Phone at 360 px**: only the paper page and the swept pages; the AVD is 412 px, 360 was made with `wm size`.
