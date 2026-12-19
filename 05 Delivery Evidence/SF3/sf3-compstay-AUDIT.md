**Verdict: FIX** (1 blocker, 6 should-fix, 10 notes)

# SF3 lane C1 `compstay` — Opus audit

Audited 19 Dec 2026 by an Opus session (audit only; no product code or test changed). Branch `claude/sf3-compstay`, head `74aca82d`; the lane's work is `ff652311..74aca82d` (73 files, +3314 / −65). Read: contract §1, §3 (C1), §5, §7 (C1 golden), §9 (D-3); brief C1 and the audit template; `sf3-compstay-DESIGN.md`; `sf3-compstay-DONE.md`; the whole diff. Checked against the owner's decisions as the orchestrator relayed them (request by anyone with billing permission, Manager / Owner approves, same step for an approver, no limit; Rs 0 / 0 % nights with a memo on folio A; no GST on Rs 0 lines; a typed Rs 0 rate refused; only the room free; late check-out / upgrade chargeable with the waiver; a mid-stay mark frees tonight and later; the company folio shows nothing).

Severities: **Blocker** = wrong money or a broken rule on a path a user can reach; **Should-fix** = the two sides disagree, or a rule has no test that can fail; **Note** = for the record or the owner / CA.

## What is right (checked, no finding)

- **Approval path cannot be bypassed.** Request needs billing (`req('billing')` / `ChargePost`); the decision needs the PERM-APR-001 cell at amount 0 on both sides, checked again at decision time (`csDecide` `handlers/comp-stay.ts:88`, `DecideAsync` `StayComplimentaryService.cs:120`; the server check is untested, S4); nobody decides their own request (generic APPROVAL `folio.ts:371`, server `:118`); one pending request per stay (`COMP_PENDING`); every rule runs again at the decision; a rejected or expired request writes nothing. The generic routes refuse the action: server `RequestAdjustment` rejects it (`IsLfMoney`, `BillingService.cs:325`), and the generic decision hands it to the lane's handler (`BillingService.cs:441`). The server rejection path also needs the approver cell.
- **RBAC.** `STAY_COMPLIMENTARY(_REVOKE)` = Owner, Manager, Reception, Cashier (`stream-rbac-matrix.mjs`), the same cells as `CHARGE` / `SF_LINE_MOVE`; no new permission, `_role-reads.json` untouched. This is not wider than the owner's rule.
- **Night posting.** A covered night = one Rs 0.00 room line, `taxBps` 0, tax 0, GST snapshot rule `COMPLIMENTARY_NIL`, memo = the agreed rate, explicitly on folio A (prototype `commands.ts:37`, server `ComplimentaryNightPosting.cs:27-46`, hooked before the bundle, the slab and the cap cut in `BillingService.cs:69`); a re-run posts nothing more (server test `part2_PostRoomNightAsync_itself…`). The agreed rate is never changed.
- **Re-post.** Already-posted open nights are reversed (both halves of a capped pair, each on its own folio) and re-posted as one Rs 0 line on A in one command / one transaction; closed-day nights are never touched. Audit scenario G (prototype): nights posted to a company folio B, then marked with scope `all` → three reversals on B, three Rs 0 lines on A, both folios at 0.00.
- **Company folio.** Scenario C: room routed to company folio B, marked, nights posted → all three on A at Rs 0; revoke → reversals of the Rs 0 lines and Rs 3,000.00 nights on B again.
- **Room move.** Scenario D: a complimentary stay moved 106 → 105 stays complimentary, the nights stay Rs 0, `stayRoomChanges` gives one change with who and why. Server `MoveRoom` keys nothing to the room (the record is keyed by reservation).
- **Ledger.** No voucher for a Rs 0 night (prototype: trial-balance period movement and live vouchers equal to the stay with no nights; server `StayComplimentaryLedgerTests`). The reversal of a charged night moves the ledgers by its own amounts.
- **Invoices.** SFQ-8 kept: a Rs 0 folio A gets its tax invoice (both sides, tested); a company folio gets no Rs 0 line.
- **Migrations 4982-4985.** Idempotent by reading and by the lane's run-twice test. In `migrations.lock.json` and `Hcc.slnx`. Append-only triggers on `gst.stay_complimentary` and `bill.charge_memo`. 4982 drops and rebuilds `CK_approval_action`, `CK_approval_scope`, `CK_approval_sod_refund` and `IX_approval_folio` around the widening of `bill.approval.action` to 24 characters. I compared each rebuilt definition with its latest earlier one (4972, 4679, 0400, 0400): identical, plus the new action. No code passes the action as a 16-character parameter any more (`SqlBillingStore.cs:374` widened).
- **Reports, no double counting.** Charged nights, ADR, room-wise "nights sold", company business room-nights and the customer average rate all keep `amount > 0` and exclude the free night. Occupancy counts it. Room-wise revenue gets a separate `compNights` column. The zero-rate study lists the stay once, under Complimentary. GSTR-1 on the prototype has no 0 % row (but see S1 for the server).
- **DEC-061.** The new money column `memo` sits in `rpt.rooms.inventory-exceptions`, whose view permission PERM-RPT-001 is held only by Owner, Manager and Accountant (`tests/_role-reads.json`). Housekeeping and maintenance never see it.
- **Built after release.** `11219b4c` holds the design note only. The build commits (`f8490c1b`, `74aca82d`) follow the owner's 19 Dec answer.
- **Line endings.** `git diff --stat` and `--ignore-cr-at-eol` agree (73 files, +3314 / −65).
- **FIT.** `mobile/money/Folio.tsx` is already on the `FROM_MAIN` list (F8).
- **Goldens.** Only the two report goldens the DONE file names changed, and only by new columns. The P2-A column count went from 7 to 8. No accounting, FY26 or server golden moved.
- **Literal words.** All `COMP_*` texts are identical on both sides (`comp-stay.ts:19-31` and `StayComplimentaryRules.cs:23-32`); the scope and locked-period texts are identical too.

## Blocker

**B1 — The server and the prototype disagree on which record decides a night: after "Make complimentary from the next night" then "Stop, tonight and later", the server still posts tomorrow free.**
`08 Production/src/Hcc.Infrastructure.SqlServer/Stays/SqlStayComplimentaryStore.cs:116-122` (`InForceRecordAsync`).
- The server picks `TOP (1) … WHERE from_date <= @n ORDER BY from_date DESC, record_id DESC`, so the record with the **latest from-date** wins.
- The prototype (`csNightOn`, `comp-stay.ts:39-44`) and the server's own `StayComplimentaryRules.NightOn` (`StayComplimentaryRules.cs:77-82`, never called by the posting path) take the **last approved record** whose from-date is on or before the night. The design note says the same ("a later request wins").

Both commands are normal Manager actions and the sequence is reachable. A Manager marks a 3-night stay with scope `next` (record `set`, from tomorrow), then stops it the same day with `today-next` (record `revoke`, from today):
- **Prototype (scenario F):** log `[set 25 Oct, revoke 24 Oct]`; all three nights post at Rs 3,000.00.
- **Server:** for 25 Oct the `set` row has the later from-date and wins, so the night posts Rs 0 with a memo after the stop was approved.

The reverse also happens: `set` today, `revoke` from tomorrow, then `set` again today. The prototype frees tomorrow; the server charges it.

Fix (one rule on both sides):
- the last record in approval order (`record_id`) among those with `from_date <= night` decides;
- i.e. `ORDER BY record_id DESC` in `InForceRecordAsync` (or call `NightOn` over `RecordsAsync`);
- the same in view 4985 (see N9);
- one test per side for both sequences.

**Confirmed on the server** (scratch probe `AUDIT-ORDER`, Hcc.Billing.Tests harness): Manager marks with `next`, then stops with `today-next`, then the nights of 24 and 25 Oct post through `PostRoomNightAsync`. Result:
- `24 Oct 300000`, but `25 Oct 0 / memo 300000`;
- `InForceRecordAsync(25 Oct)` = the `set` record.

The prototype charges both nights (scenario F).

## Should-fix

**S1 — Server GSTR-1 makes a 0 % rate row and a SAC row from the free nights; the prototype makes none.** `08 Production/src/Hcc.Domain/Invoices/Gstr1Summary.cs:97-104` adds every invoice line to `rates` and `sac`; `Table12` (line 65) also counts the nil document under SAC 996311. The prototype skips a line with bps 0, taxable 0 and tax 0 (`03 Prototype/src/domain/gstr1.ts:99-101, 112`) and its test pins "no 0 % rate row, no SAC row". There is no server GSTR-1 test. Right: skip nil lines in `Add`, `Sac` and the Table 12 document count, keep the invoice in the document series, and add a server test (nil invoice and mixed invoice, as the prototype test does). The money is not wrong, but the filed return would differ by screen.

**S2 — A bundled meal plan (CP) on a free night is taxed differently on each side.**
- **Prototype:** posts a stand-alone food line at the restaurant slab, no longer bundled (`comp-stay.ts:81-90`, `csPlanNight`; the design's CA point 3; prototype test 208).
- **Server:** `CatalogueCommands.PostMealPlanNightsAsync` (`Hcc.Application/Catalogue/CatalogueCommands.cs:405-416`) is unchanged. It still takes `RoomNightAsync(0 + add-on)` (category room, SAC 996311) and keeps the line `MealPlanLine.Bundled` on the night's folio.

The SAC differs; the rate also differs when the restaurant slab is 18 % (specified premises). There is no server test. Right: the server posts the plan line of a complimentary night as food (`gst.ChargeAsync(…, GstCategory.Food)`, separate), and a server test pins it against the prototype figure.

**S3 — Bill correction of a free night: same outcome, different code and words.**
- **Server:** refuses `INVALID_TRANSITION` / `COMP_BILL_CORRECTION` (`BillCorrectionService.cs:229-231`, tested).
- **Prototype:** reaches `blcPreview` and refuses `VALIDATION` "No room rent is billed for the night of 2026-10-24." (audit scenario A; `bill-correction.ts:45`).

The contract asks for the same reason code and text on both sides. Right: in `bill-correction.ts`, before `blcPreview`, refuse a `room-rate` change on a night whose live room line is a complimentary night (`isCompNight`) with `COMP_BILL_CORRECTION`, and add a prototype test.

**S4 — Rules with no test that can fail.** Mutations I ran (prototype; scratch copy):
- `COMP_LOCKED_PERIOD` check removed (`handlers/comp-stay.ts:40`): 71/71 still pass.
- The rest line of a capped pair not reversed on a mark (`handlers/comp-stay.ts:54`): 71/71 still pass. Only the server has a capped-pair test.

**On the server, the decision-time approver check has no test that can fail** (`StayComplimentaryService.cs:120`). The DecideApproval route has no permission check of its own (`BillingEndpoints.cs:40`), and the generic step hands the action straight to the handler. So this check is the only thing stopping a Cashier or Reception from approving someone else's request.
- The lane's narrowed-role test makes the narrowed Manager decide **their own** request. The PERM-SOD-001 refusal (FORBIDDEN) answers first, and the test accepts FORBIDDEN.
- With the check removed (scratch mutation), all 18 `StayComplimentary` Billing tests still pass, except the one hit by the other mutation. My probe `AUDIT-CASHIER` then showed a Cashier approving a Reception request: `Executed`, record written.

The code is right today; the test must make it stay right. Add a server test where a non-approver who did not file the request (a Cashier) tries to decide a Reception request: refused `COMP_APPROVER`, nothing written.

Also missing: the contract §7 room-shift golden "three nights charged Rs 9,000.00 + tax 450.00" is asserted on neither side. The prototype test only says "no Rs 0 line", and the server has no room-shift test beyond the rate-0 refusal. Contract §7 asks for these tests on both sides.

Right:
- a prototype test for the locked day / GST month / FY refusal;
- a prototype capped-pair mark test;
- the room-shift golden by numbers on both sides (one stay, three charged nights, 900000 + 45000, no zero-rate event for the old room).

**S5 — Readers disagree before the night is posted.** Records versus posted lines:
- **Prototype:** flash "Comps" (`flash.ts:44`), inventory exceptions (`inventory-exceptions.ts:34-39`) and the zero-rate study (`legacy-input.ts:20-25`, `csMemoOfStay`) read the **record**.
- **Server:** `ManagerFlashReport.DayAsync`, `InventoryExceptionsReport.CompSql` and `SqlAnalyticsInputSource.LiveStaySql` read **posted memo lines** only.

Scenario B, marked on the arrival day before close:
- prototype: flash Comps = 1, an exceptions row with nights 0 / memo 0;
- server: Comps = 0 and no row.

For an in-house stay the prototype study memo also includes the nights not yet posted, at the agreed rate. Right: pick one definition (recommended: posted complimentary nights, as the server does, plus the record for approver and reason) and make the other side follow it, with a twin test of the arrival-day case.

**S6 — The owner's digest memo line is not built.** D-3's default "memo value shown" was answered "yes". The memo is shown on the folio, the inventory-exceptions report and the zero-rate study, but not in the Owner digest the design promised (design §7 row "Owner digest"; DONE seam 7). Either build the line (`MeasurementDigest.Compose` / `DigestDrafts.cs`, and the prototype twin), or get the orchestrator to record that the owner accepts the report as the place. Should-fix only because the design and D-3 named the digest.

## Notes

**N1 — Late check-out / upgrade on a free night (my view, asked by the orchestrator).** The builder charges the service at the slab of the night's **agreed (memo) rate** (Rs 8,000 room → 18 %, Rs 3,000 → 5 %), with the existing waiver. Both twins agree: `mdNightSlab` `turnaway.ts:64-65`, `MemoOfNightAsync` + `PostUpsellChargeAsync` `BillingService.cs:187-194`. Tested both sides, with a control.
- **My view:** keep it, and list it for the CA. It is the conservative reading: it never taxes below the slab the room would have carried, it matches B2's "slab of the night's tariff" rule, and it gives the same answer as an ordinary night.
- **The other reading:** since 22 Sep 2025 the slab follows the value actually charged per unit per day. On a free night that value is only the late-check-out / upgrade amount, so a Rs 1,500 charge on a free Rs 8,000 room would be 5 %, not 18 %. This lowers tax, so it needs the CA's word, not a default. If the CA prefers it, the change is two lines (`mdNightSlab`, `MemoOfNightAsync`) and the two theory rows.
- **One gap to fix with S2:** a night not yet posted uses `rate + bundled add-on` on both sides. A bundled plan on a free night is not bundled on the prototype (S2), so that add-on should not raise the slab there.

**N2 — "A Rs 0 rate typed at booking is refused".** No booking path takes a typed rate:
- prototype `BOOK` takes the tariff or a guest's agreed rate (`> 0`, `stay-rate.ts:113`);
- server `CreateReservation` prices from a quote;
- `AmendReservation` has no rate.

So the rule holds by construction, but the DONE file does not say so and no test pins it. `COMP_USE_COMPLIMENTARY` blocks exactly Rs 0 on rate change, move and extension (both sides, tested). Rs 1 is still judged only by CTL-01. The Owner's bill correction can still set a past night to Rs 0 (Owner-approved). For the owner: the "legacy zero-rate" pattern is closed only at exactly 0.

**N3 — Approval amount and the record's memo on the server.** `PlanAsync` values unposted nights at `inv.reservation.nightly_rate_paise ?? 0` (`StayComplimentaryService.cs:178-179`). A reservation priced per night may show the approver a wrong figure, or Rs 0.01 (the `Math.Max(1, …)`). The posted lines take each night's own agreed rate (`night.Rate`), and the reports sum the line memos, so no report is wrong. The prototype has one rate per stay. Better: value the plan from `IAgreedNightRateSource`.

**N4 — Approver words differ when a non-approver decides.**
- **Prototype:** "Access denied: approve permission is required." (generic `req('approve')`, scenario E).
- **Server:** `COMP_APPROVER`, or `PERM-SOD-001` first when it is the requester's own request.

On the prototype, a role holding `approve` but narrowed off the PERM-APR-001 cell can **reject** a request (the reject path does not call `csDecide`). The server refuses that rejection. Minor; worth aligning with S3.

**N5 — The dialog says "approved in this step" by role name.** `CompStay.tsx:17` uses `user.role==='Owner'||'Manager'`, not the PERM-APR-001 cell. A narrowed Manager reads "approved in this step" but files a pending request. UI text only.

**N6 — Company / group exposure.** `GroupLedger`, `GroupEstimate.Exposure` and prototype `sfFolioExposure` still value a complimentary stay's unposted nights at the agreed rate (DONE seam 6 "belongs to lane cap"; that lane is closed). The exposure is overstated, so it errs on the refusing side; no money is lost. It needs an owner of its own in stage D or a later wave.

**N7 — Flash label.** The prototype says "Comps (pending DEC-266)" (golden-pinned) and the server says "Comps". The orchestrator's call with the golden refresh, as the DONE file says.

**N8 — The server daily pack shows a "room 0 %" GST row** with zero amounts for a free night (`DailyPackCalculator` not touched; disclosed). Harmless, but it is the same question as S1. Decide both together.

**N9 — View `gst.v_stay_complimentary_now` (4985) is unused and wrong.**
- It correlates on `stay_id`, which is NULL for a record made before check-in. NULL never equals NULL, so those records drop out of the view.
- It orders by `from_date DESC`, the B1 rule.

Nothing reads it (grep). Fix it with B1, or leave it unused and say so in the file.

**N10 — Server-mode details.**
- The folio read's log carries no request time and no approval id, so `requestedAt = approvedUtc` and `approvalId = ''` on the prototype side (`wire.ts:93`).
- The server revoke runs the D7 company-limit guard; the prototype revoke does not. This is the same asymmetry as the existing stay-rate re-post, so it is not new.

## Test quality — mutations I ran

Prototype, scratch copy of `74aca82d` (`git archive`, node_modules junction), `HCC_TEST_ONLY=stream-sf3-compstay`, base 71/71. Caught (1 test fails each):
- M2 the decision-time approver check removed;
- M3 the one-pending rule;
- M4 room change not recorded;
- M5 a reversed comp line still counted;
- M7 the free night not forced to folio A;
- M8 the invoiced check;
- M9 the revoke re-posting nothing;
- M10 flash Comps reading nothing;
- M11 the zero-rate study ignoring the record;
- M12 the status check.

**Not caught:** M1 the locked-period check; M6 the rest line of a capped pair (S4).

Server, scratch copy, through the lock:
- S2 (the locked-day check removed) is caught.
- **S1 (the decision-time approver check removed) is not caught** (S4).

## Golden (contract §7) checked by hand

- **Complimentary stay:** 3 × 300000 marked by the Manager:
  - lines 0 / 0 % / memo 300000 each; memo total 900000 (Rs 9,000.00), not in the stay total;
  - laundry 50000 at 18 % = 9000 → stay total 59000 (Rs 590.00);
  - the approval amount is 900000 (prototype test line 29; server golden test, same figures).
- **ADR control stay K:** 200000 / 1 charged night = Rs 2,000.00. Asserted.
- **Room shift:** 3 × 300000 + 3 × 15000 = Rs 9,450.00. Arithmetic right, but **not asserted** (S4).

## What I ran myself

1. Read the whole diff, both contracts' sections, brief, design, DONE; grep checks named above.
2. Prototype in the scratch copy (not the worktree): `stream-sf3-compstay` + `sync-sf3-compstay` 77/77 before mutations; 12 mutations (above).
3. Seven scenario probes in a scratch test file (never committed), scenarios A-G:
   - A bill correction;
   - B arrival-day readers;
   - C company route;
   - D move and early departure;
   - E pending request, direct mark and self-decision;
   - F record order;
   - G re-post onto a company folio.
4. Server, scratch copy, one call through `tools\Invoke-Serialized.ps1`: `Hcc.Billing.Tests` and `Hcc.Invoices.Tests` filtered to `StayComplimentary`, with two mutations and two probes (results below).

Server results (scratch copy of `74aca82d`, two calls through the lock, both exit 0; nothing in the worktree changed):

**Call 1** (mutations S1 "decision-time approver check removed" and S2 "locked-day check removed", plus probe `AUDIT-GSTR1`):
- Hcc.Billing.Tests `StayComplimentary`: 17/18 pass. Only `…COMP_INVOICED_and_a_locked_business_day_COMP_LOCKED_PERIOD` fails, so S2 is caught and **S1 is not** (S4).
- Hcc.Invoices.Tests probe: `rates = B2CS/0 %/0/2 docs; B2CS/18 %/50000/1`, `sac = 996311/0 %/0; 999712/18 %/50000` (S1 confirmed).

**Call 2** (same copy, filter `AUDIT_PROBE`):
- `AUDIT-ORDER`: 24 Oct 300000, 25 Oct 0 / memo 300000 (B1 confirmed).
- `AUDIT-CASHIER`: Executed, records = 1 (the approver check is the only lock; S4).

## What I did not run

- The full `npm test`; `npx tsc` in the worktree (the lane's tree is unchanged by me).
- The builds; any other server project in full (Stays, Accounting, Meas, Reporting, Integration, Closing, Configuration).
- `GstSpecifiedPremisesPerfTests` (the posting hook adds one indexed lookup per night; not measured).
- Any emulator or browser look at the dialog, the note or the phone sheet.
- The known red `LcoUpgLedgerTests` (lane B2) and the timing-sensitive `Concurrent_changes…` were not looked at.
