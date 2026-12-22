FIX

# Fix round 7 (DEC-331 / 332 / 333, F6-1 … F6-10): re-check

Branch `claude/fix6`, range `66db5916..228d046c` (29 files). Builder's report: `fix7-DONE.md`. First audit: `fix6-AUDIT.md`. Auditor: Opus, 22 Dec 2026. Audit only: no code or test changed. Fictional data only.

Verdict **FIX**: one new S1 and two new S2. DEC-331 and DEC-333 are built as decided and hold in every order I tried, except a revoke after the charge (R7-3). DEC-332 works when the guest paid the rounded total, but the new "up to 0.50 open at a paper check-out" lets a stay leave HCC with 50 paise unpaid (or overpaid) and a confirmed paper bill (R7-1), or get stuck with a bill that can never be entered (R7-2). Both were shown by running the prototype; the server has the same code (read, not run).

## Findings of the first audit

| Finding | Status | Where |
|---|---|---|
| F6-1 S1 charged night turns free on a rate change | **Closed** (one order still wrong: R7-3) | prototype `src/domain/streams/stay-rate.ts:45` (`strPlan` leaves a paid line on a covered date out), `handlers/stay-rate.ts:37`; server `StayRateCommands.cs:214` (`kept`), `:246` (`n.Free`) |
| F6-2 S2 rounded paper total cannot be settled | **Partly closed**: the normal case works; the tolerance opens R7-1 and R7-2 | prototype `handlers/paper-invoice.ts:131-151`, `handlers/folio.ts:548-550`; server `PaperInvoiceService.cs:187-200`, `BillingService.cs:579`, `FolioInvoiceSource.cs:129,140` |
| F6-3 S3 charge ignores the per-night cap | **Closed** | prototype `handlers/folio-split.ts:225-230` (`sfNightLines`); server `SplitFolioService.cs:337-346` (`CutNight`, which still refuses a pair whose tax differs from the night's, `SplitFolioRules.cs:68`) |
| F6-4 S3 raw paise in audit text | **Closed** | `SplitFolioService.cs:347-349`, `:427` |
| F6-5 S4 kept-free approval amount differs | **Closed** (prototype now carries the memo, as the server) | `handlers/folio-split.ts:246` |
| F6-6 S4 word in `also_charge_ids` | **Open by choice** (note only, column at the next migration). The migration comment and a code comment in `MoveRequestAsync` were not added. | `4953_charge_move.sql:39` |
| F6-7 S4 "agree to the paisa" | **Closed** both sides | `paper-reports.ts:23,41`; `PaperReports.cs:96,127` |
| F6-8 S4 N2 depends on server words | **Closed** (server sends `Totals` apart; client uses them, words only as fallback). Client test only; no server test asserts `Totals`. | `PaperReentryService.cs:341-353`, `PaperInvoiceContracts.cs:83`, `clients/sync/paper-invoice.ts:40` |
| F6-9 S4 tests | **Partly closed**: the asked-for tests exist (charge then rate change, cap, rounded payment). Gaps in R7-7. | `tests/sync-zz-pap-fix7.mjs`, `Sf3CompStayTests.cs`, `Fix7PaperRoundOffSqlTests.cs` |
| F6-10 S4 company limit on moves differs | **Open** (pre-existing, deferred to the next split-folio round, as the report says) | – |

## New findings

### R7-1 · S1 · a paper check-out can leave up to ₹0.50 unpaid (or overpaid) for good, with a confirmed paper bill (both sides)
- Prototype `handlers/folio.ts:550` lets `CHECKOUT {paperNeeded}` pass with any balance up to ₹0.50 either way. `handlers/paper-invoice.ts:135` `if(r===0)return ''`: when the paper total equals HCC's figure, the balance is not looked at. Server the same: `BillingService.cs:579` (tolerance), `PaperInvoiceService.cs:189` `if (r == 0) return string.Empty;`, `FolioInvoiceSource.cs:140` (the folio loads with up to 0.50 open).
- Example (run, probe P1): folio ₹2,121.00 (a whole-rupee folio: the common case, e.g. ₹3,000 + 5 % = ₹3,150). Guest pays ₹2,120.50. Paper check-out: accepted, ₹0.50 open. Paper bill entered at ₹2,121: **Confirmed**, no round-off line, folio left at ₹0.50 due on a departed stay, "needs paper invoice" cleared. Probe P1b: guest pays ₹2,121.30, bill ₹2,121 confirmed, ₹0.30 paid in excess and never refunded.
- No outage is needed when none was ever recorded (N1, still open), so any stay can take this path.
- Fix: at entry, `r == 0` must also mean balance 0 (else `PAPER_ROUND_SETTLE`). At a paper check-out, accept an open balance `b` only when the money received (HCC total − b) is a whole rupee within 0.50 of HCC's total, i.e. `b` is exactly the round-off of a legal paper total. Same rule both sides. Test both.

### R7-2 · S2 · a paper check-out can leave a stay that no paper bill can ever clear (both sides)
- Same tolerance (`folio.ts:550`, `BillingService.cs:579`) does not check that the open amount is a possible round-off.
- Example (run, probe P2): folio ₹2,121.80, guest pays ₹2,121.40 (₹0.40 open). Check-out on paper: accepted. Paper bill ₹2,122 → refused `PAPER_ROUND_SETTLE`; ₹2,121 → refused `PAPER_ROUNDOFF` (−₹0.80). A payment of ₹0.40 or ₹0.60 after departure → refused "This booking is no longer open". The stay waits for a paper bill forever and, as the builder says, the day close holds on it. There is no way out except a data fix.
- Fix: the check-out rule of R7-1 refuses this at the desk, while the guest is still there.

### R7-3 · S2 · DEC-331 is decided by date coverage, so after a revoke the charged night is re-priced (both sides)
- Prototype `stay-rate.ts:45` keeps a paid room line only while `csNightOn(b,l.date)`; server `StayRateCommands.cs:214-215` the same (`FreeNightRecordAsync(...) is not null`). DEC-331 says the rule goes by what the line is, not by whether the date is covered.
- Example (run, probe P7): night charged to the company at ₹3,000 + ₹150. The complimentary record is then revoked (the other nights become ₹3,000 each). Rate change to ₹4,000: folio B's night is reversed and re-posted at ₹4,000 + ₹200. The company now owes ₹4,200 for that night, not the ₹3,150 it was charged.
- Whether DEC-331 still applies after a revoke is an owner point (point 1 below). If yes: mark the charged line when it is made (prototype flag on the line, server a column or the `movedFrom` free line) and test that, not the record.
- Other orders I ran held: rate change twice (P5: B stays ₹3,000 + ₹150, free nights memo ₹4,000 then ₹2,500), charge then move back to folio A then rate change (P6: the night stays ₹3,000 on A, never free), capped pair then two rate changes (P8: ₹2,000 on B + ₹1,000 rest on A untouched, stay ₹3,150).

### R7-4 · S4 · comments say the opposite of the code
- `handlers/stay-rate.ts:35` "it is re-posted as a charged night at the new rate"; `StayRateCommands.cs:245` "re-posts as a charged night". The code does not re-post it at all (DEC-331). Fix the words.

### R7-5 · S4 · the round-off line is found by its words on the server and in sync mode
- `PaperInvoiceRules.IsRoundOffLabel` (`Contains`), used by `FolioInvoiceSource.cs:59` (left out of every tax invoice, system invoices too) and `P2ASupport.cs:52`; client `money/wire.ts:69`. A typed charge whose label holds "Round-off · paper invoice" would vanish from a tax invoice. Unlikely, but a flag or column is safer at the next migration.
- Small difference: the reject reversal is dated the business date in the prototype (`paper-invoice.ts:151`) and the original line's date on the server (`PaperInvoiceService.cs:210`).

### R7-6 · S4 · ledger 4910 is contra revenue
- The line books to `line:adjustment` → 4910 "Refunds, reversals & credit notes". That account sits in the revenue section, so net revenue moves by up to ₹0.50 per paper bill (up as well as down), and the closing report shows it under "Adjustments & corrections". The trial balance balances (prototype, probe P4 after two rejects and three entries: one live line, sum 0). DEC-332 says "not revenue": CA to confirm 4910 or a "Round off" ledger (point 2).

### R7-7 · S4 · tests
- The new prototype tests are real: each asserts a line, amount or balance that did not exist on `66db5916` (charge then rate change keeps ₹3,000 + ₹150 on B; the cap pair ₹2,000 / ₹1,000, tax ₹100 + ₹50; round-off −₹0.40 / +₹0.40, balance 0, trial balance 0). I did not run them on the old code. The F6-7 test is a source regex.
- No test: R7-1 (paper total = HCC figure with money open), R7-2, revoke after a charge, a second entry after a reject on the server checking one live line (the test counts 2 rows, then re-enters and only checks balance), GSTR-1 / register with a round-off line on the server, the server refusal `CapTaxMismatch` on the charge path, the server `Totals` field (F6-8), idempotent replay of an entry.

## Changed but not in the builder's report
- `domain/gst.ts:217`: a round-off line is left out of the "unnamed credit" that reduces the GST cap of the lines. Right (else −₹0.40 would count as a discount).
- `FolioInvoiceSource.LoadForIssueAsync` now skips round-off lines for system invoices too (harmless: such lines exist only on paper stays).
- The prototype's `CHECKOUT {paper}` posts the line at check-out (`ppRoundOffAtCheckout`); the server has no such path (paper check-out, then entry). The report says so in its order of events; noted for parity.

## For the owner or the CA
1. DEC-331 after a revoke: a night charged to the company, then the complimentary record revoked, then a rate change. Keep the old charge (₹3,150) or re-price (₹4,200)? (R7-3)
2. CA: round-off on 4910 (contra revenue) or a ledger of its own? (R7-6)
3. A paper check-out with money open: may the desk check out on paper only when the guest paid HCC's figure exactly or a whole-rupee amount within 0.50 of it? (R7-1, R7-2; my proposed rule)
4. Carried: N1 (paper check-out with no outage ever recorded), the three DEC-328 defaults, a charged night moved back to a guest folio (stays charged; confirmed by DEC-331 "never free again").

## What I ran
- Through `tools/Invoke-Serialized.ps1`, label `fix7-recheck`, in `03 Prototype`: `node tests/_one.mjs tests/sync-zz-pap-fix7.mjs <probe>`. The 12 `[FIX7]` tests passed. The probe (P1–P8, figures quoted above) was copied into the ignored `tests/.generated/` folder for the run and is not committed.

## What I did not check
- No server test run (no `dotnet test`); every server statement above is from reading. No full `npm test`, `tsc`, build, browser or APK.
- GSTR-1 and the register with a round-off line on the server; day close and the debtors list holding a departed folio with ₹0.50 open; night audit on a charged pair; the server revoke path after a charge (prototype only).
