# Paper bills re-entry, lanes 5-6: re-check of fix round 3 (Opus audit 2)

Branch `claude/mre`, range `b99586cc..b7cf25d3` (one commit, 27 files), read with `git diff --ignore-cr-at-eol`. Builder's report: `pap-lanes56-FIX1.md`. First audit: `pap-lanes56-AUDIT.md`.
Read only: no code changed, **no test, build or screen run** by this audit (the builder's results are quoted, not re-run). Fictional data only.

## Verdict: PASS WITH NOTES

M1, M2 and S1-S7 are closed. S8 is closed in code; what remains needs a real screen. There is no must-fix. There are two narrow should-fix items, both about the gap list: R1 and R2.

## Point by point

| Point | State | Evidence |
|---|---|---|
| **M1** gap list | **CLOSED** | Server `PaperReentryRules.cs:65-97` (`GapList(prefix, first, used, widening, fillers)`) and `PaperReentryService.cs:145-149`. Prototype `domain/streams/paper-invoice.ts:186-205` (`ppCancelledOwn`, `ppGapList`). Rule, the same on both sides: the range = the typed first number (or the lowest own number) up to the highest **own** number. Own = invoices the outage owns, plus numbers marked cancelled at or after its declaration and before the next outage's declaration (server `Utc >= DeclaredUtc && < NextFrom`; prototype `at>=declaredAt && at<next.declaredAt`; an unknown time never widens on either side). Any cancelled number only **fills** a gap. Break attempts in the next section. |
| **M2** paid-outs | **CLOSED** | `PaperPage.tsx:157, 168-175`: a list of voucher no / purpose / amount (add / remove), sent as `paidOuts` (rows with no amount dropped). Expected = opening + cash − paid-outs − handover, so the booked difference (S3) is the real one. The Rs 200 Owner rule works on that difference (unchanged handler and service). The paid-outs themselves are still **not booked**: only `ShiftDifferenceDecided` / `accCashDifference` reach the books, so O6 stays open. The warning text now explains the false short. Test `PaperReentrySqlTests.M2_…` per the builder. |
| **S1** GST summary | **CLOSED** | Server `GstSummaryQueries.cs:72-77` and prototype `accounting-gst-summary.ts:46-50`. The tie is `books + paper variance == GSTR-1`, with its own named line "Paper invoices: the GST as written on the paper differs from HCC's by Rs x (paper minus books)". A real mismatch still fails, and its amount is shown net of the paper variance. **Variance:** server `PaperTaxVarianceAsync` = `ivc.invoice` CGST+SGST (the stored paper figures) minus `hcc_json` `$.cgst`/`$.sgst`. `StoredHcc` is written with web (camelCase) JSON options, so the keys exist and the value is not silently NULL. Prototype: Σ paper line tax − `p.hcc` tax. Both are by paper / invoice date in the month, so they match GSTR-1's dating. Nothing is recomputed and the books are untouched. |
| **S2** table 13 MAN range | **CLOSED** | Server `Gstr1Summary.cs:53-69`, prototype `gstr1.ts:130`: first / last are taken over entered **and** cancelled numbers (ordinal sort; one month never spans two FYs); a period with only cancelled numbers has real from / to. The latent overwrite of `Cancelled` on an existing MAN row remains (a paper invoice still cannot be cancelled), note N3. |
| **S3** deadline | **CLOSED** | Server `PaperReentryRules.DueAt(restored, time, earliestDocument)` + `PaperReentryService.cs:330-337`; prototype `ppDueAt`, `ppEarliestDoc`. Due = the earlier of restoration + 24 h and the 11th, 23:59, of the month after the earliest document the outage owns (invoices and receipts, not cancelled numbers); with no document, the start day. **Cases:** 28 Nov - 12 Dec gives 11 Dec 23:59, red on the restoration day; December documents give 11 Jan of the next year; restoration on 5 Dec with 5 Dec documents gives 6 Dec (24 h). It is computed only once restored, flagged only while not Closed, and appears only in views (no command reads it). |
| **S4** masking | **CLOSED** | Server `PaperReports.cs:162` `ReportMask.GuestName`; prototype `paper-reports.ts:58` `mask:'guestName'`; both catalogues changed by that one key (2-line diffs). |
| **S5** take-back reason | **CLOSED** | `PaperPage.tsx:201-202`: a typed reason (10-200 characters) is required and sent; the hard-coded text is gone. |
| **S6** SAC | **CLOSED** | Server `PaperInvoiceRules.CategoryOf(desc, sac)` (lines 105-116), prototype `ppCategoryOfDesc(desc, sac)`: same five SACs, same fallback. "Room … with breakfast" typed as 996311 stays accommodation. Any other SAC (999799, a mistyped one) falls back to the words. |
| **S7** prototype log scope | **CLOSED** | `ppOutageLog` lists only `ppCancelledOwn` numbers, with the marked date. The server `LogAsync` now also has `cancelled_utc >= @own`, so both sides use the same window. |
| **S8** phone | **CLOSED in code**; a screen check is still owed | `y-paper.css:31`: `.m-shell .paper-f input,select{min-height:48px}`. Log as cards below 900 px (media block; header moved off-screen; cells wrap). Invoice lines in their own panel `.paper-lines{max-height:min(44vh,420px);overflow:auto}`. See note N1 for what still needs a screen. |

## M1: break attempts (both sides compute the same)

| Case | Own numbers / fillers | Gaps | Right? |
|---|---|---|---|
| A, no first number: outage 1 cancelled M0001 and entered M0002-0005; outage 2 enters M0006-0007 | own {6,7}; fillers {1} | none | yes |
| A, first number M0006 typed | lo 6, hi 7 | none | yes |
| B, first M0012: M0050 torn and cancelled before the outage; M0012-0013 entered | own {12,13}; 50 only fills | none | yes |
| B, no first number | same | none | yes |
| Real gap: M0012, M0014 entered, nothing for M0013 | own {12,14} | **M0013** | yes, a true gap still shows |
| M0013 cancelled long ago (before the outage) | 13 fills | none | yes: it really is cancelled |
| Cancelled number above the last entered, marked **inside** the window: M0012-0013 entered, M0016 spoilt and cancelled | own {12,13,16} | M0014, M0015 | a true gap if those leaves were skipped; but see R2 |
| Two outages on one day using one book: outage 1 enters 12-13 (closed); outage 2 (18:00) enters 14-15 | outage 2 own {14,15} | none | yes |
| Outage with only cancelled numbers marked in its window (M0020, M0022) | own {20,22} | M0021 | yes (a true gap) |
| Outage with no number at all | none | none | yes |
| A number written on paper above the highest entered one and never typed in | n/a | **not shown** | a limit since lanes 3-4: the range ends at the highest number. The FO-23 invoice count still differs, but that is a totals item the Owner can override with a reason (note N2). |

**No false pass found:** a filler is always a number really marked cancelled, so no missing number is hidden by the fix. A number cancelled under a later outage can fill an earlier outage's gap in a later report, but by then the earlier outage is closed. That is harmless, because the number really is cancelled.

## Should-fix

- **R1. A number entered under another outage, or with no outage (lanes 1-2), does not count as present.**
  - **Where:** server `PaperReentryService.cs:147-149`, prototype `ppGapList`.
  - **What is wrong:** fillers are only cancelled numbers. A number entered as an invoice outside this outage's own window is neither own nor filler.
  - **Case (two bill books in parallel):** outage 1 used book A (M0012-0013) and book B (M0051); outage 2 uses book A M0014 and book B M0052. Outage 2's range is 14..52 and every number 15..50 is a "gap". Those numbers include unused leaves, and M0051 is outage 1's entered invoice, which can be neither entered again nor cancelled. The result is a hard block. The same happens within one outage that uses two books, which was already the case in lanes 3-4. Two books in parallel may be rare at this hotel, but nothing stops it.
  - **Fix:** let **any** number entered on any paper invoice (any status with a number) fill, as cancelled numbers do. Optionally, compute the gap range per bill book from the Numbers tab.
- **R2. A spoilt leaf far ahead, marked cancelled during the outage, widens the range to it.**
  - **Where:** `widening` includes every cancelled number marked in the window, whatever its value (server line 147, prototype `ppCancelledOwn` → `put`).
  - **Case:** M0012-0013 entered; during re-entry the desk also marks the torn last leaf M0050 of the book cancelled. M0014-M0049, good unused leaves, become hard blockers.
  - **Workarounds:** take the M0050 cancellation back, close, and re-mark it; or cancel 36 good leaves.
  - **Fix:** let cancelled numbers widen the range only up to the highest **entered** own number (they still fill). Keep the current rule only for an outage with no entered number. No true gap is lost: a gap above the last entered number can't be detected either way.

## Notes

- **N1. S8, what the code cannot settle.**
  - The invoice entry on the phone is still one long form. Six header fields, the lines panel (up to 44 vh) and the round-off / total / Enter controls together probably exceed a 360 x 740 screen, so the task itself still scrolls: DEC-213 is improved but likely not met.
  - The lines panel is a scroll area inside a scrolling `ScrollPanel`. Check touch scrolling (no scroll trap) and that focus scrolls into view.
  - The shift form grows with each paid-out.
  - All of this belongs to the screen pass: phone 360 / 412 px, text 1.0 / 1.3, tablet.
- **N2. Limit since lanes 3-4.** A written number above the highest entered one is not seen by the gap list. Only the FO-23 count / total line catches it, and the Owner can close over that with a reason. The close screen could make an FO-23 invoice-count difference a hard item unless the Owner names the missing numbers.
- **N3.** On the server, `Gstr1Summary.Build` still replaces `Cancelled` of an existing MAN row with the paper cancelled count. This is latent while a paper invoice cannot be cancelled.
- **N4.** `OutagesAsync` now runs `ScopeAsync` + `LogAsync` per restored outage (closed ones too) on every read of the outage view. Cheap at this hotel's volume.
- **N5. Goldens / catalogue / themes.**
  - The range holds no golden file and no `themes.css` change.
  - Both `catalogue.json` files change only by the `who` mask (`mask: guestName`), which is S4.
  - The builder's "goldens re-accepted" refers to its test run; no golden file changed in this commit.
- **N6. Rules kept.**
  - No migration, no SCHEMA change, no permission or route change; the only contract change is the new `Gstr1View.PaperTaxVariancePaise` field, defaulted.
  - No real names or mobile numbers in added lines.

## Owner / CA questions

- **With the builder's defaults:**
  - C8: the books keep HCC's GST, and the summed paper variance is named in the GST summary;
  - C9: the return date counts from the month of the paper bills;
  - C10: the SAC follows the typed kind.
- **Standing:** C5, O7, O3, O4, O5, O6 (paid-outs not booked), C6, C7, O1 with its 30-day follow-up, O2, C1-C4, O8.
- **New, optional (R1):** does the hotel ever use two bill books at the same time (for example two desks)? If yes, the gap list should work per bill book.

## Not checked

- **No tests, builds or screens run.** The builder reports, all on the final tree:
  - server Invoices 121/121, Accounting 331/331, Reporting 267/267 and the rest;
  - prototype `npm test` 3812/3812;
  - no emulator or browser.
- The new test bodies beyond their names (`PaperGapRulesTests`, the `M2_…` / S1-S6 tests, `stream-pap-lanes56.mjs`, `stream-pap-ui.mjs`).
- The page on a real screen (N1).
- Tally narration, the N4 back-fill and the N6 fixed clock: still open by agreement.
