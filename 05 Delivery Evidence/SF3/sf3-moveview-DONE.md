# SF3 lane A1 `moveview` — DONE

Builder: Sonnet 5.5, 17 Dec 2026. Branch `claude/sf3-moveview` (cut from `claude/sf3` = `ae11e740`), worktree `E:\Projects\HCC\worktrees\sf3-moveview`. Brief: `SF3_Briefs.md` "Brief A1"; contract `SF3-CONTRACT.md` §1, §3, §5-§8.

## What was found first (it changes the brief's step 2)

The brief and `inventory.md` section 3 note 1 say the server folio view does not send `movedTo` / `movedFrom`. **That is stale: SF2B already sends them.** `BillingQueries.GetFolioAsync` fills `FolioLineView.MovedToChargeId / MovedFromChargeId / MoveNote / MoveApprovedBy` from `bill.charge_move` (SF2B-MOVE), `clients/sync/money/wire.ts` maps them to `Line.movedTo / movedFrom / moveApprover`, and `SplitFolioMoveSqlTests.SF2B_MOVE_the_folio_read_carries_the_move_links_and_the_approver_note` pins the DTO. What was really missing was the words on the **printed documents** (tax invoice / folio print) and the tests listed in step 4-5. So step 2 needed no change; step 3 and the tests are what was built.

## What changed (files)

Prototype
- `03 Prototype/src/domain/streams/folio-split.ts` — new `sfMoveDocSuffix(s, b, l)` (block `SF3-A1`): the suffix a printed line gains.
- `03 Prototype/src/domain/reports/documents/folio.ts` — one-line call: a split stay's folio / invoice document appends the suffix to the line description. **This file is not in the contract's list for A1** (the statement text builder is here, not in `folio-split.ts`); no other lane touches it. The on-screen statement (`features/folio/modals.tsx`, `mobile/money/Folio.tsx`) already showed "Moved to / from folio X" with the approver (SF2B) and was not changed.
- `03 Prototype/tests/stream-sf3-moveview.mjs` — new, 5 tests.

Server
- `Hcc.Application/Invoices/FolioInvoiceSource.cs` — `LoadForIssueAsync` appends `MoveText(...)` to each line's description at issue (public static `MoveText`, pure).
- `Hcc.Application/Billing/BillingPorts.cs` and `Hcc.Infrastructure.SqlServer/Billing/SqlBillingStore.cs` — **smallest block, marked `SF3-A1`** (not in the A1 file list; needed because the invoice is built inside the command transaction and the existing `ChargeMovesAsync(folioId)` opens its own connection): a transaction-aware overload `ChargeMovesAsync(tx, folioId, ct)`, same SELECT as the existing one, CRLF kept.
- New tests only: `tests/Hcc.Billing.Tests/Sql/SplitFolioMoveViewSqlTests.cs` (4), `tests/Hcc.Integration.Tests/Sf3MoveViewTests.cs` (3), `tests/Hcc.Accounting.Tests/Sql/Sf3MoveTrialBalanceTests.cs` (1).
- Document: `02 Planning/agents/SF-CONTRACT.md` §6 "Known difference": the pin is in `stream-sf2b-fixes2`, not `stream-sf2b-meals20` (Session 22 nit 4).

Not changed: what a move posts, invoice numbering, the move rules, migrations (none used; 4965-4966 stay unused), permissions, any golden, `SCHEMA`, line endings (`git diff --stat` equals `--ignore-cr-at-eol`).

## The rule now in force (plain words)

On a split stay, a tax invoice (server, at issue) and a printed folio / invoice (prototype document) read:
- the **original** charge on the source folio: `Laundry · Moved to folio B (approved by <name>)`;
- the **reversal** on the source folio: `Moved to folio B · Laundry` — this is the label the move command already writes; no second suffix is added;
- the **new line** on the target folio: `Laundry · Moved from folio A (approved by <name>)`.
The name is the Manager / Owner who approved the move; if the approver is not known only the words print. A line that never moved prints exactly as before. A moved pair is still not a correction or a void (R7 unchanged; the allowances / voids report is unaffected). Golden (SF-CONTRACT golden stay, laundry A to B): folio A net 1,200.00 + tax 60.00 = 1,260.00; folio B net 9,500.00 + tax 540.00 = 10,040.00; sum 11,300.00; the laundry keeps `taxBps` 1800 on B; revenue, CGST, SGST and the receivable control are equal in the trial balance before and after.

## Tests

| Test | Side | Proves | Result |
|---|---|---|---|
| `stream-sf3-moveview.mjs` (5) | prototype | golden figures A 1,260.00 / B 10,040.00 / sum 11,300.00, laundry 18 % on B; `sfMoveNote` on original, reversal, new line with approver; printed folio of A and of B carry the words, reversal not doubled, unmoved line unchanged; no suffix on a stay without a move; pair not in allowances / voids | PASS 5/5 |
| `SplitFolioMoveViewSqlTests` (4) | server SQL | `MoveText` pure cases; **approval-time re-check**: stay departs between request and approval → `SF_MOVE_INVOICED`, approval stays Pending, nothing posted; company limit crossed between request and approval → `CREDIT_LIMIT`, nothing posted; **two companies, two moves in opposite directions at once (4 rounds)**: both finish, no deadlock, stay total unchanged, every `charge_move` row whole | PASS 4/4 |
| `Sf3MoveViewTests` (3) | server HTTP | golden stay over HTTP: folio summary A 126,000 / B 1,004,000 paise, DTO links and notes with approver, after check-out the invoice lines of A and B carry the words (and none of the wrong words); **`SF_MOVE_DISCOUNT_EXCEEDS` end to end** for Owner and Reception (refused at the request, before an approval row exists, nothing posted); **`DecideCreditNote`**: one pending request per invoice, an expired request is refused at the approval, nothing posted | PASS 3/3 |
| `Sf3MoveTrialBalanceTests` (1) | server SQL | golden stay through the real services, projected, six-column trial balance before and after the move: net balance of every account equal (1100 = 1,130,000; 2110 / 2120 = -30,000 each; 4100 = -170,000), every voucher balances; detail rows' receivable total equal | PASS 1/1 |

Counts: new tests 13 (prototype 5, server 8); all 13 pass. Start (SF2B gate figures, not re-measured on the branch): prototype 3585, server 4965 in 43 projects. End: prototype **3590** (measured); server: Billing 128 -> 132, Invoices 63 (unchanged), Accounting +1, Integration +3: Accounting 325/325, Integration 111/111 in full.

Mutation checks (disable the new rule, see the new test fail, restore, nothing committed):
- Prototype: `sfMoveDocSuffix` made to return `''` → `[SF3-MOVEVIEW] the printed folio of A prints "Moved to folio B …"` FAILS (60/61 in the filtered run), restored.
- Server: the line `description += MoveText(moves, l.ChargeId)` commented out in `FolioInvoiceSource` → `SF3_MOVEVIEW_golden_laundry_A_to_B_figures_the_links_and_the_words_on_both_invoices` FAILS at the invoice-text assertion (`Expected: 1, Actual: 0`), restored.

## Full runs

| Check | Result |
|---|---|
| `npx tsc --noEmit` | clean |
| `dotnet build Hcc.slnx` | succeeded, 0 warnings, 0 errors (run twice: after the first test files and after the corrections; the last chained build step answered exit 75 "lock busy" and was not repeated, the Billing run rebuilt the same projects) |
| `npm test` (full, four processes) | **3590/3590 passed** (916 + others; start = SF2B gate 3585, +5 new) |
| `dotnet test tests/Hcc.Billing.Tests` (full) | **132/132 passed** (128 before + 4 new) |
| `dotnet test tests/Hcc.Invoices.Tests` (full) | **63/63 passed** |
| `dotnet test tests/Hcc.Accounting.Tests` (full) | **325/325 passed** |
| `dotnet test tests/Hcc.Integration.Tests` (full) | **111/111 passed** (18 m 29 s) |
| new server classes alone | Billing 4/4, Accounting 1/1, Integration 3/3 (each class run on its own, after one correction round) |
| Mutation checks | both failed as expected, see above |

The PC was shared with ETP's tests and with the other SF3 lanes' jobs through the one lock; the full `Hcc.Accounting.Tests` and `Hcc.Integration.Tests` projects were queued (exit 75 for 8 minutes at a time) and I stopped my own queued wrapper rather than wait longer (contract: no more than 30 minutes of waiting). They are listed under NOT verified.

## What a test found (reported, nothing weakened)

1. The first trial-balance test compared the gross period movement of each account. A move is a reversal (Dr) plus an identical line (Cr), so the movement of 1100, 2110, 2120, 4100 grows by the pair while the **net balance** does not (the same reading the SF2B prototype test uses). The test now compares net balances; the rule it proves is the brief's.
2. **The brief's "company party +590.00, guest party -590.00" is not visible in the trial balance.** A charge voucher posts to the guest ledger 1100 whatever the folio's payer (the payer's party sub-ledger appears on the settlement voucher), the same fact the SF2B-CAP trial-balance test records. The test therefore asserts that the receivable control and the total of the 1100 detail rows are unchanged, and the folio split (A 1,260.00 / B 10,040.00) on `bill.charge`. If the owner wants the party split to move at the charge, that is a posting-rule change (new ledger behaviour) and not in this lane.
3. A competing credit note cannot be filed while one is pending on the same invoice (409 "already pending"), so the approval-time re-plan of a credit note against changed credits has no reachable trigger over HTTP; what can be (and is) tested is the expiry refusal at the approval. The re-plan itself is the same `CreditNoteRules.Plan` call used at the request.

## NOT verified

- `SF_MOVE_DISCOUNT_EXCEEDS` **at the approval**: not testable separately. The amounts in a stored move request cannot change (lines are append-only), so the same check cannot start failing between request and approval; it is the same `PlanAsync` call, which the departed / company-limit tests show is run again at the approval. At the request it is tested over HTTP.
- "Folio invoiced between request and approval": covered through the same refusal as "stay departed" (`SF_MOVE_INVOICED` is raised for both: departed OR any folio invoiced); a separate invoiced-while-in-house case cannot occur (an invoice is issued only after check-out).
- (Closed after the orchestrator released the PC: full `Hcc.Accounting.Tests` 325/325 and `Hcc.Integration.Tests` 111/111 passed.) The change to existing behaviour is limited to the description text of moved lines on an invoice, so the existing move / invoice tests in `Hcc.Integration.Tests` (`Sf2bMeals20Tests`, `SfInvoiceOrderTests`, `F8*`) are the ones that could notice; the gate will run them. Not run either: `dotnet test Hcc.slnx` (the gate does).
- Start counts of the lane were not measured on the branch before the first edit (the PC was in use by ETP then); the SF2B gate numbers are used as the start.
- Phone screens, the APK, real printing of the invoice PDF / HTML (only the stored invoice line text was read), a visual check of the printed folio in a browser.
- `GstSpecifiedPremisesPerfTests` not run (no tariff, night or charge lookup term was added).

## Defaults used

- Approver on the invoice text: the name of the user who approved the move; no name known → words only.
- Reversal line: keeps its own label ("Moved to folio B · Laundry") with no extra suffix, so the words never print twice.
- A line that is both the new line of one move and the original of a later move prints "Moved to folio X" (the later move), the same order as `sfMoveNote` / `GetFolioAsync`.

## For the CA

Nothing changes in tax: the moved line keeps its `taxBps` snapshot and its CGST / SGST; only the description text of an invoice line grows. The original and its reversal appear on the source folio's invoice and net to nil.

## Open questions

- Should the invoice text name the approver at all (it prints a staff name on a GST document the guest receives)? Built as the brief says ("with the approver's name where the approval is known"); the one place to remove it is `FolioInvoiceSource.MoveText` and `sfMoveDocSuffix`.
- Inventory section 3 note 1 is stale (the DTO was already sent); the orchestrator may close it.

## Shared files touched

`BillingPorts.cs`, `SqlBillingStore.cs` (marked `SF3-A1`, one overload each), `03 Prototype/src/domain/reports/documents/folio.ts` (one line), `SF-CONTRACT.md` §6 (one phrase). No `Hcc.slnx`, no migrations lock, no `FROM_MAIN`, no catalogue, no stylesheet.

## Contract paragraphs corrected

`SF-CONTRACT.md` §6 "Known difference": `stream-sf2b-meals20` → `stream-sf2b-fixes2` (the pin of the per-line cap after an unnamed credit; Session 22 nit 4a). Not touched (not my files): the stale test title "FIX6 … never above the server" in `tests/stream-sf2b-meals20.mjs` and the comment at `handlers/catalogue.ts` l. 119 (Session 22 nits 4b, 4c).

## Decisions proposed (reserved DEC-305, DEC-306)

- **DEC-305:** a moved charge prints "Moved to folio X" (original) and "Moved from folio X" (new line) on the tax invoice and the printed folio, with the approving Manager / Owner's name; the reversal keeps its own label. (Owner to confirm the approver's name on the invoice.)
- **DEC-306 (note, not a rule):** the server folio view already carried `movedTo` / `movedFrom` since SF2B; inventory note 1 closed. The party split of a move is a folio-level fact; the charge voucher posts to guest ledger 1100 whatever the payer (CAP-test finding repeated).
