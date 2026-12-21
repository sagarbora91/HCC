# Paper bills re-entry, lanes 3-4: re-check of fix round 2 (Opus audit 2)

Branch `claude/mre`, range `f38d8df6..ef80e0fa` (one commit), read with `git diff --ignore-cr-at-eol`. Builder's report: `pap-lanes34-FIX1.md`. First audit: `pap-lanes34-AUDIT.md`.
Read only: no code changed, **no test or build run** by this audit (the builder's results are quoted, not re-checked). Fictional data only.

## Verdict: PASS WITH NOTES

M1 and S1-S6, note 2 and note 7 are closed or closed in substance. There is no must-fix. The fix for note 2 adds one narrow dead-end (R1), and four tests are still missing (R2-R5). None of these stores a wrong figure.

## Finding by finding

| Finding | State | Evidence |
|---|---|---|
| **M1** restoration bounded by the business date | **CLOSED** | Server `PaperReentryService.cs:96-98`: bound = `DateOnly.FromDateTime(Now.AddHours(5.5))` (IST calendar day, the same pattern as `RemindersEndpoints.cs:39`). Prototype `handlers/paper-invoice.ts:249` + `ppClockDate` (`domain/streams/paper-invoice.ts:154`). The guard window (`PaperOutageGuard`, line 338; `needOutage`, line 39) now runs to the true restoration day. `PAPER_DATE_AHEAD` still keeps each document behind the business date, so days 2 and 3 open one after the other as each day is closed. The 24-hour clock (`ppOverdue`) runs from the true restoration date and time; the golden test checks it on day 3 at 09:00 and at +25 h. |
| **S1** paper check-out not outage-guarded | **CLOSED** | Guarded doors: server `MarkNeededAsync` (`PaperInvoiceService.cs:104`) and `PaperCheckoutPort.MarkNeededAsync` (`CheckoutStay {PaperBill}`, `StaysCommands.cs:240`, same transaction, so a refusal also rolls back the check-out); prototype `ppBuild` checkout mode (line 98) and `ppEnterInCheckout` (line 144). The server has only these two marking doors (`SetNeededAsync` has no other caller); the prototype has these two plus the reject path (line 179), which only re-marks a row that already exists. Entry of an existing Needed row skips the guard (server line 140, prototype standalone mode). **No new way in:** once any outage is on record, a Needed row can only be created inside an open outage; with no outage on record, behaviour is unchanged from lanes 1-2. The old lanes 1-2 rows that were stuck can now be entered, so the outage close and day close are no longer blocked for ever. |
| **S2** payment-type correction moves paper cash in a live drawer | **CLOSED** | Server `PaymentTypeCorrectionService.cs:86` refuses `PAPER_RECEIPT_CORRECT` inside `PlanAsync`, which runs before any drawer leg is planned, both when the request is raised and when it is decided. `IPaperReentryStore` is registered as a singleton (`InvoicesEndpoints.cs:24`), so the optional constructor parameter is filled in the API. Prototype `payment-correction.ts:32` refuses with the same code. Both sides give it its own code and text. |
| **S3** paper difference / handover / paid-outs not booked | **CLOSED (difference only, as agreed until C7)** | See section S3 below. |
| **S4** paper cash outside the Rs 2,00,000 check | **CLOSED in substance**, one twin gap (R3) | Server: `SqlFlowsStore.cs:43-44` counts `ivc.paper_receipt.is_cash = 1` in both the day total and the stay total, so a later live cash receipt sees earlier paper cash. `CashOnFolioDayAsync` warns on the paper entry; the receipt and the new `Warning` field are recorded and nothing is refused. Prototype: `accCashFlows` already counted paper receipts on their paper date (later live receipts were covered before this round); the paper entry now warns through `accCashGuard` (handler line 300). Gap: the server warning looks at the day total only, while the prototype also warns on the stay total (R3). |
| **S5** no test of a refused release | **CLOSED**, weak assertion (R5) | `PaperReentrySqlTests.S5_…`: a hotel with no GSTIN; the Needed row survives, no invoice row exists and the `paper` preflight check is still blocking. |
| **S6** "cash" by name in the prototype blocker | **CLOSED** | `domain/streams/paper-invoice.ts:193` uses `mnyIsDrawer`. |
| **Note 2** overlapping outages | **CLOSED**, new edge R1 | Server `PaperReentryService.cs:63-64` + `SqlPaperReentryStore.LastRestorationAsync`; prototype `OUT_OPEN` (lines 237-238). Same code `PAPER_OUTAGE_START`, same rule (start must be after the latest restoration date). |
| **Note 7** twin differences | **CLOSED**; choices accepted | (a) Paper deposit permission: the server now asks `PERM-PAY-001` like the prototype. In seed `0101_access_rbac_seed.sql:118-125`, PAY-001 and PAY-002 go to the same four roles (OWN, MGR, REC, CSH), so nobody gains or loses anything today. If an Owner later splits the two in a role template, paper deposits will follow PAY-001; that is acceptable for one desk act, and the code comment says so. (b) FO-23 collections: the prototype now counts payments and deposits only, like the server. Correct, because a paper refund does not exist. (c) Receipt-on-stay: no change needed. |

### S3 in detail (the questions in the brief)
- **Entry:** `EnterShiftAsync` (`PaperReentryService.cs:288-290`) publishes `ShiftDifferenceDecided(ShiftId = -id, ApprovalId = 0, "Approved", req.Date, expected, counted)` only when the difference is not 0. The projector (`AccountingVoucherProjector.cs:157-163`) books it through the same `AccountingEventMapper.CashDifference` as a live difference: cash over / short against the cash ledger, dated the event's `BusinessDate`, which is the paper date. Property comes from `plat.outbox.property_id`. `TillOfAsync(-id)` finds no row and returns till 0; that is used only in the narration ("shift -12 · till 0", cosmetic, note N2).
- **Date:** the paper date. A paper shift can only be entered on the business date or the Owner's reopened day (`checkDate`; the server has the same rule), so it never lands in a day whose voucher snapshot is already locked.
- **Idempotency:** a command retry returns the stored result and does not publish again; the unique (date, shift) constraint of 5015 refuses a second sheet; the projector has consumer dedup plus the unique `source_key` `shift:-<id>/cash-difference` under UPDLOCK/HOLDLOCK. Live shift ids are positive identities, so the negative key cannot collide with one. `plat.outbox.aggregate_id` is `BIGINT NOT NULL` with no sign check (`0001_platform.sql:34`). `ShiftDifferenceDecided` has no other consumer; live differences still come from the `pay.shift` sweep, which is keyed on positive ids, so nothing is booked twice.
- **Handover and paid-outs are still not booked:** the server publishes only the difference; prototype `accCashDifference` adds only `x.difference`, and the test checks that the 431,000 handover and the 20,000 paid-out are absent.
- **Twin difference (note N3):** the prototype folds the paper difference into the day's one cash-difference voucher, while the server books a separate source per paper shift. The ledger effect is the same; the voucher count differs.

## Should-fix

- **R1. A second outage on the restoration day of a closed outage cannot be recorded** (new, comes from the note 2 fix). Server `PaperReentryService.cs:63`, prototype `handlers/paper-invoice.ts:238`: `start <= lastRestored` refuses a new outage that starts on the same calendar day the previous one was restored. Case: outage 1 restored at 09:00, entered, closed and countersigned the same day; HCC fails again at 18:00. Outage 2 can only start the next day, so every paper document of that evening is refused `PAPER_NOT_OUTAGE` and can never be entered. The case is narrow: while outage 1 is only Restored, the evening documents still fall inside its window and are accepted. It bites only once outage 1 is closed on its restoration day. Two fixes are possible:
  - allow a start on the restoration date when the start time is at or after the restored time (both outages then claim that date, so FO-23 and the gap list must say which outage a document of that date belongs to);
  - or let a restored or closed outage of today be reopened.

  This is a design decision, owner question O7. Add a test either way.
- **R2. No server test of the `CheckoutStay {PaperBill}` door** (S1). `S1_…` tests only `MarkNeededAsync`. Add a test for the `CheckoutStay` door: it is refused `PAPER_NOT_OUTAGE`, and the reservation stays In house with no Needed row (the rollback).
- **R3. The server warning on a paper cash entry ignores the stay total** (S4). Server `PaperReentryService.cs:227-228` checks the day total only. The live guard (`SqlFlowsStore` stay total) and the prototype (`accCashGuard` scope) also warn when the stay total reaches Rs 2,00,000 over several days. s.269ST also covers receipts "in respect of a single transaction or one event". Use the stay total too, or name the difference as accepted until C6.
- **R4. Two S3 / S4 paths are tested only up to the outbox or the paper side.** (a) `S3_…` counts the outbox row but never runs the projector: no test shows the cash-short voucher, its date, or that a second run books nothing. (b) No server test shows the other S4 direction: paper cash of Rs 1,99,000, then a live cash receipt of Rs 1,000 refused by the live guard. `is_cash` is never asserted directly either.
- **R5. The S5 test asserts any `HccException`** (`PaperReentrySqlTests.cs`, S5). A refusal raised before `IssueInTransactionAsync` (reason text, permission) would also pass. Assert the reason code of the missing-GSTIN refusal.

## Notes
- **N1. M1 golden tests simulate the day close.** Both sides move the business date (server `SetBusinessDateAsync` by SQL, prototype `advance`). I read both close preflights (`SqlClosingStore.cs:150-198`, `closing.ts:166-200`): no check looks at the outage itself. The only paper blocker is Needed (any date) / Pending (`paper_date <= d`) invoices, and the golden test leaves none of those open at each step. A real close would demand only the routine steps on each re-entry day: room nights posted, a live cash shift opened and closed (with nothing in it, since paper cash never reaches the drawer), approvals decided, and Pending paper invoices confirmed. Two SF2A checks (key cards, backup) can be overridden. So I found no hidden blocker. It is still unproven, and one server test with the real close command on a two-day outage would settle it; this is the strongest of the missing tests. Design case A also means live receipts taken on the restoration day carry the business date of the first outage day until the desk catches up. That is the design's choice; staff should catch up quickly.
- **N2.** The narration of a booked paper difference reads "accepted at shift close · shift -12 · till 0". It could say "paper shift 12 (FO-10)".
- **N3.** Voucher shape differs (see S3).
- **N4. Migration 5016:**
  - It can run twice safely (`COL_LENGTH` guard), has a named default and is UTF-8.
  - It is in `migrations.lock.json` (hash `8CE24ADA…71FD41` recomputed and matches) and in `Hcc.slnx`.
  - 5010-5015 are untouched: the only migration file in the range is 5016.
  - There is **no back-fill**: existing `ivc.paper_receipt` rows get `is_cash = 0`. The branch has never been installed anywhere, so no real row exists. A development or test database with 5015 rows would under-count paper cash; a back-fill joining the receipt's tender to the payment-method master's till flag would cost one statement. This is acceptable as it stands.
  - No SCHEMA or permission change, and no route change (the role-read fixture is untouched).
- **N5.** The prototype paper warning calls `accCashGuard` without `date`, so it uses `s.date`. A paper receipt can only be dated before the business date on the Owner's reopened day, so the two sides differ only there.
- **N6.** The M1 server test depends on the real clock being after 26 Oct 2026 (the world's `TimeProvider` is the system clock). It passes today; a fixed clock would make it independent of the date it runs on.
- **N7. Tests run by the builder.** The builder ran Closing, Billing, Access, Stays, Counter and Platform before its last edits, and says only test files changed afterwards. In this range the only test file changed is the Invoices one, which is consistent with that claim, but I cannot see the order of the edits inside the single commit. The Invoices project was re-run on the final tree (100/100), per the builder.
- **Still open, as agreed:** audit-1 notes 1, 3, 4, 5, 6; the messaging trigger on a paper `ReceiptRecorded`; reports for a reopened day; N4 of audit 2 of lanes 1-2 (GST month lock on cancel / un-cancel, lane 5); the server view still has no overdue flag.

## What the new tests prove
- **M1:** both tests fail on the old code. Old server: restore on 26 Oct with the business date on 24 Oct would be refused. Old prototype: restore on d3 with the business date on d1 would be refused.
- **S1:** the prototype test covers both check-out doors and the rejected-then-re-entered row; the server test covers the MarkNeeded door and an old row.
- **S2:** both sides check the code.
- **S3:**
  - prototype: the value, and that the handover and paid-out are absent;
  - server: the outbox row only (R4).
- **S4:**
  - both sides: the paper entry is recorded with its warning;
  - the live-receipt direction on the server is untested (R4).
- **Note 2:** both sides test the refusal. The same-day case R1 is untested.

## Not checked
- No build or test run. All results above come from reading the code and the builder's report.
- The projector run end to end for a negative shift id (read, not executed).
- The `IssueInTransactionAsync` split-folio path (unchanged since audit 1).
- The screens: the warning text shown to the desk, and the S2 refusal on the correction dialog.
- The prototype test bodies outside the new block.

## Owner / CA questions
- **New O7:** HCC fails again later on the day an outage was restored and closed (R1). Should the second outage start the same day (with times, and each document of that day assigned to one outage), or should the closed outage be reopened?
- **Standing:**
  - O3: handover booking (the default books nothing);
  - O4 and C6: s.269ST and paper cash (the default warns and records, never refuses);
  - O5;
  - O6: the paid-out expense head;
  - C7: booking a paper shift difference (the default books it like a live one);
  - O1 follow-up: a release more than 30 days after check-out;
  - C5;
  - O1, O2, C1-C4 from lanes 1-2.
