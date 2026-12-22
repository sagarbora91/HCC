# SRV1 · three server gaps closed in `08 Production` (22 Dec 2026)

Branch `claude/srv1`, cut from `claude/sf3` `3652354e`. Server only: no change in `03 Prototype/src` or `04 Android`. **No migration** (lock in step: 263 migrations, highest 5016). No new permission, no new decision number, no wire-contract change.

Every gap was first reproduced with a failing test on the unfixed code (the five source files were put back to `3652354e` for one run: 4 + 1 tests failed), then fixed.

## A. Paper-bill messages in rupees

**Was wrong**
- `PaperInvoiceRules.cs` (`Assess`): a bad line gave one message for every case ("Type one to eight invoice lines; each needs a description, a gross amount and its tax rate"), naming no line and no field; a negative total fell into the arithmetic message; the round-off refusal said "At most 5 paise per rate slab".
- `PaperReentryService.cs` close blockers: "paper invoices 1 / 419000 paise, HCC 1 / 420000 paise" and "paper collections 730000 paise, HCC …" (the D29-4 words of the prototype); the FO-23 refusal said "(paise for money)".

**Changed**
- `Assess` now checks line by line and refuses with `PAPER_LINES` in the prototype's words: "Line 2, Description: type what the line is for.", "Line 2, Qty: type a whole number, 1 or more.", "Line 2, GST %: type the rate as a percent between 0 and 28 (for example 5).", "Line 2, Amount incl. GST / Taxable / CGST / SGST: type an amount in rupees, 0 or more, up to 10,00,000." (the field names are those of the paper form; `details` also carries `line` and `field`). A negative total: "Total on the paper: type the total of the bill in rupees."
- Round-off limit: "At most 0.05 per rate slab (n slabs)" (`Rules.Money`). **Difference from the prototype:** the prototype still prints "5 paise" for this limit and its fix report keeps it on purpose (a unit of a limit). The task said never raw paise, so the server prints rupees; if the owner prefers the prototype wording both sides change together.
- Blockers: "2026-10-24: paper invoices 1 for 4,190.00, HCC 1 for 4,200.00" and "paper collections 7,300.00, HCC 0.00" (same shape as the prototype, `Rules.Money` = two decimals, no rupee sign, as the server's other paper texts). FO-23 refusal: "…as whole numbers (a count, and amounts of 0 or more)."
- Searched every `paise` in the paper services, rules, SQL and report: the remaining hits are field / column names, XML comments and code. Audit texts already used `Rules.Money`.
- **Wire contract / GST field:** the prototype's "GST %" field is a plain percent that the page converts to basis points (5 becomes 500). The server contract is unchanged: `PaperLineRequest.Bps` stays basis points (0 to 2800); only the refusal text says "GST %" and "a percent between 0 and 28". The server needs nothing else; the production page must convert before sending, as the prototype does.

**Tests** (`tests/Hcc.Invoices.Tests`): new `Domain/PaperRupeeMessagesTests.cs` (2 tests: all seven line fields name line and field; total and round-off in rupees, no "paise"); `PaperReentrySqlTests.Close_blockers_…` extended (blocker text in rupees, no "paise").

## B. Shift sheets in the paper log and CC-03

**Was wrong:** `SqlPaperReentryStore.LogAsync` (the log behind the outage view and the CC-03 report `rpt.admin.paper-reentry`) read invoices, receipts and cancelled numbers only; `ivc.paper_shift` (migration 5015) was never read.

**Changed:** `LogAsync` adds a fourth source, the shift sheets, as the prototype's `ppOutageLog` does: type `Shift`, number `PSH-<id>`, who = "cashier · shift from-to", date = the shift date, amount = counted cash, status "Entered" or "Entered, difference -10.00"; the same outage ownership rule (`ScopeSql("shift_date", "entered_utc")`) as the other rows. Columns and order are unchanged (outage, type, no, date, who, amount, status; sorted by date then number). Totals rule: a shift row is a row only; the log's invoice total counts confirmed invoices as before. The due-date computation in `PaperReentryService.OutagesAsync` (earliest document) ignores shift rows, as the prototype's `ppEarliestDoc` does.

**Tests:** `PaperReportsSqlTests.SRV1_B_…` (outage + confirmed invoice + a shift with a Rs 10 shortage: rows Outage, Invoice, Shift; number, who, amount 499,000 paise, status with the difference; invoice amounts still sum to 420,000).

**Parity / golden:** there is no golden or parity test between prototype and server for `rpt.admin.paper-reentry` (the prototype golden `rpt.admin.paper-reentry.json` has no rows and the server only reads `catalogue.json`, columns unchanged). Nothing to extend.

**Difference to tell the prototype session:** the prototype's CC-03 *report* (`03 Prototype/src/domain/reports/tax/paper-reports.ts:72`) filters shift rows out (`log.rows.filter(x=>x.type!=='shift')`); only its log page (`ppOutageLog`) lists them. The server's report now lists them (the task asked for it). For the two to agree, the prototype report should drop that filter (type label "Shift"). I did not touch the prototype.

## C. Complimentary memo survives a folio move

**Paths that move or re-post a room line (all `bill.charge` writers searched):**

| Path | Loses the memo? | Action |
|---|---|---|
| `FolioChargeMoveService.ApplyAsync` (`MoveFolioCharge`, SF_LINE_MOVE): reversal + identical new line on the other folio (`SplitFolioService.cs`) | **Yes**: the new line got no `bill.charge_memo` row, the original is reversed, so every reader (analytics, MEAS daily, Owner digest line, room-wise revenue, customer ADR) dropped the night | **Fixed** |
| same path, **before** the memo question: moving a Rs 0 night crashed with a raw 503 "database rejected the request" because the move's approval row took the sum of the lines (0) and `CK_approval_amount` demands more than 0 | n/a, the move never happened | **Fixed**: the approval carries the memo value (at least 1 paisa) |
| `StayComplimentaryService` set / revoke (reverses open nights and re-posts at Rs 0 + memo, or at the normal rate on revoke) | no: set writes a memo per night, revoke ends the status on purpose | none |
| `BillCorrectionService` | refuses a complimentary night (`COMP_BILL_CORRECTION`) | none |
| split / cap pair, group routing | a Rs 0 night is never a cap pair; `SF_MOVE_CAP_PAIR` refuses pairs | none |
| `StayRateCommands.ApplyAsync` (rate change re-posts the open nights, reversal + new line) | **Yes, and worse**: a night of a complimentary stay is re-posted at the new rate, i.e. charged | **Not fixed**, see question 2 |
| room move (`MoveRoomAsync`), POS, extras, discounts | no room line is copied | none |

**Changed:** `ISplitFolioStore.CopyChargeMemoAsync` (default: nothing) + `SqlSplitFolioStore` insert of a `bill.charge_memo` row for the new line with the original's `memo_paise` and `record_id` (an insert, so the append-only trigger is satisfied; the original's row stays). The reversal carries none (the readers skip reversed and reversing lines), so the night counts **once**; money untouched (all lines Rs 0, tax 0). `ISplitFolioStore.MemoTotalAsync` (default 0) feeds the approval amount. This is what the prototype does (`sfMoveRun` spreads the line, memo included, onto the new line). The move is also the safe reading for the company folio: the night keeps counting as complimentary for every report because the readers count by stay.

**Tests:** `Hcc.Integration.Tests/Sf3CompStayTests.SRV1_C_…` (HTTP, real composition: a complimentary night posted on folio A is moved to a new guest folio B; exactly one live memo row for the stay with the original memo value, 2 rows in all (append-only), the folio read of B shows Rs 0, 0 % and the memo, the room money of the stay stays 0).

## Results

All through `tools/Invoke-Serialized.ps1` (label srv1), `-maxcpucount:1`, SQL Express, after committing and pushing.

| Check | Result |
|---|---|
| fail-first run on the base code of the five source files | Invoices tests: 4 of 4 failed (2 A, 1 B, 1 blocker text); Integration `SRV1_C`: 1 of 1 failed (the move returned 503) |
| `dotnet build Hcc.slnx -warnaserror` | succeeded, 0 warnings, 0 errors |
| `node tools/migrations-lock.mjs` | in step (263 migrations), no migration added |
| `Hcc.Invoices.Tests` (full) | **129 passed**, 0 failed |
| `Hcc.Reporting.Tests` (full) | **267 passed**, 0 failed |
| `Hcc.Billing.Tests` (full) | **181 passed**, 0 failed |
| `Hcc.Stays.Tests` (full) | **116 passed**, 0 failed |
| `Hcc.Integration.Tests` filtered (Sf3CompStay, F8Tests2Split, Sf2b*: every move, split, comp and cap test) | **55 passed**, 0 failed (includes the new SRV1_C) |
| `Hcc.Accounting.Tests` filtered (Sf3Move trial balance, StayComplimentary ledger) | 2 passed |
| `Hcc.Groups.Tests` filtered (GroupSplitFolio) | 8 passed |

New tests: 2 + 1 + 1 (A: two new, one extended; B: one; C: one). No prototype-server parity or golden test touches these reports (see B).

## Questions for the owner

1. **Moving a free night to a company folio.** DEC-321 says the company folio shows nothing for a complimentary stay. The safe reading implemented: a moved free night keeps its memo wherever it goes (reports still count the night once), and the folio read of the company folio would show the memo on that moved line. Should a night moved to a company folio stop being complimentary (the company is then charged what? the agreed rate), or should the folio page hide the memo there?
2. **Rate change on a complimentary stay.** `StayRateCommands` re-posts the open nights at the new rate, so a free night becomes charged and loses its memo. Prototype and server both allow it today (only a rate of 0 is refused). Should a rate change on a complimentary stay be refused (like the bill correction), or keep the nights free and only update the memo to the new rate?
3. Round-off limit wording: rupees ("0.05") on the server against "5 paise" in the prototype; which one do you want on both sides?

## Not fixed or not checked

- The rate-change path above (question 2); the company-folio display (question 1).
- The prototype CC-03 report still hides shift rows (see B); the production paper page was not checked on a screen (no UI change here).
- Not run: the full solution test run (the gate's job), the prototype tests, any emulator. Test projects run are listed in the results above.
- The memo-copy and the zero-amount approval were found together by one test; the memo copy was not re-proved on its own against a build that only has the approval fix.
