# SF3 fix 11, lane C: typing with the keyboard open, and the paper screens that scrolled (branch `claude/fix11c`, from `3f0ff5e8`, 25 December 2026)

## What changed

| Item | Change |
|---|---|
| D34-1, D34-2: keyboard open, phone upright | `src/app/keyboardFocus.ts` marks the page (`html[data-kbd]`) when the visible height drops by 150 px or more below the tallest seen at the same width while a text field is typed in, on an upright touch screen. On the paper page the bottom bar, the page tabs, the sub-screen buttons, the stay heading and panel titles then hide until the height comes back. Cancel / Enter stay. The focused field is centred with its label. Not triggered sideways, by a mouse, by a hardware keyboard, by rotation or by a browser address bar. |
| Breadcrumbs | Hidden on the paper page on any upright phone, keyboard or not. The app bar (with Back) and the bottom bar stay. This is what made most screens fit. |
| Outage > Declare | Two sub-screens: "What failed" and "First paper numbers". The same command with the same fields. A refusal that names a number opens the second one; the second one says when "What failed" is still missing. |
| Shift > Paid-outs | One voucher at a time (previous, next, add, remove), like the invoice lines. All vouchers with an amount are sent, as before. |
| Outage, invoice heading | The Outage panel title is not shown on the phone; the stay heading of the invoice entry is one line. |
| D34-3 | The report view ends the basis with one full stop, for every report (the view added a second one to any basis that ended with one). The server twin `PaperReports.cs` has one full stop and adds none: not changed. |

Money rules, permissions and saved data are unchanged. No new decision (DEC-338 not used). No file under the phone paths of `stream-fit.mjs` changed, so no `FROM_MAIN` entry.

Changed checks: `stream-pap-ui.mjs` and `sync-zz-pap-fix4.mjs` looked for "First invoice no" and its example number on the first declaration screen; they now read them from the source, because they are on the second sub-screen.

New checks: `tests/sync-zz-zfix11c.mjs` (keyboard rule, CSS, sub-screens, full stop) and `tools/paper-fit-check.mjs` (browser, by hand: content against box of every paper sub-screen; exit 1 if a task screen scrolls).

## Content / box height, px (browser, demo data, Owner)

360 = 360 x 734, text 1.3. 412 = 412 x 800, text 1.0. A screen fits when the two numbers are equal. Outage > Declare was one screen before: 558/335 at 360 and 487/475 at 412.

| Sub-screen | 360 before | 360 after | 412 before | 412 after |
|---|---|---|---|---|
| Outage > Declare > What failed | — | 497/497 | — | 599/599 |
| Outage > Declare > First paper numbers | — | 497/497 | — | 599/599 |
| Outage > Restoration | 382/335 | 497/497 | 475/475 | 599/599 |
| Outage > Day totals | 448/335 | 497/497 | 475/475 | 599/599 |
| Invoices > Waiting | 288/271 | 375/375 | 459/459 | 531/531 |
| Invoice entry > Bill | 180/155 | 285/285 | 376/376 | 448/448 |
| Invoice entry > Buyer | 180/155 | 285/285 | 376/376 | 448/448 |
| Invoice entry > Line 1 | 220/155 | 285/285 | 376/376 | 448/448 |
| Invoice entry > Amounts | 220/155 | 285/285 | 376/376 | 448/448 |
| Invoice entry > Totals | 278/155 | 285/285 | 376/376 | 448/448 |
| Invoice entry > Line 2 of 2 | 276/155 | 285/285 | 376/376 | 448/448 |
| Receipts and shifts > Receipt > Stay | 180/146 | 250/250 | 336/336 | 408/408 |
| Receipts and shifts > Receipt > Payment | 180/146 | 250/250 | 336/336 | 408/408 |
| Receipts and shifts > Shift > Shift | 180/147 | 251/251 | 336/336 | 408/408 |
| Receipts and shifts > Shift > Cash | 180/147 | 251/251 | 336/336 | 408/408 |
| Receipts and shifts > Shift > Receipts | 180/147 | 251/251 | 336/336 | 408/408 |
| Receipts and shifts > Shift > Paid-outs | 218/147 | 251/251 | 336/336 | 408/408 |
| Receipts and shifts > Shift with a paid-out > Shift | 180/147 | 251/251 | 336/336 | 408/408 |
| Receipts and shifts > Shift with a paid-out > Cash | 180/147 | 251/251 | 336/336 | 408/408 |
| Receipts and shifts > Shift with a paid-out > Receipts | 180/147 | 251/251 | 336/336 | 408/408 |
| Receipts and shifts > Shift with a paid-out > Paid-outs | 218/147, 345/56 | 251/251 | 246/178 | 408/408 |
| Outage > Day totals (restored) | 500/335 | 497/497 | 475/475 | 599/599 |
| Outage > Close (restored) | 406/335 | 497/497 | 475/475 | 599/599 |

`tools/paper-fit-check.mjs` also passes at 412 x 800 text 1.3, 360 x 734 text 1.0 and 360 x 800 text 1.0 and 1.3 (138 screens). Sideways (866 x 364 text 1.0 and 1.3, 640 x 364 text 1.0): no screen overflows more than before.

The page is one component, so the two declaration sub-screens and the one-at-a-time paid-outs also show on the desktop and the tablet; checked in a browser at 1280 x 744 and 800 x 1280, nothing scrolls.

## Emulator, real keyboard

Debug demo APK of this branch (versions unchanged, not in `Builds`), AVD `codex_api35_google`, the only emulator running, closed afterwards. Each field was tapped with a real tap, the on-screen keyboard open. State: an outage declared in the app; one in-house stay marked as waiting for a paper number directly in the app's stored data.

| Window | Fields tried | Field and label whole | Form area with keyboard | Cancel / Enter on screen |
|---|---|---|---|---|
| 360 x 800 (CSS 360 x 734), text 1.0 | 26 | 26 (the first one by screenshot; it was read before the keyboard had opened) | 333 to 388 px (v34: about 16) | yes |
| 412 x 915, text 1.0 | 26 | 26 | 420 to 464 px | yes |
| 360 x 800, in-app text 1.3 | 26 | 26 | 326 to 370 px | yes |

The 26: invoice number, buyer name and GSTIN, description, SAC, Qty, GST %, the four amounts, round-off, total, reason; receipt number, amount, reference; opening, handed over, counted, cashier, cash receipt numbers, difference reason; voucher no, amount, purpose. The focus ring is clear of every label seen in the screenshots. After the keyboard closed, the bottom bar, tabs, sub-screen buttons and section buttons were back.

Sideways (text 1.3, one field, the receipt number): the keyboard mode does not switch on; field and label whole, as in v34. Screenshots: `05 Delivery Evidence/Acceptance/device-fix11c/`.

**D34-2 on v33:** not run. By the code, v33 did the same: the only paper-page change between v33 (`wave/sf3e`) and v34 is the gap under a field's label (2 px, then 6 px upright), so v33 had the same bars over the same form, 4 px higher per field.

## Checks

| Check | Result |
|---|---|
| `npx tsc --noEmit` | clean |
| Paper, fit, mobile, phone, report and fix 9 / 10 suites (`HCC_TEST_ONLY`) | 834 / 834 |
| `node tools/themes.mjs --check` | up to date |
| `npm run build` | built |
| Gradle `assembleDebug` | BUILD SUCCESSFUL |

**Not run:** the full `npm test` and the gate (the orchestrator's), `dotnet` (no server file changed), the tablet emulator and the real tablet (the tablet uses the desktop layout, which these styles do not reach), a hardware keyboard on a device (covered by the rule test only), the D34-3 wording on screen (source test only).

## Questions for the owner

1. The breadcrumbs are now hidden on the paper page on every upright phone (they were already hidden sideways). Keep, or show them again on the larger phones and accept scrolling at 360 px with large text?
2. A guest's long name is now cut with "…" in the invoice entry heading on a phone (the room number can be cut with it). Acceptable?
