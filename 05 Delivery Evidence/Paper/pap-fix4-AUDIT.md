# Paper bills · fix round 4 (APK v29 defects): audit

Branch `claude/sf3` (head `3652354e`, already on `main`), range `8d53521f..07c290bf` (commits `8d29a74f`, `07c290bf`; 14 files, prototype only). Builder's report: `pap-apk29-FIX.md`. Earlier audits: `pap-lanes12/34/56-AUDIT*.md`.
Read only: no tracked file changed. **No `npm test`, build, `dotnet` or screen was run.** One pure-JS check (`node -e`, no project code loaded) of the `gstPercentToBps` expression on edge inputs. The builder's results (npm test 3857/3857, tsc, build) are quoted, not re-run. Fictional data only.

## Verdict: PASS WITH FIXES

No S1 and no S2. The tick box cannot send `paperNeeded:true` past the rules: the mock handler and the real server both refuse it on a split stay, to a role without `checkout`, and outside the outage window once an outage is on record. Three S3 items need fixing: F4-1, F4-2 and F4-4. F4-3 is the known server-wording gap. The S4 items are optional.

## Point by point

| Area | State | Evidence |
|---|---|---|
| Tick box: permission | OK | UI `PaperCheckout.tsx:11` `permission('checkout')`. Mock `folio.ts` CHECKOUT `req('checkout')`. Server `StaysCommands.cs:205` `StaysPermissions.CheckOut`. All three use the same permission. |
| Tick box: split stay | OK | UI hides it (`split` argument). Sync precheck `clients/sync/frontdesk.ts:140`. Mock `folio.ts:503` (before anything changes) plus `ppEnterInCheckout`. Server `StaysCommands.cs:225` refuses before the check-out is written and rolls the transaction back. |
| Tick box: outage | OK in the handlers, **UI too wide** (F4-1) | Mock `needOutage` (`handlers/paper-invoice.ts:36-40`) and server `PaperOutageGuard.EnsureAsync` (`PaperReentryService.cs:361-368`, called by `PaperCheckoutPort`) apply the same rule. Once an outage is on record, the business date must be inside start..restored, otherwise `PAPER_NOT_OUTAGE`. The UI uses `ppOpenOutage` (status not Closed), which also matches a **Restored** outage after its restoration day. |
| Other check-out paths | OK | `type:'CHECKOUT'` appears only in `modals.tsx`, `mobile/money/logic.ts` (phone) and fixtures. There is no bulk or automatic check-out in the UI, and fixtures never send `paperNeeded`. A direct API call meets the handler rules above. |
| Downstream of `paperNeeded` | Unchanged (existing path) | Mock: no `fdmAllocate` (no INV number is used), `x.paperInvoiceNeeded = s.date`, the stay shows as Needed, and the day close is blocked by `ppCloseBlockers` until a paper invoice is entered and confirmed. Server: `MarkNeeded` runs in the same transaction, and no `IssueInvoice` call is made (`frontdesk.ts:169-170`). A stay cannot get both numbers: the system number is skipped on the paper branch, and server `MarkNeeded` / `Enter` refuse a folio that already has an invoice. A stay cannot get neither: it stays Needed and blocks the close. GSTR-1, the cash book and the night audit are fed by the confirmed paper invoice, which this round did not change (not re-traced). |
| Server agreement | OK for the flag; wording differs (F4-3) | `CheckoutStayRequest.PaperBill` is set from `paperNeeded` (`frontdesk.ts:164`). The rules are the same as above. |
| GST % | OK, one inherited gap (F4-4) | `PaperPage.tsx:117` `Math.round(Number(v.replace(',','.'))*100)`. Checked: `5`→500, `2.5`/`2,5`→250, `28`→2800, `0.29`→29 (no float drift), `5%`/`abc`/`1,2,5`→NaN (refused, "Line n, GST %"), `-5`→-500 (refused), `28.01`→2801 (refused), `5e1`→5000 (refused), **blank→0 (accepted as 0 %)**, `12.345`→1235 (accepted: no slab check). Readers: only the submit at `PaperPage.tsx:134`. The form keeps no stored draft (state is in memory only; checked: no `localStorage` on the page), so no old basis-point value is read back into the percent field. The server takes `Bps` as an int (`PaperInvoiceService.cs:155`), the same unit. The old code already sent ×100 (`Number(l.bps)*100`), which is why a typed 500 was refused before. |
| Entry date default | OK in the mock, **not in a production build** (F4-2) | `PaperPage.tsx:125` `b.paperInvoiceNeeded ?? b.departure ?? s.date`. In the mock, `paperInvoiceNeeded` is the business date at check-out (or, after a reject, the rejected bill's date). That matches the D4 rule in `ppBuild:105`. Plain date strings are used, so no time zone is involved. A stay not yet checked out falls back to the planned departure, and the handler refuses its entry anyway. |
| Rupee wording | OK (values unchanged) | `paper-invoice.ts:233-234`: the same paise values pass through `money()`, and the comparisons are untouched. The word "paise" remains only in the round-off band note and in the server texts (F4-3). |
| Shift sheets in the log | OK, two notes (F4-6) | `ppOutageLog`: shift rows use the same `ppOwns` rule. `manualTotal` and `hccTotal` are unchanged (they come from `o.days` and confirmed invoices). The page does not sum the Amount column. The CC-03 report filters out shift rows (`paper-reports.ts:72`), so its rows are unchanged. |
| Series prefix | OK, one note (F4-8) | `useSeries` = `ppPrefix(s, s.date)`: the MAN series first, then INV, so the hotel's own prefix. Only one property's state is read, so a wrong hotel cannot appear. |
| MobileShell `useTightTabs` | Layout only | Canvas measurement, then the short labels. It does not change behaviour beyond the labels. |
| `fit.tsx` `className` | Layout only | Optional prop. |

## Findings

### F4-1 · S3 · the tick box is offered after the restoration day, then the check-out is refused
`03 Prototype/src/features/folio/PaperCheckout.tsx:11`: `ok = … && !!ppOpenOutage(s) && …`. `ppOpenOutage` (`paper-invoice.ts:169`) returns any outage that is not Closed, including one that is **Restored**.
Scenario: outage 1 is restored on 24 Oct and not yet closed, so the Owner is still reconciling. On 25 Oct Reception checks out a guest. The dialog offers "The guest was given a paper bill (HCC was down)", Reception ticks it, and "Check out on paper" fails with `PAPER_NOT_OUTAGE` (mock `needOutage`, server `PaperOutageGuard`), even though HCC was up. No wrong data is written, but the desk is offered a choice the rules forbid.
Verified by reading. Fix: `const o=ppOpenOutage(s); ok = … && !!o && ppInOutage(s,o,s.date) && …`. This is the same window as `needOutage`.

### F4-2 · S3 · production build: the date still starts at the planned departure (suspected)
`03 Prototype/src/features/paper/PaperPage.tsx:125`. `b.paperInvoiceNeeded` is a mock-only booking field, and the sync client never sets it. In server mode the Needed date comes in `s.paperX.stays[id].date` (`clients/sync/paper-invoice.ts:36`, from `paperDate`).
Scenario: in the production build, a stay planned to 26 Oct checks out on paper on 24 Oct. The entry form starts at 26 Oct. The server refuses a date other than the Needed day (or, on 24 Oct, refuses it as ahead), which is the v29 symptom the report says is fixed.
Not verified: whether the server's GET returns `paperDate` for a **Needed** row. Fix: `date: b?.paperInvoiceNeeded ?? s.paperX?.stays?.[b.id]?.date ?? b?.departure ?? s.date`, and confirm that the server fills `paperDate` from the Needed row.

### F4-3 · S3 · the server still speaks paise, and the old line-refusal wording (known, stated in the fix report)
`08 Production/src/Hcc.Application/Invoices/PaperReentryService.cs:165-166` (close blocker totals "… / … paise") and `:113`, and the server's paper line check, which has no line or field names. In the production build, a Manager who tries to close the outage gets the server's refusal text, which names raw paise ("730000 paise"). D29-2 and D29-4 are therefore fixed in the demo and APK (mock) builds only.
Verified by reading. Fix: mirror `money()` wording in the two `totals.Add` lines and the "Line n, field" texts in the server line check, and update the server tests that match the old text.

### F4-4 · S3 · a blank or non-slab "GST %" is accepted (inherited; now enshrined by a test)
`PaperPage.tsx:117` and `handlers/paper-invoice.ts` `readLines` (bps is checked only as an int from 0 to 2800). The server applies the same int-only check.
Scenario: the desk clears the GST % box on a room line and types CGST 2,381 and SGST 2,381. The line goes in at 0 %. The arithmetic passes, the slab variance then makes the bill "over band", and it waits for the Owner. There is no refusal on the field. `12.345` goes in as 1235 bp, a rate that does not exist. `sync-zz-pap-fix4.mjs` asserts `gstPercentToBps('')===0` as correct behaviour.
Verified by reading and by the `node -e` run. Smallest fix: blank gives NaN, so the handler refuses "Line n, GST %". Optionally, refuse any bps outside the GST slabs the hotel uses (0, 500, 1200, 1800, 2800) on both sides.

### F4-5 · S4 · phone: the paper tick box overwrites the OTA idempotency key
`03 Prototype/src/mobile/money/Checkout.tsx:57`: `…(ota.on?{…,key:'checkout:id:ota'}:{}),…(paperBox.on?{paperNeeded:true,key:'checkout:id:paper'}:{})`. With both boxes ticked, the key is `checkout:id:paper`, the same key as paper alone. The desktop builds `checkout:id:ota:paper`. A retry after changing the OTA box may return the earlier result.
Fix: build the key the way the desktop does.

### F4-6 · S4 · log shift rows: the page and the CC-03 report differ, and "Number" shows an internal id
`paper-invoice.ts:215` puts `sh.id` (the record id) in the Number column; the FO-10 sheet has no own number. The page log now has rows that the CC-03 report (`paper-reports.ts:72`) and the server log do not have. This is stated in the fix report, but a reader of both will see different row counts.
Fix: show "—" or "FO-10" as the number, and either add the shift row to the report and the server log or label the page row "not in CC-03".

### F4-7 · S4 · tests prove less than the report claims
- `sync-zz-pap-fix4.mjs` D29-1: the command is checked by a source **regex** (`/\.\.\.\(paper\?\{paperNeeded:true\}:\{\}\)/`). No rendered click or state-to-command path is exercised. Only an **Open** outage is tested; Restored (F4-1) is not.
- The D29-3, 5, 6 and 7 and T1/T5 tests are CSS or source regexes. D29-6 only checks that `useTightTabs` and `measureText` exist.
- `stream-pap-ui.mjs` is weaker: `'Log'` and `'Receipts'` are now loose substrings (for example, "Log" also matches inside other words), and `'Day summary (FO-23)'` became `'Day totals'`. These follow the renames, but the FO-23 code is no longer asserted.
- `stream-pap-lanes34.mjs`: the golden filters out shift rows and asserts one shift row. This is a legitimate change, and the other rows are still exact.
- No assertion was found to be weakened just to pass a wrong value.
- **Claims in `pap-apk29-FIX.md` with no test:** the entry date starts at the check-out day (no test at all); the desktop button label "Check out on paper" and its note; the Owner role sees the box; the phone tick-box key; the server-synced path (`paperNeeded` → `paperBill`); D29-9 "first-number hints" on the phone; T4 placeholder 150; the measurements (by their nature).

### F4-8 · S4 · the series header uses the business date's financial year
`PaperPage.tsx:24` `ppPrefix(s,s.date)` / `fdmFyCode(s.date)`. If an outage runs over 31 Mar → 1 Apr, the header and examples show the new FY (`…/2728/M`) while bills dated 31 Mar carry `…/2627/M`. This affects the text and examples only; the handler checks each number against its own date.
Fix (optional): derive the year from the open outage's start date, or show both years.

## Pre-existing (not from this round, for the record)

- **N1:** `paperNeeded` is accepted when **no outage has ever been recorded** (mock `needOutage:37`, server `PaperOutageGuard:364`: "once one is on record"). The UI never offers the box then, but an API caller with `checkout` can check out a stay with no invoice number. The day close still blocks it until a paper invoice is entered. This was a deliberate choice of audit S1 (lanes 1-2); it is worth an owner decision.
- **N2 (suspected, not verified):** `paperFromServer` drops the server's `blockers`, and `ppOutageBlockers` counts confirmed invoices from `b.paperInvoice`, which server-mode bookings do not carry. In a production build, the totals line could then read "HCC 0 for ₹0" on every day. This needs a check against a server.

## Not checked

- No test, build, `npm test`, `dotnet` or screen run; the targeted `sync-zz-pap-fix4.mjs` was not run either.
- The `PaperPage.tsx` layout diff (244 lines) and `y-paper.css`: read for behaviour only; not judged visually.
- GSTR-1, cash book and night audit for a paper stay: not re-traced (unchanged by this round).
- Whether the server's paper list returns `paperDate` for Needed rows (F4-2).
- Which roles hold `billing` / `Invoice.Issue` (whether Reception, who can tick the box, can also type the paper number).
- No emulator, device or touch run.
