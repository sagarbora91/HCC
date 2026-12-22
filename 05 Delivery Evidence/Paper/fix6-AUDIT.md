FIX

# Fix round 6 (DEC-328 / 329 / 330, F4 items, N2): audit

Branch `claude/fix6`, range `c547dada..70c835bc` (42 files). Builder's report: `fix6-DONE.md`. Auditor: Opus, 22 Dec 2026. Audit only: no code or test changed. Fictional data only.

Verdict **FIX**: one S1 (money lost) and one S2 (a rule that blocks check-out). Both were shown by running the prototype (probe below). The rest of the round is sound: the choice is required, the charged night is posted once with the right slab, the free night stays free on rate change, the paper total rules agree on both sides, and every F4 item is closed.

## Findings

### F6-1 · S1 · a night charged to the company turns free again on a rate change (both sides)
- Prototype `03 Prototype/src/services/mock/handlers/stay-rate.ts:35` `if(csNightOn(x,l.date))`. Server `08 Production/src/Hcc.Application/Stays/StayRateCommands.cs:242` `FreeNightRecordAsync(...) is { } compRecord`.
- Both test only "is the DATE covered by an in-force record", not "was this line free". A night charged under DEC-328 is still covered by the record, so the re-post makes it free.
- Example (run in the prototype, probe A): free night ₹3,000 moved to company folio B with "Charge the company". Folio B holds ₹3,000 + GST ₹150 = ₹3,150; stay total ₹3,150. Then a rate change to ₹4,000 (today and later). Folio B now holds ₹0.00 with memo ₹4,000; stay total ₹0.00. The ₹3,150 charge to the company is gone without anyone choosing it. The server code has the same test (read, not run).
- The only paid nights an in-force record can cover are the DEC-328 charged ones (a `set` record re-posts every open paid night free when it is approved), so this hits exactly the new feature.
- Fix: re-post free only a line that was free (prototype `isCompNight(x,l)`, server `n.Free`). A charged night re-posts as a charged night on its folio at the new rate and that night's slab (owner to confirm the new rate applies; see owner point 1).
- Test to add on both sides: charge, then rate change, then folio B still charged.

### F6-2 · S2 · a rounded paper total cannot be settled: check-out is refused (both sides)
- DEC-330 and the builder's rule "paper total within 0.50 of the folio total" (`paper-invoice.ts:20` `ppTotalAgrees`, `PaperInvoiceRules.cs:29` `TotalAgrees`). The folio keeps HCC's figures (DEC-327), and check-out needs the folio balance to be exactly 0 (prototype `handlers/folio.ts:568`, server `BillingService.cs:578`). Nothing posts the round-off on the folio.
- Example (run in the prototype, probe B): folio ₹2,121.40. The paper bill says ₹2,121 and the guest paid ₹2,121 (paper receipt entered). Balance ₹0.40. Check-out on paper with that bill: refused "Settle the folio exactly before checkout." The desk can only enter ₹0.40 that was never received (the paper shift count is then ₹0.40 short) or ask for a discount. Rounding up (₹2,122) leaves ₹0.60 paid in excess, which must be "refunded".
- The new tests hide this: `sync-zz-pap-fix6.mjs:59` pays the whole folio balance (₹x.40) by UPI before entering the rounded paper total.
- Fix (owner / CA choice, owner point 2): post the round-off as a folio line of its own (no GST, a round-off account) when the paper bill is entered at check-out, so folio = paper total; or accept a settlement difference of at most 0.50 on a paper check-out and book it to round-off. Until then the rule makes most paper check-outs fail.

### F6-3 · S3 · "Charge the company" ignores the company folio's per-night cap (both sides)
- Prototype `handlers/folio-split.ts:221-224` posts one line at the full memo on the company folio. Server `SplitFolioService.cs:330-336` the same. A normal night on a capped company folio is cut (`sfNightLines` / `SplitFolioRules.CutNight`): the company pays up to the cap, the guest folio the rest.
- Example: company folio B with a cap of ₹2,000 a night. Charged night ₹3,000 → B gets ₹3,000 + ₹150 GST. A normal night would give B ₹2,000 + ₹100 and the guest ₹1,000 + ₹50.
- Fix: post the charged night through the same cap cut, or the owner confirms that "charge" means the full agreed rate whatever the cap (owner point 3). Add a test either way.

### F6-4 · S3 · server audit and approval text show raw paise
- `SplitFolioService.cs:336` "… (was free, memo 300000)", `:338` "kept free (memo 300000)", `:404` "charge the company 300000 + GST". The prototype writes ₹3,000.00. The audit screen shows these to the Owner.
- Fix: print `new Paise(x)` (its `ToString` is ₹ with Indian grouping) or `Rules.Money`.

### F6-5 · S4 · the approval amount of a kept-free move differs between the sides
- Prototype `handlers/folio-split.ts:242`: keep free → approval amount ₹0.00. Server: the memo value (at least 1 paisa, SRV1 C). The approval row reads "· Keep the night free · ₹0.00" in the demo and "₹3,000.00" in production.
- Fix: prototype uses the memo value for a free night, as the server does.

### F6-6 · S4 · `also_charge_ids` now holds a word: safe today, fragile tomorrow
- The column has three readers: `SqlBillingStore.cs:259` (letter list) and `SqlSplitFolioStore.cs` insert and `MoveRequestAsync`. All parse by token and skip `free` / `charge`. No report, export or migration reads it. Length is fine (one word added to a 400-character list).
- Risk: the migration comment still says "comma list of discount charge ids" (`4953_charge_move.sql:39`). A future reader doing `long.Parse` on every token will fail on a DEC-328 request. Fix: note the word in the schema docs and in a comment in `MoveRequestAsync`; a column of its own at the next migration.

### F6-7 · S4 · the rounding report still says "the totals agree to the paisa"
- `03 Prototype/src/domain/reports/tax/paper-reports.ts:41` (and the catalogue text that comes from it). Since DEC-330 the paper total and the folio total may differ by up to ₹0.50. Fix: reword; optionally add a column "paper total − folio total" (today only the typed round-off line, total − parts, is shown).

### F6-8 · S4 · N2 depends on the server's wording, pinned only by a prototype literal
- `ppSplitServerBlockers` (`paper-invoice.ts`) recognises FO-23 differences by the text "<date>: paper invoices …" / "paper collections …". The server writes them at `PaperReentryService.cs:165-166`. The test in `sync-zz-pap-fix6.mjs:198` uses a typed literal, not the server text; no server test ties the two. The report says "a test pins it": only on the prototype side.
- Fix: send the two lists apart from the server (`blockers` and `totals`), or add a server test that asserts the shape.

### F6-9 · S4 · tests: what they prove and what has none
- Good: the DEC-330 tests check whole rupee, exactly 0.50 both ways, 0.51 refused, typed round-off, rupee wording with no "paise". The DEC-328 prototype tests check the amounts (₹3,000 + ₹150, 5 %), counted once, the approval carrying choice and amount. The DEC-329 tests check the new memo and one live memo row. None passes trivially.
- Weak: the dialog test is a source regex (`useState<''|'free'|'charge'>('')`). The server charge test asserts GST > 0 but not ₹150 / CGST ₹75 / SGST ₹75. The trial-balance test quoted in the report (`Sf3Move`) predates this round and does not cover a charged night.
- No test: charge then rate change (F6-1), charge onto a capped folio (F6-3), a paper check-out where the guest paid the rounded total (F6-2), a charged night moved back to a guest folio, the record revoked after a charge or a keep-free move, a correction on a charged night, a group member's folio, the server free move to a guest folio over HTTP. No test was run against the base first (the builder says so).

### F6-10 · S4 · company limit on moves: the two sides still differ (pre-existing)
- Server skips the after-move limit guard when a night is charged (`SplitFolioService.cs`, owner default "never refused") but keeps it for keep-free and ordinary moves. The prototype move path has no limit guard at all. A move that the server refuses for the limit goes through in the demo. Not new; worth a line in the next split-folio round.

## Checked and found right
- DEC-328 choice: required for a free night to a company folio, refused when blank or unknown, "charge" refused to a guest or Udhaar folio, ignored when no free night moves. Same rule and words on both sides (`SF_MOVE_COMP_CHOICE`).
- Charged night: free line reversed at ₹0 (no −0), new line at the memo, slab of that night at that rate (`gstForRoomNight` / `RoomNightAsync`), no memo, " · Complimentary" dropped; server writes one GST snapshot for it (CGST / SGST by `GstMath.Split`) and publishes `ChargePosted` with the charged amount, so the ledgers and trial balance follow. Counted once: the reversed line's memo row is skipped by every reader (live-line rule).
- The approval carries the choice (`meta.compChoice` / `ApprovalView.CompChoice`) and is re-planned at decision time; the decision is the existing single-use approval (status and version), so a second decision is refused. The idempotency key of the dialog includes the choice.
- DEC-329: covered free nights re-post at ₹0.00, GST 0, memo = new rate, on the folio that held them (`onFolio`, `fol??SF_PRIMARY`); uncovered nights at the new rate as before; closed nights untouched.
- DEC-330: whole-rupee total, |total − lines| ≤ 0.50, typed round-off = total − (taxable + CGST + SGST) and ≤ 0.50, same order and words on both sides; GSTR-1 and the register still read the typed round-off (DEC-327). The golden case (round-off 0.02, total = gross) passes unchanged. Confirm re-checks with the new tolerance on both sides.
- F4-1 (window, `paperCheckoutOffered`), F4-2 (`COALESCE(paper_date, needed_date)` and `paperEntryDate`; the booking id is the server reservation id in sync mode, so the lookup works), F4-4 (blank → −1 → refused, only 0/5/12/18/28, both sides), F4-5 (`checkoutCommand`, key `checkout:<id>:ota:paper`, phone and desktop), F4-6 (shift rows in CC-03), F4-7 (state-to-command test; no rendered click), F4-8 (year of the outage start), N2 (server gaps and blockers kept; see F6-8): all closed.

## For the owner to decide
1. A night charged to the company, then the rate changes: charge the new rate, keep the old charge, or (as built today, F6-1) make it free again?
2. DEC-330: where does the round-off go? The guest pays the rounded paper total but the folio keeps HCC's figures (DEC-327), so the folio is ₹0.01–₹0.50 off and check-out is refused (F6-2). A round-off line on the folio, or a settlement difference booked to round-off? CA to confirm the account.
3. Charge the company on a company folio with a per-night cap: full agreed rate, or up to the cap with the rest to the guest (F6-3)?
4. A charged night moved back to a guest folio becomes a ₹3,150 charge to the guest with no question. Is that right, or should it go back to free?
5. The three DEC-328 defaults still open (charge = memo value, kept-free night printed at ₹0.00 without memo, the company limit never refuses a charged night).
6. DEC-330 "lines": the builder checks both |total − Σ gross| and typed round-off = total − Σ parts (fix6-DONE §5.1). Confirm with the CA.
7. N1 (carried over): check-out on paper when no outage was ever recorded.

## What I ran
- Through `tools/Invoke-Serialized.ps1`, label `fix6-audit`, in `03 Prototype`: `node tests/_one.mjs tests/sync-zz-pap-fix6.mjs <scratch probe>`. The 21 `[FIX6]` tests passed. Probe A (F6-1) and probe B (F6-2) printed the figures quoted above. The probe lives outside the repository and was not committed.
- Server, same lock, in `08 Production`: `dotnet test tests/Hcc.Invoices.Tests/Hcc.Invoices.Tests.csproj --filter FullyQualifiedName~Fix6PaperRulesTests`: 7 passed, 0 failed (the DEC-330 and F4-4 domain rules). No other server test project was run.

## What I did not check
- No full `npm test`, no `tsc`, no build, no browser, emulator or APK.
- No integration test run (Sf3CompStay, split folio, trial balance); the server side of F6-1 and F6-3 was found by reading.
- GSTR-1, night audit and day close for a charged night; a credit note after check-out on a charged night; group block folios; revoke of the record after a move (server); printed folio and invoice of a kept-free night.
- F4-6 against the server log; N2 against a running server.
