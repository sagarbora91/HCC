# APK v31 emulator report (23 Dec 2026, versionCode 32, versionName 31)

Branch `claude/apk31`, source = `33239b45` (`claude/sf3`) plus the version bump in `04 Android\android\app\build.gradle` (versionCode 32, versionName "31", commit `c9773b59`, CRLF kept). The full gate passed on `2abb1c68` (prototype 3919/3919, server 5228/5228, tag `wave/sf3d`); `33239b45` is that commit plus gate reports, documents and the test runner's process count, so the app source is the same. **No product code was changed by this run; defects are only reported.**

**State of this report: run in progress** (phone emulator done in part; tablet not started).

## Builds (`E:\Projects\HCC\Builds\2026-12-23\`)

| File | SHA-256 | Manifest |
|---|---|---|
| `HCC-31-vc32-demo-debug.apk` | `ccde5344b9c146e6c99e5dc0db01ad7b6dc2b00d14ea8ba466a1c108eca969de` | `in.hcc.prototype` 32 / 31 |
| `HCC-31-vc32-server-debug.apk` | `1b5fb81fb9f6d90dbb7b0ff41a59b837c828fffc3254f67e9178ac35889dc319` | `in.hcc.prototype.server` 32 / 31-server |
| `HCC-Test-CA-throwaway.cer` | `da467d0f5226af75ce7998ddc61acfbd79e5b5d9f96d2e24a2a0b03d3d2bed04` | test CA |

`SHA256SUMS.txt` and `BUILDINFO.txt` are beside them. The server APK is build-only: it was not installed (no hotel server).

## Method

Phone AVD `codex_api35_google` (412 x 842 css), one emulator, `-no-snapshot-save`. Installed over the v30 data, then `pm clear` (fictional demo data). Screens were driven by real taps over `adb`; the WebView DevTools port was used to read the screen, to measure controls and to get a stay ready (post nights, payment, extra charge, one fictional OTA booking), not for the action under test unless a note says so. Screenshots (half size) are in `device-v31\`.

## G. Build and install

| # | Check | Result | Notes |
|---|---|---|---|
| G1 | `tsc --noEmit` | PASS | exit 0 |
| G2 | Both web builds | PASS | |
| G3 | Demo APK | PASS | BUILD SUCCESSFUL |
| G4 | Server APK with the throwaway CA | PASS | build only |
| G5 | Manifests | PASS | 32 / 31 and 32 / 31-server |
| G6 | Files and hashes | PASS | new folder, nothing overwritten |
| G7 | Install over v30 data (phone) | PASS | `versionCode=32 versionName=31`, first install date kept, Modules home, Owner |
| G8 | First start after `pm clear` | PASS | 0 fatal, 0 ANR, no "Error injecting safe area CSS" |

## A. Fixes since v30

| # | Check | Result | Notes |
|---|---|---|---|
| A1 | Paper tick box, text 1.0 (phone) | PASS | box 118 px, sentence inside, tick works |
| A2 | Same, text 1.3 | PASS | box 176 px |
| A3 | Dark, high contrast, 360 px at 1.3 | PASS | box 206 px at 360, no sideways scroll |
| A5 | Paper page sideways (866 x 364), five tabs, 1.0 | PASS | app bar stays, breadcrumbs and bottom bar hidden, section buttons in a left rail, lists 244 px, forms 167 px, no page scroll, nothing under 48 |
| A6 | Every sub-screen of invoice, receipt and shift entry sideways | PASS | each field reachable in its own box; Cancel / Enter or "Enter receipt" / "Enter shift" visible |
| A7 | Enter one paper invoice sideways | PASS | "Paper invoice entered" (HCC-1043); see D31-5 |
| A8 | Sideways at text 1.3 | PASS | invoice form box 162 px, receipt and shift 187 px, only the box scrolls, nothing under 48 |
| A9 | Back to portrait (phone) | PASS | breadcrumbs and bottom bar return (tablet part: see tablet section) |
| A10 | "Payment methods…", "Bank accounts…" | PASS | 48 px high (200 x 48 and 169 x 48 at 1.3) |
| A11 | "Manage list…" | PASS | 48 px high |
| A12 | Search fields, Customers and Master configuration | PASS | 48 px high |
| A13 | "Reason for the change" in the split-bill dialog | PASS | 380 x 48; see D31-1 |
| A14 | DEMO pill, Auto / Desktop / Mobile, report Print / Excel / CSV at 360, 1.3 | PASS | 48 px, all three footer buttons whole |
| A15 | Sweep for controls under 48 px, 11 pages, 1.0 and 1.3 | PASS | none; no sideways overflow |

## B. New money rules (phone)

| # | Check | Result | Notes |
|---|---|---|---|
| B1 | Make HCC-1045 complimentary, post tonight | PASS | pill and approver; night at ₹0, no GST, memo ₹2,000 |
| B2 | Open a company folio | PASS | the free night stays on folio A |
| B3 | Move the free night: the question | PASS | nothing selected, "Move charge" disabled with its reason, rows 75 to 190 px, no sideways scroll at 360 / 1.3 |
| B4 | "Keep the night free" | PASS | ₹0 line on B, total and GST unchanged, no memo value in the company folio preview |
| B5 | "Charge the company" (HCC-1046) | **FAIL** | money right (₹4,500 + ₹225 on B, total up by ₹4,725); the complimentary note still counts the charged night (D31-2) |
| B8 | Charge the company with a ₹1,500 cap, rate ₹2,500 | PASS | B ₹1,500 + ₹75, A ₹1,000 + ₹50; dialog words ignore the cap (D31-4) |
| B10 | Rate change on a stay with free nights | PASS | "Rate changed.", memo re-posted at ₹2,500, total unchanged; "uncovered night posts at the new rate" not checked (no such night) |
| B11 | Rate change after "Charge the company" | PASS | the charged night keeps amount, GST and date; not posted again. No live free night was posted on this stay |
| B12 | Rate change with the capped pair | PASS | both parts unchanged |
| B14 | Total with paise | PASS | "type a whole number of rupees, rounded to the nearest rupee (for example ₹6,419, not ₹6,419.18)" |
| B15 | Round-off limit | PASS | ₹0.82 refused "at most 0.50 either way"; exactly 0.50 passes the rounding rule (then asked for the slab reason, entered) |
| B16 | GST % blank | PASS | "Line 1, GST %: type one of the GST rates: 0, 5, 12, 18 or 28 (for example 5)." |
| B17 | Paper total far from the folio | PASS | "Paper ₹6,420, folio ₹6,416.82, difference ₹3.18." |
| B18 | Guest pays the rounded total, down and up | PASS | HCC-1041: round-off -₹0.18 without GST; HCC-1042: +₹0.18; both balances ₹0 |
| B19 | Guest pays the exact figure | PASS | HCC-1043 (₹9,569.18): accepted, no round-off line, balance ₹0 |
| B21 | Money received neither exact nor a whole rupee | PASS | "collect ₹0.28 more (HCC's figure ₹6,419.18), or settle to the nearest whole rupee"; button disabled. The "refund" wording was not produced |
| B24 | Outage close and day-close blockers | PASS | "Paper invoice number not entered yet · room 201 · Arjun Kapoor" (and the other two), FO-23 day summary named; amounts in rupees |
| B26 | Paper check-out with approved company credit, and with OTA credit (phone) | PASS | HCC-1044 "Approved company credit covers the balance"; HCC-1185 (fictional BookNest) "Paid by the channel: the balance moves to its receivable"; both departed, no system invoice |

## C. Smoke rows (phone)

| # | Check | Result | Notes |
|---|---|---|---|
| S1 | "Record payment" whole, 1.0 / 1.3 | PASS | 177 x 48 and 224 x 48 |
| S2 | "Split bill" is a button | PASS | 87 x 48 |
| S3 | Owner digest as cards | PASS | 1.0 / 1.3, no sideways scroll |
| S4 | Paper tick box only when allowed | PASS | Owner, Manager, Reception: present on a plain stay, absent on a split stay; Cashier, Accountant, Housekeeper: absent. "No outage" not checked here |
| S5 | Who reaches the paper page | PASS | five tabs for Owner, Manager, Reception; Cashier, Accountant, Housekeeper sent to Modules home |
| S6 | Declare an outage | PASS | "Manual mode declared", series `DEMO/2627/M` |
| S11 | Log and print | PASS | invoices listed, Android print sheet, Back closes it (no receipt, shift or cancelled number existed to list) |
| S14 | Bottom bar at 1.3 | PASS | "Approve" whole |
| N2 | Rate back-test, phone 1.3 | PASS | cards, no sideways scroll; see D31-6 |
| N3 | No "Invalid Date" / "NaN" | PASS | 20 pages at 1.0 and 1.3, no sideways overflow |
| G9 | Logcat (phone) | PASS | FATAL EXCEPTION 0, ANR 0; see the observation on "safe area CSS" |

## Tablet emulator (`hcc_tablet_api35`, 1280 x 744 unless stated)

Installed v31 over the v30 data, then `pm clear` (the data left by the v30 run already had departed stays).

| # | Check | Result | Notes |
|---|---|---|---|
| G7 | Install over v30 data | PASS | `versionCode=32 versionName=31`, first install date kept, Modules home, Owner |
| A4 | Paper tick box on the desktop dialog, 1.0 / 1.3 | PASS | box 59 / 90 px, sentence inside, next item below; at 1.3 the company-account list shows "Choose an accour" (cut inside the closed list) |
| A9 | Paper entry body in landscape | PASS | about 450 px at 1280; 231 px at 1023 x 544, text 1.3; no page scroll |
| A16 | Paper page controls | PASS | tabs, sub-tabs, inputs, buttons at least 48 |
| A17 | Other pages, 19 pages swept | PASS | none under 48 (only the 22 px tick glyph on Appearance, inside a 761 x 48 label) |
| A18 | Layout | PASS | no sideways scroll, no page scroll |
| A19 | 800 x 1224, text 1.3 | PASS | search 48 x 48, breadcrumb buttons at least 48 wide, no sideways scroll |
| A20 | Dark and high contrast | PASS | 14 pages and the five paper tabs: no text below AA |
| B14-B18 | Paper check-out and bill, rounding down and up (desktop) | PASS | HCC-1041 -₹0.18, HCC-1042 +₹0.18, balances ₹0 |
| B20 | Reject a pending bill, enter again | PASS | round-off line reversed, balance ₹0.18 as before, number free; re-entry posts it once |
| B22 | Desktop refusal words | PASS | "collect ₹0.28 more" and "refund ₹0.32"; button disabled |
| B26 | Company credit and OTA credit, desktop dialog | PASS | HCC-1044 and HCC-1135: not blocked, departed, no system invoice |
| S6 | Declare an outage | PASS | "Manual mode declared" |
| S7 | Reception enters, Manager confirms | PASS | "Paper invoice confirmed" |
| B3 | Move a free night: the question (desktop) | PASS | asked once the company folio is chosen, nothing selected, "Move charge" disabled with its reason |
| B6 | Free night moved back to the guest folio | PASS | no question; moves at ₹0 (HCC-1153) |
| B7 | Reception asks, Manager approves | **FAIL** | "Move requested…", amount ₹3,000 (the memo, not 0), after approval ₹0 on B, the folio's request list says "Keep the night free"; the Approvals page does not name the choice (D31-7) |
| B9 | Cap above the rate (₹20,000, rate ₹3,000) | PASS | one ₹3,000 line on B at 5 %, nothing on A |
| B13 | Stop the complimentary stay, then raise the rate | PASS | HCC-1173: the company's night keeps ₹3,000; the night the stop made chargeable is reversed and re-posted at ₹3,500 |

## Defects

| ID | Severity | Where | What happens and steps |
|---|---|---|---|
| D31-1 | S4 (cosmetic, older than v31) | Phone, Split bill dialog | The "Room" / "Extras" routing tick boxes sit above their words. Open a stay, Split bill. `hall.css` line 52 gives tick boxes a 48 px minimum height. `ph-a13-split-reason` |
| D31-2 | S3 | Folio note and "Stop complimentary stay" dialog | After "Charge the company" on the only posted free night, both still count it as free: HCC-1046 "Nights covered: 2 · value not charged: ₹9,000" (true: 1 night). Same on HCC-1048 (2 · ₹6,000, true 1 · ₹3,000). Money is right. Steps: make complimentary, post tonight, split to a company, move the night, "Charge the company". `ph-d31-comp-note`, `ph-d31-stop-dialog` |
| D31-3 | S3 (older than v31) | "this folio ₹…" company exposure | Counts complimentary nights not yet posted at the full rate (HCC-1046 shows ₹9,450 including the free 25 Oct) |
| D31-4 | S3 | Move dialog, capped company folio | "Charge the company · ₹2,500 plus GST … posted on folio B" although the cap sends only ₹1,500 to B. `ph-b8-move-cap` |
| D31-5 | S4 | Phone sideways, paper invoice entry, keyboard open | The focused "Number on the paper" field is cut in half: field 99 to 147 px, visible height 127 px. `ph-a7-keyboard` |
| D31-6 | S4 | Phone, Rate back-test, text 1.3 | The link "Rate settings are also in Master configuration" does not wrap and is cut at the right edge (ends at 453 px of 412). `ph-n2-backtest-13` |
| D31-7 | S3 | Approvals page, a move of a complimentary night | The row and its detail show only "line-move", ₹3,000 and the reason: neither "Keep the night free" / "Charge the company" nor the folio. The Manager cannot tell from there whether ₹3,000 will be charged. Steps: as Reception move a free night to a company folio, "Keep the night free"; as Manager open Approvals. `tab-b7-approval`, `tab-b7-detail` |

Observations (not counted):
- Posted nights are labelled with an ISO date ("Room night · 2026-10-24"), the fixture night "23 Oct".
- The phone log held 39 lines "Error injecting safe area CSS" after the G8 check, collected over the run with its rotations and text-size changes (each restarts the screen). G8 itself (first start) was clean. No visible effect was seen.
