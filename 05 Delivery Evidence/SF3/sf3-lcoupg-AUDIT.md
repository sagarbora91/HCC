FIX

# SF3 lane B2 `lcoupg` — Opus audit (money lane)

Branch `claude/sf3-lcoupg`, head audited `d5b1d773`, base `7ae003ff` (25 files, +1362 / −35). Auditor: Opus, 19 Dec 2026. No product code or test was changed; the only output is this file.

**Plain verdict.** The slab rule itself is right and the twins agree on the goldens to the paisa. The 18 % "other services" path is gone on both sides, and the empty fee master refuses with the same words. **One blocker:** a paid late check-out does not count as the stay's late-check-out decision. At check-out the desk is then asked for the LF A6 half-day charge as well, so the guest pays twice for the same lateness. That was already true on the prototype; this lane makes it reachable on the server for the first time. There are also five should-fix items and several notes.

## Findings

### 1. Blocker — paid late check-out + the check-out half-day = the same lateness billed twice (the normal flow)
Files: `08 Production/src/Hcc.Application/Stays/DeskFieldService.cs` lines 153–159 (`EnsureLateDecisionAsync`) and 172–183; `03 Prototype/src/domain/streams/desk-fields.ts` line 175 (`deskLateDecided`) and `services/mock/handlers/desk.ts` lines 41–54; the lane's guard `MeasUpsell.cs` `HalfDayPosted` / `meas-desk.ts` line 115.
The lane's guard blocks a paid LCO **after** the half-day line is posted. That order is rare: the half-day is decided at check-out (or by `PostLateCheckoutCharge` once the stay is past due-out), and after check-out the folio is closed anyway. The common order is the other way round, and it is not guarded:
1. The desk records a paid LCO2 at 18:00. The line posts on folio A.
2. The guest checks out at 18:30. The stay is past due-out + grace, and `LateDecisionAsync` is still null, because a paid LCO never calls `SetLateDecisionAsync`. Check-out therefore refuses until the desk chooses `half-day` or `waived`.
3. Reception cannot waive (PERM-APR-001), so it chooses half-day. The guest is billed the paid LCO **and** the half-day.

The prototype behaves the same way: `deskLateDecided` looks only at the `late-half:` / waived line ids.
How confirmed: code reading on both sides. No test covers "paid LCO, then check-out past grace". The DONE file lists the issue as open point 2 and leaves it unchanged.
Fix expected: a live (not reversed) paid LCO line counts as the stay's late-check-out decision on both sides. On the server, record `SetLateDecisionAsync(stay, "paid")` in the same transaction as the paid LCO, or have `EnsureLateDecisionAsync` / `PostLateAsync` treat a live `LCO1·`/`LCO2·` line as decided. On the prototype, add the same check to `deskLateDecided`. Check-out then asks nothing more. A manual `PostLateCheckoutCharge` half-day after a paid LCO is refused with the lane's wording, reversed. Tests on both sides:
- paid LCO then check-out past grace: no half-day asked or posted;
- paid LCO reversed, then check-out: the half-day is asked again.

### 2. Should fix — a night with a bundled meal plan: the charge and the night take different slabs
Files: `MeasUpsell.cs` `NightTariff` (only `ChargeKind.Room` lines); `turnaway.ts` `mdNightTariff` (`kind==='room' && !planCode`). Compare with how the night itself is taxed: `BillingService.cs` lines 66–68 (`gst.RoomNightAsync(..., rate + bundled)`) and prototype `catalogue.ts` lines 172–184 (a bundled plan gives the night the slab of room + meals).
Example: a CP stay at Rs 7,000.00 with a bundled Rs 600.00 plan. The **night** is taxed at **18 %**; the paid LCO on that night is taxed at **5 %**. The brief says the line takes "the room's slab for that night … via the same helper the room night uses". The night's slab is 18 %, so this is a 13-point under-charge of GST in that case. The twins agree with each other, so the tests cannot see it. The builder chose this on purpose (DONE §4 point 2, §11 last bullet) and sent it to the CA. The brief, however, already settles which slab: the night's.
Fix expected: take the slab from the **night's own live room line** (`taxBps` of the line(s) for that date — a capped pair carries the full-night slab on both lines, and a re-posted night carries its new slab). Fall back to `RoomNightAsync(rate + bundled)` / `gstForRoomNight(rate + plan add-on)` only when the night is not posted. This also removes the separate "tariff" sum and its edge cases. Test: CP Rs 7,000 + Rs 600 bundled → LCO at 18 % on both sides. Keep the CA question open on the composite-supply rule itself.

### 3. Should fix — which night: the planned last night is used instead of the night actually departed, and the server fallback uses the headline rate
Files: `MeasUpsell.cs` `Night` (LCO = `departure − 1`) and `BillingService.cs` line 179 (`ReservationNightlyRateAsync` = `inv.reservation.nightly_rate_paise`); prototype `turnaway.ts` `mdUpsellNight` and `mdNightTariff` (fallback `b.rate`).
* **Early departure.** A guest booked for 3 nights leaves after night 1, late. When the LCO is recorded, `departure` is still the planned date, so the "last night" is night 3. Night 3 is not posted, so the tariff falls back to the stay's headline rate instead of night 1's posted line. With per-night rates or a re-posted night 1, the slab can be wrong. For a late check-out the night being departed is `business date − 1`, clamped into the stay. That figure is posted in every normal case.
* **Fallback on the server.** It reads the reservation's single `nightly_rate_paise`. Night posting uses the agreed rate **of that night** (`IStayNightSource` / `inv.reservation_night`). For an upgrade on arrival day, before night audit, the fallback is the common path and can differ from the rate night 1 will post at.
* **Twin difference.** The server refuses when there is no rate ("This stay has no agreed rate for that night…"); the prototype never refuses (DONE §5.1).

Fix expected: LCO night = `min(departure − 1, businessDate − 1)`, clamped to ≥ arrival. Fallback = the agreed rate of that night plus the bundled add-on (the same inputs as `PostRoomNightAsync`), the same on both sides. Tests: early departure with differing night rates; upgrade on night 1 with a per-night agreed rate different from the headline rate.

### 4. Should fix — the half-day guard differs between twins
`03 Prototype/src/services/mock/handlers/meas-desk.ts` line 115 checks only that a line with id `late-half:<booking>` **exists**. The server's `HalfDayPosted` (`MeasUpsell.cs` lines 74–79) requires a **live** service line labelled `Late check-out · half day` (not reversed). After the half-day line is reversed, the prototype still refuses and the server posts. The two sides also detect it differently: the prototype by line id (its half-day line is kind `room`), the server by label (kind `service`). The prototype test injects the line by hand with `structuredClone` rather than through the desk command.
Fix expected: the prototype ignores a reversed half-day line, as the server does. Add a test on both sides with a reversed half-day line. This becomes part of the fix for finding 1.

### 5. Should fix — migration 4976 is not idempotent
`08 Production/database/migrations/4976_meas_extra_log_charge.sql` line 3: a bare `ALTER TABLE … ADD`. A second run fails ("column names must be unique"). SF3-CONTRACT rule 4 requires idempotent migrations. Migration 4920 sets the same bad precedent, but that is no reason to repeat it. The `Hcc.slnx` line was also added **inside the `SF3-PAYCORRECT` block** (lines 412–416), not in a block of its own (shared-file rule).
Fix expected: `IF COL_LENGTH('meas.booking_extra_log','charge_id') IS NULL ALTER TABLE …` (one guard per column, or one around both), and a `<!-- SF3-LCOUPG -->` block in `Hcc.slnx`. The lock hash must then be refreshed with `--add`. Optional: an FK from `charge_id` to `bill.charge`.

### 6. Should fix — tests whose fixtures match the happy case
* My own mutation: the prototype `mdNightTariff` returning `b.rate` always, ignoring the posted lines. Only **1 of 81** filtered tests fails (the which-night test). The capped-night and re-post tests pass under that mutation. Their fixtures set `b.rate` equal to the posted night (`STAY_RATE_CHANGE` also rewrites `b.rate`, and the capped fixture's `rate` is the pair sum). They therefore prove "pair sum" and "live line" only against a rule that reads the posted lines; they do not show those lines are read. Restored with `git checkout`; nothing committed.
* The builder's M7 strengthening (Rs 8,000 → Rs 7,000 re-post) is real: it catches "reversed line counted". As above, it does not separate the posted line from `b.rate`.
* Server: the D7 refusal with the real exposure is proved only over HTTP (`Sf3LcoUpgTests` line 169). The Billing SQL rig fakes the exposure. That is acceptable, because the HTTP test goes through the real `CompanyFolioPostingGuard`. S4 (guard off → the HTTP test fails) is the builder's claim; I did not re-run it.

Fix expected: in the capped and re-post tests, set the booking's `rate` to a value that would give the **other** slab (e.g. rate Rs 5,000 with the posted pair Rs 8,000), so only the posted-lines rule passes. Do the same in the server `LcoUpgSqlTests` capped case if its reservation rate equals the pair sum.

### 7. Note — what the interplay paths do (point 6 of the request), by code reading
* **Discount or credit note naming the line (server):** `CatalogueCommands.cs` lines 470–475 give a named line's discount `named.TaxBps` and the snapshot category, so an LCO/UPG line takes its own room-slab rate. Credit notes use the same SF2B-MEALS20 path. This should work, but it is **untested on the server for these lines**. Add one HTTP test before merge, cheap: a named credit note on the UPG golden → 5 %, SAC 996311.
* **Discount not naming a line:** follows the room-night rate of the date (`gstForFolioAdjustment` / `AdjustmentRateAsync`), as before.
* **Bill correction / cancel and re-issue per folio:** the prototype test shows the line keeps its own snapshot (5 %) when a rate correction moves the night to 18 %. Server: not tested and not traced line by line.
* **Day close / locked periods:** the server `PostUpsellChargeAsync` posts on `f.BusinessDate` and does **not** call `PostingDateAsync`. It does not need to: the business date is always the open day and no service date can be named. A locked accounting day or GST month affects only later corrections. That is acceptable.
* **Group member:** the line follows the extras route → folio A. Folio A reaches the group, so a group whose company pays a member's folio A also receives that member's paid LCO / upgrade. This is the same as any extras line, but the owner may not expect it. Not tested on either side.
* **Two companies:** the line follows whichever folio holds `extras`. Covered by routing; no separate test.

### 8. Note — several paid lines of the same kind are possible
Neither side stops LCO1 and then LCO2 on the same stay, or a second paid upgrade. Each record is a new idempotency key and a new line. LCO2 ("after 18:00") most likely replaces LCO1 rather than adding to it. Owner question; at least show a warning, or refuse a second live LCO line.

### 9. Note — SAC, ledger and GST category (CA points)
* Both sides print SAC **996311** (accommodation) and rate 5 % / 18 % on the tax invoice and in GSTR-1. The server derives it from the snapshot category `room` (`RecordGstAsync` with `RoomNightAsync`). The prototype uses a **label regex** (`gstr1.ts` lines 34–36, `^(UPG|LCO1|LCO2) ·`). The rule matches today, but a manual "Add line" whose label starts with `UPG · ` would get SAC 996311 at the 18 % "other" rate on the prototype and SAC 999799 on the server. A line flag would be safer than the label.
* Ledger: revenue goes to **4100** (service revenue), not 4000 (room revenue), on both sides. The server's `LcoUpgLedgerTests` asserts exact movements: 1100 Dr 200,000; 4100 Cr 190,476; 2110 / 2120 Cr 4,762 each; 4000 unchanged. ADR, room revenue and occupancy (server `DailyPackCalculator` by `ChargeKind.Room`; prototype by kind `room`) are not inflated. The server daily pack's **GST-by-category** row puts these lines under `room` (category from the snapshot). I did not trace the prototype's equivalent row.
* For the CA: GST at the room slab, SAC 996311, and booking to service revenue 4100 while the supply is declared as accommodation. Plus the composite-supply question of finding 2.

### 10. Note — leftover built-in amounts on the server
`08 Production/src/Hcc.Operations/Meas/DeskRules.cs` lines 26–27 and 45 still hold `Late1Paise = 30000`, `Late2Paise = 60000` and `LateCheckoutPaise()`. They are used only by `DeskRulesTests`; no posting path reads them (grep). Remove them, or mark them as not a fee, so nobody wires them back in. The prototype `MD_ITEMS` lost its amounts. No fixture or history generator posts UPG / LCO lines (grep over `src/fixtures`, `domain/reports`). The FY26 history and the goldens do not move: the builder's full run 3632 → 3657 kept all earlier tests green, and I did not re-run the full suite.

### 11. Note — minor twin differences (accepted; DONE §5 lists them)
- Refusal words for a closed stay ("…is no longer open" vs "This folio is no longer open.").
- The server caps a typed amount at Rs 10 crore; the prototype has no cap.
- Audit text.
- Ledger timing: the prototype books at invoice, the server at the event; the totals per ledger are equal.
- The prototype `req('billing')` vs the server's `PERM-FOL-002`.

## Hand checks of the goldens and my own cases
| Case | Working | Both sides |
|---|---|---|
| Upgrade on a Rs 1,904.76 night | 190,476 × 5 % = 9,523.8 → **9,524** (half away from zero); CGST 4,762 + SGST 4,762; line 200,000 | yes (prototype golden, Billing SQL, HTTP) |
| LCO Rs 1,000 on a Rs 8,000 night | 100,000 × 18 % = **18,000**; 9,000 + 9,000; 118,000 | yes |
| Tariff exactly Rs 7,500.00 / Rs 7,500.01 | 750,000 → 5 %; 750,001 → 18 % (≤ threshold rule) | yes (boundary tests) |
| Odd tax, e.g. net 33,333 at 5 % | 1,666.65 → 1,667; split by the shared line helper (same as every other line, not this lane's code) | shared helper |
| Capped pair Rs 5,000 + Rs 3,000 | pair 800,000 → 18 % | yes, but see finding 6 |
| Night re-posted Rs 8,000 → Rs 7,000 | live 700,000 → 5 % (the reversed line is not counted) | yes |
| Bundled CP Rs 7,000 + Rs 600 | the night is at 18 %; the LCO is at **5 %** | **finding 2** |
| Rs 0 night (complimentary) | live line 0 → 5 %; the night itself is 5 % | consistent |
| Upgrade before night 1 is posted | fallback rate: prototype `b.rate`, server headline `nightly_rate_paise` | finding 3 |
| Nights on both sides of 22 Sep 2025 | slab date = the night's date (dated master); a pre-22 Sep night gives 12 % | by code; no test of a pre-boundary night |

Amounts are typed **before GST**, so no tax-inclusive amount is back-calculated. "An inclusive amount that does not divide evenly" therefore does not arise in this lane.

## Checks against the request, briefly
1. GST: as in the table. The `taxBps` snapshot is on the line, with `tax.charge_gst` on the server.
2. Which night: findings 2 and 3. Snapshot after re-post, extension or room change: the line keeps its `taxBps`. The prototype bill-correction test shows it; the server code never recomputes a posted line.
3. Twins: findings 2, 4, 9 and 11. Refusal words are pinned equal by `SF3_LCOUPG_words_and_keys_equal_the_prototype`.
4. Empty master: both sides refuse with the same words and post nothing. A typed 0, negative or fractional amount is refused ("Enter the … charge in paise."). A typed 0 is not "use the master". Both masters are Owner-only, money, empty in the seed (prototype `mdSettingDefs`, server `MeasUpsellRules.Settings`). The Rs 300 / Rs 600 amounts remain only as dead server constants (finding 10).
5. Landing: extras route on both sides. `CompanyFolioPostingGuard` Before/After surround the insert (`BillingService.cs` lines 183–185). Udhaar / two companies / group: by routing only (finding 7).
6. Interplay: finding 7.
7. Half-day: findings 1 and 4.
8. Reports: room revenue / ADR not inflated (kind `service`). The MEAS upsell report still counts by the `UPG` / `LCO` label prefix, once, by net. `meas.target.upsellPerArrival` reads that figure, unchanged. GST summary: finding 9. Owner digest and study reports were not traced line by line; they read the same charge rows and kinds.
9. Server mode: `MEAS_BOOKING_EXTRA_SET` sends `amountPaise` for both UPG and LCO (`sync-sf3-lcoupg.mjs`). The command is reachable. The builder's M9 claim (the mapping drops the amount → the test fails) is consistent with the test's exact `deepEqual`. The folio DTO shows the line as an ordinary service line. In server mode the UI shows no "room slab" label on the line, only the rate.
10. Tests: the prototype filter `HCC_TEST_ONLY=sf3-lcoupg` gives **81/81** on head. One mutation of my own (finding 6) was caught by only 1 test.
11. Migration: new file only, in the lock and `Hcc.slnx` (inside the wrong block), no older migration edited, no permission seed, `_role-reads.json` untouched — but not idempotent (finding 5).
12. Line endings: `git diff --stat 7ae003ff d5b1d773` and the same with `--ignore-cr-at-eol` both give `25 files changed, 1362 insertions(+), 35 deletions(-)`.

Scope: every changed file is in the B2 row of contract §3, a new lane file, or a minimally changed existing test (DONE §6). Two exceptions: `services/mock/handlers/folio.ts` (`chargeAtSlab`) and `domain/streams/config.ts` (the `cfgImportPlan` "unset = unchanged" line, which affects every setting, not just these two). Both are small and explained in the DONE file; the `cfgImportPlan` change is outside the lane's list and should be named to the orchestrator.

## Not checked
* **No server test was run by me.** The server mutation table S1–S7 and the counts (Meas 208, Billing 154, Accounting 330, Invoices 63, Reporting 267, Integration 122) are the builder's claims. Other lanes were testing on this PC.
* No full `npm test`. Only the lane's filtered prototype tests, plus one mutation of my own.
* Server bill correction / cancel-and-re-issue with these lines, the Owner digest, study loaders and the prototype daily-pack GST category row: not traced line by line.
* No screen opened (UpsellModal, Master configuration rows), no phone width, no APK.
* The odd-paisa CGST / SGST split was not re-derived (shared helper, not changed by this lane).
* No pre-22 Sep 2025 night was tested by anyone.
