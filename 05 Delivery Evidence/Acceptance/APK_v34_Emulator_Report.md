# APK v34 emulator report (25 Dec 2026)

Build: `claude/apk34` at `bbead25c` (app source `claude/sf3` `3d15fcb2`, tag `wave/sf3f`), versionCode 35, versionName 34. Tested file: `E:\Projects\HCC\Builds\2026-12-25\HCC-34-vc35-demo-debug.apk`. The server APK was not installed. Gate on `3d15fcb2`: app 4006/4006, server 5287/5287.

Method: AVDs `codex_api35_google` (412 and 360 wide) and `hcc_tablet_api35`, one at a time, serial `emulator-5560`, driven by `adb` and the WebView DevTools socket. Fictional demo data. Screenshots in `device-v34\`.

**What was prepared by command or script, not by taps:** the demo stays for rows d and e (company billing, limits, complimentary stay, night posting, split folio, line discount), the wake-up calls, the data mark for row a, page navigation, the demo user switch, and the values typed into dialog fields. The action under test was a real tap, except the tablet move request (row e, tablet), which was made by command as Reception. In row c, text fields were tapped with the real on-screen keyboard; date, time and list fields were focused by script.

## Phone

| # | Check | Result | Notes |
|---|---|---|---|
| a | Install v33, then v34 over it: data kept, main pages | PASS | versionCode 34 to 35, first install time unchanged, payment mark and counts identical; 15 pages open at 412 and 360, none scrolls sideways (filter chip strips scroll, as designed) |
| b | D32-2 Move / extend tabs | PASS | 48 px high at 412 and 360 |
| b | D32-3 PM calendar | PASS | month arrows 48 x 48, no control under 48 at 412 and 360 |
| b | D32-4 wake-up banner | PASS | Done 67 x 48, Snooze 104 x 48 at 412 and 360 |
| b | D32-6 toast dismiss | PASS | 48 x 48 at 412 and 360 |
| c | Focus ring upright, 412, real keyboard | **FAIL** | Ring never lies over the label (gap 6 px). Invoice "Line 1" Description and shift "Paid-outs" fields are cut off by the form bar (D34-2). Receipt entry and the other invoice and shift fields are whole |
| c | Focus ring upright, 360 x 800, real keyboard | **FAIL** | Every text field of the paper invoice shows as a slit about 16 px high (D34-1) |
| c | Focus ring sideways, 866 x 364 and 606 x 312 | PASS | invoice (both sizes), receipt, shift and paid-out (866 only): ring whole and clear of the label. Two first readings taken 1 s after the tap showed a cut ring; after 3 s the same fields were whole |
| d1 | Company limit, in-house rate change, own company (HCC-1046, CO-3) | PASS | limit ₹10,724.99 refused ("this booking needs ₹10,725"), rate unchanged; ₹10,725 accepted, Used ₹10,725 of ₹10,725 |
| d2 | Same, group master pays (HCC-1044, block of CO-1) | PASS | limit ₹71,649.99 refused ("needs ₹5,350"), rate unchanged; ₹71,650 accepted, Used ₹71,650 of ₹71,650 |
| e1 | Free night moved with "Charge the company" (HCC-1045, CO-2) | PASS | limit ₹90,099.99 refused ("this split folio needs ₹2,100"); ₹90,100 accepted: free line reversed on A, ₹2,000 on B |
| e2 | Approval of a move with its discount (HCC-1042) | PASS | request and Manager's card show ₹1,800 and "Room night · 23 Oct ₹2,000, less Discount · Service recovery (fictional) ₹200"; approved, posted lines agree |
| f | Check-in, charge, payment, check-out | PASS | HCC-1049 checked in through all steps; HCC-1047: laundry ₹500 + 18 % (total ₹4,790), cash ₹2,790, departure changed to 25 Oct, check-out with outstanding ₹0 |

## Tablet

| # | Check | Result | Notes |
|---|---|---|---|
| a | Install v33, then v34 over it: data kept, main pages | PASS | data mark and counts identical; 15 pages open at 1280 and 600 x 904 text 1.3, no page scrolls sideways (at 600 the Arrivals and Reservations tables scroll inside their panel) |
| b | D32-3 PM calendar month arrows | PASS | 48 x 48 at 1280 |
| b | D32-5 list footer "More", 600 x 904, text 1.3 | PASS | whole (Guests x 528 to 584, Reservations 511 to 567), 48 high |
| b | D32-6 toast dismiss at 600 | PASS | 48 x 48 |
| b | D32-7 report favourite stars | PASS | 128 stars, smallest 48 x 48. The phone report library shows no stars |
| b | D32-8 rounding report wording | PASS | "rounded to the nearest rupee (at most 0.50 apart either way)"; no "5-paise band" (see D34-3) |
| e2 | Approval of a move with its discount, desktop page | PASS | list shows ₹1,800, detail names the discount |

(b rows are counted once per defect; D32-3 and D32-6 were checked on both devices.)

## Logcat (g)

Phone: 0 `FATAL EXCEPTION`, 0 ANR (two logs saved before the data reset and before shutdown). Tablet: 0 and 0 (saved before shutdown).

## Real tablet

NOT RUN: `adb devices` did not list `747db86e`.

## Defects

**D34-1 (S3, not new).** Phone 360 x 800, paper invoice, upright with the keyboard open: the form area is about 16 px high, so the field being typed in is a slit and its label is hidden. All 14 text fields tried. The typed text stays readable. v33 does the same at this size (16 px, plus the ring over the label, which v34 no longer has). Receipt and shift entry were not tried at 360. `ph360-c-inv-line1-desc.png`, `ph360-c-inv-line1-desc-typed.png`, `ph360-c-v33-inv-line1-desc.png`.

**D34-2 (S3; not compared with v33).** Phone 412, upright with the keyboard open: invoice "Line 1" Description is cut at the bottom (about 14 px hidden behind Cancel / Enter), also after typing. Shift "Paid-outs": Voucher no, Amount and Purpose are cut; after typing in Purpose the form area is 68 px and the label is hidden. `ph-c-inv-line1-desc-typed.png`, `ph-c-shift-paidout.png`, `ph-c-shift-paidout-typed.png`.

**D34-3 (S4, wording).** "Paper invoice rounding report" basis ends "by the Owner only.." (two full stops). `tab-b-d32-8-rounding.png`.

## Not run

- Real tablet; server APK install.
- D32-3: calendar entries were measured only as part of "no button under 48".
- Tablet portrait 800 wide at text 1.0; focus ring on the tablet.
- Company limit on a new room pick-up for a block (only the rate change of an existing member).

## Totals

19 rows: 17 PASS, 2 FAIL (both row c, upright), real tablet not run. D32-2 to D32-8 are confirmed fixed on the emulators. The focus ring no longer covers the label.
