# SF3 lane A1 `moveview` — AUDIT

Auditor: Opus 5.5, audit only, 17 Dec 2026. Branch `claude/sf3-moveview`, head audited `2decfe05`, base `claude/sf3` = `ae11e740` (7 commits, 11 files, +702 / −3). Read: `SF3-CONTRACT.md` §1, §2, §3 row A1, §5, §6, §7 A1; `SF3_Briefs.md` "Brief A1" and the audit template; `sf3-moveview-DONE.md`; the full diff; the code around it (`BillingQueries.GetFolioAsync`, `ChargeMoveLink`, `SqlBillingStore.ChargeMovesAsync`, `FolioInvoiceSource`, `SqlInvoiceStore` line insert, `Hcc.Reporting/Documents/DocumentBuilders.Folio`, `SplitFolioService` / `FolioChargeMoveService` lock order, `BillingService.DecideApprovalAsync`, `AccountingVoucherProjector` ChargePosted, prototype `sfMoveNote`, `clients/sync/money/wire.ts`).

## Verdict: **FIX**

One must-fix: the prototype and the server do not end with the same words for a moved charge on the printed folio. The money is right: the golden is encoded exactly on both sides, no tax is recomputed, nothing posted changes, and the trial balance holds. The rest are should-fix test-strength points and notes.

## Findings

1. **Must-fix: the printed folio says different words on the two sides.**
   `03 Prototype/src/domain/reports/documents/folio.ts:28` with `domain/streams/folio-split.ts:240-245` against `08 Production/src/Hcc.Reporting/Documents/DocumentBuilders.cs:85` (SF2B, unchanged).
   *What is wrong:* the prototype's `folioDocument` (folio and invoice print) now prints `Laundry · Moved to folio B (approved by X)`, `Laundry · Moved from folio A (approved by X)`, and the reversal as its bare label `Moved to folio B · Laundry`. The server's twin, `DocumentBuilders.Folio` (folio summary and the folio behind an issued invoice), already printed `Laundry (Moved to folio B · approved by X)`, `Laundry (Moved from folio A · approved by X)` and, for the reversal, `Moved to folio B · Laundry (Reversal of the move to folio B · approved by X)`. That format is pinned by `tests/Hcc.Reporting.Tests/Documents/Sf2bMeals20StatementTests.cs:42`. The new server tax-invoice text (`FolioInvoiceSource.MoveText`) uses the prototype's format. So the server now has two formats (folio print and tax invoice) and the prototype matches only one of them. The DONE file's "the rule now in force" does not mention `DocumentBuilders`. Contract §1 rule 8 and audit point 1 need the same rule and the same words on both sides.
   *What right looks like:* one wording for a moved line on every printed surface: the server folio print, the server tax invoice and the prototype folio / invoice document. That covers the original, the reversal (suffix or no suffix) and the new line. Because `DocumentBuilders` is pinned by an SF2B test and is not an A1 file, the cheapest fix is to make `sfMoveDocSuffix` and `FolioInvoiceSource.MoveText` produce the existing server format, `Label (Moved to folio B · approved by X)`, and to decide the reversal case the same way on all three. Otherwise the orchestrator must allow `DocumentBuilders.cs` and the SF2B test to change, recorded as an old-rule pin per §1 rule 14. Add one assertion per side that pins the same literal string, so a future drift fails.

2. **Should-fix: the prototype prints a raw user id when the approver is not a known user, and the server prints nothing.**
   `03 Prototype/src/domain/streams/folio-split.ts:243` (`…?.name.split(' · ')[0] ?? n.approver`).
   *What is wrong:* on a synced stay, `moveApprover` is `protoUserId(n)` from `wire.ts:68`. If that user is not in `s.users`, the GST document reads "approved by u12" (an internal id). The server (`MoveText`, `By()` in `BillingQueries`) prints the words alone when there is no name. The DONE file's default ("no name known → words only") is true for the server only.
   *What right looks like:* drop the `?? n.approver` fallback so an unknown approver prints the words alone, the same as the server. Add one prototype case with an approver id that is not in `s.users`.

3. **Should-fix: the trial-balance proof does not show that the move reached the ledger.**
   `08 Production/tests/Hcc.Accounting.Tests/Sql/Sf3MoveTrialBalanceTests.cs:124-132`.
   *What is wrong:* the test compares net balances before and after. They are equal both when the move's reversal and new line are projected correctly and when the move is not projected at all (a missing or broken projection of the move's `ChargePosted` events would pass). The first run found the movement grew by the pair, but no assertion keeps that. The last assertion, `Total(beforeDetail) == Total(afterDetail)` at line 132, adds nothing, because the detail total of 1100 equals the control already asserted at line 124.
   *What right looks like:* also assert that the period movement grew by exactly the pair. 1100 Dr and Cr each +59,000; the laundry revenue account Dr and Cr each +50,000; 2110 and 2120 each +4,500 on both sides; or the same facts read from the vouchers of the move. Then net-equal plus gross-grew proves "in the books and nets to nil". The DONE file explains the party split (+590.00 / −590.00 from the contract): charge vouchers carry no party (`AccountingVoucherProjector.cs:121-125`, no `PartyContext` on ChargePosted), so that split cannot be seen in the trial balance. I confirm that. It is a contract-text issue for the orchestrator (see note 9), not a lane defect.

4. **Should-fix: the two-company concurrency test cannot fail for the reason it names, and it accepts a refusal that should not happen.**
   `08 Production/tests/Hcc.Billing.Tests/Sql/SplitFolioMoveViewSqlTests.cs:143-180`.
   *What is wrong:* (a) both moves take `LockStayAsync` first (`SplitFolioService.cs:339`; the approval path at `:374-378` keeps the same order, stay → folio → approval). Two moves on one stay are therefore serialised by the stay lock before any folio or company lock, and a folio-order deadlock cannot arise. The test shows that four runs did not deadlock. It does not show that they overlapped (nothing records that the second transaction waited) and does not prove deadlock freedom. That proof is the code-level lock order, which this audit confirms. (b) `catch (HccException) => "Refused"` plus `Assert.Contains("Moved", results)` lets one of the two moves fail with any typed error. These two moves are independent and both legal, so after serialisation both must finish "Moved". A regression that wrongly refuses the second one (for example a stale version) would pass. (c) The integrity query at line 179 checks only that the new line is on the target folio, while the comment says the original and the reversal exist too. (d) Only the same-step Manager path is exercised. Two `DecideApproval` calls in opposite directions are not.
   *What right looks like:* assert both results are "Moved". Check each `charge_move` row's reversal and new line by joining all three charge ids. Name the test for what it shows ("serialised by the stay lock"). Optionally add a variant that holds the stay lock in one transaction and checks that the second move waits, then completes.

5. **Note: the "not a void" prototype test checks an empty report.**
   `03 Prototype/tests/stream-sf3-moveview.mjs:77-78`.
   *What is wrong:* I ran the same scenario and `rpt.money.allowances-voids` returns 0 rows. The assertion `!JSON.stringify(rep).includes('Moved to folio')` holds, but it would hold just as well if the report's rows did not carry the label. It does not cover `rpt.admin.cancelled-lines` or the bill-corrections report (brief "Must not"). The SF2B tests (`Sf2bMoveReportSqlTests`, `stream-sf2b-move`) already cover the pair, so the risk is low.
   *What right looks like:* assert `rep.rows.length === 0`, or assert that no row names the moved line ids. Better still, add a positive control: a real void in the same stay that does appear.

6. **Note: the name check is a wildcard on both sides.**
   `stream-sf3-moveview.mjs:61,65` (`\(approved by .+\)`) and `Sf3MoveViewTests.cs:77,80` (`LIKE '…(approved by %'`).
   *What is wrong:* nothing pins which name prints. Finding 2 (a raw id) would pass. The two sides also derive the name differently: the prototype takes the first part of `users.name` before " · ", and the server uses `plat.app_user.display_name`.
   *What right looks like:* pin the approver's expected display name in one test per side.

7. **Note: the contract's approval-time checks are only partly reachable, and the DONE file explains why.**
   `Sf3MoveViewTests.cs` (credit note), `SplitFolioMoveViewSqlTests.cs` (departed, limit).
   *Covered and meaningful:* the stay departs between request and approval, giving `SF_MOVE_INVOICED`. The company limit is crossed between request and approval, giving `CREDIT_LIMIT`. In both cases the approval stays Pending, no `charge_move` row exists and no reversal row exists. Both tests would fail if the approval did not plan again.
   *Not covered:* "folio invoiced while in house" (the DONE file says it cannot happen). `SF_MOVE_DISCOUNT_EXCEEDS` at the approval: its check (`SplitFolioRules.cs:282`) sums posted lines that cannot change, so I accept the DONE file's argument. `DecideCreditNote` re-plan against changed credits cannot be reached, because a second request on the same invoice is refused. The credit-note test was rewritten twice within this lane (`10ab4632`, `1e9f1fd4`). It is a new test in a new file, so no existing test was weakened. It now proves the expiry refusal at the decision, and reading the bumped `row_ver` is the correct token, not a weakening. It does not prove a re-plan; its name says "checks the request again", which overstates it a little.

8. **Note: the 200-character invoice line can cut off the words.**
   `FolioInvoiceSource.cs:57` → `SqlInvoiceStore.cs:190`.
   A charge label may be up to 200 characters. The appended `· Moved to folio B (approved by <name up to 100>)` is clipped silently at 200, so it cannot fail. On a long label the move words would be lost from the GST invoice. This is acceptable as is; it is recorded so nobody relies on the words always being present.

9. **Note for the orchestrator (contract text, not the lane).**
   `SF3-CONTRACT.md` §7 A1 and brief step 5 say "only the party split of the receivable moves (company party +590.00, guest party −590.00)" and "only the party sub-ledgers differ". In this ledger a charge voucher has no party; the payer's party appears only at settlement, as the SF2B-CAP test already records. The lane cannot assert it. Either correct the contract sentence (DONE file DEC-306 proposes the note) or plan a posting-rule change as its own item.

## Checks done and their results

- **Golden (§7 A1), checked by hand and in the tests:** before the move, A 170,000 + 15,000 = 185,000 and B 900,000 + 45,000 = 945,000. After, A 120,000 + 6,000 = **126,000**; B 950,000 + 54,000 = **1,004,000**; sum 1,130,000. The new laundry line is 50,000 at 1800 bps, tax 9,000. These are asserted exactly in `stream-sf3-moveview.mjs` (test 1), `Sf3MoveViewTests` (folio summary, `bill.charge` of the new line, `ivc.invoice.total_paise` of both invoices) and `Sf3MoveTrialBalanceTests`. Integer paise throughout, and no tax computed on a sum: the new code touches only description text.
- **Prototype loader against the server DTO:** unchanged by the lane. As the DONE file says, SF2B already sends `MovedToChargeId` / `MovedFromChargeId` / `MoveNote` / `MoveApprovedBy` (`BillingQueries.cs:24-40`), mapped in `wire.ts:64-68`, and pinned by the SF2B `sync-sf2b-move.mjs` and `SplitFolioMoveSqlTests`. The roles match: the reversal carries `movedTo`, the new line carries `movedFrom`, and both sides apply "original first" precedence for a line that was moved back.
- **On-screen statement words:** the prototype `sfMoveNote` and the server `MoveNote` agree on "Moved to folio B" / "Reversal of the move to folio B" / "Moved from folio A". They join the approver differently (" · approved by X" in the server DTO; the prototype shows it in its own UI element). That is unchanged from SF2B and outside this lane's change.
- **Mutation:** I did not re-run the server mutation. I read both mutation targets: removing `MoveText` breaks the `LIKE` asserts at `Sf3MoveViewTests.cs:77,80`, and removing `sfMoveDocSuffix` breaks `stream-sf3-moveview.mjs:61,65`. The DONE file's claims are consistent with that.
- **Scope:** files outside the §3 list are `folio.ts`, `BillingPorts.cs` and `SqlBillingStore.cs` (each a one-line or one-overload change, marked `SF3-A1`, declared in the DONE file), plus `SF-CONTRACT.md` §6 (allowed by rule 11). None of them belongs to A2 or A3. No `Hcc.slnx`, migrations lock, migration (4965-4966 unused), `FROM_MAIN`, catalogue, stylesheet, `SCHEMA`, BASE / FY26 fixture or golden file changed. No new package.
- **Line endings:** `git diff --stat` and `--ignore-cr-at-eol` both give 11 files, +702 / −3.
- **SQL:** the new transaction overload repeats the existing SELECT exactly, inside the command transaction, CRLF kept. The lock order of the move and of the approval path is stay → folio → approval.

## Light runs by this auditor

- `node tests/_one.mjs tests/stream-sf3-moveview.mjs`: 5 passed, 0 failed.
- `npx tsc --noEmit`: clean.
- A probe of the golden move printed `A: "Laundry · Moved to folio B (approved by <owner's first name>)", "Moved to folio B · Laundry"` and `B: "Laundry · Moved from folio A (approved by <owner's first name>)"`. The allowances / voids report had 0 rows. The probe script was deleted.

## Not checked

- No server test was run by me: no `dotnet build`, no `dotnet test` and no `--filter` run. The PC is shared with ETP and with the other lanes. The server counts (Billing 132, Invoices 63, Accounting 325, Integration 111, 0 warnings) and the server mutation result are the builder's claims, read from the DONE file and not from logs.
- The full `npm test` (3590) was not re-run.
- A rendered tax invoice (HTML / PDF through `SimpleInvoiceRenderer`). Only the source of the description string was read.
- Whether the 4-round concurrency test ever overlapped on this PC (finding 4).
- The prototype reason text for `SF_MOVE_DISCOUNT_EXCEEDS` against the server text (SF2B, not changed here).
- The Session 22 text nits beyond the one `SF-CONTRACT.md` phrase the lane corrected.
