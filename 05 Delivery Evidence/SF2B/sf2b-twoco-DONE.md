# SF2B lane `twoco` - DONE

Branch `claude/sf2b-twoco` (base `claude/sf2b` 1a23f7b7). Owner answers of 2 Dec 2026: SFQ-14 (two companies on one stay), SFQ-13 (Manager limit per company folio), SFQ-15 order among companies. Migration 4957 used (4958-4960 untouched). No golden moved, no SCHEMA / BASE / FY26 / APK change.

## Rule now in force (prototype and server the same)
1. A stay may have **one live folio per company**; two different companies may each pay a part of it (A is always the guest, at most 4 folios). The booking's own `company.account` is no longer compared: it may be one of the payers, or neither.
2. **What is still refused (one typed reason each, same words on both sides):** the same company twice on one stay `SF_COMPANY_TWICE` ("<company> already pays folio B of this stay. A company holds one folio per stay."); a retired company `SF_COMPANY_INACTIVE` ("<company> is retired: choose an active company account."); an unknown account NOT_FOUND; cash on any company folio and company credit on a non-company folio `SF_COMPANY_FOLIO` (unchanged); prototype only: a company-credit request that does not name its folio when the stay has 2+ company folios `SF_COMPANY_FOLIO` ("This stay has 2 company folios (B, C): name the folio that asks for company credit."; the server request always carries the folio id). `SF_COMPANY_MISMATCH` is no longer raised (kept in the reason list as "not raised"); `SF_COMPANY_FOLIO` is no longer raised for a second company folio.
3. **D7 per company folio:** each company's exposure counts only its own folio of the stay (a stay whose company folios all name other companies adds nothing to it); the posting guard / `sfAfterCommand` checks every company folio against its own company; open / route-set, request, approval and check-out re-check use that folio's company (one company can be refused while the other passes; a refused check-out rolls back, not even the other company's credit is booked); a move onto either company folio is guarded by that company's limit. Manager's Rs 10,000 limit is per company folio (policy limit on the approval = that folio's balance).
4. Company-credit receipts / receivable: each receipt names its folio's company (`1110/<that company>`); `grpReceivable`, the company statement and credit-bills count only the receipts of that company's folio (prototype `sfReceiptCompany`).
5. Invoices: company folios in letter order among themselves, then Udhaar, then guest; each company invoice B2B with its own name and GSTIN (unchanged code path, now proven with two companies).
6. Reports: `rpt.money.high-balance` stays one row per stay (company names joined, limit = limits added, over-by = largest overage, folio letter in the exception text only when 2+ company folios; one-folio text unchanged); `rpt.guests.company-business`, `rpt.money.company-credit` ("Used" and statement), `rpt.money.credit-bills`: each company only its own folio; the owner digest's high-balance lines follow the same test.
7. UI: desktop Split dialog offers every company without a folio yet, shows limit / used / left per company and a limit / folio / company-uses line per company folio (also on the folio bar); phone routing editor accepts room to one company and extras to another (no "at most one company folio"), shows limit / used / left, and a swap between two companies reuses the folios (a removed letter is never reused).

## Files
Prototype: `domain/streams/folio-split.ts` (`sfCompanyFolios`, `sfReceiptCompany`, shared messages, reasons), `domain/streams/groups.ts` (exposure, receivable), `services/mock/handlers/folio-split.ts` (open rule, `sfAfterCommand` per folio), `services/mock/handlers/folio.ts` (company-credit request names its folio), `domain/reports/meas-daily/high-balance.ts`, `domain/reports/p2-b/company-credit.ts`, `domain/streams/measure-digest.ts`, `clients/sync/money.ts`, `clients/sync/money-split.ts`, `features/folio/Split.tsx`, `SplitLogic.ts`, `mobile/frontdesk/routing.ts`, `BillRouting.tsx`.
Server: migration `4957_sf_one_folio_per_company.sql` (drops `UX_folio_one_company`, creates `UX_folio_one_per_company (reservation_id, payer_company_id)` filtered, idempotent), `SplitFolioRules.cs` (open rules, `EnsureCanOpen` loses the booking-company parameter), `SplitFolioService.cs`, `CompanyFolioPostingGuard.cs` (one watch per company folio, company id order = lock order), `SqlCompanyCreditStore.cs` (exposure facts per company's own folio), `BillingService.cs` / `CompanyCredit.cs` (refusal word "split folio" on a split stay, as the prototype), `MeasDailyReportsA.cs` + `MeasDailySupport.cs` (high-balance), `CompanyBusinessReport.cs`.
Docs: SF-CONTRACT (I8, §2.2 table, §2.3 index, §4 open / credit-request / error rows, §5.2, §5.7 variant, §7.2-7.4, R6, R8), report catalogue block `SF2B-TWOCO`.
Shared files touched: `migrations.lock.json` (via the tool). FIT allow-list: nothing to add (`BillRouting.tsx`, `routing.ts` already listed; `[FIT]` passes inside the full run). Line endings kept (`--stat` = `--ignore-cr-at-eol`).

## Existing tests changed (old rule)
- `stream-split-folio.mjs`: same company twice is `SF_COMPANY_TWICE` (was `SF_COMPANY_FOLIO`); the `SF_COMPANY_MISMATCH` test now asserts a company folio may name a company other than the booking's (SFQ-14).
- `stream-split-ui.mjs`: same assertion and words. `stream-mf-routing.mjs`: two companies accepted (two assertions turned from refusal to ''), test titles changed.
- `Hcc.Billing.Tests/SplitFolioTests.cs`: `EnsureCanOpen` calls lose the booking-company argument; the `SF_COMPANY_MISMATCH` and "second company folio = SF_COMPANY_FOLIO" assertions removed (SFQ-14), replaced by new tests.

## Tests
New: prototype `stream-sf2b-twoco.mjs` 13 (golden with 2 companies, same company twice, retired, limits per company at post / request / approval / check-out, Manager limit per folio, no cash on either, move guard, credit note + re-issue on folio C, R6 / R8 reports), `sync-sf2b-twoco.mjs` 4, `stream-mf-routing.mjs` +1 (phone two companies + swap). Server: `SfTwoCompaniesTests` 8 (HTTP + SQL: golden 3 invoices two GSTINs sum 11,300, receivable per company, index, typed refusals, posting guard, open estimate, request / approval / check-out per company with rollback, move guard, credit note + re-issue on C, R6 / R8), `SplitFolioTwoCompaniesSqlTests` 2 (Manager limit per folio with three company folios, index + guard watches), `SplitFolioTests` +2 rule tests (net of the removed ones), `MeasDailyRulesTests` +1.
Results (all passed, 0 failed): `npx tsc --noEmit` 0 errors; `npm test` **3502/3502 in 4 processes** (898 in the last); `dotnet build Hcc.slnx` 0 warnings 0 errors; `Hcc.Billing.Tests` 111/111; `Hcc.Invoices.Tests` 58/58; `Hcc.Meas.Tests` 189/189; `Hcc.Groups.Tests` 51/51 (these three ran before the last small BillingService refactor); `Hcc.Integration.Tests` filtered `Sf|F8|SF2` 50/50 (after it); `Hcc.Platform.Tests` Migration 16/16; `node tools/migrations-lock.mjs` in step.

## Not verified
Full `Hcc.Integration.Tests` and the other server projects (Reporting.Tests, Accounting.Tests...) not run; screens not viewed in a browser or on the phone; the desktop Split dialog with 3 company options not exercised by a UI test (logic helpers are); the trial-balance party ledgers `1110/<company>` are proven through `pay.receipt.company_id` and the prototype vouchers, not through a server voucher projection run; no concurrent-command (deadlock) test of the two-company lock order.

## Defaults used
- Unnamed company-credit request on a stay with 2+ company folios: refused (never guessed) in the prototype; the server already needs a folio id.
- High-balance row of a stay with company folios: Limit column = sum of the companies' limits; Over by = largest overage; letter in the exception text only when 2+ company folios.
- Order of the two refusals when a retired company is also already on the stay: `SF_COMPANY_TWICE` first on both sides.
- Company rows locked in company-id order (not letter order) in the posting guard to avoid crosswise locks between stays.
- Owner digest high-balance lines changed to the per-company-folio test for split stays (the digest mirrors the report).

## For the CA
Several B2B invoices on one stay, one per company with its own GSTIN; none of GST changes (tax stays per line).

## Open questions
None.

## Audit notes fixed
1. `rpt.money.high-balance` (server `MeasDailyReportsA.cs`, prototype `high-balance.ts`): with two or more company folios the Limit cell is blank (the companies' limits are no longer added); each company folio over its own limit appears in the exception text as "folio B Name: balance X, limit Y, over by Z" (same words both sides). Zero or one company folio unchanged. Tests turned on both sides (`stream-sf2b-twoco`, `MeasDailyRulesTests`, `SfTwoCompaniesTests`).
2. `rpt.guests.company-business`: the Total row's Guests counts distinct guests across the company rows, both sides; asserted in both two-company tests.
3. `SqlSplitFolioStore.CompanyFolioCreditAsync`: comment that ignoring `folioId` is right only because `UX_folio_one_per_company` (migration 4957) allows one live folio per company per stay.
4. `SF_COMPANY_TWICE`: server now words the refusal with the company's current account name (`EnsureCanOpen` takes `companyName`, `SplitFolioService` loads the account first), as the prototype does.
5. The two unused helpers `HighBalanceSplitReasons` / `HighBalanceSplitOverBy` removed (no caller, no test).
Notes 6 and 7 left as they are.
