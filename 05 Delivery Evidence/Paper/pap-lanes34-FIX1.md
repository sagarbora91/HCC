# Paper bills re-entry, lanes 3-4: fix round 2 (answer to pap-lanes34-AUDIT.md)

Branch `claude/mre`, from audit commit `f38d8df6`. Fictional data only. Prototype = `03 Prototype`, server = `08 Production`.

## What changed per finding

| Finding | Prototype | Server | Tests |
|---|---|---|---|
| **M1 (must)** restoration bounded by the real clock date, not the business date; 24-hour clock runs from the true restoration | `domain/streams/paper-invoice.ts` `ppClockDate(s)` (date of `s.clock`); `handlers/paper-invoice.ts` restore bound/default | `PaperReentryService.RestoreAsync`: bound = local date of the TimeProvider clock (`Now.AddHours(5.5)`, IST) | prototype `stream-pap-lanes34.mjs` M1 two-day golden (declare day 1, restore day 3 with business date day 1, day 1 entered, close day, days 2 and 3, FO-23 x3, close, countersign; 24 h clock checked); server `PaperReentrySqlTests.M1_...` (future date refused, restore on 26 Oct while business date 24 Oct, receipts on three days, FO-23 x3, close, countersign). The server test simulates the day closes by moving the business date by SQL, it does not run the day-close command |
| **S1** all paper check-out doors guarded | `needOutage` also in the `CHECKOUT {paperNeeded}` branch; existing Needed row entry skips the guard | guard moved from `PaperInvoiceService.EnterAsync` to `MarkNeededAsync` and `PaperCheckoutPort.MarkNeededAsync` (`CheckoutStay {PaperBill}`) | both sides: refused `PAPER_NOT_OUTAGE` once an outage is on record but not covering the day; a Needed row from before any outage (lanes 1-2) still enters |
| **S2** no payment-type correction on a paper receipt | `handlers/payment-correction.ts` refuses with `PAPER_RECEIPT_CORRECT` | `PaymentTypeCorrectionService` refuses with `PaperReentryRules.ReceiptCorrect` | both sides |
| **S3** paper shift difference booked like the live one | `domain/streams/accounting.ts` `accCashDifference` adds paper shift differences for the date | `PaperReentryService.EnterShiftAsync` publishes `ShiftDifferenceDecided` (ShiftId = minus paper shift id, so it cannot collide with a live shift) when the difference is not 0 | prototype: only the difference is booked, never handover or paid-outs; server: outbox row with negative aggregate id |
| **S4** paper cash counts in the Rs 2,00,000 day total | cash-limit warning on a paper entry (audit text, `accCashGuard`), recorded never refused | migration `5016_paper_receipt_cash.sql` (`ivc.paper_receipt.is_cash`); `SqlFlowsStore` day total counts paper cash; `PaperReceiptResult.Warning` | both sides |
| **S5** refused release keeps state | (prototype already refused in the lane 3 tests) | n/a | server: hotel with no GSTIN, release refused, Needed row survives, no invoice, `paper` preflight check still blocking |
| **S6** prototype blocker uses the money master | `mnyIsDrawer(s,r.method)` instead of `/cash/i` | - | existing blocker tests |
| **Note 2** outage start on or before the last restoration date refused | `PAPER_OUTAGE_START` | `PaperReentryRules.OutageStart` | both sides |
| **Note 7** twins agree | see below | see below | - |

### Note 7: which side was picked
- Deposit permission: server changed to `PERM-PAY-001` for both kinds (the prototype already used payment permission).
- Receipt-on-stay rule: already agreed in effect, no change.
- FO-23 collections: prototype changed to count payments and deposits only, like the server (refunds not counted).

## Results (all through the lock tool)
- `dotnet build Hcc.slnx -warnaserror`: 0 warnings, 0 errors.
- Server: Invoices 100/100, Closing 120/120, Billing 181/181, Access 113/113, Stays 116/116, FrontDeskMasters 20/20, Counter 114/114, Platform 84/84, Integration RoleReadMatrix 1/1 (fixture unchanged: no route changed).
- Prototype: `tsc` clean, `npm run build` ok, full `npm test` 3795/3795 (4 processes).
- Line endings: `git diff --shortstat f38d8df6` and the same with `--ignore-cr-at-eol` are both 17 files, 265 insertions, 29 deletions.
- Not run: the Closing/Billing/Access/Stays/Counter/Platform server projects were run before the last test-only edits (only test files changed afterwards, Invoices re-run on the final tree); no emulator; no gate.

## Deviations and defaults awaiting answers
- S3 books only the difference (cash over/short on the paper date) until the CA answers C7; handover and paid-outs are not booked (wait for O3 / O6).
- Desk warning: do not enter FO-12 paid-out vouchers as ordinary till expenses; they would hit a live drawer. Paid-outs on the paper shift sheet only.
- S4: warn and record, never refuse (default until O4 / C6; Income-tax Act s.269ST).
- Server test for M1 simulates the day close (business date moved by SQL).

## Still open (not built, as agreed)
Audit notes 1, 3, 4, 5, 6 and the unchecked items (messaging trigger on paper `ReceiptRecorded`, dated reports for a reopened day); N4 (GST month lock on cancel / un-cancel, lane 5); O1 follow-up (30-day release rule); owner / CA questions O1-O6, C1-C7.
