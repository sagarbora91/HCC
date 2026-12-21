# PAP lanes 3-4 · Opus audit (21 Dec 2026)

Range `33e72eb0..53d29754` on `claude/mre` (plus `cee6521f`, the line-ending commit: with `--ignore-cr-at-eol` it changes nothing). Read only: no code changed and no tests run; every point below was checked by reading the code on both sides. Inputs: `pap-lanes34-DONE.md`, design `02 Planning/HCC_Paper_Bills_Reentry_Design_v1.md` (2.5, 2.7, 2.9, section 6 golden), the earlier audits `pap-lanes12-AUDIT.md` and `pap-lanes12-AUDIT-2.md`.

## Verdict: **FIX**

There is one must-fix. The outage cannot cover the design's own case: an outage that runs over more than one day while HCC's business date stays on the first day. Everything else holds or is a should-fix:
- the receipt, shift and close rules;
- N1 and N2;
- the migrations and the role-read change.

The paper cash is booked once and never reaches the live drawer. What is still missing is the entries that take it *out* of cash in hand: the handover, the paid-outs and the shift difference.

## Must-fix

**M1 · A multi-day outage dead-ends: the restoration date may not be later than the business date.**
- **Where:**
  - server `PaperReentryService.cs:93-94` (`d > bd` refused);
  - prototype `handlers/paper-invoice.ts:245` (`d>s.date`).
- **Why it breaks:**
  - Design 2.5 case A, and the section 6 golden (declared 13 Nov, restored 15 Nov), say HCC's business date is *still the first outage day* when HCC comes back. Nobody could close a day while HCC was down.
  - CC-01 procedure (design, line 55): "Write the restoration time" first, then re-enter.
- **What happens:**
  1. On 15 Nov the desk records the restoration as the plan says. The only date accepted is 13 Nov or earlier (default = business date 13 Nov).
  2. The outage window becomes 13 Nov only.
  3. The desk enters 13 Nov, closes the day, and the business date moves to 14 Nov.
  4. Every paper document of 14 and 15 Nov is now refused with `PAPER_NOT_OUTAGE`. Both guards cut at `RestoredDate`: `PaperOutageGuard.EnsureAsync` and `needOutage` (`handlers/paper-invoice.ts:35`).
- **Why there is no way out:**
  - A restoration cannot be undone.
  - A second outage cannot be opened while this one is not closed.
  - The refusal text tells the desk to "Open the outage" — the one thing it cannot do.
  - The only escape is to finish and close outage 1 (all its FO-23 days), then open outage 2 from 14 Nov. That splits one CC-01 serial in two.
  - The 24-hour clock is also wrong (it starts from the false date).
- **Fix (both sides, same rule):**
  - Bound the restoration date by the real clock date, not the business date:
    - server: the local date of `clock` (`TimeProvider`);
    - prototype: the date of `s.clock`.
  - Documents dated after the business date are already refused by `PAPER_DATE_AHEAD`, so nothing is back-dated or forward-dated by this.
  - Then the FO-23 day check (`BlockersAsync` / `ppOutageBlockers`) covers start..restored, as designed.
- **Test:** add the two-day golden on both sides. Declare day 1, restore on day 3 while the business date is day 1, enter day 1, close the day, then:
  - enter days 2 and 3;
  - type FO-23 for all three days;
  - close and countersign.

  The builder's golden is one day (`GoldenAsync`, `stream-pap-lanes34.mjs:90`), so this was never exercised.

## Should-fix

**S1 · Paper check-out is not outage-guarded, so a stay can be marked paper but never get its number.**
- **Where:**
  - server `StaysCommands.cs:237` (`CheckoutStay {PaperBill}`) and `MarkPaperInvoiceNeeded`;
  - prototype `handlers/paper-invoice.ts:143` (`CHECKOUT {paperNeeded}`).
- **Only one door is guarded:** the number entry (`EnterAsync`) and `CHECKOUT {paper}` check `PAPER_NOT_OUTAGE`; these three do not.
- **Two ways a stay gets stuck in Needed with its entry always refused:**
  - **a. Paper check-out outside an outage.** Once any outage is on record, a paper check-out outside an open outage leaves a Needed stay whose entry is always refused.
  - **b. Lanes 1-2 rows from before the first outage.** A Needed row from before the first outage, or a Pending one rejected after it, goes back to Needed dated before the outage. It is refused for good.
- **What follows:**
  - Such a row blocks the day close and *every* outage close: `OpenInvoiceItemsAsync` has no date filter, and neither does `ppCloseBlockers`.
  - The only exit is `ReleasePaperStay`, which now issues a **system** number. If a handwritten FO-08 exists, the guest then holds two tax invoices for one stay.
- **Fix:**
  - Guard the three paper check-out doors with the same rule.
  - Let the entry of an *existing* Needed row skip the guard: its date was fixed and accepted at check-out.
- **Test:** add a test of a rejected entry after an outage is on record.

**S2 · A payment-type correction on a paper receipt moves money in a live drawer** (server only).
- **Where:** `PaymentTypeCorrectionService.cs:117-151`.
- A paper receipt has `till_id` NULL, so the two directions go wrong:
  - **cash → UPI:** the request is refused unless the caller names a till. Then a **negative** `pay.cash_movement` is written on that live till, for cash the drawer never held.
  - **UPI → cash:** a positive movement goes into the live drawer. The cash is on no paper shift either.
- The prototype keeps the derived rows out of the drawer, because they copy `paperNo` (`payment-correction.ts:43-46`). So the twins differ.
- **Fix:** refuse the correction on a paper receipt (both sides, own code), or correct it without a drawer leg. Either way, re-check the paper shift.

**S3 · The cash that leaves a paper shift is never booked** (builder's O3, widened).
- The paper receipt itself is correct: Dr cash / Cr guest on the paper date, through the normal `ReceiptRecorded` → `AccountingVoucherProjector.cs:131`. Nothing *wrong* is stored. But "cash in hand" in the ledger is overstated by three things the live till books and the paper shift does not:
  - **handover:** live = an Owner drawing or banking movement (DEC-073, `AccountingEventMapper.OwnerDrawing`);
  - **paid-outs:** live = an expense from the till; on paper they are stored in `paid_outs_json` only;
  - **shift difference:** live = `ShiftDifferenceDecided` → cash over / short; the paper difference, even one the Owner decided, has no entry.
- The trial balance still balances; only the split between cash and the other accounts is wrong.
- **Fix:** book the difference like the live one now (no decision needed). Handover and paid-outs wait for O3 / O6 below.
- **Warning to give the desk:** do not enter the paid-out vouchers as ordinary till expenses — they would hit a live drawer.

**S4 · Paper cash escapes the Rs 2,00,000 cash guard, in both directions** (builder's O4).
- **Where:** `SqlFlowsStore.cs:43`.
- The guard's day total counts only receipts with `shift_id IS NOT NULL`, so:
  - a paper cash receipt is not checked when entered;
  - it is also left out of the day total when a *live* cash receipt for the same guest is taken later that day.
- **This is a legal point, not only a setting:** Income-tax Act s.269ST forbids receiving Rs 2 lakh or more in cash from one person in a day, in one transaction, or for one event (penalty of the same amount, s.271DA).
- HCC cannot stop what was taken on paper. But it can:
  - count paper cash in the day total (include `ivc.paper_receipt` rows);
  - flag a paper entry that crosses the limit (warn and record, do not refuse: the cash is already taken).
- **For the CA list:** C6 below.

**S5 · No test covers the N1 refusal path.**
- **The code is right:** the delete and `IssueInTransactionAsync` share the command's transaction, and any refusal rolls the delete back.
- **The test proves only the success case:** `N1_release_…` never makes the invoice fail (no hotel GSTIN, unsettled folio) and checks that the Needed row survives and the day close stays blocked.

**S6 · Twin difference in the "cash receipt on no shift" blocker.**
- **The two sides decide "cash" differently:**
  - prototype `domain/streams/paper-invoice.ts:188` tests `/cash/i.test(r.method)`;
  - the server, and the prototype's own shift check, use the drawer flag (`mnyIsDrawer` / `SettlesToTill`).
- **Effect:** a drawer method not named "cash", or a non-drawer method whose name contains "cash", gives a different blocker list on the two sides.
- **Fix:** use `mnyIsDrawer`.

## Notes

1. **Close reads outside its transaction.**
   - `BlockersAsync` reads on fresh connections, not in the command's transaction. The outage row's `UPDLOCK, HOLDLOCK` does serialise the close against receipt, shift and entry: each takes the same lock through `NotClosedAsync`.
   - Not serialised: confirm, reject, cancel, un-cancel and paper check-out (they take no outage lock).
   - So an un-cancel committed between the read and the close can leave a gap in a closed outage. Day close still blocks on Needed / Pending, so the money side is safe.
   - I found no deadlock cycle: every waiter on the outage row holds only update locks, which the fresh connections' shared reads pass.
2. **Overlapping outages are possible.** A new outage may start on or before the previous one's restoration date, so documents of the overlap appear in both logs. Suggest refusing a start date on or before the last restoration date.
3. **No separation of duties on close.**
   - The person who typed the FO-23 figures may also close the outage. The design wants "a second person compares".
   - An Owner who closes also countersigns in the same step (as built and stated). There is nobody above the Owner, so this is acceptable, but CC-01 will show one signature.
4. **The deadline is 24 hours only.** The design's "or before the next GST return date, whichever is earlier" is not built. The server view has no overdue flag, so the production screen must compute it from `restoredDate` / `restoredTime` and real time.
5. **Gaps and old numbers.**
   - With no first invoice number typed, the gap range starts at the lowest manual number ever used in that FY, across all outages and lanes 1-2. The same holds on both sides.
   - Harmless if the book runs on; a gap from lanes 1-2 data then blocks the first outage. Typing the CC-01 first number avoids it.
6. **One printed receipt can be entered twice in two ways:**
   - as a paper receipt and as a live receipt with reference `R-0021`: nothing cross-checks the two;
   - as `R-0021` and `R-00021`: both pass the 4-to-6-digit pattern and are different numbers.

   The number lock and the unique key do make the *same* number impossible twice (`UQ_ivc_paper_receipt_no` + `sp_getapplock paper-receipt:` on the server; a whole-property scan in the prototype).
7. **Small twin differences.**
   - Deposit permission: the server asks `DepositRecord` for kind deposit; the prototype asks `payments` for both kinds.
   - Receipt on a stay: the server asks "folio open", the prototype asks "In house / Confirmed".
   - FO-23 collections: the prototype subtracts refunds, the server does not (no paper refund exists yet, so the totals agree today).
8. **Lane 5 still owed:** N4 from audit-2 is untouched, as the builder states. Cancel and un-cancel still ignore the GST month lock.

## What was checked and holds

- **Money:**
  - A paper receipt is an ordinary `pay.receipt` (folio, ledgers, reports follow) with no till, no shift and no `pay.cash_movement`.
  - The prototype `drawer()` skips `paperNo` rows, correction rows included.
  - The cash book (`SqlCashBookSource`, drawer movements) and the live shift totals never see it.
  - The ledger sees it once. Nothing counts it twice.
  - The paper shift arithmetic is the same on both sides: book = opening + cash receipts (refund / return negative) − paid-outs − handover, and difference = counted − book. The difference rule is also a check constraint (`CK_ivc_paper_shift_diff`).
  - The limit is the same: Rs 200, `ManagerDiffLimitPaise` = `SHIFT_MANAGER_DIFF_LIMIT` = 20000.
  - All money is integer paise.
- **Receipts and shifts:**
  - **Receipt number:**
    - pattern `R-` + 4-6 digits, normalised;
    - unique per property (application lock + unique key + check constraint);
    - date not ahead, and an earlier date only for a reopened day;
    - method from the master, with a reference when the method asks for one;
    - stay rule.
  - **Shift:**
    - one shift per date and name (`UPDLOCK` read + unique key);
    - each receipt on one shift only (primary key `property_id, paper_no`, so two users at once get NOT_AVAILABLE);
    - cash receipts of that date only;
    - a reason of 10-200 characters for a difference, and the Owner above Rs 200.
- **Outage:**
  - one not closed at a time (filtered unique index + `UPDLOCK, HOLDLOCK`);
  - the serial under a lock;
  - state order Open → Restored → Closed (check constraints + `WHERE status` updates);
  - the FO-23 upsert serialised by the outage row lock;
  - the dates of a document inclusive at both ends of the window;
  - every close refusal enforced on the server, not only on screen;
  - the Owner-only close over differing totals, with a reason;
  - countersign only by `PERM-INV-003`, once.
- **N1 is closed:** release deletes the Needed row and issues the system invoice in one transaction, through `IssueCoreAsync`. The `PAPER_NEEDS_INVOICE` guard sees the delete in the same transaction. A refusal rolls everything back, the row stays Needed and the day close stays blocked. The prototype does the same.
- **N2 is closed:**
  - **Reads:** `GET /invoices/paper` and `/invoices/paper/outages` use `PERM-INV-001`, like `/invoices/corrections`. In `_role-reads.json`, the two new routes get exactly the 200 / 403 of `/invoices/corrections` in every role block. Housekeeping and maintenance get 403 (DEC-061).
  - **Matrix diff:** the matrix change is only these two routes (+22 lines).
  - **Client:** the sync loader fills `paperX.stays`, and `ppStayState` drives the `INVOICE_ISSUE` and `CREDIT_NOTE` prechecks and hides "Issue invoice".
- **Migrations:**
  - 5014 and 5015 are idempotent (`OBJECT_ID … IS NULL`).
  - In the lock with matching SHA-256 (recomputed: 7142014D…, AE5A97D7…) and in `Hcc.slnx`.
  - `git diff 33e72eb0..53d29754 -- "08 Production/database"` shows only the two new files and two appended lock lines; 5010-5013 are untouched.
  - No SCHEMA bump: the new prototype fields are optional, SCHEMA stays 16.
  - No new permission (RBAC seed untouched).
  - The new SQL and C# files are LF like their neighbours. The prototype handler is back to CRLF (`cee6521f`, no content change).
- **Small issues from audit-2 are fixed:**
  - the lock timeout has its own message (both stores);
  - the master message counts the `M`;
  - the "number too long" text says what to change;
  - there is a server bill-correction refusal test;
  - there is a forced-overlap race test.
- **Privacy:** only "Meera Joshi (fictional)" from the design. No mobile number or other personal data in the diff.

## Tests: do they bite?

- **They would fail on wrong behaviour:**
  - the golden day (zero cash movements; receipts with no till or shift; book 5,000.00; difference 0);
  - each close blocker, named;
  - the Manager refused and the Owner with a reason over differing totals;
  - `PAPER_NOT_OUTAGE` after close;
  - one outage at a time;
  - the shift limits;
  - the receipt rules;
  - N1 success;
  - the N3 overlap (an outside connection holds the application lock, both entries are seen waiting, exactly one wins);
  - the prototype N2 prechecks.
- **Not tested:**
  - **M1:** the multi-day outage;
  - **S1:** the paper check-out guard, and an entry refused after a reject;
  - **S2:** a payment-type correction on a paper receipt;
  - **S5:** the N1 refusal path;
  - **cash guard:** paper cash against the cash guard;
  - **accounting projector:** paper cash in the projector, trial balance, cash book or day report (the builder says so);
  - **timeouts:** the 30-second lock-timeout message (both locks);
  - **date edges:** a document dated before the outage start (server);
  - **overlapping outages**;
  - **production screens:** none exists yet.

## What I did not check

- No test, build or gate was run.
- No screen exists to render.
- I did not follow `IssueInTransactionAsync` into the split-folio path for a released stay. Release is refused on a split stay anyway, because a paper split is refused at check-out.
- I did not check the messaging trigger that a paper `ReceiptRecorded` (payment) fires. It may send the guest a live "payment received" message days after the fact (R4).
- I did not check the dated reports by `business_date` for paper receipts dated a reopened day.
- I did not read the prototype test bodies line by line beyond their assertions.

## Owner / CA questions

- **O3 (owner, CA).** The paper shift's handover:
  - Is it an Owner drawing (as the live till books it, DEC-073) or a bank deposit?
  - Is it posted on the paper date?
- **O4 (owner) → see C6.** Should paper cash count in the cash-per-day limit? Recommendation: yes, count and flag, never refuse.
- **O5 (owner).** Keep Rs 200 as the Manager limit on a paper shift difference? It matches the live till.
- **O6 (owner, new).** FO-10 paid-outs: which expense head, and should each be entered as an expense with no till (like the receipt)?
- **O1 follow-up (audit-2).** For a release more than 30 days after check-out: refuse, or Owner only? Still not built.
- **C5 (CA, audit-2).** Un-cancelling a paper number in a month whose GSTR-1 is filed (lane 5).
- **C6 (CA, new).** s.269ST:
  - Does cash written on paper and entered later count toward the Rs 2 lakh per person per day / event limit? (It does in law: the receipt date is the paper date.)
  - What should HCC record when an entry shows it was crossed?
- **C7 (CA, new).** A paper shift difference: book it like a live one (cash over / short) on the paper date?
- O1, O2 and C1-C4 from the first audit stand.
