# APK v27 emulator report (20 Dec 2026, versionCode 28, versionName 27)

Branch claude/sf3, head 17cbd48e (gate PASS on 76962ede; the head only adds the gate report and the version bump). Nothing in product code was changed. Phone AVD first, then tablet AVD, one at a time; every adb call used `-s emulator-5554` (the only device attached). Both AVDs were started with `-no-snapshot-save` (no snapshot made) and are shut down (`adb emu kill`, qemu process count 0).

## Builds
Folder `E:\Projects\HCC\Builds\2026-12-20\` (outside the repo; `SHA256SUMS.txt`).

| File | SHA-256 | Manifest (`aapt dump badging`) |
|---|---|---|
| HCC-27-vc28-demo-debug.apk | b973c3cdf40cc05c330bc6fada5f789b870143fb455871a5a9b6ccac9e14e174 | in.hcc.prototype, versionCode 28, versionName 27 |
| HCC-27-vc28-server-debug.apk | d033790bceda8974308f46f6c82efea872e4a6ed14922ba19c744d259c08d24f | in.hcc.prototype.server, versionCode 28, versionName 27-server |
| HCC-Test-CA-throwaway.cer | da467d0f5226af75ce7998ddc61acfbd79e5b5d9f96d2e24a2a0b03d3d2bed04 | the 5 Nov throwaway test CA (same file as v24 to v26) |

Pipeline as v26, one serialized job (label sf3-apk27, through `tools\Invoke-Serialized.ps1`, JDK 21 set first): `npm run build`, `npm run build:production` in 03 Prototype, `npm ci --prefer-offline` in 04 Android, `copy-web.mjs`, `cap sync android`, `gradlew assembleDebug`, then `build-production.mjs --ca <cer> --assemble`. Both Gradle runs: BUILD SUCCESSFUL. No Norton trust store was needed (README note of 20 Dec; one earlier online build refilled `E:\Cache\gradle`). `git status` was clean after the build (the sync rewrote no tracked file). `04 Android\node_modules` is a real folder created by `npm ci` (git-ignored, no junction), left in place as in v26. `dumpsys package in.hcc.prototype` on both AVDs: versionCode=28, versionName=27. The server APK was **built and read with aapt only; it was not installed and not run** on either AVD, and no hotel server or certificate exists here.

## AVDs and method
- Phone `codex_api35_google`: 1080x2400 at 420 dpi = **412 css px wide** (innerWidth 412 x 842), Android 15.
- Tablet `hcc_tablet_api35`: 2560x1600 at 320 dpi = 1280 x 744 css px (desktop layout); portrait (rotation set with `settings put system user_rotation 1`) = 800 x 1224. It started with the high-contrast theme and a closed cashier shift left from v26; I reset the demo (Demo controls > Reset) before the folio checks, so its data is the seed again. The high-contrast theme stayed on for the whole tablet run.
- Method: UI driven through `adb` plus the WebView DevTools socket (DOM clicks, text and layout rectangles read from the page; screenshots by `adb exec-out screencap`, halved in size). A fact read from the DOM and not from a picture is marked "DOM". Screenshots are in `05 Delivery Evidence/Acceptance/apk-v27/` (`ph-*` phone, `tab-*` tablet).
- Signed in as Sagar (Owner) unless a row says otherwise; demo clock 24 Oct 2026.

## A. SF3 screens (the rows fixed after the screens pass and never seen in the app)
| # | Check | Result | Screenshot / notes |
|---|---|---|---|
| S1a | Complimentary dialog closes after "Make complimentary" (phone) | PASS | ph-04-comp-dialog, ph-05-comp-after: toast "Complimentary stay approved", dialog gone, back on the folio list (F1 of the pass) |
| S1b | Same on the tablet | PASS | tab-08-comp-dialog, tab-09-comp-after |
| S1c | Note shows the covered nights | PASS | ph-06-comp-folio: "Complimentary approved by Sagar · ... Nights covered: 2 · value not charged: ₹4,000 · posted by the night audit" (was "0 · ₹0"); tab-10-comp-folio-note the same on the tablet. Requests tab lists "Complimentary stay · ₹4,000 ... Executed" (DOM) |
| S2a | Rate back-test on the phone: cards, no table, no sideways scroll | PASS | ph-02-backtest-top, ph-03-backtest-scrolled. DOM: 0 `<table>`, scrollWidth = clientWidth = 412, no control under 44 px, smallest text 13 px (the footnote), body text 16 px; cards show occupancy, mean change, rise/fall/same, guard clamps, sold nights, both money lines and the difference |
| S2b | Rate back-test on the tablet, landscape 1280: tables inside a scroll wrapper, panel scrolls | PASS | tab-02-backtest, tab-03-backtest-scrolled. DOM: three `.bt-scroll` wrappers (`overflow-x:auto`, 1246 wide, no overflow needed), page height 744 = viewport (no page scroll), panel body scrolls inside (244 px visible of 502 and 3,454). The first panel shows only the intro and the warning until it is scrolled (known cramped panel, F5 of the pass, not changed) |
| S2c | Same page, tablet portrait 800 | PASS | tab-04-backtest-portrait. DOM: tables 945 and 955 px wide in a 766 px panel, `scrollLeft` moved to 179: they scroll sideways inside the panel; page scrollWidth 800 |
| S3a | QR guest survey page on the phone (route ON) | PASS | ph-15-guest-survey-on, opened with `#/survey/<token>` of a card made in the app, after a reload. DOM: scrollWidth 412, no control under 48 px (score buttons, consent box, send), smallest text 16 px, no name / mobile / ID asked. The "Send my answers" button was not pressed, nothing was stored |
| S3b | Room survey cards sheet, switch OFF, address empty | PASS | ph-12-cards-off-noaddr: "The guest page is closed until the Owner switches ... on in Master configuration > Measurement reports." and the line asking to set the address first |
| S3c | Same sheet, switch ON, address set (`https://hcc-hotel:5443`) | PASS | ph-13-cards-on-addr, ph-14-cards-made: "The guest page is **open**: guests can answer without signing in. The Owner can close it with ..." (the wrong "stays open until ... switches on" is gone), "Guests will open https://hcc-hotel:5443/", 27 cards made, QR drawn |
| S4a | Payment-correction heading, phone | PASS | ph-09-requests-heading: no heading "No one approves their own request"; the entry reads "requested by Sagar · decided by Sagar · Executed" |
| S4b | Payment-correction heading, tablet | PASS | tab-11-paycorrect-folio: "Someone else decides a request; a Manager's or the Owner's own request is approved in the same step" (DOM) |
| S5 | Possible duplicates list tells same-name pairs apart | PASS | ph-17-duplicates-list: "Same e-mail address · mobile ...9074 / mobile ...0257, last stay 2026-07-04"; "Anil Agarwal · Anil Agarwal ... mobile ...2403 / ...0951"; the "Marked as different people" row shows names only (as noted in the pass) |
| S6 | Master configuration help texts without project codes | PASS (with a note) | ph-11-master-help. DOM over the whole Measurement reports group: no "SF3", "owner answer", "D-4", "B3", "contract". The three new switches and the address / daily-cap rows read plainly. Note: older rows still carry "M-2", "M-6", "M-7" codes ("M-6: 0 for every type.") |

## B. Checks the screens pass left open
| # | Check | Result | Screenshot / notes |
|---|---|---|---|
| U1 | Payment-corrections report | PASS (tablet only) | tab-12-payment-corrections-report: "Payment type corrections", row 24 Oct / HCC-1041 / Ananya Rao / Cash to Card / ₹2,000 / reason / Sagar / Sagar / 2026-10-24 08:01, Total ₹2,000. **Not on the phone by design** (`phone:'no'` in `p2-c/payment-corrections.ts`; the phone report library does not list it) |
| U2 | Moved-charge "Moved to / from" on a printed folio | **FAIL** | tab-15-folio-a-preview, tab-16-folio-b-preview, tab-17-print-b. Folio line list shows "Moved to folio B · approved by Sagar" (tab-14 / DOM) = PASS, but the on-screen folio preview and the Android print preview show **neither** "(Moved to folio B · approved by Sagar)" on A's original line **nor** "(Moved from folio A · ...)" on B's line: A prints `Room night · 23 Oct` and a reversal row `Moved to folio B · Room night · 23 Oct` (-₹2,000) only; B prints plain `Room night · 23 Oct`. The A1 wording lives in `domain/reports/documents/folio.ts` (`sfMoveDocSuffix`); the preview / print path of the folio dialog (`features/folio/modals.tsx` around line 239, "FOLIO PREVIEW") does not use it. The document-builder surface itself was not reached (see Not run). See D27-2 |
| U3 | System health per database (phone) | PASS | ph-10-system-health: "Databases: Hcc ... version 4674 ... Last backup 24 Oct 2026 02:00; HccDocuments ... version 0002 ... Files 0"; parked event with Retry |
| U4 | Text size 1.3 on the new screens (phone, `settings put system font_scale 1.3`, reset to 1.0 afterwards) | PARTIAL: PASS on the new screens, **FAIL** on the folio action bar | ph-18-textsize13-backtest (page scrollWidth 412, nothing under 44 px), ph-20-textsize13-comp-dialog (reflows, body scrolls, buttons full width). ph-19-textsize13-folio: the bottom bar clips "Record payment" ("Record paymen") (D27-1). Tablet at 1.3 NOT RUN |
| U5 | High-contrast theme on a new screen | PASS | ph-21-hc-comp-dialog (phone; thick outlines, legible, `data-theme=hc`, set back to Light afterwards); the whole tablet run was in high contrast (tab-05 to tab-16, legible) |
| U6 | Housekeeping role sees no money | PASS (limited) | Ravi (Housekeeper, via Demo controls > Preview as; set back to Sagar): DOM of Master configuration (read only) and its Money and tax group: **0** rupee amounts, 36 masked "••" values. The command palette offers no folio, report or Rate back-test page for the role (ph-22-housekeeper-no-reports: "Nothing matches “report”"). I did not walk Revenue & Sales or the folio menu entry by entry as this role |

## C. Regression smoke (the core list of the v26 report; this run covered a subset)
| # | Check | Result | Screenshot / notes |
|---|---|---|---|
| A1 | App starts, version | PASS | ph-01-launch, tab-01-launch; `dumpsys`: versionCode 28, versionName 27 on both AVDs |
| A2 | Phone drawer: one "Admin & Setup" entry, admin pages reachable | PASS | DOM: 1 drawer link "Admin & Setup"; the page lists Administration, Approvals & audit, Master configuration, Backup & recovery, System health, Legacy import, Roadmap, Appearance & display |
| A3 | Display mode Desktop on phone as Owner / Cashier / Tech admin | NOT RUN | |
| A4 | Wake-up alert | NOT RUN | |
| A5 | Cashier shift page (phone) | PASS (formula only) | ph-23-cashier-shift: "₹5,000 + ₹5,525 − ₹1,800 = ₹8,725 ... UPI, card, bank, vendor credit and room charges are excluded" |
| A6 | Phone payment sheet methods | PASS | ph-24-payment-sheet: Payment / Deposit / Return deposit; Cash, UPI, Card, Bank, Split. The retired-method wording was not re-read |
| A7 | Tablet: Manager menu, lists, Messages, counter bill, payments | NOT RUN | (folio list, folio dialog, payment correction and Split bill were used on the tablet, see sections A and B) |
| A8 | Hall booking terms | NOT RUN | |
| A9 | Cashier shift expected vs close | NOT RUN | (the tablet's shift was already closed from v26; the demo reset reopened it) |
| A10 | OTA inbox accept | NOT RUN | |
| A11 | Reports: Cash book, Daily operations | PARTIAL | ph-25-cash-book opens, no "Invalid Date", totals present. Daily operations not opened |
| A12 | Dark and high-contrast themes on a folio | PARTIAL | high contrast seen on the complimentary dialog (U5) and all tablet folio screens; dark not opened |
| B1 | "Invalid Date" on the other three money reports, paging (B2), duplicates merge flow (B3), hall terms (B4), stock and server-side reports (B5), merge screen in dark and HC (B6) | NOT RUN | The FX list of v26 was not repeated; only the Possible duplicates list was read (S5) |

## D. Logcat (read before each shutdown)
- Phone: `adb logcat -d` 37,472 lines; `FATAL`: 0, `ANR in`: 0. The AppsFilter lines about `in.hcc.prototype.server` are package-visibility notes, not errors.
- Tablet: 35,178 lines; `FATAL`: 0, `ANR in`: 0.

## Defects and observations
- **D27-1 (S3, FAIL, not an SF3 lane):** phone folio, text size 1.3 (Android font scale 1.3): the bottom action bar clips the "Record payment" label ("Record paymen", ph-19-textsize13-folio); "Add charge" and "More" fit. File / component: `03 Prototype\src\mobile\money\Folio.tsx` (bottom action row). Older than SF3 (the row predates the folio lanes); shared fit rule DEC-213 says never shrink text, so the row needs to wrap or stack at large text. Lane: none of SF3; suggest a fit follow-up.
- **D27-2 (S3, FAIL, lane A1 moveview):** the moved-charge wording of A1 does not appear on the folio dialog's preview or on the Android print of it (tablet, Folio A and Folio B; tab-15, tab-16, tab-17). Files: `03 Prototype\src\features\folio\modals.tsx` (preview block, "FOLIO PREVIEW", line ~239, which prints `l.label`) versus `03 Prototype\src\domain\reports\documents\folio.ts` (`folioDocument`, uses `sfMoveDocSuffix`). Open question for the lane: is the dialog preview meant to be a printed document? The A1 test (`stream-sf3-moveview.mjs`) pins only the document builder, so it cannot see this. The document-builder surface was not reachable from the dialog on the tablet (the "Print folio (Lodge look)" button did not respond to DOM clicks after the Android print dialog was shown; see Not run).
- **O27-1 (S4):** targets under 48 px on the phone: "Make complimentary" 172x40 and "Split bill" 87x44 (folio), "Renew this card" 144x38 (27 times on the cards sheet), "Propose again" 132x38, the toast close 28x18. "Make complimentary" and "Split bill" are far better than the 11 px text links of the desktop finding F4 but still under 48.
- **O27-2 (S4, wording):** the move dialog (tablet) says the charge is "posted again ... on folio the chosen folio" (a placeholder left in the sentence).
- **O27-3 (S4):** older Master configuration help texts keep M-2 / M-6 / M-7 codes (see S6).
- **O27-4:** the tablet AVD shows the Owner's folio footer buttons and `Split bill` as plain text links on desktop (known F4); the Owner digest table width on the phone (F11) was not looked at.

## Not run / not verified
- **NOT RUN:** A3, A4, A7 to A10, the rest of A11 / A12, all of B1 to B6 of the v26 list (see section C); text size 1.3 on the tablet; dark theme on the new screens; Cashier / Supervisor / Accountant / Reception role views of the new screens; the late check-out / upgrade dialog; the QR page on a real phone camera (the guest page was opened by address in the app's own WebView, and "Send my answers" was not pressed); the "Print folio (Lodge look)" / document-builder print of a moved charge (D27-2).
- **Server APK:** built and read with aapt only; **not installed, not started, not exercised against a server** (no hotel server, no certificate). The server paths of the SF3 lanes (payment correction, complimentary record, QR route, back-test switch) were therefore not run from the APK.
- Real device (Galaxy Tab S7), release APK, physical printing (the Android print service preview was opened once, no printer), rotation other than the one portrait step.
- 360 px width: the phone AVD is 412 css px; the 48 px measures are css px on that AVD, read from the page layout (`getBoundingClientRect`), not from `uiautomator`.
- Demo data left changed inside both AVDs: phone: Ananya Rao (HCC-1041) complimentary approved and receipt corrected Cash to UPI, survey address set to `https://hcc-hotel:5443`, public survey switch ON, 27 survey cards made, theme Light, font scale 1.0, role back to Owner; tablet: demo reset first, then Ananya Rao complimentary and receipt corrected Cash to Card, Vikram Shah (HCC-1042) split with a company folio B and the room night moved to it, theme high contrast, rotation restored to automatic. Both AVDs are shut down.
