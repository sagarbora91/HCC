# APK v31 emulator report (23 Dec 2026, versionCode 32, versionName 31)

Branch `claude/apk31`, source = `33239b45` (`claude/sf3`) plus the version bump in `04 Android\android\app\build.gradle` (versionCode 32, versionName "31", commit `c9773b59`, CRLF kept). The full gate passed on `2abb1c68` (prototype 3919/3919, server 5228/5228, tag `wave/sf3d`); `33239b45` is that commit plus gate reports, documents and the test runner's process count, so the app source is the same. **No product code was changed by this run; defects are only reported.**

## Result

**93 rows: 67 PASS, 3 FAIL, 23 NOT RUN.** Emulators only; the real tablet was not connected.

No crash, no ANR and no wrong money figure in the rows run. The failures are on screens around the money, not in it:

| Row | Failure | Defect |
|---|---|---|
| B5 | After "Charge the company" the folio still counts the charged night as complimentary | D31-2 |
| B7 | The Approvals page does not say "Keep the night free" or "Charge the company" | D31-7 |
| S13 | Two controls in dialogs are under 48 px (contrast passes) | D31-8 |

Defects: 8 (S3: D31-2, 3, 4, 7; S4: D31-1, 5, 6, 8). None S1 or S2.

## Builds (`E:\Projects\HCC\Builds\2026-12-23\`)

| File | SHA-256 | Manifest |
|---|---|---|
| `HCC-31-vc32-demo-debug.apk` | `ccde5344b9c146e6c99e5dc0db01ad7b6dc2b00d14ea8ba466a1c108eca969de` | `in.hcc.prototype` 32 / 31 |
| `HCC-31-vc32-server-debug.apk` | `1b5fb81fb9f6d90dbb7b0ff41a59b837c828fffc3254f67e9178ac35889dc319` | `in.hcc.prototype.server` 32 / 31-server |
| `HCC-Test-CA-throwaway.cer` | `da467d0f5226af75ce7998ddc61acfbd79e5b5d9f96d2e24a2a0b03d3d2bed04` | test CA |

`SHA256SUMS.txt` and `BUILDINFO.txt` are beside them. The server APK is build-only: it was not installed (no hotel server).

## Method

Phone AVD `codex_api35_google` (412 x 842 css; 360 wide, sideways 866 x 364, text 1.3), then tablet AVD `hcc_tablet_api35` (1280 x 744; 1023 x 544; 800 x 1224), one at a time, `-no-snapshot-save`. Each was first installed over its v30 data, then the demo app's data was cleared (fictional data only).

The buttons that commit an action (check out, move, enter, confirm, reject, approve, apply, close, countersign) were real taps over `adb`. Text fields and list choices were mostly filled, and some dialogs opened, through the WebView DevTools port, which was also used to read and measure the screen. Stays were got ready by app commands (post nights, payments, extra charges, fictional walk-in and OTA guests, one company-credit approval; on the tablet also marking the complimentary stays and opening their company folios). Screenshots (half size) are in `device-v31\`.

Ph = phone, Tab = tablet.

## G. Build and install

| # | Check | Where | Result | Notes |
|---|---|---|---|---|
| G1 | `tsc --noEmit` | PC | PASS | exit 0 |
| G2 | Both web builds | PC | PASS | |
| G3 | Demo APK | PC | PASS | BUILD SUCCESSFUL |
| G4 | Server APK with the throwaway CA | PC | PASS | build only |
| G5 | Manifests | PC | PASS | 32 / 31 and 32 / 31-server |
| G6 | Files and hashes | PC | PASS | new folder, nothing overwritten |
| G7 | Install over v30 data | Ph, Tab | PASS | `versionCode=32 versionName=31`, first install date kept, Modules home, Owner |
| G8 | First start after clearing data | Ph | PASS | 0 fatal, 0 ANR, no "Error injecting safe area CSS" |
| G9 | Logcat before shutdown | Ph, Tab | PASS | FATAL EXCEPTION 0, ANR 0 (see the observation on safe-area lines) |

## A. Fixes since v30

| # | Check | Where | Result | Notes |
|---|---|---|---|---|
| A1 | Paper tick box, text 1.0 | Ph | PASS | box 118 px, sentence inside, tick works |
| A2 | Same, text 1.3 | Ph | PASS | box 176 px |
| A3 | Dark, high contrast, 360 px at 1.3 | Ph | PASS | box 206 px at 360, no sideways scroll |
| A4 | Same box on the desktop dialog, 1.0 / 1.3 | Tab | PASS | box 59 / 90 px, sentence inside |
| A5 | Paper page sideways, five tabs, 1.0 | Ph | PASS | app bar stays, breadcrumbs and bottom bar hidden, section buttons in a left rail, lists 244 px, forms 167 px, no page scroll, nothing under 48 |
| A6 | Every sub-screen of invoice, receipt and shift entry sideways | Ph | PASS | each field reachable in its own box; commit buttons visible |
| A7 | Enter a paper invoice sideways | Ph | PASS | "Paper invoice entered" (HCC-1043); see D31-5 |
| A8 | Sideways at text 1.3 | Ph | PASS | invoice form box 162 px, receipt and shift 187 px, only the box scrolls |
| A9 | Back to portrait; tablet entry height | Ph, Tab | PASS | bars return; entry box about 450 px at 1280, 231 px at 1023 x 544 and 1.3 |
| A10 | "Payment methods…", "Bank accounts…" | Ph | PASS | 48 px high |
| A11 | "Manage list…" | Ph | PASS | 48 px high |
| A12 | Search fields, Customers and Master configuration | Ph | PASS | 48 px high |
| A13 | "Reason for the change" in the split-bill dialog | Ph | PASS | 380 x 48; see D31-1 |
| A14 | DEMO pill, Auto / Desktop / Mobile, report footer at 360, 1.3 | Ph | PASS | 48 px, all three footer buttons whole |
| A15 | Controls under 48 px, 11 pages, 1.0 / 1.3 | Ph | PASS | none |
| A16 | Paper page controls | Tab | PASS | tabs, sub-tabs, inputs, buttons at least 48 |
| A17 | Other pages, 19 swept | Tab | PASS | none under 48 (only the 22 px tick glyph on Appearance, inside a 761 x 48 label) |
| A18 | Layout with the taller controls | Tab | PASS | no sideways scroll, no page scroll |
| A19 | 800 wide, text 1.3 | Tab | PASS | search 48 x 48, breadcrumb buttons at least 48 wide |
| A20 | Dark and high contrast | Tab | PASS | 14 pages and the five paper tabs: no text below AA |

## B. New money rules

| # | Check | Where | Result | Notes |
|---|---|---|---|---|
| B1 | Make a stay complimentary, post tonight | Ph | PASS | pill and approver; night at ₹0, no GST, memo ₹2,000 |
| B2 | Open a company folio | Ph | PASS | the free night stays on folio A |
| B3 | Move a free night: the question | Ph, Tab | PASS | nothing selected, "Move charge" disabled with its reason; no sideways scroll at 360 / 1.3 |
| B4 | "Keep the night free" | Ph | PASS | ₹0 line on B, total and GST unchanged, no memo value in the company folio preview |
| B5 | "Charge the company" | Ph | **FAIL** | money right (₹4,500 + ₹225 on B, total up by ₹4,725); the complimentary note still counts the charged night (D31-2) |
| B6 | Free night moved back to the guest folio | Tab | PASS | no question; moves at ₹0 |
| B7 | Reception asks, Manager approves | Tab | **FAIL** | "Move requested…", ₹3,000 (the memo), after approval ₹0 on B, the folio's request list says "Keep the night free"; the Approvals page does not (D31-7) |
| B8 | Charge the company with a ₹1,500 cap, rate ₹2,500 | Ph | PASS | B ₹1,500 + ₹75, A ₹1,000 + ₹50; dialog words ignore the cap (D31-4) |
| B9 | Cap above the rate | Tab | PASS | one ₹3,000 line on B at 5 %, nothing on A |
| B10 | Rate change on a stay with free nights | Ph | PASS | "Rate changed.", memo re-posted at ₹2,500, total unchanged. "An uncovered night posts at the new rate" not checked (none existed) |
| B11 | Rate change after "Charge the company" | Ph | PASS | the charged night keeps amount, GST and date; not posted again |
| B12 | Rate change with the capped pair | Ph | PASS | both parts unchanged |
| B13 | Stop the complimentary stay, then raise the rate | Tab | PASS | the company's night keeps ₹3,000; the night the stop made chargeable is reversed and re-posted at ₹3,500 |
| B14 | Paper total with paise | Ph | PASS | "type a whole number of rupees, rounded to the nearest rupee (for example ₹6,419, not ₹6,419.18)" |
| B15 | Round-off limit | Ph | PASS | ₹0.82 refused "at most 0.50 either way"; exactly 0.50 passes the rounding rule (then asked for the slab reason, entered) |
| B16 | GST % blank | Ph | PASS | "Line 1, GST %: type one of the GST rates: 0, 5, 12, 18 or 28 (for example 5)." |
| B17 | Paper total far from the folio | Ph | PASS | "Paper ₹6,420, folio ₹6,416.82, difference ₹3.18." |
| B18 | Guest pays the rounded total, down and up | Ph, Tab | PASS | round-off -₹0.18 and +₹0.18 without GST; balances ₹0 |
| B19 | Guest pays the exact figure | Ph | PASS | accepted, no round-off line |
| B20 | Reject a pending bill, enter again | Tab | PASS | round-off line reversed, balance as before, number free; re-entry posts it once |
| B21 | Money received neither exact nor a whole rupee | Ph | PASS | "collect ₹0.28 more (HCC's figure ₹6,419.18), or settle to the nearest whole rupee"; button disabled |
| B22 | Same on the desktop dialog | Tab | PASS | "collect ₹0.28 more" and "refund ₹0.32"; button disabled |
| B23 | Wording of the paper reports and the log | Tab | NOT RUN | log half checked: shift listed as PSH-1215, no "paise". The report-library screens were not opened |
| B24 | Outage close and day-close blockers | Ph | PASS | each missing paper invoice named with room and guest; FO-23 summary named; rupees |
| B25 | Owner digest complimentary line | Ph | NOT RUN | the digest shows closed days only, and the test day was not closed |
| B26 | Paper check-out with approved company credit, and with OTA credit | Ph, Tab | PASS | "Approved company credit covers the balance" / "Paid by the channel: the balance moves to its receivable"; departed, no system invoice |

## C. Smoke of the main v30 rows

| # | Check | Where | Result | Notes |
|---|---|---|---|---|
| S1 | "Record payment" whole, 1.0 / 1.3 | Ph | PASS | 177 x 48 and 224 x 48 |
| S2 | "Split bill" is a button | Ph | PASS | 87 x 48 |
| S3 | Owner digest as cards | Ph | PASS | no sideways scroll at 1.0 / 1.3 |
| S4 | Paper tick box only when allowed | Ph, Tab | PASS | present on a plain stay for Owner, Manager, Reception; absent on a split stay, for Cashier, Accountant, Housekeeper, and after the outage closed |
| S5 | Who reaches the paper page | Ph, Tab | PASS | five tabs for Owner, Manager, Reception; the others sent to Modules home |
| S6 | Declare an outage | Ph, Tab | PASS | "Manual mode declared", series `DEMO/2627/M` |
| S7 | Reception enters, Manager confirms | Tab | PASS | "Paper invoice confirmed" |
| S8 | Paper receipt; paper shift with two paid-outs | Tab | PASS | R-0001 entered; wrong count refused "Book ₹1,350, counted ₹1,000."; shift entered. Phone not run |
| S9 | Cancel a number, take it back; record a bill book | Ph | NOT RUN | time and usage budget |
| S10 | Restore, day totals, close, countersign | Tab | PASS | 4 invoices, ₹21,236; Manager closed, Owner countersigned |
| S11 | Log and print | Ph, Tab | PASS | invoices, shift and receipt listed; Android print sheet; Back closes it. No cancelled number existed |
| S12 | One screen, no sideways scroll | Ph, Tab | PASS | 412, 866 x 364, 1280 x 744, 1023 x 544; 600 x 904 not checked |
| S13 | Dialogs in dark and high contrast | Tab | **FAIL** | folio, check-out, split, charge, discount, payment, rate, move, stop complimentary, late check-out: no text below AA; two controls under 48 (D31-8). Cancel dialog and phone not checked |
| S14 | Bottom bar at 1.3 | Ph | PASS | "Approve" whole |

## D. v30 "NOT RUN" rows

| # | Check | Where | Result | Notes |
|---|---|---|---|---|
| N1 | Themes on main pages | Tab | PASS | dark and high contrast; phone not run |
| N2 | Rate back-test, phone 1.3 | Ph | PASS | cards, no sideways scroll; see D31-6 |
| N3 | No "Invalid Date" / "NaN" | Ph, Tab | PASS | 20 pages |
| N4 | Controls under 48, portrait 800 | Tab | PASS | none (checked at text 1.3) |
| N5-N16 | Action column, guest list at 600, "Close 24 Oct" and exports, banner text, folio tab buttons, status bar pixels, request toast, remaining dialogs, report totals, swipe, Comps row, meal-plan estimate | Tab | NOT RUN (12 rows) | time and usage budget. N15: the Manager's flash was not found from the screens tried |

## E. Real tablet (Samsung SM-T385, `747db86e`)

R1-R8: **NOT RUN** (8 rows). `adb devices` did not list it at the end of the run.

## Defects

| ID | Severity | Where | What happens and steps |
|---|---|---|---|
| D31-1 | S4 (older than v31) | Phone, Split bill dialog | The "Room" / "Extras" routing tick boxes sit above their words. Open a stay, Split bill. `hall.css` line 52 gives tick boxes a 48 px minimum height. `ph-a13-split-reason` |
| D31-2 | S3 | Folio note and "Stop complimentary stay" dialog | When the charged night was the only posted free night, both still count it as free: HCC-1046 "Nights covered: 2 · value not charged: ₹9,000" (true: 1 night). Same on HCC-1048 (2 · ₹6,000, true 1 · ₹3,000). Money is right; with another posted free night the count is right. Steps: make complimentary, post tonight, split to a company, move the night, "Charge the company". `ph-d31-comp-note`, `ph-d31-stop-dialog` |
| D31-3 | S3 (older than v31) | "this folio ₹…" company exposure | Counts complimentary nights not yet posted at the full rate (HCC-1046 shows ₹9,450 including the free 25 Oct) |
| D31-4 | S3 | Move dialog, capped company folio | "Charge the company · ₹2,500 plus GST … posted on folio B" although the cap sends only ₹1,500 to B. `ph-b8-move-cap` |
| D31-5 | S4 | Phone sideways, paper invoice entry, keyboard open | The focused "Number on the paper" field is cut in half: field 99 to 147 px, visible height 127 px. `ph-a7-keyboard` |
| D31-6 | S4 | Phone, Rate back-test, text 1.3 | The link "Rate settings are also in Master configuration" does not wrap and is cut at the right edge (ends at 453 px of 412). `ph-n2-backtest-13` |
| D31-7 | S3 | Approvals page, a move of a complimentary night | The row and its detail show only "line-move", ₹3,000 and the reason: neither the choice nor the folio. The Manager cannot tell from there whether ₹3,000 will be charged. Steps: as Reception move a free night to a company folio, "Keep the night free"; as Manager open Approvals. `tab-b7-approval`, `tab-b7-detail` |
| D31-8 | S4 | Tablet, dialogs | The folio's "Move" line buttons are 39 x 48; the check-out "Comment" box is 39 px high (41 in high contrast). `tab-d31-8-checkout` |

## Observations (not counted)

- Posted nights are labelled with an ISO date ("Room night · 2026-10-24"), the fixture night "23 Oct".
- The log holds "Error injecting safe area CSS: TypeError: Cannot read properties of null (reading 'style')" (39 lines on the phone, 12 on the tablet), collected over runs with many rotations and text-size changes, each of which restarts the screen. The first start (G8) was clean and no visible effect was seen.
- Tablet, text 1.3: the closed company-account list on check-out shows "Choose an accour".

## Not verified

- The server APK on a device, and anything against a real server.
- The real tablet, the real camera, and printing on paper (only the Android print sheet was opened).
- The NOT RUN rows above, and the parts marked "phone not run" or "not checked" inside passing rows.
