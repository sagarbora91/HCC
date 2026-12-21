# PAP lanes 1-2 · paper bills re-entry · DONE report (20 Dec 2026)

Branch `claude/mre` (cut from `claude/sf3` `31fe57a2`). Design: `02 Planning/HCC_Paper_Bills_Reentry_Design_v1.md` (B1 / B2 marked answered, review point 1 added to section 2.4). Rulings DEC-326 / 327 (owner, 20 Dec 2026; the register is on `claude/sf3`, not edited here). Built by Sonnet; **an Opus audit of lanes 1-2 comes before lanes 3-4.** Nothing pushed to `main`.

## What was built, per design section

| Design section | Built | Where |
|---|---|---|
| 2.1 manual series in the master | document `MAN` ("Manual bill book") is a valid document of the numbering-series master on both sides, **optional and not seeded** (the seeded list is pinned); its prefix / digits are read when the Owner adds a row, otherwise the tax-invoice prefix is used (DEC-197: HPE). `fdmAllocate(MAN)` refuses `MAN_NOT_GENERATED`. | prototype `domain/streams/frontdesk-master.ts`; server `FrontDeskMastersRules.cs`, `SqlFrontDeskMastersStore.cs` |
| 2.2 typed number | pattern `PREFIX/<FY code>/M` + 4 digits, case / spaces normalised, FY of the date, duplicate (any paper row, invoice, credit note, revision), cancelled numbers, recorded book ranges (warn-free: no books recorded = accepted; once a book of the year exists the number must lie inside one) | `domain/streams/paper-invoice.ts`, `handlers/paper-invoice.ts` (`ppCheckNumber`); server `PaperInvoiceRules.cs`, `PaperInvoiceService.CheckNumberAsync` |
| 2.3 date | the paper date is the invoice date; it must be the day the guest left; ahead of the business date `PAPER_DATE_AHEAD`; an earlier closed day `DAY_CLOSED` unless it is the Owner's reopened day (DEC-077) | same |
| 2.4 who | enter = billing (prototype) / `PERM-INV-002` (server); confirm / reject / books / cancel number = Manager, Owner (`PERM-INV-007`, migration 5013); a Manager's or Owner's own entry confirms in the same step unless a slab is beyond the band (Owner only); nobody confirms their own entry otherwise | both |
| 2.4 review point 1 (Pending) | the stay checks out and the books move as for any check-out; only the invoice document waits (`invoiceNo` empty until confirmed, so no register / GSTR-1 row); **`DAY_CLOSE` refuses** while a paper invoice dated on or before the business date is Pending **or** a stay checked out on paper has no number typed yet (preflight / server check id `paper`, never overridable); **reject** frees the number and returns the stay to "needs a paper invoice", never a system number | prototype `closing.ts` + handler; server `CloseRules.Paper`, `SqlClosingStore.PreflightDataAsync` |
| 2.5 locks | locked accounting day, GST month or financial year `PAPER_MONTH_LOCKED`; reopened day only for a later entry of a stay that checked out on that day | both |
| 2.6 reconciliation | folio total = paper total to the paisa (hard, `PAPER_TOTAL_MISMATCH`, both amounts in the words); lines add up to the written total (`PAPER_ARITH`); round-off bound 5 paise per slab (`PAPER_ROUNDOFF`); per slab taxable / CGST / SGST within 5 paise else a reason is required (`PAPER_SLAB_VARIANCE`) and the Owner confirms; paper figures, HCC figures and variance are stored side by side; the folio is never edited | both |
| B2 figures | the confirmed invoice stores the **paper** taxable / CGST / SGST / round-off / total over HCC's own invoice lines (`ivc.invoice.round_off_paise`, migration 5010) | server `PaperInvoiceService.ConfirmCoreAsync` |
| 2.10 | complimentary Rs 0 paper invoice accepted (a Rs 0 rate is still refused); company bill B2B with GSTIN check (`PAPER_GSTIN`); **split stay refused** `PAPER_SPLIT_V1` | both |
| commands | prototype `PAPER_INVOICE_ENTER`, `PAPER_INVOICE_CONFIRM`, `PAPER_INVOICE_REJECT`, `PAPER_BOOK_RECORD`, `PAPER_NO_CANCEL`, and `CHECKOUT {paper}` / `{paperNeeded}`; server `EnterPaperInvoice`, `ConfirmPaperInvoice`, `RejectPaperInvoice`, `MarkPaperInvoiceNeeded`, `RecordPaperBook`, `CancelPaperNumber` (POST `/api/v1/commands/<name>`) | handlers, `InvoicesEndpoints.cs` |
| sync | all five prototype commands mapped; `CHECKOUT {paper}` = `CheckoutStay` then `EnterPaperInvoice`, `{paperNeeded}` = `CheckoutStay` then `MarkPaperInvoiceNeeded`; **neither calls `IssueInvoice`** | `clients/sync/paper-invoice.ts`, `frontdesk.ts`, `registry.ts` |

## Files

Prototype: `src/domain/streams/paper-invoice.ts` (new), `src/services/mock/handlers/paper-invoice.ts` (new), `src/clients/sync/paper-invoice.ts` (new); edited `domain/types.ts` (optional `Booking.paperInvoice`, `Booking.paperInvoiceNeeded`, `State.paperX`), `domain/streams/frontdesk-master.ts`, `domain/streams/closing.ts`, `handlers/{folio,closing,index}.ts`, `services/mock/index.ts`, `clients/sync/{frontdesk,registry}.ts`; tests `tests/stream-pap-lanes12.mjs`, `tests/sync-pap-lanes12.mjs`, `tests/stream-rbac-matrix.mjs` (five commands listed), `tests/_role-reads.json` (regenerated: only PERM-INV-007 for OWN and MGR).

Server: `Hcc.Domain/Invoices/PaperInvoiceRules.cs` (new; `GstIdentity.cs`: `InvoiceDocType.ManualInvoice` = `MAN`), `Hcc.Application/Invoices/PaperInvoiceService.cs`, `PaperInvoicePorts.cs` (new), `InvoicePorts.cs` (`PaperConfirm = PERM-INV-007`, `InvoiceRecord.RoundOff`), `InvoiceService.cs` (two `internal` helpers), `Hcc.Contracts/Invoices/PaperInvoiceContracts.cs` (new), `Hcc.Infrastructure.SqlServer/Invoices/SqlPaperInvoiceStore.cs` (new), `SqlInvoiceStore.cs` (writes / reads `round_off_paise`), `Hcc.Api/Endpoints/InvoicesEndpoints.cs`, `Hcc.Domain/Closing/CloseRules.cs`, `SqlClosingStore.cs`, `FrontDeskMastersRules.cs`, `SqlFrontDeskMastersStore.cs`; tests `Hcc.Invoices.Tests/Domain/PaperInvoiceRulesTests.cs`, `Sql/PaperInvoiceSqlTests.cs`, `Paper/pap-golden.json` (the shared twin case), `Hcc.Access.Tests/Sql/RbacV2MatrixTests.cs` (PERM-INV-007 pinned).

## Migrations (5010-5016 range; 5010-5013 used, 5014-5016 free; all in the lock and `Hcc.slnx`)

5010 `ivc.series` / `ivc.invoice` accept `MAN`; `ivc.invoice.round_off_paise` (default 0, so every existing invoice keeps `total = parts`) and `CK_ivc_invoice_total` = parts + round-off · 5011 `ivc.paper_invoice` (one row per folio: Needed / Pending / Confirmed, paper lines / HCC figures / variance as JSON) · 5012 `ivc.paper_book`, `ivc.paper_cancelled` · 5013 `PERM-INV-007` (VALUES-tuple seed, Owner + Manager, not money-flagged). The lock was appended with `node tools/migrations-lock.mjs --add`; **the migrations are not to be edited after this** (lock).

## SCHEMA

**No SCHEMA bump** (still 16): every new prototype field is optional (`paperInvoice`, `paperInvoiceNeeded`, `paperX`), so the BASE / FY26 pins did not move and were not re-pinned.

## Tests added and run

| Suite | New | Result |
|---|---|---|
| prototype `npm test` (4 processes) | 22 (17 stream + 5 sync) | full run **3769/3770** (base 3748 + 22); the one failure was a test's own arithmetic (round-off 12 instead of 14 in the golden-refusals test); fixed, and the two PAP suites re-run alone with the other core suites: all pass (78/78 in the filtered run). **The full run was not repeated after that one-line test fix**, so 3770/3770 is expected, not measured |
| `Hcc.Invoices.Tests` | 13 (6 rule tests incl. the golden, 7 SQL) | 79/79 (66 before) |
| `Hcc.Closing.Tests` | 0 | 120/120 (CloseRules / preflight touched) |
| `Hcc.FrontDeskMasters.Tests` | 0 | 20/20 (document list gained `MAN`) |
| `Hcc.Access.Tests` | 0 (cell pinned) | 113/113 |
| `Hcc.Billing.Tests` | 0 | 181/181 |
| `Hcc.Architecture.Tests` | 0 | 3/3 |
| `Hcc.Platform.Tests` (migration lock) | 0 | 16/16 |
| `Hcc.Integration.Tests` RoleReadMatrix | 0 | regenerated once (`HCC_UPDATE_ROLE_READS=1`), then verified 1/1 |
| `tsc --noEmit`, `npm run build`, `dotnet build Hcc.slnx -warnaserror` | | clean; 0 warnings, 0 errors |

What the tests prove: **the golden** (Meera Joshi, `HPE/2627/M0012`, Rs 7,510.00; hand arithmetic in the comments of `stream-pap-lanes12.mjs` and `PaperInvoiceRulesTests.cs`): HCC slabs 686,666 / 17,168 / 17,166 and 25,424 / 2,288 / 2,288, total 751,000; paper CGST in the 5 % slab 17,166, variance -2 paise, inside the band, no system number allocated, folio unchanged; the shared file `pap-golden.json` is **compared** on the prototype side (rewrite with `HCC_WRITE_GOLDEN=1`) and **read** on the server side. **Pending** (stay Departed, invoiceNo empty, absent from GSTR-1 until confirmed; enterer and Reception cannot confirm; Manager confirms), the **day close refusal** (prototype `DAY_CLOSE` also with an override reason; server `GetPreflight` / `CloseAsync` blocker `paper`), **reject** (number free, stay "needs an invoice", never a system number, freed number reused by another stay, corrected entry confirms), **unchanged behaviour**: `CHECKOUT` without `paper` allocates the system `DEMO/2026-27/NNNN` number, creates no paper state and leaves the preflight list as it was (the full suite's existing goldens are the second proof: 3748 old tests pass unchanged); server: every existing invoice satisfies `CK_ivc_invoice_total` (query over `ivc.invoice`), `round_off_paise` is 0 outside `MAN`, an ordinary invoice still numbers `INV/2627/0000001`, the constraint definition includes the round-off; round-off beyond 5 paise per slab refused on both sides.

## Deviations from the note, with reasons

1. **Band and bound are constants (5 paise)**, not the Owner setting `paper.reconcile.bandPaise`: a setting needs catalogue entries on both sides plus the pinned settings lists; it lands with the screens lane. Same number, same rule.
2. **No outage record yet** (lane 4): so no `PAPER_NOT_OUTAGE`, and D4 "paper date before the outage start" is replaced by "the paper date is the day the guest left" (the business date at check-out; for a later entry the day recorded when the stay was marked Needed).
3. **`MAN` is an optional master row, not seeded, marker `M` fixed in code** (the seeded series list is pinned by an existing test; a configurable marker has no use yet). Without the row the prefix is the tax-invoice prefix in force.
4. **`ivc.series` MAN row keeps `last_seq = 0`**: the existing trigger `TR_series_forward` allows only +1 steps, so a high-water mark cannot be kept there; the row only anchors the foreign key. The numbers in use are `ivc.invoice.seq`; the gap report (lane 4) reads them.
5. **A `Needed` status and a `MarkPaperInvoiceNeeded` command** were added (not in the note) so that "checked out on paper, number not typed yet" and "rejected, needs a corrected entry" are one state the day close can see on the server, exactly as the prototype's `paperInvoiceNeeded`.
6. **The day-close block is "dated on or before the business date"** (the note said "with that paper date"): a Pending paper invoice of an earlier date must hold every later close as well.
7. **`PERM-INV-007` is not money-flagged** (like `PERM-CLS-005`); it grants no money limit.
8. **Interim, until lane 5:** once confirmed, the prototype booking's `invoiceNo` is the paper number, so GSTR-1, the invoice register and the print still read HCC's lines (2 paise different in the golden) and the invoice date is the stay's departure; the paper figures, the copy mark and the table-13 row come with lane 5. On the server the invoice header already carries the paper figures; `Gstr1Summary` / register still sum the HCC lines and sort `MAN` before `INV` in the documents table.
9. **Server read side is not built** (no GET for the paper row, no loader): in server mode the prototype state shows no `paperInvoice` until the screens lane adds it. Commands are complete and mapped.

## Not run / not verified

Full `dotnet test Hcc.slnx` (only the projects listed above, each whole), `Hcc.Integration.Tests` beyond RoleReadMatrix, `Hcc.Hall.Tests`, `Hcc.Counter.Tests`, `Hcc.Pos.Tests`, `Hcc.Reporting.Tests` (they read `ivc.invoice` / `CloseRules` but were not touched), the gate, an emulator or APK, the secret scan, and any rendering (no screen exists yet). `Tally` narration for a paper invoice was not looked at (lane 5). The shared lock was busy for hours: runs were batched.

## Open questions

- CA: SAC as typed on paper (laundry 999715, food 996331, hall 997212, other 998599) against HCC's codes: stored as typed in `lines_json`; which SAC the GSTR-1 SAC table uses for a paper invoice is lane 5 (default D9: as typed).
- Owner: Rs 0 complimentary stay with no FO-08 (D11: system INV on re-entry date, flagged) is **not built** (a stay with no paper invoice stays "needs an invoice" until one is typed).
- A 4-digit marker means numbers above M9999 cannot be typed; the printed books stop at M0500.
- The next free migration for the other lanes is 5014 (range ends 5016).
