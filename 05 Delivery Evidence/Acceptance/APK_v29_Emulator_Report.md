# APK v29 emulator report (21 Dec 2026, versionCode 30, versionName 29)

Branch `claude/apk29`, source head `77a4334f` (= `claude/sf3` with `claude/mre` merged) plus the version bump in `04 Android\android\app\build.gradle` (versionCode 30, versionName "29"). **No product code was changed by this run; defects are only reported.** Phone AVD `codex_api35_google` first, then tablet AVD `hcc_tablet_api35`, one at a time, every adb call with `-s emulator-5554`. Both AVDs were started with `-no-snapshot-save` and are shut down (`adb emu kill`, no qemu / emulator process left). Logcat read before each shutdown is not available for the phone (shut down before it was read); tablet: `FATAL EXCEPTION` 0, `ANR in` 0.

## Builds
Folder `E:\Projects\HCC\Builds\2026-12-21\` (outside the repo; `SHA256SUMS.txt`, `BUILDINFO.txt`).

| File | SHA-256 | Manifest (`aapt dump badging`) |
|---|---|---|
| HCC-29-vc30-demo-debug.apk | f8e1a76a2d817914f5aa348b0d6d31540dbe92a139e5327a4ad3062209c00a92 | in.hcc.prototype, versionCode 30, versionName 29 |
| HCC-29-vc30-server-debug.apk | d48ce85b9e9db69f3d88489fa70d416a8936337890ab65a6b4dc62606bd94e0f | in.hcc.prototype.server, versionCode 30, versionName 29-server |
| HCC-Test-CA-throwaway.cer | da467d0f5226af75ce7998ddc61acfbd79e5b5d9f96d2e24a2a0b03d3d2bed04 | the throwaway test CA used for the server APK (same file as v24 to v28) |

Pipeline: one job through `tools\Invoke-Serialized.ps1` (label apk29, JDK 21 set first, it waited behind another session's merge check): `npx tsc --noEmit`, `npm run build`, `copy-web.mjs`, `cap sync android`, `gradlew assembleDebug`, `npm run build:production`, `copy-web.mjs`, `cap sync android`, `build-production.mjs --ca <throwaway CA> --assemble`. All exit 0, no `PKIX path building failed`, no trust store used. The `04 Android\node_modules` junction pointed at the `sf3` worktree's copy, so `cap sync` rewrote `capacitor.settings.gradle` with a junction-relative path; that generated change was reverted (`git checkout`) after the build and is not in the commit. The server APK is **build-only**: no hotel server is set up, so it was not installed or started (see "Not checked").

## Method
- UI driven through `adb` taps plus the WebView DevTools socket (`adb forward` to `webview_devtools_remote_<pid>`, a small CDP client): DOM clicks, field fills through the native value setter, `getBoundingClientRect` for sizes (css px), a contrast probe over all visible text nodes (4.5:1, 3:1 for large text), `adb screencap` for screenshots (shrunk). A fact read from the DOM is "DOM". Screenshots: `05 Delivery Evidence/Acceptance/device-v29/` (`ph-*` phone, `tab-*` tablet).
- Themes were switched in the app's own preferences on the tablet (`prefs.save`, which also repaints the status bar) and with `data-theme` on `<html>` on the phone (the phone status bar was therefore not checked per theme).
- **Text size 1.3** = Android font scale 1.3 (`settings put system font_scale 1.3`, in-app size Default, root 18.2 px). Font scale is back to **1.0** on both AVDs; the tablet's rotation is back to automatic.
- **The phone AVD is 412 css px wide** (1080x2400, 420 dpi). **360 px was not run** (no 360 px AVD / `wm size` change in this run). Tablet: 1280 x 744 landscape, 800 x 1224 portrait (`user_rotation 1`), and 1023 x 600 landscape through `wm size 2046x1200` (reset afterwards).
- Both AVDs held data of earlier runs (Ananya Rao complimentary, split stay HCC-1042, etc.); the demo clock reads 24 Oct 2026. The demo hotel's invoice prefix is `DEMO`, so paper numbers were typed as `DEMO/2627/M00nn` (D29-9).
- **A stay can only be put "on paper" by a command** (D29-1): the check-out screens have no paper option. To reach the Invoices tab I posted the nights, paid the balance and ran `CHECKOUT {paperNeeded:true}` through the app's own command runner (`useHcc().run`), the same path the screens use. Fictional guests only (Nisha Desai, Kabir Sen, Dev Malhotra).

## Counts
**83 results (the paper table P1-P22 has a phone and a tablet result per row): PASS 65, FAIL 6, NOT RUN 12.** Defects: 9 (D29-1 to D29-9; none S1; two S2, three S3, four S4). Observations O29-1 to O29-4.

## A. Build
| # | Check | Result | Notes |
|---|---|---|---|
| B1 | `npx tsc --noEmit` | PASS | exit 0 |
| B2 | `npm run build` and `npm run build:production` | PASS | exit 0 |
| B3 | Demo APK `assembleDebug` | PASS | 7,054,496 bytes |
| B4 | Server APK `assembleProductionDebug` with the throwaway CA | PASS | 7,168,463 bytes, build-only |
| B5 | Manifests read with aapt | PASS | demo 30 / 29, server 30 / 29-server |
| B6 | Demo APK installed over the old data, phone AVD | PASS | `adb install -r` Success, starts, Modules home, Owner |
| B7 | Demo APK installed, tablet AVD | PASS | `dumpsys package`: versionCode=30, versionName=29 |
| B8 | Server APK installed / started | NOT RUN | needs a hotel server and CA flow; no deployment script may be run here |

## B. Tablet fixes T1 to T8 (`tabfix-DONE.md`), tablet AVD
| # | Check | Result | Notes |
|---|---|---|---|
| T1a | Top bar: user chip whole, inside the window (portrait 800, text 1.0) | PASS | chip 689-788 of 800, 48 high, bar 56 px, tab-01-home-p |
| T1b | Same at text 1.3 | NOT RUN | the probe picked the wrong element at 1.3; the bar was not measured, see tab-16-t13-paper for the picture (chip whole on the right, bar one row) |
| T2 | Status bar colour per theme (screencap pixels, portrait) | PASS | light (255,252,248) with dark icons (102,101,99); dark (36,28,25) with light icons; high contrast (94,22,32) with light icons: the same values as the tabfix report |
| T3a | Action column sticky inside the panel: Arrivals, Reservations, Cash book (portrait 800) | PASS | Arrivals "Start check-in" 671-756 in a panel 17-783; Reservations last cell 723-771; Cash book "Open day" 696-760 |
| T3b | Cash book "Open day" visible in landscape up to 1023 px | PASS | at 1023 px: 618-682 inside the panel 17-694, sticky; at 1280 it is simply in view (834-898) |
| T3c | Guests & folios list | NOT RUN | the page opened for `guests` is the profile list, no action-column table; the folio list was not located |
| T4a | Controls under 48 px on Arrivals, Reservations, Cash book, Day closing, Cashier, Guests (portrait) | PASS | 0 (only the "Skip to main content" link, 161x37, which is a skip link) |
| T4b | Day closing banner text 11 px | PASS | eyebrow, p, pill all 11 px |
| T4c | Tick-box / radio label heights: split-bill routing, Owner digest | PASS | split dialog labels 48 high (box 16); digest 32 labels, minimum 48 |
| T4d | Tick-box label height: check-in tariff tick | NOT RUN | the guided check-in opened (HCC-1050) but the tariff step was not reached; nobody was checked in |
| T5 | Day closing: "Close 24 Oct" whole, step rail inside the window | PASS | button 363-508 inside its box, rail 768/768 |
| T6 | Reception's complimentary request toast says "requested" | PASS | "Complimentary stay requested - it waits for a Manager or the Owner to approve it" (tab-07-comp-toast) |
| T7 | Cash book header CSV / Excel not clipped, no overlap | PASS | CSV 427-510, Excel 518-609, same row |
| T8 | Folio tab buttons 10 px, 48 high | PASS | split stay HCC-1042: "A . Vikram Shah" 10 px 132x48, "B . Sahyadri ..." 10 px 269x48; dialog `.btn` 10 px |
| T9 | Console error "Error injecting safe area CSS" gone at first start | NOT RUN | needs `pm clear` (not allowed: no wiping) |

## C. Theme fixes (`thm-DONE.md`): light, dark, high contrast
Probe: contrast of every visible text node (0 below AA expected; the phone avatar "S" is a white circle drawn by a pseudo element and is ignored), controls under 48 px, sideways scroll.

| # | Check | Result | Notes |
|---|---|---|---|
| H1 | Phone: Owner digest, Rate back-test, Reports, Kitchen display, Maintenance in light / dark / hc (text 1.0) | PASS | 0 below AA, 0 controls under 48, document width = window (412/412) on all 15 runs |
| H2 | Phone: folio dialog (Riya Mehta) in light / dark / hc | PASS | 0 below AA, 0 under 48, 412/412; ph-27-folio-dark, ph-27-folio-hc |
| H3 | Tablet (portrait 800): Owner digest, Rate back-test, Reports, Kitchen display, Day closing, Cash book in light / dark / hc | PASS | 0 below AA, 0 controls under 48, 800/800 on all 18 runs; tab-theme-*-closing |
| H4 | Phone: Owner digest and Rate back-test at text 1.3 | PASS | no control under 48, no sideways scroll, digest table 379/379 |
| H5 | Split bill dialog, payment-correction dialog, QR cards sheet, move-charge dialog, PM calendar, report-library selected row in dark and hc | NOT RUN | only the pages above and the folio dialogs were swept |

## D. Technical notes round 2, on screen
| # | Check | Result | Notes |
|---|---|---|---|
| N1 | Manager's flash shows the row "Comps" (tablet, report library) | PASS | row "Comps 0 0", the basis text says what a comp is (posted Rs 0 night with its memo, DEC-266); tab-18-flash. The value 1 after a posted free night was not produced |
| N2 | Company-credit estimate counts a meal plan | NOT RUN | the figure only shows in the company-credit refusal / approval; no company stay with a limit and a meal plan was set up |

## E. NEW page "Paper re-entry" (`pap-lanes56-*.md`)
Roles by `switchUser` (Demo controls "Preview as"). "Phone" = 412 px, "Tablet" = 800 px portrait, 1280 landscape.

| # | Check | Phone | Tablet | Notes |
|---|---|---|---|---|
| P1 | Page opens from Menu > Front Desk > Paper re-entry (search finds it) as Owner | PASS | PASS | five tabs: Outage, Invoices, Receipts and shifts, Numbers, Log (CC-03) |
| P2 | Same as Manager | PASS | PASS | restore, countersign, bill book and cancel forms present |
| P3 | Same as Reception | PASS | PASS | no restore, no bill book / cancel form, "A Manager or the Owner confirms" on its own invoice |
| P4 | Outage: declare (Owner) | PASS | PASS | "Manual mode declared"; the example number in the field (`HPE/2627/M0012`) is refused in the demo hotel (D29-9); `DEMO/2627/M0012` accepted |
| P5 | A stay checked out on paper appears under "Waiting for a paper number" | FAIL | FAIL | D29-1: the screens give no way to check out on paper; reached with a command only |
| P6 | Paper invoice with two lines, rate typed as the label says (500) | FAIL | NOT RUN | D29-2: refused with a misleading message; the field starts at 500 |
| P7 | Paper invoice with two lines, rate typed as 5 | PASS | PASS | "Paper invoice entered"; Owner entry is confirmed at once, Reception entry waits "A Manager or the Owner confirms", Manager Confirm gives "Paper invoice confirmed" (phone and tablet) |
| P8 | Paper receipt (FO-09) | PASS | PASS | "Paper receipt entered" |
| P9 | Paper shift (FO-10) with two paid-outs | PASS | PASS | book difference named (Rs 900 vs counted 800, then exact with both paid-outs): "Paper shift entered"; the paid-out list grows the form (D29-3) |
| P10 | Cancel a number, take it back, cancel again; record a bill book | PASS | PASS | "Number marked cancelled" / "Number is no longer cancelled"; Reception has neither form |
| P11 | Restore the outage, try to close, enter FO-23 day totals, close | PASS | PASS | close is disabled with a named blocker until the day totals are saved; Owner closes over a difference with a reason; Manager closes when the totals agree; the blocker words show raw paise (D29-4) |
| P12 | Log (CC-03) lists invoice, cancelled number, receipt, shift | PASS | PASS | phone as cards (rows `display:block`, table 375/375), tablet a table 762/762 with Print |
| P13 | Phone 412 px: every control 48 px high on all five tabs | FAIL | n/a | tab buttons 41-45 px wide (height 52-68) and the invoice entry's "Cancel" link 49x44; D29-7 |
| P14 | No sideways scroll (document width = window) on all five tabs | PASS | PASS | phone 412/412 (360 px NOT RUN, see below), tablet 800/800 and 1280/1280; at text 1.3 too |
| P15 | Phone: does the invoice entry scroll as a whole or only its lines panel (DEC-213)? | FAIL | PASS | phone: the lines panel scrolls inside (371 px window, content 416 to 836 px with 2 lines) but the page also scrolls as a whole on every tab (document 946 to 2,601 px against 842) and the header fields and "Enter" travel with it: a task scrolls (D29-5). Tablet: the page is fixed (1224/1224) and the form scrolls inside its panel, but see D29-6 |
| P16 | Phone: nested touch scrolling in the lines panel (real `adb input swipe`) | PASS | n/a | swipe inside the lines panel scrolled the panel first (0 to 251 to 465 of 465), then the page took over (844 to 1082): no scroll trap |
| P17 | Phone: the shift form grows with each paid-out | PASS | PASS | phone page 1846 to 2105 to 2365 px (259 px each, whole page scrolls); tablet panel content 638 to 1153 px inside a 461 px panel |
| P18 | Phone: Log is cards below 900 px | PASS | n/a | but the card values carry no field names (D29-8) |
| P19 | Text size 1.3: five tabs, entry form, no sideways scroll, nothing clipped | PASS | PASS | phone tabs fold into a "More" menu (Numbers, Log inside it); widths fine; tablet 800/800 on Paper, Day closing, Cash book, Arrivals, Digest, Back-test; D29-7 for 44 px items |
| P20 | Dark and high-contrast themes, all five tabs | PASS | PASS | contrast 0 below AA, 0 controls under 48 (tablet) / only tab-strip widths (phone); ph-13-dark-invoices, ph-14-hc-numbers, tab-17-hc-log |
| P21 | Accountant, Cashier and other roles | NOT RUN | NOT RUN | the page is for Owner, Manager, Reception only; the "No access" screen for another role was not opened |
| P22 | Countersign (Owner) after a Manager closed an outage | PASS | PASS | tablet: "CC-01 Sr. 2 . closed" with a "Countersign (Owner)" button; phone Owner closing countersigns at once |

## F. Smoke of the main v28 rows (`APK_v28_Emulator_Report.md`)
| # | Check | Result | Notes |
|---|---|---|---|
| S1 | Version read on the device | PASS | tablet `dumpsys`: 30 / 29 (phone installed by the same file) |
| S2 | Phone folio bottom bar shows "Record payment" whole (text 1.0 and 1.3) | PASS | 177x48 at 1.0; 224x48, Add charge 146x48, More 380x48 at 1.3, none clipped (D27-1 stays fixed) |
| S3 | "Split bill" is a button, 48 high | PASS | 87x48 at 1.0, 104x51 at 1.3 |
| S4 | Owner digest as cards, no sideways scroll (phone, 1.0 and 1.3) | PASS | table 379/379, 412/412 |
| S5 | Rate back-test cards, no table, no sideways scroll (phone, 1.0 and 1.3) | PASS | 0 tables, no control under 48 |
| S6 | Phone controls under 48 px on the pages swept | PASS | none on digest, back-test, reports, kitchen display, maintenance, folio |
| S7 | Tablet: no "Invalid Date" / "NaN" on Cash book, Day closing, Customers, Kitchen display, Digest, Back-test | PASS | tablet 1280 |
| S8 | Tablet: Daily operations and Cash book in the report library show their total rows | PASS | "Total" and "Range total" |
| S9 | Tablet: split-bill dialog, two folios, folio switcher | PASS | HCC-1042 A and B shown, routing tick labels 48 high |
| S10 | Phone text 1.3: bottom tab bar | FAIL | the tab "Approvals" is cut to "Approva" (D29-6) |
| S11 | Phone: complimentary dialog, QR cards sheet, payment correction dialog, wake-up alert, merge screen, hall quotation print, print dialog | NOT RUN | not repeated in this run |
| S12 | Phone: Reports with Daily operations paging and Cash book totals | NOT RUN | only the tablet was checked |

## Defects (not fixed; report only)
Severity: S1 blocks use, S2 a feature cannot be used as intended, S3 a rule or readability is broken, S4 cosmetic or minor.

| ID | Sev | Where | What | Steps | Screenshot |
|---|---|---|---|---|---|
| D29-1 | S2 | Paper re-entry > Invoices, phone and tablet | No screen puts a stay "on paper": `CHECKOUT {paperNeeded}` is sent by no check-out dialog (the only callers are the production sync layer and tests), so the list "Waiting for a paper number" is always empty and "Enter the paper invoice" cannot be reached by a user. The tab's own empty text says "A stay checked out on paper appears here" | open the page, open an outage, Invoices: "Nothing waits for a paper number"; search the check-out dialogs for a paper option: none | ph-04-outage-open (empty list) |
| D29-2 | S2 | Invoice entry, line field "GST rate (basis points, 500 = 5 %)" | The field starts at 500 and is labelled in basis points, but the code multiplies what is typed by 100, so 500 becomes 50,000 and the entry is refused with "Type one to eight invoice lines; each needs a description, a gross amount and its tax rate" (which names no field). Only 5 works | Invoices > Enter the paper invoice, fill a line with the pre-filled 500, press Enter | ph-19-t13-invoice-entry (shows 500) |
| D29-3 | S3 | Paper re-entry, phone, all five tabs | The page scrolls as a whole (document 946 to 2,601 px against 842) instead of fixing the head and Enter button and scrolling only a list (DEC-213: a list scrolls in its panel, a task never scrolls). In the invoice entry only the lines panel is a fixed 371 px scroller; the header fields, "Add a line", totals and "Enter" travel with the page. The shift form grows 259 px per paid-out and the page grows with it | Invoices > Enter the paper invoice, swipe; Receipts and shifts > Add a paid-out twice | ph-05-invoice-entry, ph-06-invoice-lines, ph-08-shift |
| D29-4 | S3 | Outage tab, close blockers (phone and tablet) | The blocker shows money in paise: "paper collections 730000 paise, HCC 100000 paise" | restore an outage, save FO-23 totals Rs 6,300 / Rs 7,300 that differ from HCC | ph-11-close-blocker |
| D29-5 | S3 | Invoice entry, tablet portrait 800 | The entry form sits in a panel whose body is 201 px high (content 750 px) while the two empty lists below ("Waiting for confirmation (0)", "Confirmed (0)") keep their full panels: about four fields are visible at a time | Tablet portrait, Invoices > Enter the paper invoice | tab-11-invoice-entry |
| D29-6 | S4 | Phone, text 1.3 | The bottom tab "Approvals" is cut to "Approva" on every page | font scale 1.3, any page | ph-15-t13-menu |
| D29-7 | S4 | Paper re-entry, phone | Tab buttons are 41-45 px wide (height 52-68), "Log (CC-03)" wraps to three lines at 1.0; at 1.3 the visible tabs and the "More" menu items are 44 px high; the invoice entry's "Cancel" link is 49x44 (63x44 at 1.3) | read the tab strip and the entry form | ph-02-paper-outage, ph-16-t13-invoices |
| D29-8 | S4 | Log tab cards, phone | Each card lists type, number, date, who, amount, status on separate lines with no field names, so "2026-10-24" and "Nisha Desai . room 202" have no labels | Log (CC-03) at 412 px | ph-12-log-cards |
| D29-9 | S4 | Paper re-entry (demo hotel) | The example number in the fields and the header "Series HPE/2627/M" name prefix `HPE`, but the demo hotel only accepts `DEMO/2627/M....` (the first attempt with the example is refused). Probably demo data only; check that the production hotel's prefix feeds the header and the example | Outage > Declare manual mode with `HPE/2627/M0012` | ph-03b-declare-tap |

Observations (not defects): **O29-1** the disabled "Not a paper bill" link is drawn struck through, which reads as a deleted item (ph-05-invoice-entry). **O29-2** the phone's declare form has a "Start time" select that is empty by default; a second outage on the restoration day needs a start time at or after the restored time (the refusal says so). **O29-3** at the tablet's text 1.3 the breadcrumb buttons are cut with an ellipsis (known T-10, older). **O29-4** the tablet text in the paper forms is about 10 px (tablet "dense" size), as in the rest of the tablet layout.

## Not checked
- **Server APK** (`in.hcc.prototype.server`): built, manifest read, **never installed or started**; no server, no certificate flow, no deployment script. The paper page through the server (production sync), payment correction, complimentary record, QR route and the check-out-on-paper path of the server are not covered.
- **360 px phone width** (the AVD is 412 px) for the paper page and the others; **phone landscape**; **phone status bar per theme** (themes on the phone were switched with `data-theme`, the native bar was not read).
- **Physical tablet / phone**: not connected; touch behaviour was tested with `adb input swipe` on the AVDs only.
- T1 at text 1.3, T4 check-in tariff tick, T3 "Guests & folios" list, T9 (needs `pm clear`), the THM screens listed in H5, N2 (company-credit estimate with a meal plan), the Accountant / Cashier roles, the v28 rows listed under S11 and S12, the "Comps 1" value after a posted free night.
- Phone logcat (read only on the tablet).
- The check-out-on-paper step itself (D29-1) and the paper page's behaviour for a stay that was checked out through the real dialogs.
