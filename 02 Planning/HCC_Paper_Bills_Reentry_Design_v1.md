# HCC · Paper bills re-entry · design note v1

Version 1 · 20 December 2026 · branch `claude/mre` (cut from `claude/sf3` `31fe57a2`) · design only, no code · for review by the orchestrating session, then the owner and the CA.

**What this is.** When HCC is down, Hotel Parth Executive writes bills by hand in a pre-numbered book whose invoices run `HPE/2627/M0001` … `M0500`. The paper plan says those numbers "are kept as they are … never renumbered, because the guest and the GST return already carry it", and that HCC must accept them when the days are typed in afterwards. Today HCC cannot: its invoice number is always generated, and the only fallback is "put the paper number in the bill remarks, the CA reconciles" (plan section 5). This note says how to build the real thing.

Sources read: `Manual System\Hotel Parth - Manual Operations Plan.docx` v1.1 (sections 2, 3, 4, 5, 6.1, 9, Appendix A), the forms FO-07, FO-08, FO-09, FO-10, FO-11, FO-14, FO-20, FO-21, FO-23, FB-01, FB-02, AC-04, CC-01, CC-02, CC-03, HANDOFF Session 14b, the decision register (DEC-065, 072, 077, 131, 136, 197, 279, 292, 312), `HCC_Accounting_Rulebook_v1.md`, and the number-series and invoice code on both sides. Paths in section 4 were checked against this worktree.

---

## 0. The proposal in ten lines

1. The manual series is a **second invoice series** in the number-series master (document code `MAN`, pattern `HPE/2627/M` + 4 digits). HCC **never generates** a number in it; the desk **types** the number from the paper copy.
2. A typed number must match the pattern, belong to the financial year of the paper date, be unused, and fall inside a printed book range recorded in the stationery register. Duplicates are refused; gaps are not refused one by one but must be explained (entered, or marked cancelled/spoilt) before the outage can be closed.
3. The **paper date is the invoice date** (never today's date). Paper time is kept too.
4. A person with billing permission **enters**; a Manager or the Owner **confirms** (a Manager's or the Owner's own entry is confirmed in the same step, as in DEC-312). Nothing is final until confirmed.
5. Re-entry is **day by day, in order, on the business date** (the plan's order: reservations, arrivals, charges and receipts, departures, credit notes). Because HCC's business date moves only at day close (DEC-042), a normal outage leaves HCC's date on the first outage day, so nothing is back-dated. If HCC's date already moved on, the existing Owner **reopen of one day** (DEC-077) is the only door; a **locked GST month** refuses the entry until the Owner unlocks it (DEC-131).
6. **Reconciliation:** the paper total must equal HCC's folio total **to the paisa, hard stop**. Taxable value and CGST / SGST are compared per rate slab; a difference up to a small rounding band (default 5 paise per slab, which covers the plan's own "round-off line") is accepted and recorded; more needs the approver's reason.
7. The stored invoice carries the **figures as written on paper** (including the round-off line) plus HCC's own figures and the variance. GSTR-1 table 13 shows the manual series as its **own series**; the other GST tables read the paper figures for these invoices.
8. **Money taken on paper** is entered with its paper receipt number (`R-0021`), paper date and mode, and goes to the cash book and the books on the paper date through a **closed "paper shift"** built from the FO-10 sheet, so cash that already sits in the safe or the bank is **not counted again in today's drawer**.
9. The outage is a record (CC-01) with a re-entry log (CC-03) kept by HCC; it can be closed only when every document is entered or cancelled, gaps are explained and the day totals agree. The Owner countersigns.
10. v1 refuses **split-folio stays, paper credit notes, hall and counter bills** with a clear message and a pointer to the existing manual fallback; they come as later lanes (section 5.4). Complimentary and company bills are supported inside the single-folio rules.

**Build size:** 7 Sonnet lanes + 3 Opus audits, about 110 to 140 new tests, migrations 5010 to 5016, one new permission, no new npm packages. **Two build-blocking questions** (section 3.1), both for the owner and the CA.

---

## 1. What the paper system produces

### 1.1 The numbered documents (found in the plan and the forms)

| Form | Name | Number on it | Printed as | What staff write | Copies |
|---|---|---|---|---|---|
| FO-08 | Tax Invoice (manual bill book) | `HPE/2627/M` + 4 digits, `M0001`…`M0500` | press-printed, 3-part carbonless, 50 sets per book, 10 books | invoice date and time, folio no., GRC no., room, check-in / check-out, nights, pax; recipient name, company, GSTIN, address, place of supply (Maharashtra 27), reverse charge Y/N; up to 8 lines: description, SAC, qty, rate incl. GST, gross, taxable, CGST % and amount, SGST % and amount, line total; carried-forward total; copy tick (original / duplicate / triplicate) | white to the guest, pink with the folio, yellow to accounts |
| FO-09 | Money Receipt | `R-0001` onwards | press-printed, 2-part, 50 per book | receipt no., date, payer, room, booking, folio, amount (figures and words), "towards" (advance / room bill no. / deposit / other), stay dates, mode (cash / UPI / card / bank transfer-NEFT / cheque), transaction ref or UTR or cheque no. and bank, balance payable | guest, hotel |
| FO-20 | Credit Note / Refund Voucher | `HPE/2627/CN` + 3 digits (`CN001`) | press-printed, 2-part, 25 per book | type, date, guest/company, GSTIN, room/booking, against invoice or receipt no. and date, original amount, taxable value reversed, CGST, SGST, total credit, reason, refund mode and ref | guest, accounts |
| FO-01 | Guest Registration Card | `G-0001` onwards | press-printed pad of 100 | the stay: names, ID, rate (GST-inclusive), plan EP or CP, dates | one |
| FO-11 | Miscellaneous Charge Voucher | `MC-` series | press-printed | charge type (extra guest, late check-out, laundry, food, telephone, damage), qty, rate, amount incl. GST, guest signature | 2 |
| FB-01 | Kitchen Order Ticket | `K-` series | press-printed | CP breakfast (no charge) / paid / staff / complimentary, items, amounts | 3 per sheet |
| FO-12 | Paid-Out voucher | `PO-` series | press-printed | cash paid out | 2 |
| FO-14 | Discount / complimentary / rate-variance authorisation | an "Auth. No." (not pre-printed) | printed in house | type, stay, rack and approved rate, reason, manager and owner signatures | 2 per sheet |

### 1.2 How the `HPE/2627/M` numbers run

- **One book series, not one per department.** A single running series `M0001` to `M0500` is bought as 10 books of 50 sets. Rooms, food, laundry, halls and other charges all go on the same invoice as separate lines; there is no separate restaurant or hall invoice book. Walk-in restaurant sales have no paper bill form at all (open point 7 of plan section 9).
- **Prefix and digits.** `HPE` + `/` + `2627` + `/` + `M` + four digits = 14 characters, inside the 16-character GST limit. The financial-year part is printed by the press, so a book is good only for FY 2026-27; on 1 April 2027 the books must be reprinted as `HPE/2728/M…` (and the CA must declare the new series).
- **Issued per check-out.** One FO-08 per departing stay (plan 4.5). The plan never describes a split stay on paper; two FO-08 for one FO-07 folio is possible but undocumented.
- **Controls on paper:** CC-02 records every book (serial range, who holds it, first and last number used, cancelled / spoilt numbers); CC-01 records the first unused invoice, receipt and GRC numbers when manual mode is declared; FO-23 records first number, last number, count and cancelled numbers per day; AC-04 is the GST outward register (one line per invoice or credit note, with an "Entered in HCC (date)" column); a spoilt form is cancelled and kept.
- **Rounding on paper (Appendix A).** Taxable value = gross ÷ 1.05 (rooms, breakfast, food) or ÷ 1.18 (halls, laundry, other), rounded to the paisa; the tax is split equally into CGST and SGST; totals for several nights multiply the single-night figures; **"rounding differences of a paisa are adjusted in the round-off line of the invoice"**. Example from the plan's own table: Luxury Suite CP, guest pays 3,500.00, taxable 3,333.33, CGST 83.33, SGST 83.33 (adds to 3,499.99; the missing paisa is the round-off).
- **SACs on paper** differ from HCC's: paper laundry 999715, food 996331, hall 997212, other 998599; HCC laundry 999712, restaurant 996331, banquet 996334, other 999799 (`domain/gstr1.ts` `GSTR1_SAC`). Room accommodation 996311 agrees.
- **Collision to fix on the stationery:** plan 4.2 gives paper bookings "the serial number of that line … prefix M". A paper booking `M12` and a paper invoice `M0012` look alike. HCC's field label must say which it is; recommend the owner changes the booking prefix to `B` at the next stationery revision.

### 1.3 What the plan says must happen when the system is back (section 5)

Write the restoration time (CC-01); look at HCC's last state and note anything it half-saved so it is not entered twice; enter documents **in the order they happened** (reservations, arrivals, charges and receipts, departures, credit notes), **using the manual invoice number as the invoice number and the manual receipt number as the receipt reference**; tick each on CC-03 with the HCC reference; a second person compares manual FO-23 with HCC's day report for the same date; Form C and police acknowledgements are recorded; the manager closes the outage when every CC-03 line is ticked and totals agree, the owner countersigns; **deadline: 24 hours after restoration or before the next GST return date, whichever is earlier**; an outage of more than 3 days is re-entered day by day from a laptop during the outage.

### 1.4 What HCC must end up holding, per paper document

| Paper | HCC must hold | Exists today? |
|---|---|---|
| FO-01 GRC + FO-02 register | the stay (booking, guest, ID, rate, plan, arrival), check-in on its true date | yes (CHECKIN); GRC number kept as a reference field |
| FO-07 folio | nightly room lines (rate incl. GST read back to net), each voucher as a charge on its date | yes (night post at day close; CHARGE); voucher numbers go in the reference |
| FO-11 / FB-01 | a charge line per voucher, GST slab by kind (food 5 %, laundry 18 %) | yes |
| FO-14 | the approval behind a discount or complimentary; the paper Auth. No. in the reason | yes (DISCOUNT / STAY_COMPLIMENTARY); paper ref is new |
| FO-09 advance / balance | a receipt with the paper number, date, mode, reference; advances held on the stay | yes (PAYMENT, deposit); **typed paper number and paper date are new** |
| FO-10 shift report | a closed shift per paper shift with receipts by mode, paid-outs, handover, counted cash, short / excess | partly (SHIFT_SUBMIT / SHIFT_CLOSE exist for the live till; **a paper shift is new**) |
| FO-08 invoice | an invoice record: number as typed, paper date and time, recipient (B2C, or B2B with GSTIN), lines by slab with SAC, taxable, CGST, SGST, round-off, total; the copy tick; link to the stay | **new** (number is always generated today) |
| FO-20 credit note | a credit note in the paper CN series against a paper or system invoice | **new**, later lane |
| FO-21 credit register | the company-credit approval and the receivable | yes (company credit) |
| FO-23 day summary | HCC's own day close and day report for the same date | yes (DAY_CLOSE) |
| CC-01 / CC-02 / CC-03 | the outage record, the book ranges, the re-entry log with HCC references | **new** |
| Hall bill | the hall booking's invoice | hall billing exists; **paper path later** (no hall form exists, plan 9 item 7) |
| Restaurant bill | nothing: the paper system has no restaurant invoice (KOT charges post to the folio) | out of scope, question 3.3-Q7 |

---

## 2. Proposed behaviour

### 2.1 The manual series in the number-series master

- The number-series master (Master configuration > Front-desk policies > Numbering series; prototype `domain/streams/frontdesk-master.ts` `FDM_DOCS`, server `FrontDeskMasterIds.NumberSeries` / `bill.number_series`) gets one new document `MAN` ("Manual bill book, tax invoice"). Row fields beyond the existing ones: `marker` (`M`), `padding` (4), `rangeFrom` and `rangeTo` of the printed books per financial year, `reset` fixed to FY. The pattern for FY 2026-27 is `HPE/2627/M` + 4 digits: prefix `HPE` is the same prefix as the INV row (DEC-197).
- **Never generated.** `fdmAllocate` and the server `NextNumberAsync` refuse document `MAN` (`MAN_NOT_GENERATED`). The existing "last issued" counter for `MAN` is only a high-water mark of the highest number typed, used for the gap report.
- The master row is **Owner-only** (money list) and follows the existing rule that a series that has issued numbers cannot change; a new row from 1 April starts a new FY (the books are reprinted).
- The books themselves (CC-02) are entered as **book ranges** (`M0001`-`M0050`, issued to, date): this is what makes "outside every printed book" a real check and gives the gap report its universe. Without a recorded range the check is a warning, not a refusal (default; section 3.2-D4).

### 2.2 Accepting a typed number

A paper invoice number is accepted only when all hold:

1. It matches the pattern exactly (`^HPE/2627/M\d{4}$` built from the series row; case and spaces normalised; the FY code in the number must equal the FY of the paper date).
2. It is not already used by any invoice of any series for the property (unique on `invoice_no`, which exists on the server: `UQ_ivc_invoice_no`; the prototype checks the same).
3. It is not listed as cancelled/spoilt (a cancelled number cannot carry an invoice).
4. It lies inside a recorded book range (or the warning above).
5. Its paper date is not after the business date (no future paper bills) and not before the outage's start.

**Duplicate** = hard refusal `PAPER_NO_DUPLICATE`, naming the invoice that holds it. **Gaps:** numbers may arrive in any order; the "Paper numbers" panel lists the numbers between the outage's first and last number that are neither entered nor cancelled; the outage cannot be closed while any remain (2.9). A spoilt or cancelled form is entered by typing its number and a reason (`PAPER_NO_CANCEL`); it appears in GSTR-1 table 13 as cancelled, as FO-23 already lists "Cancelled Nos.".

### 2.3 The invoice date and time

`invoice_date` = the paper date (FO-08 "Invoice date"), `invoice_time` = the paper time, both typed. The prototype today dates an invoice by the stay's departure (`reports/tax/shared.ts`), so a new optional field on the booking stores the paper date; the report code reads it first. The date must be inside the stay's departure day (a bill is issued at check-out, plan 4.5): a paper date different from the departure date needs a reason (default: refuse; 3.2-D6).

### 2.4 Who enters, who approves

- **Enter:** anyone holding `PERM-INV-002` (invoices.issue: Owner, Manager, Reception, Cashier). The Accountant enters read-only copies for the CA through the report, not the command.
- **Confirm:** a Manager or the Owner, never the enterer (a Manager's or Owner's own entry is confirmed in the same step, DEC-312). New permission **`PERM-INV-007` invoices.paper.confirm** (Owner A, Manager A, all others none; `PERM-INV-006` is reserved for e-invoice, so it is not used). Needs a `VALUES`-tuple seed in an `*_rbac_seed.sql` file and a refreshed `tests/_role-reads.json`.
- A **variance** beyond the band (2.6) is confirmed by the Owner only, with a reason (10 to 200 characters).
- Until confirmed the entry is held as `Pending`: it has a number reserved (nobody can type it twice) but does not appear in the invoice register or GSTR-1 (the invoice document does not exist yet). A pending entry older than 24 hours is shown red on the outage panel (it does not expire; the paper is the original).
- **What Pending means for the stay (review point 1, orchestrator, 20 Dec 2026):** the check-out, the folio and the books proceed exactly as for any check-out (the stay is Departed, the room is dirty, receipts and ledgers are posted from the folio); **only the invoice document waits** for the confirmation. **`DAY_CLOSE` refuses while a paper invoice dated on or before the business date is Pending** (and while a stay that checked out on paper has no number typed yet), in the same family as "pending credit notes block the close"; it is not overridable, so no day closes with a checked-out stay that has no confirmed invoice. **A rejected entry** frees the number and puts the stay back to "needs a paper invoice": it can then take a corrected paper entry and **never silently gets a system number**.

### 2.5 The business date, the closed day, the locked month, the filed period

Four situations, in the order they will be met.

| Situation | What happens | Reuses |
|---|---|---|
| **A. HCC's business date is still on the first outage day** (the normal case: nobody could close a day while HCC was down) | Re-entry runs day by day: enter day D, close day D, next day opens. Every paper date equals the business date of the day being entered. **Nothing is back-dated.** The night post and rates run as usual. A paper date later than the business date is refused (`PAPER_DATE_AHEAD`): close the earlier day first. | `DAY_CLOSE`, `NEXT_DAY`, the plan's "enter in order" rule |
| **B. HCC's date already moved past the paper date** (days were closed empty, or the Owner advanced it) | The day is closed. The Owner **reopens that one day** with a reason (DEC-077, `DAY_REOPEN`, `PERM-CLS-004`), the desk enters that day's papers, the day is closed again. Only one reopened day at a time (existing rule). The **cash-book lock** (DEC-065) is separate: if that day's cash book is locked the Owner unlocks it first, as for any correction. No new bypass is added. | `DAY_REOPEN`, `IsReopenedAsync`, `EnsureCashBookOpenAsync` (server `BillingService.PostingDateAsync` is the pattern) |
| **C. The paper date's month is locked** (GST set-off posted, month lock, DEC-131) | Refused: `PAPER_MONTH_LOCKED` ("Month 2026-11 is locked; the Owner unlocks it first"). After the Owner unlocks, enters and relocks, the month's set-off is marked stale and must be re-run (existing behaviour of unlock). | `accMonthLocked` (prototype `accounting-gst.ts`), server `GstMonthService` |
| **D. The GSTR-1 for that period is already filed** (HCC has no "filed" marker; a locked month is the only sign) | If the CA already filed the manual series from AC-04 (the paper register is what the plan says the CA files from), HCC's entry changes **no filed figure**: the entry is bookkeeping. Default: the Owner unlocks, enters with the **paper date kept as invoice date**, relocks, and the GST reconciliation report lists "entered after filing" invoices so the CA sees them. HCC never posts a later-dated invoice to hide the difference. | new flag `entered_after_lock` on the paper record |

Also: the plan's 24-hour deadline is shown as a clock on the outage panel and flagged red; **it never blocks** the entry (a late entry is better than none).

### 2.6 Reconciling the paper total with HCC, to the paisa

For each paper invoice the desk types the lines exactly as written (up to 8): description, SAC, quantity, gross, taxable, CGST and SGST (amounts and percent), line total, and the round-off line if there is one. HCC then compares, with HCC's own figures built from the stay's folio by the normal code (`gstLineTax` / `gstSplit` in the prototype, `InvoiceRules.BuildLines` on the server: per line, half away from zero, odd paisa to CGST):

1. **Gross invoice total, paper vs HCC folio total: must be equal to the paisa. Hard stop** (`PAPER_TOTAL_MISMATCH`, showing both and the difference). Everything else follows from this: the guest paid the paper total, HCC's folio is what the guest owes.
2. **Per rate slab**, taxable, CGST and SGST are compared. A difference within the band (default 5 paise per slab per component, Owner setting `paper.reconcile.bandPaise`, CA's call) is **accepted and recorded** (it is the plan's "round-off line", or the odd paisa landing on CGST in HCC but split another way on paper). Beyond the band: refused unless the Owner confirms with a reason (`PAPER_SLAB_VARIANCE`); the variance amount is stored.
3. If the paper lines do not reproduce HCC's folio, the fix is **to correct the folio through the normal commands** (post the missing voucher, change a rate with its approval), never to edit the invoice. If the paper is wrong and the guest already paid it (a wrong rate on paper), the folio is brought to the paper total by an approved rate change on the stay (DEC-266 forbids a Rs 0 rate; others follow the existing approval), and the difference is noted on the invoice record.
4. The stored invoice carries **both** sets: the paper figures as issued (taxable, CGST, SGST, round-off, total, SAC as typed) and HCC's figures, plus the signed variance per component.

**Which figures count where (recommended default, CA's call, section 3.1-B2):** the **folio, cash book and ledgers follow HCC's figures** (they are built from posted lines); **the invoice itself, the invoice register, the printed copy and GSTR-1 follow the paper figures**, because that is what the guest holds and what the CA files from. The 2-paisa class of difference is shown on a small report `rpt.tax.paper-rounding` ("Paper bills: rounding between the paper copy and the books") so the CA can pass an entry if wanted.

### 2.7 Money taken on paper: cash book and shift

Every FO-09 is entered as a receipt on the stay with: **paper receipt number** (`R-0021`, typed, unique across HCC receipts, case-normalised; kept in a new `paper_no` field and shown in the reference), **paper date**, mode (cash, UPI, card, bank transfer, cheque), the transaction reference or UTR, the amount, and "towards" (advance, balance, deposit). The paper date follows the same rules as 2.5. Advances are held exactly as HCC holds them today (`kind: 'deposit'`).

**The drawer problem.** Cash taken on paper on 15 November is already counted on paper (FO-10), handed to the owner or the safe (AC-02) or banked. If it were posted to today's live till, HCC would expect that cash in the drawer and show a false shortage. So:

- The desk enters one **paper shift** per FO-10 sheet: date, shift (morning / evening / night), from and to time, cashier name (user if known, else typed), opening cash, paid-outs (FO-12 vouchers, amounts), cash handed to owner / deposited (AC-02 ref), counted cash, short / excess. The receipts entered with the matching paper date and shift tick are attached to it.
- HCC builds a **closed paper shift** (no live till involved): expected = opening + cash receipts - paid-outs - handover; counted and difference recorded as a normal shift difference (an existing difference rule applies: above the limit the Owner decides). The handover is a cash leaving the drawer entry (DEC-073) dated the paper date.
- The cash book and ledgers show the receipts and the handover **on the paper date** (case A: that is the business date being entered; case B: the reopened day). The live till is untouched. The day report of the re-entered date can then be compared with FO-23 line by line.
- UPI, card and bank receipts need no shift; they go to the bank / settlement ledgers on the paper date as now.

### 2.8 Where it shows

| Place | Behaviour |
|---|---|
| **Folio** (desktop, phone) | The invoice line shows `Tax invoice HPE/2627/M0012 · paper bill dated 15 Nov 2026 14:05 · entered 16 Nov by A, confirmed by B`. A paper receipt shows `R-0021 (paper)`. No system number is shown for that folio. |
| **Invoice print** | Re-print uses the stored paper figures and the typed number. It is marked **"COPY of manual invoice M0012 issued on paper on 15 Nov 2026 — original held by the guest"**, never "Original". The mark is part of the document and cannot be switched off; a re-print also counts in the existing re-print audit. (Recommended default; 3.2-D8.) |
| **Invoice register** (`rpt.tax.invoice-register`, `domain/reports/tax/invoice-register.ts`; server `Hcc.Reporting/Reports/Tax/InvoiceRegisterReport.cs`) | New series group **MAN** after INV, RST, BOS, CRN in `SERIES_ORDER`; a "Paper" column (paper date, paper time, entered by). The register's own comment "Round-off is always 0" is amended: a paper invoice shows its round-off. |
| **GSTR-1 summary** (`domain/gstr1.ts`; server `Gstr1Summary.cs`) | Table 13 gets its own row "Tax invoices · manual bill book (HPE/2627/M)", with first, last, count and **cancelled count** (from the cancelled numbers). B2B / B2CS / SAC rows read the **paper figures** of confirmed paper invoices (3.1-B2). SAC as typed on paper is mapped to HCC's category by the line's description kind and shown with a note where the paper SAC differs from HCC's (3.2-D9). |
| **Tally export** | The sales voucher keeps its own Tally voucher number; the narration carries the invoice number. For a paper invoice the narration reads `Tax invoice HPE/2627/M0012 (manual bill book)`. **To be verified in lane T** (the narration builder was not read to the end). |
| **GST reconciliation / ACC-3 GST summary** | Lists confirmed paper invoices entered after lock, and the rounding report of 2.6. |
| **Day report and Owner digest** | The outage panel's information line "Paper bills re-entered: n · total Rs X" (same style as the complimentary-nights line); not an exception row. |

### 2.9 The outage record (CC-01 and CC-03)

An **outage** (Owner or Manager opens it) holds: CC-01 serial, declared at, manual-mode start date and time, what failed, first unused invoice / receipt / GRC numbers (as CC-01 records), restoration time and cause, status Open / Re-entered / Closed, and the day range it covers. Each paper document entered is linked to it and listed on a **re-entry log that prints as CC-03** (type, paper number, date, room / guest, amount, entered date and time, HCC reference, entered by, checked by, difference remark, plus the totals block: manual invoice total, HCC total after entry, difference explained).

**Closing the outage** (Manager closes, Owner countersigns, both with their names) is refused while: any paper invoice is `Pending`; a number between first and last used is neither entered nor cancelled (gap list shown); a paper receipt has no matching shift or a paper shift has no handover line; the manual FO-23 total typed in for each day differs from HCC's day report for that date by more than zero (the desk types FO-23's collections, invoice count and invoice total; HCC compares). The Owner can close with an unexplained difference only by writing the reason (recorded, shown on the report).

### 2.10 Complimentary, company, split, hall

- **Complimentary stay on paper** (FO-14 type "Complimentary stay", owner-signed): entered through the existing explicit record (`STAY_COMPLIMENTARY`, DEC-266 / DEC-320…323) with the paper Auth. No. in the reason; a **Rs 0 rate is still refused**. If the desk wrote a Rs 0 FO-08 for it, the number is accepted as a Rs 0 paper invoice (HCC already gives a Rs 0 folio an invoice, SFQ-8; the GST rows follow the SF3 complimentary rules). If no FO-08 was written, HCC issues its own number **in the INV series on the day it is re-entered** (business date), flagged "issued at re-entry"; the CA is asked whether a Rs 0 complimentary stay needs an invoice at all (3.3-Q5).
- **Company bill on paper** (recipient GSTIN filled on FO-08): accepted as B2B; the GSTIN is checked with the same validator as today (`Gstin.Validate`; a wrong GSTIN is `PAPER_GSTIN`, with the existing "mark as B2C" option **not** offered because the paper copy already says B2B). If the bill was left on credit (FO-21), the company-credit approval is entered as **already approved on paper by a named Manager** (FO-14 number as reference) and the **company limit still applies with no override** (DEC-076, D7 limit guard). A paper credit that exceeds the limit is refused with a pointer: the Owner raises the limit or the company pays; the paper invoice cannot be left unentered, so this is the one case where the Owner must act before entry.
- **Split-folio stay on paper (v1: refused):** `PAPER_SPLIT_V1` "This stay has more than one folio; enter it with the paper number in the bill remarks as before and ask the CA to reconcile." The reason: HCC's invoice order rule for split stays (company first, then Udhaar, then guest, DEC-279 / SF2A) assumes HCC allocates the numbers; on paper two FO-08 numbers come in whatever order the cashier wrote them, and a typed-number split needs per-folio matching (which folio does `M0013` belong to). Planned as lane `papsplit` after v1 (5.4): each folio gets exactly one paper number, chosen on the folio, any order, the one-INV-series order rule not applied to paper numbers.
- **Hall on paper:** FO-08 line SAC 997212 at 18 %. v1 supports hall lines **only as a line on a single stay folio** (as the plan's invoice example does); a hall booking's own invoice (hall billing source `hall`) is the later lane `paphall`. No paper hall form exists (plan 9 item 7) and the owner has not asked for one.
- **Restaurant on paper:** the plan has KOT charges post to the stay's folio (FB-01); a walk-in restaurant paper bill has no form. Out of scope (3.3-Q7).

---

## 3. Choices, defaults, who decides

### 3.1 Build-blocking (answer before lane 1 starts)

| # | Question | Options | Recommended | Whose call |
|---|---|---|---|---|
| **B1** — **ANSWERED (owner, 20 Dec 2026, DEC-326): (a) separate series; the CA still confirms the declaration** | Is the paper series a **separate series** `HPE/2627/M…`, declared in GSTR-1 table 13 next to the system series? (plan section 9, item 2; the plan also lists "continue the system series", not recommended because the number cannot be known during an outage.) | (a) separate M series; (b) continue the HCC INV series from the last system number | **(a)** | **Owner decides, CA confirms** the declaration. If (b), the design collapses to "reserve a block of INV numbers for paper", a different note. |
| **B2** — **ANSWERED (owner, 20 Dec 2026, DEC-327): (a) paper figures as issued; the CA still confirms** | **Which figures does GSTR-1 carry for a manual invoice**: the paper figures as issued (taxable, CGST, SGST and a round-off line, so the parts may sum 1 or 2 paise short of the total), or HCC's recomputed figures? | (a) paper as issued (b) HCC's figures; paper kept only as a note | **(a)**: the guest holds the paper copy; (b) would put in the return a number different from the document the recipient claims input credit on | **CA** |

Everything else below ships on its default and can be changed by a setting or a later lane.

### 3.2 Ships on a default

| # | Point | Options | Recommended default | Whose call |
|---|---|---|---|---|
| D1 | Rounding band per slab between paper and HCC | 0 / 5 paise / 10 paise / 1 rupee | 5 paise, setting `paper.reconcile.bandPaise` | CA |
| D2 | Who confirms | Manager or Owner / Owner only | Manager or Owner; variance beyond band Owner only | Owner |
| D3 | A paper invoice number outside every recorded book range | warn / refuse | **warn** until the first books are recorded, then **refuse** once any range exists for the FY | Owner |
| D4 | A paper date earlier than the outage start, or different from the stay's departure day | refuse / allow with reason | refuse (reopen path for the exceptional case) | Owner |
| D5 | Late entry after the 24-hour / return-date deadline | block / warn | warn and show red; never block | Owner |
| D6 | Entry into a **locked** GST month | refuse / Owner unlock and enter | refuse, Owner unlocks first (DEC-131), flag `entered_after_lock`; no "later date" workaround | CA and Owner |
| D7 | Receipts: free-text reference vs own number series | keep `RCP` reserved (DEC-MA-11d) and store the paper number as text / switch `RCP` on | store `paper_no` text with a uniqueness check, leave `RCP` reserved | Owner |
| D8 | Re-print of a paper invoice | normal print / "COPY of manual invoice" mark | copy mark, not removable | CA |
| D9 | SAC differences (paper laundry 999715, food 996331, hall 997212, other 998599 vs HCC 999712, 996331, 996334, 999799) | keep SAC as typed per line / map to HCC's code | keep as typed on the paper invoice record; GSTR-1 SAC table uses the paper SAC for paper invoices; flag the differences to the CA to align the stationery | CA |
| D10 | Paper cash vs live drawer | post to the live till / closed paper shift | closed paper shift (2.7) | Owner |
| D11 | Complimentary stay with no FO-08 | system INV on re-entry date / no invoice / Rs 0 paper-style internal note | system INV on re-entry date, flagged | CA |
| D12 | Company credit written on paper over the company limit | override on paper authority / refuse | refuse, Owner raises the limit first | Owner |
| D13 | Paper booking prefix `M` vs invoice `M` | keep / change stationery to `B` | change at next stationery revision; HCC labels the fields separately meanwhile | Owner |
| D14 | Settings and masters | new Owner setting group `paper` (band, confirm limit, deadline hours 24) | yes, Owner-only | Owner |

### 3.3 Questions to put to the owner / CA, not blocking

- **Q1 (CA)** Does the CA want the manual series also declared per FY book (so `HPE/2728/M…` from 1 April 2027), and is `M` the final marker? (printed books are due before April.)
- **Q2 (Owner)** Which stationery revision fixes the FO-08 round-off line, the 8-line limit with a second page, and a "paper book no." printed on the FO-08, to make re-entry shorter.
- **Q3 (Owner)** Should HCC refuse to go live again (no new check-ins) until a closed outage is countersigned? Default: no.
- **Q4 (CA)** A paper credit note (CN series) is planned in lane `papcn`; same rounding rules?
- **Q5 (CA)** Is an invoice required for a Rs 0 complimentary stay on paper?
- **Q6 (Owner)** Paper bookings (FO-03) confirmed on paper while HCC was down: enter as reservations on their paper dates, with the paper booking number as the reference; any no-show handling follows the normal no-show rules. Confirm.
- **Q7 (Owner)** Walk-in restaurant bills: does the hotel ever sell outside the room folio on paper, and if so which book and which GST series (RST on paper is not defined)?

---

## 4. What exists, what must be added

### 4.1 What this builds on (verified in this worktree)

**Prototype (`03 Prototype/src`)**
- `domain/streams/frontdesk-master.ts`: `FDM_DOCS`, `fdmAllocate`, `fdmFormat`, `fdmSeriesFor`, `fdmIssued`, `seriesProblem`; seed in `fixtures/ext/masters-seed.ts` (`SEED_NUMBER_SERIES`).
- `services/mock/handlers/folio.ts`: `CHECKOUT` allocates `fdmAllocate(s,'INV')` for a single-folio stay (line ~572) and per folio on a split stay (~536); `bill-correction.ts` (revisions), `counter.ts` (counter bill), `hall.ts`, `pos.ts` (RST) call it too. `Booking.invoiceNo`, `Booking.invoiceRevisions`, `SFFolio.invoiceNo` in `domain/types.ts`.
- `domain/gstr1.ts` (`gstr1Documents`, `GSTR1_SAC`, `GSTR1_SERIES_LABEL`), `domain/reports/tax/invoice-register.ts` and `tax/shared.ts` (`taxEntries`, `SERIES_ORDER`), `domain/reports/documents/folio.ts` (the printed invoice / folio), `domain/gst.ts` (`gstLineTax`, `gstSplit`).
- Closing and locks: `services/mock/handlers/closing.ts` (`DAY_CLOSE`, `DAY_REOPEN`, `SHIFT_SUBMIT`, `SHIFT_CLOSE`, `SHIFT_DIFFERENCE_DECIDE`), `domain/streams/accounting-gst.ts` (`accMonthLocked`, `accMonthLockedMessage`), cash-book day lock (DEC-065).
- Approvals pattern for "request, then a different person confirms": the SF3 `paycorrect` and `compstay` lanes (`PAYMENT_TYPE_CORRECT`, `STAY_COMPLIMENTARY`) are the templates.
- Sync: `clients/sync/registry.ts` maps prototype commands to the server calls in server mode.

**Server (`08 Production`)**
- `Hcc.Application/Invoices/InvoiceService.cs` (`IssueCoreAsync`: number from `store.NextNumberAsync`, date = `supplier.BusinessDate`), `InvoicePorts.cs` (`InvoicePermissions`), `Hcc.Domain/Invoices/GstIdentity.cs` (`InvoiceDocType`, `InvoiceNumbering`), `Gstr1Summary.cs`, `Hcc.Infrastructure.SqlServer/Invoices/SqlInvoiceStore.cs` (`NextNumberAsync` under an app lock, `InsertInvoiceAsync`).
- Tables `ivc.series` (doc types INV, BOS, CRN, RST; CHECK in migration 3200), `ivc.invoice` (unique `invoice_no`, unique per FY and type and seq, `CK_ivc_invoice_total`, source kinds folio / group / pos / counter / hall, revisions), `ivc.invoice_line`; migrations 2400, 3200, 4680 to 4688, 4740. Number-series master on the server: `bill.number_series` through `FrontDeskMastersCommands` / `SqlFrontDeskMastersStore`, read by `INumberSeriesSource.InForceAsync`.
- Closing guards: `IBusinessDayGuard` (`EnsureBusinessDayOpenAsync`, `EnsureOpenAsync`, `EnsureCashBookOpenAsync`, `IsReopenedAsync`) in `Hcc.Application/Closing/ClosingPorts.cs`; `BillingService.PostingDateAsync` (DEC-077 pattern); month lock in `Hcc.Application/Accounting/GstMonthService.cs`.
- Register report `Hcc.Reporting/Reports/Tax/InvoiceRegisterReport.cs`; Tally export `Hcc.Application/Accounting/TallyQueries.cs` and `Hcc.Api/Endpoints/AccountingTallyEndpoints.cs`.
- Migration lock: `database/migrations.lock.json` (`node tools/migrations-lock.mjs --add`), `Hcc.slnx`; permission seeds `*_rbac_seed.sql`; `tests/_role-reads.json`.

### 4.2 What must be added

**State and tables (migrations 5010 to 5016, `--accept-out-of-order` as the SF3 numbers were; all go in `Hcc.slnx` and the lock)**

| Migration | Content |
|---|---|
| 5010 | `ivc.series` and `ivc.invoice` CHECK lists gain `MAN`; `ivc.invoice.round_off_paise BIGINT NOT NULL DEFAULT 0`; `CK_ivc_invoice_total` becomes `total = taxable + cgst + sgst + igst + round_off`; invoice number length stays 16; `source_kind` unchanged (a paper invoice is a folio invoice) |
| 5011 | `ivc.paper_invoice` (one row per paper invoice): `invoice_id`, `outage_id`, `paper_date`, `paper_time`, `copy_tick`, paper figures per line as typed (`ivc.paper_invoice_line`: description, SAC as typed, qty, gross, taxable, tax %, CGST, SGST, total), HCC figures, per-component variance, `variance_reason`, `entered_by`, `entered_utc`, `confirmed_by`, `confirmed_utc`, `entered_after_lock` |
| 5012 | `ivc.paper_book` (CC-02: FY, from, to, issued to, issued date) and `ivc.paper_cancelled` (number, reason, entered by, date) |
| 5013 | `bill.paper_outage` (CC-01 / CC-03 header: serial, start, restore, first numbers, status, closed by, countersigned by, close reason) and `bill.paper_entry` (the re-entry log lines: type, paper no., date, amount, HCC reference, entered / checked by) |
| 5014 | `bill.receipt.paper_no VARCHAR(20) NULL` with a filtered unique index; `paper_date` on the receipt; `bill.paper_shift` (FO-10 header, closed) with its lines |
| 5015 | `PERM-INV-007` seed rows (VALUES-tuple, Owner A, Manager A) and the `paper.*` settings keys (`paper.reconcile.bandPaise` 5, `paper.deadlineHours` 24, `paper.bookRangeRequired` on) |
| 5016 | reserve: GSTR-1 view and register view columns, if the lane needs a SQL view (like 4973 / 4985) |

Prototype state: optional slice `paperX` (outages, books, cancelled numbers, shifts) and optional fields `Booking.paperInvoice` (number, date, time, tick, paper lines, round-off, variance, entered / confirmed) and `Receipt.paperNo` / `Receipt.paperDate`; `SCHEMA` bump (16 today; the next free number at build time). Series master: document `MAN` in `FDM_DOCS` with `FDM_RESERVED_DOCS` unchanged.

**Commands** (prototype handler / server command, same names as the SF3 lanes use):

| Command | What |
|---|---|
| `PAPER_OUTAGE_OPEN` / `PAPER_OUTAGE_RESTORE` / `PAPER_OUTAGE_CLOSE` | CC-01 record, restoration, close with Owner countersign |
| `PAPER_BOOK_RECORD` | CC-02 book range |
| `PAPER_INVOICE_ENTER` | the stay id, number, date, time, recipient, paper lines, round-off, tick → `Pending` |
| `PAPER_INVOICE_CONFIRM` / `PAPER_INVOICE_REJECT` | by Manager / Owner through the generic `APPROVAL` path (kind `paper-invoice`), variance beyond band Owner only |
| `PAPER_NO_CANCEL` | a cancelled / spoilt number with reason |
| `PAPER_RECEIPT_ENTER` | a payment or deposit with paper no., date, mode, reference |
| `PAPER_SHIFT_ENTER` | an FO-10 sheet as a closed shift |
| `CHECKOUT` | gains an optional `paperInvoice` so the check-out issues no system number; refuses a system number when `paperInvoice` names a paper number |

**Error codes** (typed `HccError` / server `HccException` codes, wording plain): `PAPER_NO_FORMAT`, `PAPER_NO_DUPLICATE`, `PAPER_NO_CANCELLED`, `PAPER_NO_RANGE`, `PAPER_NO_FY`, `MAN_NOT_GENERATED`, `PAPER_DATE_AHEAD`, `PAPER_DATE_STAY`, `PAPER_MONTH_LOCKED`, `PAPER_TOTAL_MISMATCH`, `PAPER_SLAB_VARIANCE`, `PAPER_GSTIN`, `PAPER_SPLIT_V1`, `PAPER_NOT_OUTAGE`, `PAPER_PENDING`, `PAPER_APPROVER`, `PAPER_REASON`, `PAPER_RECEIPT_DUP`, `PAPER_SHIFT_DIFF`, `PAPER_OUTAGE_OPEN_ITEMS`. `DAY_CLOSED` and the cash-book refusals stay the existing ones.

**Permission:** `PERM-INV-007` (confirm); entry reuses `PERM-INV-002`; the outage commands reuse `PERM-CLS-001/003` (Owner, Manager). **Reports:** `rpt.tax.paper-register` (paper invoices with entered / confirmed, the AC-04 mirror), `rpt.tax.paper-rounding`, `rpt.ops.paper-reentry` (the CC-03 print and the gap list); the catalogue grows by three (125 → 128 on both twins; the two catalogue files must stay byte-identical).

### 4.3 Test list (about 110 to 140)

Number rules: pattern ok / wrong FY / wrong prefix / spaces and case / 3 digits refused / duplicate of a paper no. / duplicate of a system no. / cancelled number refused / outside range warn then refuse / `MAN` never generated by `fdmAllocate` or the server / numbers in any order accepted / gap list = first..last minus entered minus cancelled.
Date and day: paper date = business date accepted / ahead refused / earlier on a closed day refused / reopened day accepted and the next reopen refused / cash-book locked day refused until unlocked / locked GST month refused then ok after unlock with `entered_after_lock` set / paper date before outage start refused.
Reconciliation: golden case below / total off by 1 paisa refused / slab within band accepted and variance stored / slab beyond band needs Owner / paper split of CGST and SGST not equal accepted within band / round-off line stored and total check ok / the folio is never edited by an entry.
Money: receipt with `R-0021` stored, duplicate refused / paper date posts to the cash book on that date / paper shift counted equals expected / paper shift short 100 rupees uses the existing difference rules / the live till expected cash is unchanged by a paper cash receipt / UPI receipt no shift.
Approval: entry by Reception pending, confirm by Manager / confirm by the enterer refused / Manager's own entry confirmed at once / variance beyond band by Manager refused, Owner ok / Pending invoice absent from register, GSTR-1, ledger / confirm adds to all three.
Surfaces: invoice register MAN group and Paper column / GSTR-1 table 13 first, last, count, cancelled / B2B GSTIN row from paper / re-print shows the copy mark / Tally narration / day report line / the three new reports / catalogue parity / permission matrix and `_role-reads.json`.
Edge: complimentary stay (Rs 0 paper invoice, Rs 0 rate refused) / company bill B2B with bad GSTIN / company credit over limit refused / split stay refused / counter and hall refused in v1 / outage close refused with a pending, a gap, a missing shift, a day-total difference / Owner close with reason.
Server-only: unique index under concurrency (two sessions typing `M0012`) / `CK_ivc_invoice_total` with round-off / migrations lock / app-lock free path (no number generated) / prototype and server twin parity on the golden example (the shared parity-case pattern of `sf3-a2-parity.json`).

### 4.4 Golden example, worked by hand (all names fictional)

Guest **Meera Joshi**, Luxury Suite, plan CP, 2 nights, rate Rs 3,500.00 per night including 5 % GST. Manual mode declared 13 Nov 2026 22:10, restored 15 Nov 2026 16:00. Paper: GRC `G-0107` arrival 13 Nov, advance receipt `R-0021` Rs 3,000.00 UPI on 13 Nov, laundry voucher `MC-0044` Rs 300.00 (18 %) and a room-service food KOT `K-0302` Rs 210.00 (5 %) on 14 Nov, check-out 15 Nov, invoice **`HPE/2627/M0012`** dated 15 Nov 2026 14:05, balance receipt `R-0034` Rs 4,510.00 cash 15 Nov. HCC's business date is still 13 Nov (case A).

**Paper invoice (Appendix A method; per-night figures multiplied):**

| Line | Gross | Taxable | CGST | SGST |
|---|---|---|---|---|
| Rooms, 2 nights, 5 % (3,333.33 / 83.33 / 83.33 per night) | 7,000.00 | 6,666.66 | 166.66 | 166.66 |
| Food, 5 % (210.00 / 1.05 = 200.00) | 210.00 | 200.00 | 5.00 | 5.00 |
| Laundry, 18 % (300.00 / 1.18 = 254.2373 → 254.24; tax 45.76) | 300.00 | 254.24 | 22.88 | 22.88 |
| Total of lines | 7,510.00 | 7,120.90 | 194.54 | 194.54 |
| Round-off line (written on paper) | | | | +0.02 |
| **Invoice total** | **7,510.00** | | | |

Check: 7,120.90 + 194.54 + 194.54 = 7,509.98; + round-off 0.02 = **7,510.00**.

**HCC's own figures from the posted folio** (net posted, tax per line half away from zero, SGST = half rounded toward zero, CGST takes the odd paisa; `gstLineTax` / `gstSplit`): each room night posts net 3,333.33 (333,333 paise), tax 333,333 × 5 % = 16,666.65 → 16,667 paise, so CGST 83.34, SGST 83.33. Two nights: net 6,666.66, tax 333.34, CGST 166.68, SGST 166.66. Food: net 200.00, tax 10.00, CGST 5.00, SGST 5.00. Laundry: net 254.24, tax 25,424 × 18 % = 4,576.32 → 4,576 paise = 45.76, CGST 22.88, SGST 22.88. Totals: taxable 7,120.90; tax 389.10; CGST 194.56; SGST 194.54; **total 7,510.00**; round-off 0.

**Reconciliation result:** gross total 7,510.00 = 7,510.00 (hard check passes). Per slab: 5 % slab taxable 6,866.66 = 6,866.66; CGST 171.66 (paper) vs 171.68 (HCC) = **+0.02**; SGST 171.66 = 171.66; 18 % slab identical. The only difference is **2 paise on CGST in the 5 % slab**, inside the 5-paise band, accepted and stored as variance +0.02 CGST (paper lower), with the paper round-off +0.02. The folio is **not** edited. Stored invoice: paper figures (taxable 7,120.90, CGST 194.54, SGST 194.54, round-off 0.02, total 7,510.00); GSTR-1 for November counts 7,120.90 taxable and 389.08 tax for this invoice; the ledger carries 389.10 tax from the folio; `rpt.tax.paper-rounding` shows the 0.02.

**Money:** `R-0021` Rs 3,000.00 UPI dated 13 Nov goes to the bank / UPI settlement on 13 Nov (an advance held, as HCC holds advances). `R-0034` Rs 4,510.00 cash dated 15 Nov is attached to paper shift "15 Nov morning" (FO-10): opening 5,000.00, + cash receipts 4,510.00, − paid-out 0, − handed to owner 4,510.00 (AC-02), expected 5,000.00, counted 5,000.00, difference 0. The live till (opened 16:00) never sees the Rs 4,510.00. Payments 3,000.00 + 4,510.00 = 7,510.00 = the invoice, balance 0.

**Order of work (case A):** reservations → check-in 13 Nov (rate 3,500.00, CP) → enter `R-0021` → close 13 Nov (night 1 posts) → open 14 Nov → enter `MC-0044`, `K-0302` → close 14 Nov (night 2 posts) → open 15 Nov → enter `R-0034`, paper shift, check-out with paper number `M0012` dated 15 Nov 14:05 → Reception entered, Manager confirmed → day 15 open and live.

**Refusals on the same data:** typing `M0012` again = `PAPER_NO_DUPLICATE`; typing `HPE/2728/M0012` = `PAPER_NO_FY`; typing a paper total 7,509.98 instead of 7,510.00 = `PAPER_TOTAL_MISMATCH` (difference 0.02); Rs 0 rate on a "comp" stay = refused with the pointer to Make complimentary.

---

## 5. Lanes (Sonnet builders, Opus audits, build order)

Sizes: S about 15 tests, M 25 to 35, L 40 or more. Each lane touches both twins (prototype and server) and the sync mapping. Heavy jobs through `tools\Invoke-Serialized.ps1` as `CLAUDE.md` describes. Roles as the owner set them on 3 Dec: Sonnet builds, Opus audits every money lane.

| # | Lane | Content | Size | Needs |
|---|---|---|---|---|
| 1 | `papseries` | `MAN` series row and validation, typed-number rules (2.2), duplicate / cancel / book ranges, `ivc.invoice` round-off column and `MAN` type, migrations 5010, 5012 | M | B1 answered |
| 2 | `papinvoice` | `PAPER_INVOICE_ENTER` / CONFIRM, `CHECKOUT` with a paper number, reconciliation (2.6), variance, closed-day / month-lock rules (2.5), complimentary and company cases (2.10), migration 5011, `PERM-INV-007` seed 5015 | L | lane 1, B2 answered |
| 3 | `papmoney` | paper receipts, paper shift from FO-10, cash book on paper date, migration 5014 | L | lane 2 |
| 4 | `papoutage` | outage record, re-entry log, gap list, close rules, deadline clock, migration 5013 | M | lane 2 |
| 5 | `papreports` | invoice register MAN group, GSTR-1 table 13 row and paper figures, the three reports, Tally narration, re-print mark, folio line | M | lanes 2, 4 |
| 6 | `papscreens` | desktop page "Paper re-entry" (outage, book ranges, enter invoice, pending list, gap list, CC-03 print) and the phone cards (48 px targets, no sideways scroll at 360 px, DEC-213 fit rule), role-based nav, themes | L | lanes 2 to 5 |
| 7 | `papextras` | split-folio paper (`papsplit`), paper credit notes (`papcn`, series `HPE/2627/CN` + 3 digits), hall booking invoice (`paphall`); three separate small lanes, each its own audit | M each | owner asks for each |

**Audits (Opus):** after lanes 1 + 2 (numbers, reconciliation, closed day, GST), after lane 3 (cash, shift, double counting), after lanes 4 + 5 (gap rule, GST table 13 and register). Screens pass and the normal gate follow, as for every wave. Migration numbers 5010 to 5016 are the range given for this work; register them in `Hcc.slnx` and the lock with `tools/migrations-lock.mjs --add` and add DEC numbers from the next free (DEC-326).

**Total:** about 7 lanes (lane 7 split in three), 3 audits, 110 to 140 tests, about 3 to 4 working days of Sonnet builders in sequence (lanes 3 and 4 can run in parallel after lane 2; the PC rules about RAM and one emulator apply).

### 5.4 Later lanes, in plain words

`papsplit`: a stay with two or more folios gets one paper number per folio (typed on the folio, any order), the "company first" order rule not applied to typed numbers. `papcn`: paper credit notes `HPE/2627/CN001` entered against a paper or system invoice, with the same reconciliation. `paphall`: a hall booking's paper invoice through the hall billing source.

---

## 6. Out of scope

- Generating or reserving manual numbers inside HCC, or printing the manual book from HCC.
- Renumbering any paper invoice; editing an invoice after entry (a correction is a credit note, as always).
- A manual series for restaurant walk-in bills (no form), a hall bill book, bills of supply on paper.
- Scanning or storing photos of the paper originals (the paper envelopes stay as the 8-year audit trail, plan section 5); a photo attachment can be a later request.
- E-invoice / IRN (`PERM-INV-006` stays reserved), GST portal filing, GSTR-1 JSON export.
- Re-entering the other registers (housekeeping, stores, staff attendance, Form C filings): the plan's own re-entry of those is outside this feature, except that the outage record can hold the Form C acknowledgement number as free text.
- Changing the stationery itself (outside the repository, read only); the note lists the findings in 1.2 and 3.3 for the owner to take to the next revision.
- Running HCC on a laptop during a long outage (the plan's "more than 3 days" rule): that is an export and import question, not a re-entry one.
- Payroll, expense and cash-paid-out paper vouchers (FO-12, AC-05): only their cash effect inside the FO-10 sheet.
