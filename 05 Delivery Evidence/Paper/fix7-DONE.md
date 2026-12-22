# Fix round 7 (owner decisions DEC-331 / 332 / 333 and audit findings F6-1 … F6-10): done

Branch `claude/fix6` (same worktree), on top of the Opus audit `fix6-AUDIT.md` (head `66db5916`). Builder: Sonnet 5.5, 22 Dec 2026. Register rows DEC-331, DEC-332, DEC-333 added (LF kept). Fictional data. No migration, no new permission. Nothing merged.

## What changed per finding

| Finding | Owner decision | What changed (prototype / server) |
|---|---|---|
| F6-1 S1 | DEC-331 | A rate change re-posts a night free only if the line was a free line (`isCompNight` read before the reversal / `n.Free`). A **charged** line on a date the record covers (a night charged to the company, and a capped pair) is left out of the plan: not re-posted, not free, same amount and GST. Free nights follow DEC-329; uncovered nights are re-posted at the new rate as before. `strPlan` + `handlers/stay-rate.ts`, `StayRateCommands.cs`. |
| F6-2 S2 | DEC-332 | Round-off line, see below. |
| F6-3 S3 | DEC-333 | "Charge the company" goes through the same cap cut as a normal night: company up to the cap, rest on folio A (`nightRestOf`), both at the full night's slab, pair tax = night tax, one GST snapshot each (server). `handlers/folio-split.ts`, `SplitFolioService.cs`. |
| F6-4 S3 | – | Server audit, request and approval text now print rupees (`Paise.ToString`: ₹3,000), never `memo 300000`. |
| F6-5 S4 | – | **Chose the server's rule** (srv1 C): the approval of a kept-free move carries the memo value (₹3,000.00). The prototype now does the same (amount = Σ |amount| + memo of free nights). |
| F6-6 S4 | – | No code change. Note: `bill.charge_move_request.also_charge_ids` also holds the word `free` / `charge` (DEC-328). The three readers (`SqlBillingStore`, `SqlSplitFolioStore` insert and `MoveRequestAsync`) skip those tokens. A column of its own at the next migration; the migration comment `4953_charge_move.sql` is old and says "comma list of discount charge ids". |
| F6-7 S4 | – | The two paper report texts (register, rounding report; prototype and server) no longer say "agree to the paisa": they say the paper total is HCC's folio total rounded to the nearest rupee, at most 0.50 apart. |
| F6-8 S4 | – | The server now sends the FO-23 day-total differences **apart** (`PaperOutageView.Totals`, a subset of `Blockers`); the client uses them whatever their words (`paperFromServer`); the words regex stays only as the fallback for an older server. Test on the client side below. |
| F6-9 | – | Tests added, see below. |
| F6-10 | – | No code change (pre-existing: the prototype move path has no company-limit guard, the server keeps it for free and ordinary moves). Left for the next split-folio round. |

## DEC-332: the round-off line (what was built, by order of events)

**The line.** Paper total minus HCC's exact folio total, at most 0.50 either way (DEC-330 already enforces that). Prototype: a `Line` of kind `adjustment`, `taxBps 0`, flag `roundOff`, label `Round-off · paper invoice <no>`. Server: a `bill.charge` of kind `correction`, no tax, same label (`PaperInvoiceRules.RoundOffLabel`), published as `ChargePosted` (kind `correction`, tax 0). Nothing in HCC's own paper figures (`ppHccFigures` / `LoadFolioAsync`) includes it, and the printed invoice lines skip it, so DEC-327 (GSTR-1 carries the paper figures as issued, with the typed round-off) is unchanged.

**Account (CA to confirm).** There is no round-off ledger in the chart. The line books through the existing mapping key `line:adjustment` → **4910 "Refunds, reversals & credit notes"** (contra revenue). It is therefore never room, service or food revenue (the voucher test asserts only `line:adjustment` moves), and the voucher balances for ±0.40, ±0.50, +0.60. If the CA wants a dedicated "Round off" ledger, it is a new mapping key plus one chart row; nothing else changes. I did not add one (it needs a chart migration the owner did not ask for).
Known side effect: the line is inside the "Adjustments & corrections" row of the closing/revenue reports (a ±0.50 amount), not in any room or other revenue figure. The room-wise report (`RoomColumn`) ignores it.

**Order of events.**
1. *Paper check-out with the bill typed at once (prototype `CHECKOUT {paper}`).* The guest pays the rounded paper total. Before the folio is judged settled, the line brings the balance (−round-off) to zero; check-out goes through, the invoice is confirmed or pending as before.
2. *Checked out on paper first, bill typed later (`paperNeeded` / server `CheckoutStay{PaperBill}` then `EnterPaperInvoice`; this is also the only order on the server).* A paper check-out may leave **up to 0.50 open** (prototype `paperNeeded`, server `SettleForCheckoutAsync(paperBill)`); an ordinary check-out still needs exactly 0. When the bill is entered the line is posted if the balance is exactly minus the round-off. The day close already holds on a Needed or Pending paper invoice, so the small open balance cannot be forgotten.
3. *Folio paid at HCC's exact figure (the guest was charged the exact amount).* No line is posted (the cash was HCC's figure); the paper total rounds on paper alone. This is the audit's old path and stays accepted.
4. *Money that fits neither* (e.g. folio .50, guest paid the lower rupee, bill typed rounded up): refused `PAPER_ROUND_SETTLE` ("the folio must be paid exactly at the paper total or exactly at HCC's figure"), nothing posted. At check-out the old message "Settle the folio exactly" applies.
5. *Reject.* The line is withdrawn with a reversal of the same words; the stay is back to "needs a paper invoice" and the balance is as before the entry. A corrected entry posts it once.
6. *Pending entry confirmed later.* The line was posted at entry (so the folio equals the paper total while it waits); confirm re-checks the total against HCC's figures without the line.
7. *Split stay:* refused for paper anyway (PAPER_SPLIT_V1).
8. *Payment after the bill is entered:* the folio is Departed, so none is taken; the balance is already 0 in the cases above.

## Tests (what would have failed before)

Prototype `tests/sync-zz-pap-fix7.mjs`, 12 tests `[FIX7]`: DEC-331 charge then rate change (folio B still ₹3,000 + ₹150, the same line, not free: audit probe A); DEC-333 cap (₹2,000 company, ₹1,000 guest, pair tax ₹150, one night, then a rate change leaves the pair untouched); under-cap one line; F6-5 approval amount; DEC-332: **pay the rounded paper total, not the folio balance, then check out** (round-down .40, round-up .60, exact figure, wrong payment refused, paperNeeded then entry, reject), each with balance 0, trial balance sum 0 and revenue by kind unchanged; F6-7 wording; F6-8 totals sent apart.
Server: `Fix7PaperRoundOffSqlTests` (4: pay rounded and enter, exact-figure and refusal, reject, voucher balance), `Sf3CompStayTests` +3 (DEC-331, DEC-333 with GST snapshots, F6-4/F6-5 text and amount). I verified the server DEC-331 test goes **red** against the old condition (one run, then restored). The prototype tests were written against the audit probes; I did not run them against the old code.

## Results

Run through the lock, committed and pushed before the long runs. Head: see the final message.

| Check | Result |
|---|---|
| `npx tsc --noEmit` | clean |
| `npm run build` | OK (5,274 KB) |
| `npm test` (4 shards, after the last code change) | **3897/3897** (was 3885: +12 `[FIX7]`) |
| `node tools/themes.mjs --check` / `node tools/rpt-catalogue.mjs --check` | up to date / up to date (128 reports) |
| `dotnet build Hcc.slnx -warnaserror` | 0 warnings, 0 errors |
| `node tools/migrations-lock.mjs` | in step (263 migrations, none added) |
| Invoices (4 new) | 141/141 |
| Billing | 181/181 |
| Stays | 116/116 |
| Reporting | 267/267 |
| Integration, filtered (Sf3CompStay 8, F8Tests2Split 9, Sf2b 44, F8dSplitMoney 6, SfGolden 3; the filter "Paper" matches no Integration test) | 70/70 |
| Accounting filtered (Sf3Move, StayComplimentary) | 2/2 |
| Groups filtered (GroupSplitFolio) | 8/8 |
| `git diff --shortstat c547dada HEAD` and `--ignore-cr-at-eol` | equal |


## Not done / judgement calls to confirm
- Round-off ledger: 4910 as built, CA to confirm or ask for a ledger of its own.
- Exact-figure case posts no line (point 3 above): owner may prefer the line always, but then a closed folio would show a ±0.50 balance.
- DEC-331 as decided: a night charged to the company is not touched by a later rate change (same line, same amount and GST). It is found by "charged line on a date the in-force record covers" (only DEC-328 can create one, because approving a record re-posts every open paid night free). Consequence to know: if the Owner later wants such a night at the new rate, he must correct it by a bill correction; there is no automatic path.
- Out of scope as told: a charged night moved back to a guest folio; check-out on paper with no outage (N1).
- Server paper totals tests and the full DEC-332 flow were run on the real SQL composition; the browser was not re-run this round (no UI change except texts).
