# SF3 lane A1 `moveview`: Opus re-check of the fix round

- Branch `claude/sf3-moveview`, range audited `58e62cbe..02ed1367` (commits 7af87017, 6ac984a6, eab290d1, 1ab4b4f7, 02ed1367).
- First audit: `sf3-moveview-AUDIT.md` (verdict FIX).
- Auditor: Opus, audit only; no code or test changed. Date 18 Dec 2026.

## Verdict: **PASS WITH NOTES**

The must-fix is closed: the three printed surfaces now use one wording, and the same literal strings are pinned on both sides. Findings 2, 3, 5, 6 and 7 are closed. Finding 4 is mostly closed; two weaknesses stay as notes. Finding 8 is accepted as a note, as the orchestrator decided. The four new notes below are low and none blocks the merge.

## Findings 1-8: closed or not

| # | First audit | Status | Evidence |
|---|---|---|---|
| 1 | MUST-FIX: printed words differ between the prototype and the server | **Closed** | See section 1 below. |
| 2 | Raw user id printed when the approver is unknown | **Closed** | `folio-split.ts:243`: the `?? n.approver` fallback is gone. An unknown id gives `undefined`, so only the words print. The new prototype test (`stream-sf3-moveview.mjs:70-77`) sets `moveApprover='u-unknown-99'`. It asserts `Laundry (Moved to folio B)` and that the id appears nowhere. The server unit test covers the no-name case on the original and on the reversal (`SplitFolioMoveViewSqlTests.cs:92-93`). |
| 3 | The trial-balance test does not prove the move reached the ledger | **Closed** (by reading; not run here) | See section 3 below. |
| 4 | The concurrency test is weak | **Mostly closed**: two parts stay as notes N2 and N4 | See section 4 below. |
| 5 | The voids-report test checked an empty report | **Closed** | `stream-sf3-moveview.mjs:84-93`: `rows.length === 0` for the moved pair. A real `DISCOUNT` on the same stay appears (`>= 1` rows), and the pair still does not. I ran it: it passes. |
| 6 | The approver name was a wildcard | **Closed**, with note N3 | Prototype: the literal `approved by Sagar`. Server Integration: reads `display_name` of `bill.charge_move.approved_by` and asserts `"Sagar (Owner)"` (`Sf3MoveViewTests.cs:78-79`), then counts the three invoice lines with that name, exactly one each. Server unit: literal `Sagar`. |
| 7 | The credit-note test name claimed more than it proved | **Closed** | Renamed `..._DecideCreditNote_refuses_an_expired_request_and_posts_nothing_one_pending_request_per_invoice`. The name now says what the body proves. The re-plan against changed credits is still unreachable (one pending request per invoice), and the DONE file says so. |
| 8 | The 200-character clip can cut off the move words | **Not closed: accepted** | No code change. The DONE file (Fix round, row 8) records it as accepted. The new format adds 2 characters (` (` … `)` instead of ` · `), so the risk is the same. Still a note, not a blocker. |

### 1. One wording on all three surfaces

I compared the three code paths line by line.

- **Server folio print (unchanged).** `DocumentBuilders.cs:85` builds `{Label} ({MoveNote})`. `MoveNote` comes from `BillingQueries.cs:20,36-38`: `Moved to folio X` / `Reversal of the move to folio X` / `Moved from folio X`, plus ` · approved by {name}` when a name is known.
- **Server tax invoice (new).** `FolioInvoiceSource.MoveText` (`FolioInvoiceSource.cs:67-74`) returns ` (` + words + ` · approved by {name}` + `)`. It uses the same three words, the same order of roles (original, then reversal, then new line), and the same rule for a missing name (`ApprovedByName is { Length: > 0 }`).
- **Prototype document.** `sfMoveDocSuffix` (`folio-split.ts:241-245`) returns `` ` (${n.text}${who?` · approved by ${who}`:''})` ``. `n.text` comes from `sfMoveNote`, which uses the same three words. The reversal no longer returns `''`.
- **The reversal label.** It is `Moved to folio B · Laundry` on both sides: server `SplitFolioService.cs:298`, prototype move command. So all three lines read alike on all three surfaces:
  - `Laundry (Moved to folio B · approved by X)`
  - `Moved to folio B · Laundry (Reversal of the move to folio B · approved by X)`
  - `Laundry (Moved from folio A · approved by X)`
- **Unchanged files.** `git diff --stat ae11e740..02ed1367 -- "08 Production/src/Hcc.Reporting" "08 Production/tests/Hcc.Reporting.Tests"` is empty. So `DocumentBuilders.cs` and `Sf2bMeals20StatementTests.cs` are unchanged over the whole lane.

Where the literal strings are pinned:

| Line | Prototype (`stream-sf3-moveview.mjs`) | Server unit (`SplitFolioMoveViewSqlTests.cs`) | Server golden (`Sf3MoveViewTests.cs`, `ivc.invoice_line`) |
|---|---|---|---|
| original | `Laundry (Moved to folio B · approved by Sagar)` (:62) | ` (Moved to folio B · approved by Sagar)` (:87) | `Laundry (Moved to folio B · approved by Sagar (Owner))` (:81) |
| reversal | `Moved to folio B · Laundry (Reversal of the move to folio B · approved by Sagar)` (:63) | ` (Reversal of the move to folio B · approved by Sagar)` (:88) | `Moved to folio B · Laundry (Reversal … · approved by Sagar (Owner))` (:82) |
| new line | `Laundry (Moved from folio A · approved by Sagar)` (:66) | ` (Moved from folio A · approved by Sagar)` (:89) | `Laundry (Moved from folio A · approved by Sagar (Owner))` (:84) |

The builder's mutation check (DONE, Fix round) is consistent with these pins. Changing `· approved by` to `- approved by` fails the prototype test, the server unit test and the golden. I did not repeat the server half.

What is still only matched by reading the code: no server test pins the **folio print** (`DocumentBuilders.Folio`) with an approver name. That is note N1.

### 3. The trial-balance proof

`Sf3MoveTrialBalanceTests.cs:127-134` now asserts, for each of 1100 / 4100 / 2110 / 2120, that the period's gross debit and gross credit each grew by exactly the pair: 59,000 / 50,000 / 4,500 / 4,500 paise. The net checks are kept.

- If the move never reached the ledger, both differences are 0, and the test fails.
- If only the reversal or only the new line were projected, one side grows and the other does not, and the test fails.
- If the pair were projected twice, the difference is 2 × pair, and the test fails.

The redundant assertion and the two unused detail reads are removed. The figures match the golden: laundry 500.00 at 18 % = 590.00, CGST 45.00 and SGST 45.00.

I did not run this test. The builder reports `Hcc.Accounting.Tests` 325/325.

### 4. Concurrency

- **The main test** now asserts `["Moved","Moved"]`. A refusal or a deadlock victim throws, and the test fails. A new query, `WholeMovesAsync`, joins the original, the reversal (`reverses_charge_id` = original) and the new line (on `to_folio_id`), and expects exactly 2 rows. The test is renamed to say "serialised by the stay lock", which is what it proves. It still cannot show that the two calls overlapped. That is now stated honestly in the name and the comment.
- **The new wait test** (`SplitFolioMoveViewSqlTests.cs:193-213`). A second connection takes `UPDLOCK, HOLDLOCK` on every `bill.folio` row of the stay. `LockStayAsync` first takes `UPDLOCK, HOLDLOCK` on folio seq 1 (`SqlSplitFolioStore.cs:104`). U locks conflict with U locks, so the move blocks at the first lock it takes, which is the stay lock. The test asserts that the move has not finished after 2 s, then commits and expects `Moved` within 25 s and one whole move row.
  - **Can it hang?** No. The move's SQL command times out at 30 s. `WaitAsync(25 s)` bounds the final await. If an assertion fails, `await using` disposes the holder's transaction, which rolls it back, and its connection. Nothing is left waiting.
  - **Can it flake?** Not in the direction that fails good code: the move is blocked well inside the 30 s timeout.
  - **Can it pass for the wrong reason?** Yes: "not finished within 2 s" would also hold on a heavily loaded PC where the move is merely slow. The test does not show the move was waiting on a lock. See N2.
- **Not done:** two `DecideApproval` calls in opposite directions. The DONE file says so and gives the reason (same stay lock, no new path). By reading `SplitFolioService.cs:374-378`, `DecideAsync` takes the stay lock first, as `MoveAsync` does. I accept that, but the approval path is still untested. See N4.

## New notes (all low, none blocks the merge)

**N1. The server folio print is not pinned with an approver.**
- Where: `08 Production/tests/Hcc.Reporting.Tests/Documents/Sf2bMeals20StatementTests.cs:42`.
- What is wrong: it pins `Laundry (Moved from folio A)` with no name. The `· approved by X` part on the folio print is equal to the invoice text only by reading `BillingQueries.cs:20` and `DocumentBuilders.cs:85`.
- What right looks like: one row in a lane-owned Reporting test with `MoveNote = "Moved to folio B · approved by Sagar (Owner)"`, asserting the cell `Laundry (Moved to folio B · approved by Sagar (Owner))`. Adding it to the existing SF2B test would edit an SF2B file. Optional.

**N2. The wait test proves "slower than 2 s", not "blocked".**
- Where: `SplitFolioMoveViewSqlTests.cs:208`.
- What right looks like: while the holder is open, read `sys.dm_exec_requests` and assert a `LCK_M_%` wait whose `blocking_session_id` is the holder's `@@SPID`.
- A side effect worth knowing: the holder's `HOLDLOCK` takes a key-range lock on the stay's `bill.folio` rows. For up to about 2 s this may also delay an insert into `bill.folio` by another test class that runs at the same time against the same database. It cannot hang. Optional.

**N3. Neither side proves that the approver, not the requester, is named.**
- Where: the prototype `moved()` (`stream-sf3-moveview.mjs:31-35`) and the server golden (`Sf3MoveViewTests.cs:39`).
- What is wrong: in both, the Owner requests the move, so it is approved by the same user. A bug that printed the requester's name would still pass.
- What right looks like: one case on each side where Reception or a Manager asks, the Owner approves, and the printed name is the approver's. Low; the code reads the approver in both places (`sfMoveNote` → `moveApprover` / `approvals[].approver`; `ChargeMoveLink.ApprovedByName`).

**N4. The approval path under concurrency stays untested.**
- What is wrong: two `DecideApproval` calls in opposite directions are not exercised. The DONE file says so, so its claims are not overstated.
- Kept for the record; no action needed before the merge.

## Builder's point: `Sagar` (prototype) and `Sagar (Owner)` (server)

I see no reason this must be one string before the merge.

- **Only the server issues the tax invoice.** The prototype document is a demo print, and the server owns the legal document.
- **On a synced stay**, the prototype takes the approver from the wire (`wire.ts:68`, `moveApprover = protoUserId(moveApprovedBy)`). It then prints that user's prototype `name` cut at ` · `. Whether that equals the server's `display_name` depends on how users are synced. I did not check this.
- **If the id is not in `s.users`**, the prototype now prints the words alone (finding 2), and the server prints the name. The words, the folio letter and the format still agree; only the name part can differ.
- **Recording it in the contract** is the right step, as the orchestrator plans.
- **Whether a GST invoice should carry the role in brackets** (`Sagar (Owner)`) is the owner's call under DEC-305 ("Owner to confirm the approver's name on the invoice"). Ask it there.

## Scope, goldens, line endings

- **Files.** The fix round touches 7 files, all lane-owned: `folio-split.ts`, `stream-sf3-moveview.mjs`, `sf3-moveview-DONE.md`, `FolioInvoiceSource.cs`, `Sf3MoveTrialBalanceTests.cs`, `SplitFolioMoveViewSqlTests.cs`, `Sf3MoveViewTests.cs`. Nothing else changed.
- **Goldens.** No golden or fixture file changed. `sf-golden.fixture.json` is read only.
- **Migrations, paise, tax.** No migration. No money or tax code changed; only text and tests.
- **Line endings.** `git diff --stat` and `git diff --stat --ignore-cr-at-eol` agree (7 files, +151/−66). Every one of the 7 files is all-CRLF before and after; I counted CR lines against total lines per file.

## Runs (light only, this PC under shared load)

| Check | Result |
|---|---|
| `npx tsc --noEmit` (03 Prototype, head 02ed1367) | clean, exit 0 |
| `node tests/_one.mjs tests/stream-sf3-moveview.mjs` | 6 passed, 0 failed |

## Not checked

- **No server build or `dotnet test`.** The server counts in the DONE file (Billing 133, Invoices 63, Accounting 325, Reporting 262, Integration 111) and the server half of the mutation check are the builder's claims. The new wait test and the gross-pair asserts are judged by reading only.
- **Full prototype `npm test`** (builder: 3591/3591) was not re-run.
- **Rendered output:** no tax invoice PDF or HTML, and no screen.
- **User sync:** how users are synced to the production page, so whether the prototype and server names agree on a synced stay.
