# Fix round 8 (re-check findings R7-1 … R7-4, R7-5 second bullet, missing tests): done

Branch `claude/fix6`, same worktree, on top of the Opus re-check `fix7-RECHECK.md` (head `a5bec3c6`). Builder: Sonnet 5.5, 22 Dec 2026 (evening). Fictional data. **One migration: 4990** (see R7-3). Register row DEC-334 added (LF kept), status "Proposed (orchestrator default, owner to confirm)". Nothing merged.

## What changed per finding

| Finding | What changed |
|---|---|
| **R7-1 / R7-2** (S1, S2) | One pure rule per side: a paper check-out may leave an open balance `b` on a folio of HCC total `H` only when `b = 0`, or when the money received `H − b` is a whole rupee amount **and** `|b| ≤ 0.50`. Prototype `ppCheckoutOpenOk` / `ppCheckoutOpenText` (`domain/streams/paper-invoice.ts`); server `PaperInvoiceRules.CheckoutOpenOk` / `CheckoutOpenText`. Used by: prototype `handlers/folio.ts` (`paperOpen` and the refusal), server `BillingService.SettleForCheckoutAsync(paperBill)`. Everything else is refused at the desk while the guest is there, in rupees ("collect ₹0.50 more", "refund ₹0.30"; no "paise"). So a whole-rupee folio with any open balance, and a .80 folio paid .40, are refused (probes P1, P1b, P2). At entry (`ppPostRoundOff`, `PostRoundOffAsync`) the case `r = 0` now also needs balance 0, else `PAPER_ROUND_SETTLE`. Kept: a folio settled at HCC's exact figure with a rounded paper total posts no line. |
| R7-1/2 dialogs | Desktop `CheckoutModal` and phone `MmCheckout` follow the rule: `folioCheckoutBlockers(…, paper)` and `mmCheckoutChecklist(…, paper)` take the paper box; with it ticked the balance item is Done for a legal open amount (hint: "the rounding is posted when the bill is entered") and shows the rupee words otherwise; the desktop Confirm is disabled while a blocker shows, the phone Confirm already waits for every item Done. Without the paper box the old rule. |
| **R7-3** (S2) | DEC-331 now goes by the line's **own mark**, not the date or the record. Prototype: `Line.companyCharged` (set on the charged night and the rest line of a capped pair; `strPlan` leaves a marked line out; a move copies it with `...rest`; optional field, old saved state loads). Server: **migration 4990** `bill.charge_company_charged(charge_id PK)`, append-only trigger; marked when a free night is charged (and the guest's rest line), copied when the line is moved (`CopyCompanyChargedAsync`), read by `StayRateCommands` (`CompanyChargedAmongAsync`) to leave it out of the re-post plan. A revoke does not change what the line is; the nights a revoke itself turned into charged nights carry no mark and are re-priced as normal. `migrations-lock` appended with `--accept-out-of-order` (4990 is below the paper range 5010-5016, as you named it; nothing applied anywhere), added to `Hcc.slnx`. |
| R7-4 | The two comments (`handlers/stay-rate.ts`, `StayRateCommands.cs`) now say the night is not re-posted at all. |
| R7-5 second bullet | The reject reversal of the round-off line is dated the business date on the server too (the prototype already did); asserted by a server test. First bullet, R7-6, F6-6, F6-10 untouched. |
| R7-7 | Tests, below. |

## Tests (each fails on the old code: probes P1, P1b, P2, P7)

Prototype `tests/sync-zz-pap-fix8.mjs` (10 `[FIX8]`): the pure rule (all probe figures), P1 and P1b at the desk (collect / refund words, stay stays in house), P1b at entry, P2, the 0.50 boundary both ways (x.50 folio paid at the rupee below and above: line −0.50 / +0.50, balance 0), reject then corrected entry = exactly one live round-off line (line, reversal, line), the two dialogs' blockers and the phone checklist, P7 (charge one night, revoke, rate change: the company's night keeps ₹3,000 + ₹150, the revoked nights re-priced), the mark surviving a later move and the capped pair never re-priced, old state without the mark. One older test (`[FIX7]` paperNeeded far-open case) now expects the desk's rupee words instead of the generic message.
Server: `Fix8PaperCheckoutRuleSqlTests` (6: P1 + P1b, P2, entry-time settle, the 0.50 boundary both ways with reject and one live line and the reversal date, the pure rule, `CapTaxMismatch` guard), `Sf3CompStayTests.FIX8_R73…` (charge, revoke, rate change: ₹3,000 kept, mark row exists, move to the guest folio copies the mark, second rate change leaves it), `PaperReentrySqlTests` now asserts `Totals` (F6-8) is the FO-23 difference list alone and a subset of `Blockers`.

## Results

Run through the lock, committed and pushed before the long runs; temp files on E: (C: had filled up; the first attempt at the server runs died for lack of space, not for a code fault, and was rerun).

| Check | Result |
|---|---|
| `npx tsc --noEmit` | clean |
| `npm run build` | OK (5,275 KB) |
| `npm test` (4 shards) | **3907/3907** (3897 before; +10 `[FIX8]`) |
| themes check / catalogue check | up to date / up to date (128 reports) |
| `dotnet build Hcc.slnx -warnaserror` | 0 warnings, 0 errors |
| `node tools/migrations-lock.mjs` | in step, 264 migrations (4990 added) |
| Invoices | 147/147 |
| Billing | 181/181 |
| Stays | 116/116 |
| Reporting | 267/267 |
| Integration, filtered (Sf3CompStay 9, F8Tests2Split 9, Sf2b 44, F8dSplitMoney 6, SfGolden 3, FIX8 1) | 72/72 |
| Accounting filtered (StayComplimentary) | 1/1 (Sf3Move passed 1/1 in the earlier run) |
| Groups filtered (GroupSplitFolio) | 8/8 |

## Not checked / judgement calls
- `CapTaxMismatch` on the charge path: with whole-rupee caps and the legal slabs (multiples of 1 %) the pair's tax always equals the night's tax (a whole-rupee cap has an exact tax), so the guard cannot be reached through the HTTP path with real data. The test shows the guard with an injected tax function and that the golden cut holds; the charge path calls the same `SplitFolioRules.CutNight` as a normal night.
- Server P7 asserts the charged night after a revoke; the "revoke-charged nights re-priced" half is proven in the prototype only (the integration fixture has a single posted night).
- No browser or emulator run this round (dialog logic tested through `folioCheckoutBlockers` / `mmCheckoutChecklist`, the Confirm `disabled` expression read, not clicked).
- Server words print plain rupees ("collect 0.50 more", the existing `Rules.Money` form); the prototype prints "₹0.50" (the app's money format).
- Owner/CA points unchanged: DEC-334 proposed; ledger 4910 (R7-6).

## R8-1 (prototype screens only; command and server unchanged)

Fault (from `fix8-CHECK.md`): with the paper box ticked, `folioCheckoutBlockers` used only the DEC-334 rule and skipped what the CHECKOUT command settles first (approved company credit, OTA credit, guest credit), so the phone never cleared and the desktop Confirm stayed disabled.

Fix: new pure helper `folioCreditSettles(s,b,balance,ota)` (`domain/streams/folio.ts`) = exactly the command's order for a balance above 0: approved company credit for this balance and folio version, else OTA credit when the dialog ticked it, else an approved guest credit for this balance and version. With the paper box ticked `folioCheckoutBlockers(…, paper, ota)` adds the DEC-334 words only when none of them settles the balance; `mmCheckoutChecklist(s,b,paper,ota)` takes the same and its balance detail now says "Approved company credit covers the balance" / "Paid by the channel: the balance moves to its receivable" / "Approved guest credit covers the balance". Both dialogs pass `ota.on`. Without the paper box nothing changes. Udhaar guest credit traced: the command runs it for any balance above 0 (`gcrCheckout`), so the helper treats an approved guest credit the same; its own refusals (a guest with no credit account) still come from the command.

Tests (`sync-zz-pap-fix8.mjs`, +5, now 15): approved company credit (desktop and phone clear, command departs); pending, and approved-then-stale (a charge added) stay blocked; OTA ticked clear / not ticked blocked; 0.50 short in cash still blocked with the rupee words; one test runs the helper, the phone checklist and the real CHECKOUT command over 11 states (company approved / pending / none, whole folio exact / 0.50 short / 0.30 over, .40 paid below / unpaid, .80 paid .40 / next rupee) and requires them to agree.

Run (temp on E:, label fix8): `tsc` clean; `sync-zz-pap-fix8` 15/15; the other files that call the helpers (`stream-mobile-money`, `sync-zz-pap-fix4`, `-fix6`, `-fix7`) 46/46. Not run: the full `npm test` (the gate runs it on the merged head), no browser. R8-2, R8-3, R8-4 untouched.
