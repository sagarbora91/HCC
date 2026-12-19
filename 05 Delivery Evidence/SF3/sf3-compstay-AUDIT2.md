# SF3 lane C1 `compstay` — Opus re-check of fix round 1

- **Lane:** C1 compstay (complimentary stay, DEC-266; a money lane).
- **Branch:** `claude/sf3-compstay`, head `2397a9cf`.
- **What was audited:** the diff `6f6143cc..2397a9cf`, without the merge of `claude/sf3` (`bff8295a`, B2's ledger test file), so in effect `5b31719f..2397a9cf`: 19 files, +446 / −22.
- **Checked against:** my first audit `sf3-compstay-AUDIT.md` (`6f6143cc`) and the DONE file's section "Fix round 1".
- **Auditor:** Opus, 19 Dec 2026.

## Verdict: **PASS WITH NOTES**

- The blocker B1 is fixed on both twins.
- S1–S5 are fixed. Each new test fails when I remove the fix it guards; I checked this with my own mutations.
- The repaired view in migration 4985 is sound and idempotent, and the lock hash is right.
- Two points stay open; neither touches posted money:
  - R1: one small piece of the S2 fix has no test on either twin.
  - S6: the Owner-digest memo line is not built. The orchestrator has to settle it against decision D-3.

## Findings, one by one

### B1 — which record decides a night: **FIXED**
- **Server:** `SqlStayComplimentaryStore.cs:118-120` now uses `ORDER BY record_id DESC`.
  - A record is written only when a request is approved, so `record_id` order is approval order.
  - This is the same rule as the prototype's `csNightOn` (`comp-stay.ts:37-42`, the last record in log order) and the server's own `StayComplimentaryRules.NightOn`.
- **Both sequences are tested on both twins.** The server test posts its nights through the real `PostRoomNightAsync`.
  - Sequence 1: "free from tomorrow", then "stop from tonight": tomorrow is charged.
  - Sequence 2: "free tonight", "stop from tomorrow", then "free again from tonight": tomorrow is free.
- **My mutations** (back to the latest-start-date rule):
  - Prototype: 82/83; the `[B1]` test fails.
  - Server: the B1 test fails.

### Migration 4985 (note N9 of the first audit): **SOUND, IDEMPOTENT**
- **The repaired view** (`4985_stay_complimentary_view.sql:8`): it is correlated on `reservation_id` and picks `TOP (1) … ORDER BY record_id DESC`.
  - This is the rule of the night posting.
  - It no longer loses a record made before check-in, whose `stay_id` is NULL.
- **My probe** (scratch test, own database):
  - Setup: a reservation with no stay; first a 'set' record from tomorrow, then a 'revoke' from tonight that was approved later.
  - The view gives exactly one row: the revoke.
  - Running the script body (`CREATE OR ALTER VIEW`) twice more left the result unchanged. PASS.
- **Lock hash:**
  - I recomputed the SHA-256 of the file with LF line endings: `DC610727…580046004`. It equals the 4985 entry in `migrations.lock.json`.
  - `node tools/migrations-lock.mjs` (in `08 Production`): "in step (256 migrations)".
- **Editing an applied migration** (note, not a defect): `MigrationRunner.cs:220-221` stops with "checksum drift" on any database that already applied the old 4985.
  - The old 4985 exists only on this branch: `git log --all` shows only `f8490c1b` and `2397a9cf`.
  - Test databases are created fresh on every run.
  - On this PC, no other database has a migration journal that holds 4985. `dbgcomp` has no `schema_migration` table.
  - So the in-place edit is safe before release. Any private dev database built from part 1 or 2 must be rebuilt.
  - A new 4986 (the C1 range runs to 4987) would have avoided the drift entirely. Not required.

### S1 — GSTR-1 nil lines: **FIXED**
- **What the server does now:** `Gstr1Summary.cs` `IsNil` (Rs 0, 0 %, no tax) skips the line in three places:
  - the rate rows (line 105);
  - the SAC rows (line 105);
  - the Table 12 document count (line 65).
- **Table 13 is built from every invoice** (`Build`, the `docs` from `invoices.GroupBy(DocType)`). So a nil invoice stays in the INV series and in its count.
  - The new test asserts `("INV", 1)` for an invoice that holds only free nights.
  - It also checks a mixed invoice (only the charged line is reported) and an ordinary 5 % control.
- **Twin:** the server rule is the same as the prototype's `nil()` (`gstr1.ts:100-112`). The server also checks IGST, which is always 0 here.
- **My mutation** (`IsNil` always false): both tests fail.

### S2 — bundled meal plan on a free night: **FIXED for the plan line; R1 open for the late check-out slab**
- **Plan line, both twins:** a bundled plan on a free night posts as a separate food line at the restaurant slab, on the main folio's extras route.
  - Prototype: `csPlanNight`.
  - Server: `CatalogueCommands.cs:405-418`.
  - The wiring is in place: `IStayComplimentaryStore` is registered by `AddSplitFolioModule` (`HccComposition.cs:238`), and `CatalogueEndpoints.cs:26` resolves it when it builds `CatalogueCommands`. The close-night `MealPlanNightPoster` uses that same singleton.
  - **My mutations:** the server Catalogue test fails (free night stays bundled: 18 % / room); the prototype plan test fails.
- **R1 (should-fix, small; tax on a rare case): the second half of the S2 fix has no test on either twin.**
  - What it does: no bundled add-on raises the late check-out / upgrade slab of a free night that is not posted yet.
  - Code: server `BillingService.cs:206-208`; prototype `turnaway.ts:68`.
  - My mutations removed it on each side. Nothing failed: 23/23 in the server's Billing filter (all `StayComplimentary*` plus my probe), and 160/160 in the prototype's `meas-desk`, `lcoupg`, `sf2b-meals20` and `sf3-compstay` tests.
  - Missing test: an LCO on a free, unposted night with a bundled CP plan, where room + plan would cross Rs 7,500 but the room alone does not. Expect 5 %, not 18 %. One test per twin.

### S3 — bill correction of a free night: **FIXED**
- The prototype now refuses with `INVALID_TRANSITION` / `COMP_BILL_CORRECTION` (`handlers/bill-correction.ts:47-48`).
- The words are character for character the server's `StayComplimentaryRules.BillCorrectionText` (`comp-stay.ts:29` = `StayComplimentaryRules.cs:35`).
- The test has an ordinary-night control.
- **My mutation:** guard off → 1 fails.

### S4 — tests that could not fail: **FIXED**

| Rule | My mutation | Result |
|---|---|---|
| Server decision-time approver check (`StayComplimentaryService.cs:120`), i.e. my Cashier probe repeated | check removed | the new S4 test fails. With the check in place, a Cashier and a request-only approver get `COMP_APPROVER` on approve and on reject, the approval stays Pending and no record is written. The Manager control then approves. |
| Prototype locked-period refusal | check off | the `[S4]` locked-period test fails (words asserted for the day lock and the financial-year lock) |
| Prototype reversal of the capped pair's rest line | rest not reversed | the `[S4]` capped-pair test fails |
| Contract §7 room-shift golden | — | asserted by numbers on both twins: Rs 9,000.00 net, Rs 450.00 tax, three charged nights, no record, no zero-rate event |

- **Note:** the server's room-shift golden makes the move by changing `inv.reservation.room_id` directly, not through `MoveRoom`.
  - `MoveRoom` itself is covered in `Hcc.Stays.Tests`.
  - So the golden proves the billing and reader side of a room change, not the move command.

### S5 — readers from one source: **FIXED**
- **One definition on both twins:** a stay counts as complimentary in a reader when it has a POSTED free night (a live Rs 0 room line with a memo). The last approved 'set' record supplies the approver and the reason.
  - Prototype: `flash.ts:44`, `inventory-exceptions.ts:35-37`, `legacy-input.ts:21-25`.
  - Server: the readers already did this (`MeasDailyReportsB.cs:228-240` `CompSql`, Manager flash, `SqlAnalyticsInputSource`).
- **The scope matches too:** both twins take a stay whose dates touch the range and that has any posted free night; neither filters the free nights by date.
- **Twin tests of the arrival-day case:**
  - Prototype: marked but not posted → Comps 0, no exceptions row, no study row; posted → all three.
  - Server: `StayComplimentaryArrivalDayReadersSqlTests`, where Comps rises by 1 only after the night posts.
- **My mutations:**
  - Flash reads the record: 1 fails.
  - Exceptions list a stay without a posted night: 1 fails.
  - Study counts the record: 1 fails.
- **Note:** which 'set' record gives the approver is not pinned by a test. Taking the first instead of the last 'set' still passed, 83/83.
  - It only matters for a stay marked twice by different approvers.

### S6 — Owner-digest memo line: **NOT BUILT; the orchestrator must settle it against D-3**
- The builder's reason holds:
  - Today the digest's Measurement block carries only red rows, on both twins.
  - A memo line is a new kind of row, with a twin and golden updates.
- **But it is not only a design wish.** Contract §9, decision D-3, asks directly "does a complimentary stay carry a notional value in the owner's digest". The default the owner accepted is "memo value shown".
- Today the memo value appears on the folio, in the inventory-exceptions report and in the zero-rate study, but not in the digest.
- **Acceptable only if** the orchestrator records that the owner accepts the report as the place for it. Otherwise give the digest line its own small lane.
- Not a money-correctness point: nothing posted or reported is wrong.

## Notes carried from the first audit
- **N1 — LCO / upgrade on a free night:** still taxed at the slab of the agreed rate (the memo), on both twins.
  - My view is unchanged: keep it as the conservative reading and put it to the CA. The alternative, the slab of the amount actually paid, lowers tax and needs the CA's word.
- **N2:** now tested. No booking path takes a typed Rs 0 rate.
- **N3, N4, N5, N6, N7, N8, N10:** unchanged, as the DONE file lists them:
  - approval amount from `nightly_rate_paise`;
  - the prototype's reject path for a request-only role;
  - dialog words by role name;
  - company / group exposure;
  - the flash label "Comps (pending DEC-266)";
  - the 0 % room row in the server daily pack;
  - server folio-read details.
  - None of them is a money error. N8 should follow S1's rule when the daily pack is next touched.
- **New note N11 — meal-plan lines are never re-posted when a stay is marked or revoked** (neither twin does it).
  - Only the room line is reversed and re-posted, and only for a night on the open business day.
  - Case 1: a bundled plan line posted for that night before the mark stays bundled at the room slab.
  - Case 2: a free night's food line stays at 5 % after a revoke, even when the agreed rate is in the 18 % slab.
  - On the server the plan lines post at the close-night step, so the open day rarely has one. In the prototype `addNight` can post both together.
  - Narrow, the same on both twins; list it with the CA points.

## What I ran myself
**Prototype** (a scratch copy of `2397a9cf` made with `git archive`, `node_modules` linked by a junction, Node 25.9):
- `HCC_TEST_ONLY=sf3-compstay node tests/run-all.mjs`: **83/83**.
- **10 mutations, 8 caught** (1 failure each):
  - B1 record order, locked period, capped rest line, bill-correction guard;
  - flash, exceptions and study reading the record;
  - `csPlanNight` keeping the plan bundled.
- **Not caught:**
  - the late check-out slab add-on (R1): 160/160 with the `meas-desk`, `lcoupg` and `sf2b-meals20` tests added;
  - the exceptions approver being the first 'set': 83/83.

**Server** (a scratch copy of `08 Production` at `2397a9cf`, three calls through `tools/Invoke-Serialized.ps1`, SQL Server Express):
- **Baseline:**
  - `Hcc.Billing.Tests` filtered to `StayComplimentary*` + my probe: 22 green. My probe first failed on its own too-short reason text (`CK_stay_complimentary_reason`); fixed in the probe and re-run green.
  - `Hcc.Invoices.Tests` filtered to `Sf3CompStay*` + `Gstr1*`: 8/8.
  - `Hcc.Catalogue.Tests` filtered to `SF3_COMPSTAY*`: 1/1.
- **5 mutations:**

| Mutation | Result |
|---|---|
| B1 `ORDER BY from_date DESC` | fails B1 |
| Approver check off (Cashier probe) | fails S4 |
| `IsNil` off | fails both GSTR-1 tests |
| Free plan stays bundled | fails S2 |
| Late check-out slab add-on back | **nothing fails** (R1) |

**Also:**
- `node tools/migrations-lock.mjs`: in step, 256 migrations.
- My own SHA-256 of 4985: matches the lock.
- I listed the databases on `.\SQLEXPRESS` to rule out a lasting database that holds the old 4985.

## What I did not run
- The full `npm test`, `tsc` and `npm run build`. The DONE file reports 3734/3734, tsc clean and the build OK; I did not repeat them.
- The server projects in full. The DONE file reports Billing 180, Meas 227, Stays 116, Invoices 66, Accounting 331, Closing 119, Reporting 267, Catalogue 16, Integration 130.
- Configuration, Access, Platform (`MigrationLockTests`) and the other server projects.
- `GstSpecifiedPremisesPerfTests`.
- Any browser, phone or emulator look at the button and the note.
- A gate.
- I changed no product code or test in the worktree. All mutations and the probe ran in the scratch copy, which I deleted afterwards (junction removed first).
