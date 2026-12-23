# APK v33 emulator report (23 Dec 2026)

Build: `claude/apk32` at `5482515a` (app source `claude/sf3` `1c8401b2`), versionCode 34, versionName 33. Files in `E:\Projects\HCC\Builds\2026-12-23c\`: demo APK sha256 `ebb417aa6da5fb2ae63491d16d6b541739e789611fae29960f9368eaf52b92bc`, server APK `150635c2556615afbc4869fe13401d4e6cdcc117f921014f7efc7bbf98cec510` (built only, not installed).

Tests: gate run on `b60bc51e` (same app and server source, only a test list differs): server 5240/5240, npm test 3962/3963; the one failure was the guard list of phone files, corrected in `1c8401b2`. The full gate on `1c8401b2` was run separately after this build.

Method: AVDs `codex_api35_google` (412 and 360 wide) and `hcc_tablet_api35`; data prepared with the app's own commands where a row does not test the button. Fictional demo data. Screenshots in `device-v33\`.

## Phone

| # | Check | Result | Notes |
|---|---|---|---|
| a | Smoke: install over v32, data kept, main pages | PASS | versionCode 33 to 34, first install time unchanged; 12 pages open, none scrolls sideways |
| b | D31-7: phone Approvals names folio, choice and amount | PASS | "Move a charge to folio B", "charged ₹4,500 + GST to folio B" / "value not charged ₹2,000", Charge and Choice rows, pending and executed; posted lines agree |
| c | D31-5: sideways with the real keyboard | PASS | "Number on the paper" whole while typing (40 to 88 of 127 px); all 14 other text fields of the entry form and the outage Note whole too. Date and time pickers not tried. Cosmetic: the focus ring covers the bottom of the field's label |
| d | D32-9: Split bill rows at 412 and 360 | PASS | saved and new folio rows 48 to 51 px high, boxes 24 x 24 level with their words, a tap ticks; no sideways scroll |
| e1 | D32-10: block member, over CO-1's limit | PASS | HCC-1044, limit ₹67,000 and ₹70,599 refused ("this booking needs ₹4,300"), nothing changed |
| e2 | D32-10: exactly at the limit | PASS | ₹70,600 accepted, Companies shows "Used ₹70,600 of ₹70,600" |
| e3 | D32-10: split member, room on folio B, tonight posted free | PASS | accepted with CO-1 limit ₹1,000; CO-1 stays at ₹66,400, the night is charged on folio B |
| f | Refusal through an approval, no split bill | PASS | HCC-1045, CO-2 limit ₹89,000: Manager's Approve refused, nothing changed, request stays Pending |
| g | Own company stay: make and stop free, move a posted night, check-out totals | PASS | totals ₹2,100 unchanged by make and stop; after the move A ₹100 and B ₹2,100 owed, ₹4,200 in all |

Phone log: the first count after these rows found **1 `FATAL EXCEPTION`** line (0 ANR). The log was lost when the emulator was shut down before the entry was read. The device's crash store (`dumpsys dropbox`) held no app crash for the day. A repeat of the main pages, the paper form sideways with the keyboard and a change of width gave 0 `FATAL EXCEPTION`, 0 ANR. The cause of the one line is unknown.

## Tablet

| # | Check | Result | Notes |
|---|---|---|---|
| a | Smoke: install over v32, data kept, main pages | PASS | versionCode 33 to 34, first install time unchanged; 12 pages open |
| b | D31-7: Approvals page | PASS | both requests name folio, choice and amount; approved by taps, posted lines agree (₹4,500 on B; ₹0 on B) |
| | Logcat | PASS | 0 `FATAL EXCEPTION`, 0 ANR |

## Real tablet (h)

NOT RUN: `adb devices` did not list `747db86e`.

## Totals

11 rows PASS (9 phone, 2 tablet), 0 FAIL, real tablet not run. D31-7, D31-5, D32-9 and D32-10 are confirmed fixed on the emulators. D32-2 to D32-8 are known, not fixed and not re-tested.
