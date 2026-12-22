FIX

# Fix round 8 (R7-1 … R7-5, DEC-334, migration 4990): check

Branch `claude/fix6`, range `a5bec3c6..ecd9a5ae` (27 files). Builder's report: `fix8-DONE.md`. Auditor: Opus, 22 Dec 2026 (evening). Audit only: no code or test changed. Read only: no test or probe run (the heavy-job lock was held by the merge check). Fictional data only.

Verdict **FIX** for one S2: the new paper rule in the two check-out dialogs hides the company-credit and OTA-credit settlement, so a company or OTA guest cannot be checked out on paper from any screen (R8-1). The command and the server accept it; only the screens refuse. Everything else asked holds.

## Answers

**1. R7-1 / R7-2, the desk rule.** Same rule on both sides: prototype `domain/streams/paper-invoice.ts:129` `ppCheckoutOpenOk`, server `PaperInvoiceRules.cs:67` `CheckoutOpenOk` (balance 0, or money received a whole rupee and |open| ≤ 0.50). Used by the prototype `CHECKOUT` (`handlers/folio.ts:550`, refusal words at `:572`) and the server `BillingService.cs:579-584`. At entry, a paper total equal to HCC's figure now needs balance 0 (`paper-invoice.ts:136`, `PaperInvoiceService.cs:189-194`).
- Probes P1 (whole-rupee folio, ₹0.50 short), P1b (₹0.30 over) and P2 (₹2,121.80 paid ₹2,121.40) are refused at the desk by this rule, while the guest is there. I found no order left where a stay leaves with money open and a confirmed bill, or gets stuck: the only open amount allowed is the round-off of a legal paper total, and entry then needs exactly that balance.
- Split stays: refused for paper on both sides before this rule (`PAPER_SPLIT_V1`; server `StaysCommands.cs:225`). Group member, company credit, OTA credit: the prototype command and the server apply them as before (prototype `folio.ts:552` runs them when the open amount is not a legal round-off; server applies an approved company credit before the balance check, `BillingService.cs:564`). Deposit: still must be returned first on both sides.
- The two dialogs: see R8-1.

**2. R7-3, the mark.** Prototype `Line.companyCharged` is set on both lines of the charged night (`folio-split.ts:228`), in `sfMoveRun`, which is the one path for a direct move and for a move decided through its approval. A later move copies it (`...rest`). `strPlan` reads it (`stay-rate.ts:45`). Server: `MarkCompanyChargedAsync` on the charged line and the guest's rest line (`SplitFolioService.cs:364, 374`), `CopyCompanyChargedAsync` on every move (`:363`), read in `StayRateCommands.cs:215-216`. Offline sync / replay: the client sends the command and the server marks; a replay returns the stored result (no second insert, and the insert is guarded by `NOT EXISTS`).
- Server revoke path, read closely (`StayComplimentaryService.cs:252-287`): a revoke re-posts only the nights that hold a memo row (`CompNightsAsync`). A night charged to the company has no memo (the charge path does not copy it, `SplitFolioService.cs:365`), so the revoke does not touch it and its mark stays. The nights the revoke re-posts at the memo rate are new lines with no mark, so a later rate change re-prices them. That is right and matches the prototype (probe P7 figures in the builder's test).
- See R8-2 for a new complimentary record set after a revoke.

**3. Migration 4990.** A new table with an `IF OBJECT_ID … IS NULL` guard, a key that is also a foreign key to `bill.charge`, and an append-only trigger (`CREATE OR ALTER`). Safe on a database with data (no backfill needed: DEC-328 charges exist on no database yet). No GRANT, the same style as `4984_charge_memo.sql`. In `Hcc.slnx` and in the lock (sha and out-of-order entry). It sits below 5010-5016, which a test or trial database may already have, so it applies out of order; the lock entry allows that.
- The production sync client does not carry the mark (`clients/sync/money/wire.ts` has no `companyCharged`). Today this does not matter: in sync mode the rate-change dialog sends `STAY_RATE_CHANGE` to the server and reloads (`clients/sync/lfmoney.ts:116`); no client code previews the re-post plan. See R8-3.

**4. Tests.** By reasoning, the new tests fail on `a5bec3c6`: P1, P1b and P2 were accepted there; P7 (revoke, then rate change) re-priced the charged night to ₹4,000 + ₹200; entry with balance open and a paper total equal to HCC's figure was confirmed. The dialog tests call `folioCheckoutBlockers` / `mmCheckoutChecklist` with the paper box ticked but only with balances settled by money, so they do not catch R8-1. Nothing unrelated changed: the 27 files are the ones the report names; the only older test edited is the `[FIX7]` far-open case, whose words changed with the rule.

## Findings

### R8-1 · S2 · a company-credit or OTA-credit guest cannot be checked out on paper from the screens
- Prototype `domain/streams/folio.ts:89`: with the paper box ticked and any balance, `folioCheckoutBlockers` checks only `ppCheckoutOpenOk` and skips the company-credit check that the `else` branch holds. `mobile/money/logic.ts:71-72` (the balance item is Done, but the blockers list from `folioCheckoutBlockers` is not empty) builds the phone balance item and blockers the same way. The desktop Confirm is now disabled while any blocker shows (`features/folio/modals.tsx:233`); the phone Confirm waits for `clear`.
- Example: company guest, folio ₹3,150.00, approved company credit for ₹3,150.00, an outage open. The desk ticks "Check out on paper". The dialog shows "For a paper check-out the guest pays HCC's figure ₹3,150.00 exactly … collect ₹3,150.00 more" and Confirm is disabled; the phone checklist never clears. The command itself would settle the folio to company credit and check out (`handlers/folio.ts:552-559`), and so would the server. The same holds for an OTA-paid stay (`otaCredit`). Before this round the dialog showed no blocker for this case and Confirm was enabled.
- Fix: in both helpers, a balance covered by an approved company credit (or sent to OTA credit) is not a paper blocker; use the paper rule only for what money settles. Add a dialog test with an approved company credit and the paper box ticked.

### R8-2 · S4 (owner point) · a complimentary record set again turns a charged night free
- Server `StayComplimentaryService.cs:240-249` (Set): every open posted night above ₹0 in the record's range is reversed and re-posted free, the company-charged night too. The prototype does the same on `STAY_COMPLIMENTARY`.
- Example: night charged to the company at ₹3,000 + ₹150, record revoked, then a new complimentary record approved for the stay: the company's night becomes ₹0.00 with a memo of ₹3,000. That is an approved act by a Manager or the Owner, not a rate change, so DEC-331 does not forbid it. Owner to say whether a new record may free a night already charged to the company.

### R8-3 · S4 · the sync client does not know the mark
- `wire.ts` does not read a mark, and the server folio view does not send one. Harmless today (no client preview of the plan). If a client preview of a rate change is ever added, send the mark in the folio line first.

### R8-4 · S4 · the server reads the mark only when split folios are wired
- `StayRateCommands.cs:215`: `kept` needs `split is not null`. In the production composition it is wired; a composition without it would re-price a charged night. A guard or a comment is enough.

## Open from before (unchanged)
- R7-5 first bullet (the round-off line found by its words), R7-6 (ledger 4910, CA), F6-6, F6-10, N1.
- Owner: DEC-334 is proposed and must be confirmed; R8-2.

## What I did not check
- No test, build or probe run this round (reading only). No browser or emulator: R8-1 is from reading `folioCheckoutBlockers`, `mmCheckoutChecklist` and the Confirm `disabled` expression.
- The guest-credit (Udhaar) receipt at check-out with the paper box ticked: probably blocked by R8-1 too; not traced.
- Migration 4990 applied to a copy of a database already at 5016.
