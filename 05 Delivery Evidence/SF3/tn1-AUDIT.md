# TN1 — independent audit (Opus)

Lane `tn1`, branch `claude/tn1`, commits `434cb687..0ce4eb1b` (8 commits), report `tn1-DONE.md`. Auditor changed no product code. Date 20 Dec 2026.

## Verdict: **FIX**

Three must-fix findings (A1–A3); the rest are should-fix or notes. The test-only items (note 13 trial balance, R4 wire mapping, Integration harness) and the zero-amount night rule on the server are sound.

## Findings

### A1 — must-fix — payment-method lookup order is the reverse of the audited rule (server and prototype)
`08 Production/src/Hcc.Domain/MoneyMasters/PaymentMethodBook.cs:62-65`, `03 Prototype/src/domain/streams/money-master.ts:81`, tests `PaymentMethodBookTests.cs:23-37`, `stream-tn1-r2.mjs` `[TN1-PM]`.

Inventory note 9 comes from `CU/cu-pay-b-AUDIT.md` note 3: *"try the code before the former names … Stored values are always names, never codes. The safe order for a stored value is current name, then former names, then code, then case-insensitive name."* The lane left **code before former names**, so the audited clash is still there. It also moved the **case-insensitive name before former names**, which adds a second clash of the same kind. The new test asserts that new behaviour.

- Still wrong (audited example): A = {code `PAYTM`, name "Paytm", former ["Wallet"]}, B = {code `WALLET`, name "Wallet Pay"}. `Find(list, "Wallet")` returns **B**. It should return A, because receipts stored under A's earlier name "Wallet" belong to A. The same happens on the prototype (`byCode.get('WALLET')`).
- New wrong result: A = {name "UPI QR", former ["Wallet"]}, B = {name "wallet"} (the test's own rows). `Find(list, "Wallet")` used to return A. It now returns **B**. New records store the current name exactly (`TenderMethod` doc: "its current name is what new records store"), so B's own receipts store "wallet" and still resolve to B by exact name. The value "Wallet" is A's history: A's old receipts now count as B. That affects refund `SameRow`, `SettlesToTill` (till or not) and PAY-08.
- Fix: use the order name (ordinal) → former names (ordinal) → code (upper) → name ignoring case on both sides. Correct the test so that `Find("Wallet")` returns QR. Add the cu-pay-b example (former name vs another row's code) on both sides.

### A2 — must-fix — a credit note on a non-room line that carries GST category 'room' lowers the study's ROOM column
`08 Production/src/Hcc.Reporting/Analytics/SqlAnalyticsInputSource.cs:174-175`.

The new rule takes the category from `tax.charge_gst`. Several non-room charges carry category `room`:
- the late check-out line: `BillingService.PostLateCheckoutAsync`, kind `service`, GST from `RoomNightAsync`, so category room;
- the SF3-B2 paid upgrade / late check-out service line (same rate source);
- folio discounts: kind `discount`, category room (`AdjustmentRateAsync`, "Follows the room-night rate").

On the invoice these lines keep category room (`FolioInvoiceSource.cs:55`), so their credit-note lines do too (`PostCreditAsync`).

Failing example: one night at Rs 3,000 (room) plus a late check-out of Rs 1,000 (kind service, filed under "other"). The owner credits the late check-out in full: the credit note posts −Rs 1,000 as `correction`, category room.
- Before TN1: room 3,000, other 0. Correct.
- After TN1: **room 2,000, other 1,000**. The study's room column and ADR fall by Rs 1,000 and "other" keeps a charge that was credited.

The discount version: a full credit note of a stay with a Rs 500 folio discount leaves room = +500 and discount = −500 on a bill that nets to Rs 0.

Bill correction is unaffected: the credit line and the replacement line carry the same category, so they cancel.

Fix: file a credit line under the **kind of the charge it credits**, using `ivc.credit_note_line.folio_charge_id = c.charge_id`, then `ivc.invoice_line(invoice_id, invoice_line_no).source_line_id`, then that `bill.charge`'s kind. Resolve that charge's own kind the same way when it is itself a correction or reversal. File a bill-correction replacement line under the kind of the line it replaces: the revision invoice's `ivc.invoice_line.kind` where `source_line_id = c.charge_id`. Keep the category only as the fallback, and the current "other" when there is no link at all. Add the late check-out credit and the discount credit to `TN1_credit_note_and_bill_correction_lines…`.

The rest of point 1 checked out:
- `tax.charge_gst` has one row per charge (PK `charge_id`), so no line is counted twice or dropped.
- Charged nights are unchanged (that expression is untouched).
- Moved charges: the credit of the move reversal and the credit of the original cancel within one category.
- Cap pairs: both halves are category room and are summed under the primary folio.
- A comp stay's Rs 0 line credits Rs 0. Its reversals have `reverses_charge_id`, so they take the `o.kind` path, unchanged.
- Lines with no `charge_gst` row still go to "other", as before.
- The legacy (`lgc`) SQL is untouched.

### A3 — must-fix — utilities cost per night: nights cut at the To date, spend still for the whole month
`08 Production/src/Hcc.Reporting/Reports/MeasHk/UtilitiesPerRoomReport.cs:101-104`.

`monthRn` now counts nights only up to `to`, but `spend` still sums Utilities expenses from `monthStart` to the **month end**. That makes cost per night (and, already before TN1, unit cost) a whole month's spend over part of a month.

Failing example: a November power bill of Rs 30,000 posted on 28 Nov, 10 occupied rooms every night. On 1 Dec, run the report for 1–10 Nov.
- Before TN1: 30,000 / 300 nights = **Rs 100**. Correct for a finished month.
- After TN1: 30,000 / 100 nights = **Rs 300**.

The change fixes the in-house case (booked future nights no longer counted) but breaks this past partial-month case.

Fix: use the same window for spend, nights and readings: spend `BETWEEN monthStart AND min(to, monthEnd)`. A month whose bill is posted later then shows no cost yet, which is honest. Add a red test with an expense dated after `to`.

The other cases are right:
- last day of the month: whole month;
- range across a month boundary: the From month in full;
- no readings: unit cost null; cost per night still spend / nights.

The re-pinned 72,500 is right by hand (580,000 / 8) because the fixture's expense (5 Nov) lies inside the window. The test was not bent to the code.

### A4 — should-fix (existed before TN1, inside point 2) — prototype pack counts a comped night that was already posted, and a moved room night twice
`03 Prototype/src/domain/reports/study-pack/management-pack.ts:56-58`.

`packSummary` sums every `kind:'room'` line. The prototype reverses with `kind:'adjustment'` (comp-stay, rate re-post) and moves with a `kind:'room'` reversal plus a new line, and neither case is excluded.

Probe run (`tests/_one.mjs`, scratch test, not committed): stay in room 106, POST_NIGHTS, then STAY_COMPLIMENTARY scope `all`. Pack for that night: **room-nights 1, charged 1, revenue Rs 4,500**, which is the memo value counted as revenue. The server pack (`SqlStudyPackFacts.NightsSql` excludes `reversed_by_charge_id`) gives 1 / 0 / Rs 0.

A room night moved between folios counts 2 charged nights on the prototype and 1 on the server.

TN1's report says "same on the prototype pack". That holds only for lines posted at Rs 0, not for the cases above. Fix: skip lines that are reversed (`b.lines.some(r=>r.reversalOf===l.id)`) and reversal lines, as the server does, and add the comp-after-posting case to `[TN1-ZERO]`.

### A5 — should-fix — `MeasReportSqlTests.cs` line endings changed CRLF → LF
The diff shows 750 lines, but only 4 differ (`git diff --ignore-cr-at-eol`: 4+/4−). That breaks blame and makes merges against `claude/sf3` noisy. Restore CRLF, keeping the 4 changed lines.

### A6 — note — R2 undo
`03 Prototype/src/mobile/frontdesk/routing.ts:90-104`, `BillRouting.tsx:61-67`.

The step order is right: give-backs, then opens, sets and the cap, then removals last. Idempotency keys are derived (`…:undo`, and the plan key carries `b.version`, so a retry after any write gets new keys).

- When the undo itself fails or is refused, the state is what it was before R2 (cap lost). It is never worse.
- A multi-category undo whose route was taken by a later successful step is refused by `ensureRoutesFree`, which is harmless.
- When only the final SF_FOLIO_REMOVE fails, after the routing has fully succeeded, the undo puts room and cap back on the old folio. The whole save is rolled back, and the message says so. Acceptable, but skipping the undo when the failed step is a removal would match "removals come last, nothing is lost by them".
- The undo writes the plan-time routes and cap without a version check. A second user's change in the milliseconds between the failure and the undo would be overwritten. Very small window; note only.
- The server's own SetFolioRouting behaviour is covered only by the mock (the report says so).

### A7 — note — pickup: a no-show leaves the books on its arrival date itself
`PickupPaceReport.cs:55` and `pickup-pace.ts:27` agree (`Known`: released when `cancelled <= asOf`). As of the arrival date the guest was still expected; the no-show is known only after that day's close, so `arrival + 1` would be the stricter as-of. It affects only an as-of date equal to an arrival date. Owner's pick.

Otherwise correct on both sides:
- a no-show later reinstated counts as never released (the rule is status-based);
- cancelled bookings are unchanged;
- revenue incl. GST is unchanged.

The re-pinned golden is right by hand: SM-6 at Rs 2,500 × 1.05 = 262,500, 4,557,000 − 262,500 = 4,294,500; 17 → 16 rooms; SM-6 was booked inside the 7 days, so pickup7 goes 1 → 0.

### A8 — note — the prototype utilities twin is a real divergence
For an in-month range, the prototype (whole month, every reading) and production (to the To date) show different cost per night. The owner uses production; the prototype has no To date parameter. Record it in the parity list. Do not change it until A3 is settled.

### A9 — note — study and pack now differ by credit notes
After TN1 the study is **net** of credit notes. The management pack's room revenue is **gross** of credit notes and of discounts (`NightsSql` reads only room lines). The same month shows two room revenues. Add this to the CA question in report section 5.

### A10 — note (existed before TN1) — whitespace in earlier names
Server `Find` trims before every step. The prototype trims only for the case-insensitive step, so `" Counter UPI"` resolves to a row on the server and to nothing on the prototype. Fold this into A1.

### A11 — note — the items the builder left: agreed
- Landlines: a bare 7–9 digit run cannot be told from paise, bill numbers or counts. Needs a ruling.
- Devanagari collation: needs `_BIN2` on the crm keys and every joined column. That is a migration lane, and no decision needs it now.
- Cash book net or gross: a presentation choice the rulebook (§7.8) leaves open. Owner's pick.
- Merged-away customer in the production list: needs a new server read. Not a small fix.
- Credit notes net or gross in the study: CA question (see A9).

## Checked and sound
- **Zero-amount night, server** (`ManagementPackReport.cs:99-100`). By hand: 1 room, a 30-day month, night 1 at Rs 4,500, night 2 a Rs 0 comp. Slept 2, charged 1, revenue 450,000. Occupancy 2/30 = 6.7 %, ADR Rs 4,500 (before: 2,250), RevPAR Rs 150. A cap pair is one fact with cap + rest, so it is > 0 and charged. A comp memo never reaches `AmountPaise`. A night credited down to Rs 0 by a credit note stays charged at its gross amount (the pack is gross; see A9).
- **Note 13 test**: 1110 = 630,000 (3 × 210,000), 1100 = 315,000 (3 × 105,000), together 945,000 = Rs 6,300 + 3,150 = Rs 9,450, the uncapped control. It runs through the real request → Owner approval → execute → projector → trial balance path, so it proves the company share.
- **R4 test**: runs through the sync client and asserts the request body (`nightCapPaise`, `clearNightCap:true`, neither). This is the real wire mapping in `money-split.ts:240`.
- **Integration harness**: the Kestrel limits, `SocketsHttpHandler` lifetimes and timeouts live only in `tests/Hcc.Integration.Tests/Harness/HccServer.cs`. No file under `src/Hcc.Api` or the host changed, so production is unchanged. The QR test body (5,000 characters) is still over `MaxBodyBytes = 4096` and still distinguishable from the 300-character comment rule.

## What I ran and did not run
- **Ran:**
  - read the full diff;
  - read the posting code for credit notes, bill corrections, late check-out, discounts, comp stays and moves, and the `tax.charge_gst`, `ivc.invoice_line` and `ivc.credit_note_line` schemas;
  - one prototype probe through `node tests/_one.mjs` (scratch test in the ignored `tests/.generated`, deleted afterwards) for A4;
  - `git diff --ignore-cr-at-eol` for A5.
- **Not run:**
  - tsc, npm test, any dotnet test or build. The builder's counts were not re-run: every finding above is a code-path or arithmetic fact, not a test result.
  - no red check of the builder's new tests against the old source (they encode the A1 behaviour, so a red check would not change the verdict);
  - no gate, no emulator.
