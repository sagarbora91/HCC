# APK v28 emulator report (20 Dec 2026, versionCode 29, versionName 28)

Branch claude/sf3, built from head 434cb687 plus the version-bump commit 97d22a39 (only `versionCode 29` / `versionName "28"` in `04 Android\android\app\build.gradle`). **This APK contains the `scrfix` lane** (`y-scrfix.css`, fixes of D27-1, F11, "Split bill", 48 px targets), which APK v27 did not. No product code was changed by this run. Phone AVD first, then tablet AVD, one at a time; every adb call used `-s emulator-5554`. Two physical Android devices (`747db86e`, `R52N807PTTE`) were attached to the PC during the run and were never touched. Both AVDs were started with `-no-snapshot-save` and are shut down (`adb emu kill`, qemu process count 0).

**Counts (68 table rows in sections A to F):** 63 PASS, 1 PARTIAL (A7), 0 FAIL, 3 NOT RUN (B5c, S3b, V6; further sub-checks left out of rows are listed under "Not run"), 1 NOT REPRODUCED (the print oddity, E). Defects: D28-1 and D28-2 (both S4, older than SF3; fixed afterwards in source, see below); no FAIL row. Observations O28-1 to O28-3.

## Builds
Folder `E:\Projects\HCC\Builds\2026-12-20b\` (outside the repo; `SHA256SUMS.txt`).

| File | SHA-256 | Manifest (`aapt dump badging`) |
|---|---|---|
| HCC-28-vc29-demo-debug.apk | eab1902db6f3af704a720602b8cd12f0612ccda7d6dec1ec95c782af79390437 | in.hcc.prototype, versionCode 29, versionName 28 |
| HCC-28-vc29-server-debug.apk | 06a20e5145580a428b93963fc33866465b8c1b7a246cc242056d4d6722ede550 | in.hcc.prototype.server, versionCode 29, versionName 28-server |
| HCC-Test-CA-throwaway.cer | da467d0f5226af75ce7998ddc61acfbd79e5b5d9f96d2e24a2a0b03d3d2bed04 | the 5 Nov throwaway test CA (copied from the 2026-12-20 folder; same file as v24 to v27) |

Pipeline as v27, one job through `tools\Invoke-Serialized.ps1` (label apk28, JDK 21 set first, wait about 20 minutes for the lock): `npm run build`, `npm run build:production` in 03 Prototype, `npm ci --prefer-offline` in 04 Android, `copy-web.mjs`, `cap sync android`, `gradlew assembleDebug` (BUILD SUCCESSFUL, 1 m 8 s), then `build-production.mjs --ca E:\Projects\HCC\Builds\2026-12-20\HCC-Test-CA-throwaway.cer --assemble` (BUILD SUCCESSFUL). No Norton trust store was needed (no `PKIX path building failed`). The server APK's web page carries the CSP meta (`default-src 'none'`, script and style by SHA-256). `git status` stayed clean apart from this report's folder.
`node scripts\build-production.mjs --verify <server apk>` was run too: it **fails by design** on a debug APK, because `--verify` is the release check (expects `in.hcc.server`, not debuggable, `allowBackup=false`, hotel release signer; it reported application id `in.hcc.prototype.server`, debuggable, allowBackup not false, Android debug key). That is the same for v27's file; it says nothing against the APK. `node scripts\build-production.test.mjs`: 17 checks passed.

## AVDs and method
- Phone `codex_api35_google`: 1080x2400 at 420 dpi = **412 css px wide** (innerWidth 412 x 842), Android 15. Tablet `hcc_tablet_api35`: 2560x1600 at 320 dpi = 1280 x 744 css px (desktop layout); portrait 800 x 1224 (`settings put system user_rotation 1`, put back to automatic).
- **Both AVDs still held the data of the v27 run** (APK installed over it with `adb install -r`): on the phone Ananya Rao was already complimentary and the survey address and 27 survey cards existed; on the tablet the theme was high contrast at the start (set to Light, in-app text Default for the run). The tablet showed hall terms v1 and an open cashier shift.
- Method as v27: UI driven through `adb` plus the WebView DevTools socket (DOM clicks, text and layout rectangles read from the page; some taps were real `adb input tap`). A fact read from the DOM is "DOM". Sizes are css px from `getBoundingClientRect`. Screenshots are in `05 Delivery Evidence/Acceptance/device-v28/` (`ph-*` phone, `tab-*` and `tab13-*` tablet, `print-*`, `sv-*` server APK); only the ones cited are kept, halved in size.
- **"Text size 1.0 / 1.3"** was run three ways on the phone: in-app Appearance > Text size Default (`--hcc-text` 1, root 14 px), in-app Extra large (`--hcc-text` 1.3, root 18.2 px), and Android font scale 1.3 (`adb shell settings put system font_scale 1.3`, with the in-app size Default and "Honour the phone's system font size" on; root 18.2 px). `settings put` worked; font scale is back at **1.0** on both AVDs (read back with `settings get`).
- Signed in as Sagar (Owner) unless a row says otherwise (Demo controls > Preview as; set back to Sagar). Demo clock 24 Oct 2026.

## A. The `scrfix` checks on a real WebView (phone, 412 px)
Sizes `w x h` in css px. "doc" = `documentElement.scrollWidth / clientWidth` (equal = no sideways scroll).

| # | Check | In-app 1.0 | In-app 1.3 | Android font 1.3 | Result |
|---|---|---|---|---|---|
| SF1 | Folio bottom bar shows "Record payment" whole (Riya Mehta, HCC-1043) | Record payment 177x48, Add charge 114x48, More 69x48, one row, no clipped label | 224x48 / 146x48 / More 380x48 (More wraps to its own row), screenshot read | 224x48 / 146x48 / 380x48, no button `scrollWidth > clientWidth`, doc 412/412 | PASS (D27-1 is fixed on a real WebView). ph-folio-inapp1.0-riya, ph-folio-inapp1.3-riya, ph-folio-text1.0, ph-folio-android1.3 |
| SF2 | Owner digest is cards, no sideways scroll | rows display `block` (cards), table 379/379, doc 412/412 | same, screenshot read | same | PASS. ph-04-digest-text1.3, ph-digest-text1.0, ph-digest-android1.3 |
| SF3 | "Split bill" is a button | 87x48 | 104x51 | 104x51 | PASS (v27: 87x44) |
| SF4 | Make complimentary at least 48 px | 172x48 | 218x48 | 218x48 | PASS (v27: 172x40) |
| SF5 | Request correction at least 48 px | 156x48 | 197x48 | 197x48 | PASS (v27: 44 high) |
| SF6 | Renew this card at least 48 px (27 cards on the sheet) | 144x48 | 178x48 | 178x48 | PASS (v27: 144x38). ph-07-renew-card-text1.3, ph-renew-text1.0, ph-renew-android1.3 |
| SF7 | Propose again at least 48 px | 132x48 | 163x48 | 163x48 | PASS (v27: 132x38). ph-05-propose-again-text1.3 |
| SF8 | Toast close button at least 48 px, inside the toast | 48x48 in a 388x73 toast | 48x48 in 388x86 | 48x48 in 388x86 | PASS (v27: 28x18); the button box lies inside the toast box. ph-06-toast-text1.3, ph-toast-text1.0, ph-toast-android1.3 |
| SF9 | Whole folio screen: any control under 48 px (in-app 1.3, DOM sweep) | none | none | not swept | PASS (folio). See D28-1 and D28-2 for other phone pages |

## B. Rows of the v26 regression list that the v27 report marked NOT RUN (or partly)
Phone rows ran on the phone AVD, tablet rows on the tablet AVD (the v26 list ran most rows on both; rows named "phone" / "tablet" say which).

| # | Check | Result | Notes |
|---|---|---|---|
| A3 | Display mode Desktop on the phone as Owner, Cashier, Tech admin | PASS | doc 412/412 for Sagar, Priya (Cashier), Lata (Tech admin); ph-08-desktop-owner. Set back to Mobile, role Sagar |
| A4 | Wake-up alert (Reception / Cashier / Done) | PASS (with a note) | Request logged for room 101 at 12:00, clock +30 min (Manager > Checklists & handover > Dashboard). Reception: banner "Wake-up . Room 101 . 12:00 . Ananya Rao" with Done and Snooze 5 min (ph-10-wakeup-reception); Cashier: "Ask Reception to make the call", no Done in the banner; Reception Done: toast "Wake-up call for room 101 done." and banner gone. See O28-2 (a first request for 08:30 logged when the clock already read 10:09 never alerted) |
| A7 | Tablet: Manager menu, lists, Messages, counter bill, payments | PARTIAL | Counter bill: Laundry 500 + GST 90 = 590, UPI needs a reference, issued as DEMO/2026-27/1156 (tab-23-counter-bill). Message: template "Payment receipt" queued, Outbox 1354 to 1355. Cash receipt on a folio was **refused**: "The cash shift is closed. Open the next business day first." (the shift had been closed in A9 minutes earlier; correct rule, my order of checks; a receipt on an open shift was not re-run). Manager menu not walked. Alt+B not pressed |
| A8 | Hall booking > Templates: edit and save terms | PASS | General v1 to v2, Wedding v1 to v2, toast "Terms saved as a new version" (tab-15-hall-terms) |
| A9 | Cashier shift expected vs close (tablet) | PASS | expected 8,725, counted 8,725, "None · exact", toast "Cash matches exactly - shift closed" (tab-14-shift-closed) |
| A10 | OTA inbox accept | PASS | TK-30017 accepted, "accepted - booking created", Accept buttons 6 to 5, Inbox 6 to 5 |
| A11 | Reports: Cash book, Daily operations (phone and tablet) | PASS | Cash book "Range total" row; Daily operations Total row; no "Invalid Date" (ph-11-cash-book, ph-12-daily-ops, tab-17-cash-book, tab-18-daily-ops). Tablet cash book range total ₹5,000 / ₹7,525 / ₹3,800 / ₹8,725 |
| A12 | Dark and high-contrast themes on a folio | PASS | Folio of Ananya Rao: dark and high contrast on both AVDs, contrast probe over all text nodes 0 below 4.5:1 (phone 19 nodes each; tablet 154 each). ph-21-dark-folio, ph-22-hc-folio, tab-b6-dark-folio, tab-b6-hc-folio. Theme set back to Light on both |
| B1a-d | No "Invalid Date" on Cash book, Daily operations, Receipts and deposits, Expenses and cash (phone) | PASS | totals rows present; doc 412/412 |
| B1e-h | Same four reports (tablet) | PASS | Total rows: Receipts ₹5,000 / ₹14,500 / ₹2,000 / ₹0 / ₹21,500; Expenses ₹1,800; doc 1280/1280 |
| B2a | Paging on the phone (Daily operations, From 2026-04-01, 207 rows) | PASS | "Showing 50 of 207 rows. Totals above include every row." then 100 of 207 after "Show 50 more", the Total stays above the button (ph-15-paging) |
| B2b | Paging on the tablet (same report) | PASS | 100 rows (101 `tr`), "Show 100 more" gives "Showing 200 of 207 rows", one Total row (tab-21-paging) |
| B3a | Possible duplicates lists pairs with a reason (phone sheet, tablet tab) | PASS | phone 2 pairs after earlier dismissals, tablet 4 pairs (tab-08-duplicates); the buttons now read "Merge into Jay Wagh (+91 92957 69074)" with the mobile number (D26-3 largely fixed; the dialog heading still says "Merge Jay Wagh into Jay Wagh?") |
| B3b | Open a pair and compare | PASS | tab-09-pair-compare; lifetime spend now "₹21,262.50" with two decimals (D26-1 fixed); the Notes row has its two values in separate cells (D26-2 not seen in the DOM; not looked at pixel by pixel) |
| B3c | "Merge into ..." confirm text | PASS | stays, tags and notes, preferences, credit account, "not deleted: history is kept", "A second Owner or Manager must approve it first; nothing moves until then", Reason pre-filled (ph-17-merge-confirm, tab-10-merge-confirm) |
| B3d | Proposer cannot approve | PASS (UI level) | after "sent for approval" the card says "Needs another approver" and offers no Approve (DOM, phone and tablet). A forged approve command was not tried |
| B3e | The other person approves | PASS (Owner proposes, Manager approves) | phone: Jay Wagh pair, toast "Jay Wagh merged into Jay Wagh" (ph-18-approve-merge); tablet: Pooja Bhosale pair, Approve > Approve and merge, "Recent decisions ... Approved" (tab-11-approve). Manager proposes / Owner approves: NOT RUN |
| B3f | Merged-away customer gone from the list | PASS (count level) | customers 1,155 to 1,154 on both AVDs. The survivor's stay list was not opened |
| B3g | "Not the same person" dismisses a pair | PASS | phone: toast "Marked as not the same person. It will not be suggested again.", the pair moves to "Marked as different people" with "Propose again" |
| B3h | Reception sees no Possible duplicates | PASS (phone) | DOM: no "Possible duplicates" for Aarav. Tablet Reception / Accountant: NOT RUN |
| B3i | Phone sheet layout: cards, 48 px targets, no sideways scroll | PASS | doc 412/412; Back 89x48, "Merge into ..." 380x48, "Not the same person" 380x48, "Send merge for approval" 229x48, Cancel 79x48, "Approve and merge" 193x48, "Reject this request instead" 220x48 |
| B4a | Hall terms editable by the Owner | PASS | see A8 |
| B4b | Edited terms appear on a hall quotation print preview | PASS | new enquiry (fictional "Test Party Twentyeight") > Create quotation QT/2627/0001 (Wedding, Sagar Hall) > Print: clause 1 reads "Advance and payment. Wedding: 25 percent advance, balance before the event (v28 check)."; the other 9 clauses still show OWNER TO REPLACE (tab-16-quotation-print) |
| B5a | Seven stock reports, phone | PASS | Reorder alerts, Laundry batches, Stock counts, Consumption, Par and minimums show rows; Losses and Stock movements show "No rows" for the default one-day range (as v26); no "Invalid Date", doc 412/412 |
| B5b | Seven stock reports, tablet, From 2026-04-01 | PASS | Reorder 3 rows, Laundry 60, Counts 12, Losses 86 + Total, Consumption 18, Par 7, Movements "Showing 100 of 4,503" |
| B5c | Totals on the stock reports | NOT RUN | only Losses showed a Total row; the other six were not checked for a defined total |
| B5d | The seven other server-side reports, phone | PASS (partly empty) | Report dictionary, Earlier closing records (paged), Expenses month and tax feed (Total), Closed bills (Total), Banking (No rows, totals per kind), Configuration and masters history all open; "Export and print log" is not in the phone library (as v26) |
| B5e | The same seven, tablet | PASS (partly empty) | dictionary 12 rows, closing records "Showing 100 of 206", expenses 6 + Total, closed bills 7 + Total, Banking "No rows" + totals, Configuration history 0 rows, Export and print log opens with 0 rows; no "Invalid Date" |
| B6a | Merge screen in dark, phone | PASS | contrast probe compare 0 of 7, confirm 0 of 9 below 4.5:1 (ph-19-dark-compare, ph-20-dark-confirm) |
| B6b | Merge screen in high contrast, phone | PASS | 0 of 7 and 0 of 9 (ph-23-hc-compare, ph-24-hc-confirm) |
| B6c | Merge screen in dark, tablet | PASS | 0 of 54 (compare), 0 of 35 (confirm) (tab-b6-dark-compare, tab-b6-dark-confirm) |
| B6d | Merge screen in high contrast, tablet | PASS | 0 of 54 and 0 of 35 (tab-b6-hc-compare, tab-b6-hc-confirm). The v26 defect D26-2 is not visible in the DOM |

The rows A1, A2, A5, A6 and the Daily operations part of A11 that v27 already ran were not repeated, except A1 (version read with `dumpsys package` on both AVDs: versionCode=29, versionName=28).

## C. Text size 1.3 on the tablet, over the SF3 screens (tablet, 1280 x 744, Light theme)
Probe per screen (DOM): no element beyond the window width, no button with clipped text, every dialog button inside the viewport, doc scrollWidth = 1280. "In-app 1.3" = Appearance > Extra large (root 18.2 px, `--hcc-text` 1.3); "Android 1.3" = `font_scale 1.3` with the in-app size Default.

| # | Screen | In-app 1.3 | Android 1.3 | Result |
|---|---|---|---|---|
| T1 | Payment correction ("Correct payment type" dialog) | fits (dialog 670/670), buttons "Back to folio" 146x48, "Correct payment type" 254x48 | same | PASS. tab13-02-cp, tab-a13-cp |
| T2 | Late check-out / upgrade dialog | fits (469/469); Late check-out 168x48, Room upgrade 166x48, Cancel 94x48, Record 96x48 | same | PASS. tab13-02-lcoupg, tab-a13-lcoupg |
| T3 | Rate back-test | doc 1280, page height 744/744, three `.bt-scroll` wrappers 1246/1246, "Rate settings are also in..." link 453x50 | same probe, no overflow | PASS. tab13-04-backtest |
| T4 | Complimentary stay dialog | fits (376/376); "Make complimentary" 226x48 | same | PASS. tab13-02-comp |
| T5 | QR survey card sheet (Room survey cards) | fits (625/625); "Make the missing cards" 295x48, "Print the cards" 166x48, Close 83x48; no Renew buttons are shown on the tablet layout of the sheet (v27 note not re-checked) | NOT RUN | PASS (in-app only). tab13-05-qr-cards |
| T6 | Split bill dialog (Vikram Shah, company folio B) | fits (712/712); "Save routing" 95x48, "Open folio" 149x48 | same | PASS. tab13-02-split |
| T7 | Cap field ("Company pays up to (Rs per night, before GST)") | after "No cap" is pressed the amount fields are 422x48 and 488x49, none clipped; "No cap" 66x48 | NOT RUN | PASS (in-app only). tab13-03-split-cap |

Every dialog button measured 48 px high at 1.3 on the tablet. In this set the desktop folio-panel text links (Add charge 97x44 at 1.0) are 44 px, as the tablet rule allows.

## D. The 13 SF3 rows of v27, again (quick regression)
| # | Check | Result | Notes |
|---|---|---|---|
| S1a | Complimentary dialog closes after "Make complimentary" (phone) | PASS | Riya Mehta HCC-1043: dialog gone at once; the folio then reads "Complimentary approved by Sagar · ... Nights covered: 2 · value not charged: ₹6,000 · posted by the night audit" (ph-25-comp-dialog, ph-26-comp-after). The toast text was not read this time (timing) |
| S1b | Same on the tablet | PASS | Arjun Kapoor HCC-1044: toast "Complimentary stay approved", dialog closed (tab-02-comp-dialog, tab-03-comp-after) |
| S1c | Note shows the covered nights | PASS | phone ₹6,000 (above); tablet "Nights covered: 2 · value not charged: ₹4,000" |
| S2a | Back-test on the phone: cards, no table, no sideways scroll | PASS | DOM: 0 `<table>`, doc 412/412, body text 16 px, smallest text 12 px (v27 said 13); one link under 48 px, see D28-2 (ph-28-backtest) |
| S2b | Back-test on the tablet, landscape | PASS | 4 tables, three `.bt-scroll` wrappers 1246/1246, page height 744 = viewport (tab-06-backtest) |
| S2c | Back-test on the tablet, portrait 800 | PASS | tables 853 and 862 px in a 766 px wrapper, `scrollLeft` moved to 87.5, page scrollWidth 800 (tab-07-backtest-portrait). Rotation put back to automatic |
| S3a | QR guest survey page on the phone | PASS | `#/survey/<token>` of room 102's card (token read from the app's own IndexedDB) after a reload: doc 412/412, no control under 48 px, smallest text 16 px, no name / mobile / ID asked; "Send my answers" not pressed; address put back afterwards (ph-30-guest-survey) |
| S3b | Cards sheet with the switch OFF and the address empty | NOT RUN | needs the Owner switch and the address changed; the phone still held the v27 settings (switch ON, address set) and I did not switch them off |
| S3c | Cards sheet, switch ON, address set | PASS | DOM of the sheet: "The guest page is open: guests can answer without signing in. The Owner can close it with ...", "Guests will open https://hcc-hotel:5443/", 27 cards |
| S4a | Payment-correction heading, phone | PASS | no "No one approves their own request"; entry "Correct payment type · ₹2,000 ... requested by Sagar · decided by Sagar · Executed" (ph-29-requests-tab) |
| S4b | Payment-correction heading, tablet | PASS | "Someone else decides a request; a Manager's or the Owner's own request is approved in the same step" (DOM, folio of Ananya Rao; tab-05-requests-note) |
| S5 | Possible duplicates tells same-name pairs apart | PASS | "mobile …9074 / mobile …0860, last stay 2026-04-11" lines on both AVDs |
| S6 | Master configuration help texts without project codes | PASS (with a note) | Measurement reports group, both AVDs, DOM: no "SF3", "owner answer", "D-4", "B3", "contract". Older rows still carry "M-2", "M-5", "M-6", "M-7", "M-10", "DEC-058" (as v27, O27-3) |

## E. The print dialog after "Back" (tablet, Print / save PDF of the folio preview, Ananya Rao)
| # | Check | Result | Notes |
|---|---|---|---|
| P1 | 5 attempts: open Folio preview, press "Print / save PDF", wait 4 s, Android Back, read the page | **NOT REPRODUCED** | Every time `com.android.printspooler/.ui.PrintActivity` took the focus, one Back returned the focus to `in.hcc.prototype/.MainActivity`, the folio preview dialog was still open and normal, `matchMedia('print')` false, `<html>` / `<body>` class empty, window 1280x744, no second Back needed (print-1-dialog, print-1-after, print-5-after). Attempt 1: my probe first read the wrong page and showed width 0, see O28-1 |

## F. Server APK (`in.hcc.prototype.server`, versionCode 29, versionName 28-server; installed on the phone AVD with `adb install -r`)
| # | Check | Result | Notes |
|---|---|---|---|
| V1 | Installs, version | PASS | `dumpsys package`: versionCode=29, versionName=28-server |
| V2 | Starts | PASS | MainActivity resumed, WebView up (sv-01-start): sign-in page "Hotel device · Phone emulator", staff list, "The hotel server cannot be reached", "Server: https://10.0.2.2:5443". The AVD already held an address and a registration from an earlier server-APK install, so the **first-run address screen did not appear by itself** |
| V3 | Server-address screen | PASS | opened with "Change" ("Connect this device to the hotel server", "Server address", example `https://...`, "Use an https:// address. This app never talks to the hotel server over plain http.") |
| V4 | Refuses `http://` | PASS | `http://10.0.2.2:5000`: "Test connection" and "Save and continue" both did nothing but keep the message above; address unchanged after Cancel (sv-02-http-refused) |
| V5 | `build-production.mjs --verify` and its test script | PASS (test script) / not applicable (`--verify`) | fails by design on a debug APK (release check); `build-production.test.mjs` 17 checks PASS |
| V6 | Server APK pages (sign-in, pages, sync) | NOT RUN | the README's development flow needs `08 Production\deployment\windows\New-HccCertificate.ps1` run elevated on this PC (a certificate into the machine store) plus a dev server on a LocalMachine certificate; the task forbids running deployment scripts for real, and no other documented way exists. So the server paths of the SF3 lanes (payment correction, complimentary record, QR route, back-test switch) were **not run from the APK** |

## G. Logcat (read before each shutdown)
- Phone: `adb logcat -d` 41,373 lines; `FATAL`: 0, `ANR in`: 0.
- Tablet: 42,778 lines; `FATAL`: 0, `ANR in`: 0 (the `AndroidRuntime` lines are the boot-time Zygote start, not a crash).

## Defects and observations (no source changed)
- **D28-1 (S4, older than SF3, not in scrfix) FIXED after this run (not in the v28 APK):** phone, Owner digest page: the "Business date" select was 126x27 (under the 48 px phone rule). **Correction:** the 32 controls I first listed as 16x16 are check boxes of "Lines in this digest" inside labels that are already 48 px high, so the label is the target and they are not a defect. Fix: `y-scrfix.css` `.m-shell .fit-page-toolbar select{min-height:48px}`; measured in the browser pane at 412 px with the phone shell: select 102x48 (was 92x22), label 202x48.
- **D28-2 (S4, older than SF3) FIXED after this run (not in the v28 APK):** phone, Rate back-test: the "Rate settings are also in Master configuration" link was 44 px high because `.m-shell .text-btn{min-height:44px}` (mobile.css) overrides `m-config.css`. Fix: `.m-shell .cfg-hublink,.modal.m-sheet .cfg-hublink{min-height:48px}` in `y-scrfix.css`; measured 337x48 (was 218x36 in that browser). Test `[SF3-SCRFIX] D28-1 / D28-2`; `tsc`, build and `npm test` 3749/3749. The smallest text of the page (12 px) is unchanged. Both fixes need a new APK.
- **O28-1 (observation, not a defect of the app's pages):** after a print, the printer plugin leaves one extra WebView target `about:blank` titled with the printed page ("HCC Demo Residency") alive next to the app page (DevTools target list after each of the 5 attempts: exactly one, not growing). It has no layout (width 0) and the app page is unaffected; it is what made my first probe read a width of 0. It may be how the v27 "page in print mode" was seen (a tool reading the wrong WebView), but that was not shown.
- **O28-2:** a wake-up call logged for 08:30 when the demo clock already read 10:09 showed no banner after the clock was moved 90 minutes later (the 12:00 request, logged afterwards, alerted correctly). Presumably the first request belongs to the next morning; the form does not say so. Not investigated.
- **O28-3:** v27's O27-1 targets are fixed (SF4 to SF8 above); the tablet desktop links (44 px) were left as the task allows.
- **Earlier defects seen fixed:** D27-1 (folio bar), F11 (digest cards), D26-1 (customer compare spend with two decimals), D26-3 (merge buttons carry the mobile number).

## Not run / not verified
- **NOT RUN:** S3b (survey switch OFF, no address); B5c (totals on six stock reports); B3e Manager-proposes / Owner-approves; B3h on the tablet and for Accountant; the Manager menu entry by entry (A7); a cash receipt on an open shift (A7); text size 1.3 on the tablet for the QR sheet's Renew buttons and for the cap field with the Android font scale; dark theme on the new SF3 screens; Cashier / Supervisor / Accountant / Reception role views of the new screens; the late check-out / upgrade dialog's data entry (only its fit at 1.3 was measured); the QR page on a real phone camera; a forged same-person approval; the survivor's stay list after a merge.
- **Server APK:** installed, started, address screen and `http://` refusal only; sign-in, pages and every server path of SF3 **not run** (reason in V6). The first-run address screen was not seen (V2).
- Real device (Galaxy Tab S7), release APK, physical printing (the Android print preview opened five times, no printer), 360 px width (the phone AVD is 412 css px; all sizes are css px from `getBoundingClientRect`, not `uiautomator`).
- Demo data left changed inside both AVDs (both are shut down and keep their data): **phone:** Riya Mehta (HCC-1043) complimentary, Jay Wagh pair merged (1,154 customers) and Anil Agarwal pair dismissed then proposed again, two wake-up requests (the 12:00 one done), demo clock +30 min, theme Light, in-app text Default, font scale 1.0, display mode Mobile, role Owner; server APK installed beside the demo app. **Tablet:** Arjun Kapoor (HCC-1044) complimentary, Pooja Bhosale pair merged (1,154 customers), OTA TK-30017 accepted, cashier shift closed (counted 8,725), counter bill DEMO/2026-27/1156, Payment-receipt message queued, hall terms General v2 and Wedding v2, enquiry ENQ-0001 and quotation QT/2627/0001, Vikram Shah's split from v27 unchanged; theme Light, text Default, font scale 1.0, rotation automatic.
