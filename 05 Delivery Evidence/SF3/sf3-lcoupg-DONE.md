# SF3 lane B2 `lcoupg` — DONE (builder: Sonnet; audit by Opus owed)

Branch `claude/sf3-lcoupg`, cut from `claude/sf3` 7ae003ff (holds lane B1). Owner answer: MEAS 10 (2 Dec 2026). Decision D-2: the fee amounts are not decided, the user types the amount.
Reserved and used: migration **4976** only (4977, 4978 unused); DEC-315 and DEC-316 proposed below (register not edited).

## 1. What the rule is, in plain words

* A **paid upgrade** (item `UPG`) and a **paid late check-out** (`LCO1` after 14:00, `LCO2` after 18:00) are real folio **service** lines. Their GST is **the room slab of the stay's night** (dated GST master, `gstForRoomNight` / `gst.RoomNightAsync`): unit tariff up to Rs 7,500.00 = 5 %, above = 18 %. CGST + SGST per line, half away from zero; the line keeps its `taxBps` snapshot (server: `tax.charge_gst` snapshot too). The old 18 % "other services" rate is gone on both sides.
* **Which night decides.** Late check-out: the night being departed = the **last night** of the stay (`departure − 1`). Upgrade: the **current business night**, clamped into the stay (a booking not yet arrived: its first night; a date past the stay: the last night).
* **Which tariff.** The sum of the live (not reversed, not a reversal) `room` lines of that night over **all folios** of the stay. A capped night (SF2B-CAP) is two lines (company share + guest share): the **pair sum** decides, never the cap part alone. A re-posted night counts its live line only. A night that is not posted yet: the stay's rate (prototype `booking.rate`; server `ReservationNightlyRateAsync`, refused with "This stay has no agreed rate for that night…" if none). A bundled meal-plan add-on and a discount are **not** part of this tariff (the line follows the room's price).
* **Where the line lands.** The **extras** route (like any service line): folio A by default, the company folio only when the company folio holds `extras`. A company-folio posting is checked by the company posting guard (D7, `CompanyFolioPostingGuard` on the server; the routing hook on the prototype): over the limit = refused, nothing posted.
* **Amount.** The fee masters `upg.fee.default` and `lco.fee.default` (Master configuration › Front desk, **Owner only**, money, Rs 0.01 to Rs 1,00,000, effective immediately) are **empty in every seed**. The user types the amount (paise, before GST); with a master value and nothing typed, the master value is used. **Empty master and nothing typed = refused** with: *"Enter the upgrade charge in paise. No default fee is set in Master configuration › Front desk, so the amount must be typed."* (late check-out: "…the late check-out charge…"). A typed 0, a negative or a fractional amount = *"Enter the upgrade charge in paise."* / *"Enter the late check-out charge in paise."* A typed 0 is **not** "use the master". The form shows the sentence under the amount field and `required` keeps Record disabled.
* **Waiver** unchanged: Manager / Owner, reason, nothing posts, no amount needed.
* **No double bill of the same lateness:** a paid late check-out is refused while the LF A6 check-out half-day line (`Late check-out · half day`) is live on the stay (*"This stay already has the late check-out half-day charge…"*). (The other direction — check-out half-day after a paid LCO — is not changed: see open points.)
* `MEAS_CHARGE_NOT_WIRED`: both throws are gone from `MeasCaptureService`; the paid branch posts through billing in the **same transaction** as the MEAS capture record (rolls back together). The append-only `meas.booking_extra_log` row now links the posted `charge_id` and the typed `amount_paise` (migration 4976).

## 2. What was built

**Prototype** (`03 Prototype`)
* `domain/streams/turnaway.ts`: `MD_ITEMS` lost the built-in Rs 300 / Rs 600 (they were seeded fee amounts); new `MD_FEE_KEY`, `mdFeeDefault`, `mdUpsellNight`, `mdNightTariff`, `mdUpsellSlab`, `mdSettingDefs`, the three message constants.
* `services/mock/handlers/meas-desk.ts`: paid UPG / LCO use the typed or master amount, the slab, the half-day guard.
* `services/mock/handlers/folio.ts`: new exported `chargeAtSlab(k,{label,amount,taxBps})` (same posting as `CHARGE`: billing permission, open stay, extras routing; **no client command can name a tax rate** — only the MEAS handler calls it).
* `domain/streams/config.ts`: registers the two fee settings (group `frontdesk`); `cfgImportPlan` treats an unset setting as unchanged (an export of the empty masters would otherwise fail its own re-import).
* `domain/gstr1.ts`: lines labelled `UPG ·` / `LCO1 ·` / `LCO2 ·` take SAC **996311** (room), the server's value (see twin differences).
* `features/folio/UpsellModal.tsx`: amount field for the late check-out too, prefilled from the master, the slab sentence ("GST 5 % = the room slab of night …").
* **Sync**: `MEAS_BOOKING_EXTRA_SET` already mapped `amountPaise: k.amount`; the late check-out never sent an amount before. `tests/sync-sf3-lcoupg.mjs` pins the body for UPG, LCO and the waiver, and **fails if the mapping drops `amountPaise`** (mutation M9).

**Server** (`08 Production`)
* `Hcc.Application/Meas/MeasUpsell.cs` (new): `MeasUpsellRules` (keys, words, `Night`, `NightTariff`, `HalfDayPosted`, the settings provider), port `IMeasUpsellCharges`, `UpsellPosted`.
* `BillingService.PostUpsellChargeAsync` (block `SF3-B2`) + `BillingMeasUpsellCharges` adapter (`BillingIntegration.cs`).
* `MeasCaptureService`: `FeeAsync` / `PostUpsellAsync` / `FinishExtraAsync`; two optional ctor parameters (`IMeasUpsellCharges`, `ISettingsReader`).
* `IMeasDeskStore.InsertBookingExtraLogAsync` + `SqlMeasCaptureStore`: `chargeId`, `amountPaise`. Migration `4976_meas_extra_log_charge.sql` (added to `Hcc.slnx` and the lock). DI in `MeasCaptureEndpoints.AddMeasCaptureModule`.
* **No new permission** (the existing `PERM-FOL-002` charge-post right and the MEAS roles apply): no RBAC seed, `_role-reads.json` untouched. `SqlGstMasterStore` / `MaxUnitTariffSql` **not touched** (the GST perf test was not needed and was not run).

## 3. Golden cases worked by hand

| Case | Night tariff | Slab | Charge net | Tax | CGST + SGST | Line total |
|---|---|---|---|---|---|---|
| Deluxe upgrade | 190,476 | 5 % (≤ 750,000) | 190,476 | 190,476 × 0.05 = 9,523.8 → **9,524** | 4,762 + 4,762 | **200,000** (Rs 2,000.00). At 18 % it would be 190,476 × 0.18 = 34,285.68 → 34,286 — asserted not to happen |
| Late check-out, high slab | 800,000 | 18 % | 100,000 | 100,000 × 0.18 = **18,000** | 9,000 + 9,000 | **118,000** |
| Capped night | pair 500,000 + 300,000 = **800,000** (company cap Rs 5,000) | 18 % (the cap part 500,000 alone would be 5 % — not what decides) | 100,000 | **18,000** | 9,000 + 9,000 | 118,000; lands on **folio A** (extras route), not the company folio |
| Boundary | 750,000 / 750,001 | 5 % / 18 % | any (also Rs 10 lakh and Rs 1) | — | — | the size of the charge never moves the slab |
| Master filled (test only) | 190,476 | 5 % | 50,000 / 70,000 | 2,500 / 3,500 | 1,250 + 1,250 / 1,750 + 1,750 | the shipped seed is empty |
| Which night | nights Rs 7,000 / 7,000 / Rs 8,000 | LCO: last night → 18 %; upgrade tonight (first night) → 5 % | | | | and the mirror (last night Rs 7,000 → 5 %, tonight Rs 9,000 → 18 %) |

Ledger movements (by account, not only "balances"):
* Server (`LcoUpgLedgerTests`): upgrade 190,476 on a 190,476 night → the day's service voucher is exactly Dr 1100 200,000 · Cr 4100 190,476 · Cr 2110 4,762 · Cr 2120 4,762; trial-balance movement of the day between before and after the upgrade: 1100 +200,000 Dr, 4100 +190,476 Cr, 2110 +4,762 Cr, 2120 +4,762 Cr, **4000 unchanged**; 800,000 night upgrade 100,000 → Dr 1100 118,000 · Cr 4100 100,000 · Cr 2110 9,000 · Cr 2120 9,000.
* Prototype: with-vs-without comparison on the check-out day: 4100 −190,476, 2110 −4,762, 2120 −4,762 (credits), 4000 unchanged, trial balance balanced both ways.
* Invoice (server HTTP, `IssueInvoice` after check-out): the line is on the tax invoice once: taxable 190,476, 5 %, CGST 4,762, SGST 4,762, SAC 996311, category room. Prototype GSTR-1 document: same figures, SAC 996311.

## 4. Defaults I chose (for the owner / orchestrator to confirm)

1. Night rule above (late check-out = last night; upgrade = business night clamped into the stay).
2. Tariff = live room lines of the night summed over all folios; bundled meal-plan add-on and discounts excluded.
3. Route = **extras** (brief default). A company that pays only the room does **not** pay the late check-out unless the extras route is on its folio.
4. Fee master: two keys, one for the upgrade and one shared by LCO1 and LCO2; Rs 0.01 to Rs 1,00,000; group Front desk; Owner only; immediate.
5. Line kind `service`, label prefix unchanged (`UPG · Room upgrade <booked> to <assigned>`, `LCO1 · Late check-out (after 14:00)`, `LCO2 · … (after 18:00)`) so the MEAS upsell report counts them exactly as before (by net amount, once).
6. The slab date is the **night's** date (dated GST master on the night), the line's date is the business date.
7. SAC / category on the tax invoice = **room (996311)** because the server derives a line's category from the snapshot it was posted with (room slab). **CA to confirm**: GST on a paid upgrade and a late check-out at the room slab and the SAC to print.

## 5. Twin differences left (prototype vs server)

1. Night **not posted yet**: prototype uses `booking.rate`; server uses the reservation's agreed rate and **refuses** (INVALID_TRANSITION, "This stay has no agreed rate for that night…") if there is none. (Only reachable for a late check-out before the last night is posted, or an upgrade on a not-yet-arrived booking.)
2. Closed / departed stay: prototype "…is no longer open" (from `financial()`), server "This folio is no longer open." Same refusal, different words.
3. Typed amount above the master's Rs 1,00,000 default cap: both accept (the cap belongs to the *default*); the server refuses above Rs 10 crore ("Amount must be more than ₹0 and at most ₹10 crore."), the prototype has no such cap.
4. Audit / result text: prototype `… · GST 5 % (room slab, night …, tariff …)`, server `… · charge <id> posted · GST 5 % (room slab, …) · tax …`.
5. Ledger timing: the prototype books folio revenue at invoice time (check-out), the server at the charge event; the movements per ledger are equal.
6. Permission: prototype `req('billing')`, server `PERM-FOL-002` (same people).
7. Company posting guard: prototype after-the-command hook, server `CompanyFolioPostingGuard` before/after pair; same refusal text ("…this split folio needs…").

## 6. Existing tests changed, and why

* `tests/stream-meas-desk.mjs` (3 tests): the upgrade expectation `taxBps` 1800 → 500 (the seed stay's tariff is under Rs 7,500: the old 18 % was the bug); the late-check-out test no longer relies on the built-in Rs 300 / Rs 600 — it types 30,000 / 60,000 and asserts the refusal when nothing is typed; the departed-booking test types an amount so it still reaches "no longer open". **No golden figure of any other file moved** (full prototype run: all 3632 earlier tests unchanged).
* `Hcc.Meas.Tests/Capture/MeasCaptureServiceTests.cs`: the fake store's `InsertBookingExtraLogAsync` signature (two new optional parameters). Nothing else.

## 7. Tests added and the mutation checks (each rule switched off, test seen to fail, restored, nothing committed from it)

Prototype `tests/stream-sf3-lcoupg.mjs` (23) + `tests/sync-sf3-lcoupg.mjs` (2) → npm test **3632 → 3657** (all in the real runner, 42 async tests awaited). Server: `Hcc.Meas.Tests/Capture/MeasUpsellTests.cs` (11), `Hcc.Billing.Tests/Sql/LcoUpgSqlTests.cs` (7 methods, 11 cases), `Hcc.Integration.Tests/Sf3LcoUpgTests.cs` (8 methods, 10 cases, HTTP on SQL Server), `Hcc.Accounting.Tests/Sql/LcoUpgLedgerTests.cs` (2).

| # | Mutation | Side | Failing tests |
|---|---|---|---|
| M1 | slab forced back to 18 % | prototype | 12 (golden, boundary, which-night, capped…) |
| M2 | tariff = first live line only (pair not summed) | prototype | 1 (capped night) |
| M3 | empty master silently falls back to Rs 300 | prototype | 2 (master empty; refusal words) |
| M4 | late check-out night = first night | prototype | 1 |
| M5b | charge routed as `room` not `extras` | prototype | 2 |
| M5 | extras routing line removed in `chargeAtSlab` | prototype | **survived — equivalent mutant**: the routing hook stamps the folio from the extras route anyway; kept only for a client-named `folio`. |
| M6 | half-day double-bill guard off | prototype | 1 |
| M7 | reversed line counted in the tariff | prototype | 1 (first version of the test did NOT catch it; the test was strengthened with the Rs 8,000 → Rs 7,000 re-post, then caught) |
| M8 | SAC back to other services | prototype | 1 |
| M9 | sync mapping drops `amountPaise` | prototype | 1 |
| S1 | room slab → 18 % `ChargeAsync` | server | Billing 4 |
| S2 | tariff = first line only | server | Billing 1 + Meas 1 |
| S3 | empty fee master → Rs 300 | server | Meas 1 |
| S4 | company posting guard off | server | Integration 1 (the over-limit refusal) |
| S5 | half-day guard off | server | Billing 1 |
| S6 | late check-out night = arrival | server | Meas 1 |
| S7 | log row loses the charge link | server | Integration 1 (golden) |

The server D7 refusal with the **real exposure** is proved over HTTP (Integration); the Billing SQL rig uses a fake exposure source and proves only the routing.

## 8. Final run (head = the commit that holds this file)

* `npx tsc --noEmit` — exit 0. `npm test` — **3657/3657** in 4 processes (base on this branch 3632). `npm run build` — exit 0.
* `dotnet build Hcc.slnx` — **0 warnings, 0 errors**.
* `dotnet test` per project (no full-solution run), all run `--no-build` after the solution build: **Meas 208/208, Billing 154/154, Accounting 330/330, Invoices 63/63, Reporting 267/267, Integration 122/122** — all passed. `Hcc.Configuration.Tests` (not asked for; run because I added a settings provider): 46/47 — the one failure is `FeatureGateHttpTests.Gated_command_routes_are_exactly_the_listed_ones…` ("Expected ProposeCustomerMerge, actual DismissCustomerMergePair" at index 3: the CRM merge routes). It names none of this lane's routes and no file of this lane; I did not re-run it on the base, so "pre-existing" is an inference, not a measurement.
* `git diff --stat 7ae003ff HEAD` equals `--ignore-cr-at-eol` (checked, see final message).
* Heavy jobs only through `tools/Invoke-Serialized.ps1`; no gate, no emulator, no installers.

## 9. Proposed decisions (not entered in the register)

* **DEC-315 (proposed).** *A paid upgrade and a paid late check-out are folio service lines posted at the room's GST slab of the stay's night (5 % up to a unit tariff of Rs 7,500, 18 % above; a capped night by the sum of its pair), not at 18 % "other services". The amount is typed at posting; the Owner-only masters `upg.fee.default` and `lco.fee.default` stay empty until the owner gives the fees (D-2). The line is an ordinary extras-route line (company folio only if it holds extras; company limit guard applies). A paid late check-out is refused while the check-out half-day line is on the stay.* CA to confirm the slab rule and the SAC (996311).
* **DEC-316 (proposed).** *The MEAS capture log (`meas.booking_extra_log`) links each paid extra to the folio charge it posted and its typed net amount (migration 4976); `MEAS_CHARGE_NOT_WIRED` is retired.*

## 10. Open points and owner / CA questions

1. Owner: the fee amounts and times (D-2) — still not given. CA: GST on paid upgrade / late check-out at the room slab; SAC 996311 vs 999799.
2. The other direction of the double bill: the check-out half-day charge (LF A6, `CHECKOUT`) is still offered after a **paid** LCO line. Not changed (outside this lane's files); recommended: skip the half-day offer when an LCO line is live.
3. LCO lines posted in the *prototype* before this change carry 18 % and the old built-in amounts; they are history, untouched.
4. A group member (bill-to-company block member) was not exercised separately; it posts through the same extras route as any member line.

## 11. NOT verified

* **No screen was rendered.** `UpsellModal` (amount field, slab sentence, hint) is type-checked and built only; not opened in a browser, not at phone width, not on the APK.
* Server mode end-to-end with the real sync client against a running server: only the mapping body is tested (fake server); the new settings in the Master configuration UI in server mode were not opened.
* Not tested on the server: credit note naming the line, bill correction, discount naming the line (prototype tests cover discount and bill correction); day close and locked accounting periods (the posting is dated the business date like any charge; the prototype test for locks is a weak control); a split stay's company-folio B2B invoice carrying the line; group members.
* `GstSpecifiedPremisesPerfTests` not run (tariff lookup not touched). No full-solution `dotnet test`, no gate.
* Bundled meal-plan add-on is deliberately outside the tariff; a CP room at Rs 7,000 + Rs 600 plan is a Rs 7,600 composite supply for its night but a Rs 7,000 tariff here (CA to confirm).

---

# Fix round 1 (after the Opus audit `sf3-lcoupg-AUDIT.md`, verdict FIX)

Numbers follow the audit's findings 1–6 (the request's labels: BLOCKER = audit 1; "1" = audit 2; "2" = audit 3; "3" = audit 4; "4" = audit 5; "5" = audit 6). Both twins carry the same rule and the same words. **Superseded by this round:** §1 "No double bill" bullet and its "other direction" caveat, §4 defaults 1–2, §5 twin difference 1, §10 open point 2, §11 last bullet.

**1 (blocker) — a live paid late check-out is the stay's late-check-out decision.**
* Server: `IDeskFieldStore.PaidLateCheckoutLiveAsync` (new, SQL: a live service line `LCO1 ·` / `LCO2 ·` that is not a reversal and has no reversal) is read by `DeskFieldService.EnsureLateDecisionAsync` (check-out then asks for nothing and posts no half-day) and `PostLateAsync` (a manual `PostLateCheckoutCharge` half-day is refused with *"This stay already has a paid late check-out charge. A half-day charge would bill the same lateness twice."* — `MeasUpsellRules.PaidLateAlreadyPosted`).
* Prototype: `deskPaidLateLive` counts in `deskLateDecided`; `STAY_LATE_CHARGE` refuses with `MD_LCO_PAID_MSG` (same words).
* Tests (both fail without the fix, see mutations): prototype "[audit 1, blocker]" (control without LCO is asked; with LCO check-out passes and no `late-half` line; a manual half-day is refused; **reversed LCO → asked again → half-day can then be chosen and paid**); server Integration `…a_live_paid_late_checkout_IS_the_late_decision…` (control asked, refusal words, check-out passes, 0 half-day lines, 1 LCO2 line) and `…a_reversed_paid_late_checkout_no_longer_decides…` (correction approved over HTTP, check-out asks again).

**2 — the slab is the night's own.** `MeasUpsellRules.NightSlab` / `mdNightSlab`: the live room line(s) of the night give the tariff (sum) **and the slab (their `taxBps`)**, so a bundled-plan night (Rs 7,300 + CP = 18 %), a capped pair and a re-posted night are taxed exactly as the night was. A night not posted yet is priced as posting would: that night's **agreed rate** (server `IAgreedNightRateSource`; headline rate only when no per-night rate exists; refused if none) **plus the bundled add-on**, through the dated room rule (prototype: `b.rate` + the bundled plan line's amount). `BillingService` got one optional ctor parameter (`IAgreedNightRateSource? agreed`). CA question about the composite-supply rule itself stays open.
* Tests: prototype CP Rs 7,300 → 18 % (control without plan 5 %); server Billing `…audit2_a_bundled_plan_night…` (night itself 1800, charge 1800, control 500).

**3 — which night.** Late check-out = the earlier of the last planned night and the night before the business date, never before arrival (`MeasUpsellRules.Night` / `mdUpsellNight`); upgrade unchanged. The fallback for an unposted night is finding 2's. Twin difference 1 is therefore reduced to: a booking with no rate at all is refused on the server (cannot happen in the prototype).
* Tests: prototype early departure (3 nights, night 1 Rs 8,000, nights 2–3 Rs 7,000: recorded on day 2 → 18 %; on the planned departure day → 5 %); prototype unposted night with plan; server Billing `…audit3_early_departure…` (reservation headline Rs 1,000, only night 1 posted at Rs 8,000, business date day 2 → night 1, 18 %) and `…audit3_a_night_not_posted_yet…` (per-night agreed rate Rs 7,300 + add-on Rs 600 → 18 % although the headline would say 5 %; no rate at all → the refusal words); Meas unit tests for `Night` (early departure, overstay, arrival day).

**4 — half-day guard identical.** Decided the audit's way: a **reversed** half-day line no longer blocks a paid late check-out, on both sides (`deskHalfDayLive` / `HalfDayPosted`). Prototype test goes through the real desk command (`STAY_LATE_CHARGE`), refuses, then reverses the half-day line (correction approved) and the paid LCO posts. (Detection stays by line id on the prototype, by label on the server: both documented.) The old hand-injected-line test was replaced.

**5 — migration 4976 idempotent** (`IF COL_LENGTH(…) IS NULL` per column, `GO` between) and its `Hcc.slnx` line moved into its own `<!-- SF3-LCOUPG -->` block; the lock line was removed and re-added with `node tools/migrations-lock.mjs --add` (new hash; the migration has not been merged, so no history is rewritten). Platform tests (migration lock) pass.

**6 — fixtures where the posted night differs from the booking rate.** Prototype: `withRate()` sets the booking's headline rate to the *other* slab in the capped-pair, capped-below-boundary and both re-post tests (my own audit mutation "tariff = `b.rate`" is now caught by 4 tests, mutation P2/M-style below). Server: the capped-pair Billing test sets the reservation's `nightly_rate_paise` to Rs 5,000 while the posted pair is Rs 8,000; early-departure and unposted-night tests use a Rs 1,000 headline.

**Also asked**
* **Credit note / discount naming these lines (server, HTTP):** golden test now continues after the invoice: a credit note by lines naming the UPG charge takes the line's own 5 % (taxable 50,000 → tax 2,500, CGST 1,250 + SGST 1,250); a separate test: a discount naming the UPG line posts −40,000 at 5 % (tax −2,000) linked to it (`adjusts_charge_id`).
* **Unused server constants removed:** `DeskRules.Late1Paise`, `Late2Paise`, `LateCheckoutPaise` and their assertions in `DeskRulesTests` (nothing posted from them). `MD_ITEMS` had already lost its amounts.
* **Why `cfgImportPlan` was changed (kept):** the Master configuration export lists every editable setting; an empty-by-design setting (the two fee masters have no default) exports as *no value*, and the import dry run then rejected it as an invalid money value, which broke two existing tests (`[CFG] import…` and `[F12-SETTINGS] export / import…`) as soon as the masters were registered. The one-line change makes "no value in the file and no value in the system" count as *unchanged*. It affects only settings that have no default and no value; reverting it fails those two existing tests. Alternative (skip unset settings in `cfgExport`) was not chosen because it changes the export file shape.
* **Ledger test fixed** (it shared a database with a second test and used `Single`): now selects the voucher by its Rs 1,904.76 credit; the late-check-out expectation of the first version ("refused, no agreed rate") is replaced by "books the same way on the night departed".

**Notes left for the owner / CA (unchanged, not built):** audit 7 group member / two companies: the line follows the extras route to folio A, which a group may pay (same as any extras line); audit 8: LCO1 then LCO2, or two paid upgrades, are both allowed (owner question: refuse or warn); audit 9: SAC 996311 vs 999799 and revenue booked to 4100 while declared as accommodation; the prototype's SAC rule is a label regex (`UPG ·` / `LCO1 ·` / `LCO2 ·`), the server's is the snapshot category (a manual line labelled `UPG · …` would differ on the prototype); audit 11 minor twin differences as in §5 items 2–7; no pre-22-Sep-2025 night tested.

**Mutation checks of this round** (applied, test seen to fail, restored, nothing committed): prototype P1 paid LCO not a decision (1 failing), P2 slab from the tariff instead of the night line (1), P3 late check-out = planned last night (1), P4 half-day guard ignores reversal (1), P5 unposted night ignores the bundled add-on (1), P6 manual half-day not refused after a paid LCO (1). Server F1 paid LCO not seen by the desk decision (Integration 1), F2 slab not taken from the night line (Billing 1), F3 late check-out = planned last night (Meas 1 + Billing 1), F4 unposted night ignores the bundle (Billing 1), F5 manual half-day not refused (Integration 1), F6 half-day guard ignores a reversal (Meas 1). Not mutated: the "reversed LCO asks again" SQL clause (`NOT EXISTS` reversal) — its test exists and passed, the mutation was not run.

**Counts actually run at the final head** (heavy jobs through `Invoke-Serialized.ps1`): `npx tsc --noEmit` exit 0; `npm test` **3662/3662** (3657 + 5 new prototype tests), `npm run build` exit 0; `dotnet build Hcc.slnx` 0 warnings, 0 errors; `dotnet test` (no-build, one project at a time): Meas **209/209**, Billing **157/157**, Accounting **330/330**, Invoices **63/63**, Reporting **267/267**, Stays **110/110**, Platform **84/84**, Integration **125/125**; Architecture 3/3 (run before the last test-only edits). `Hcc.Configuration.Tests` was not re-run (the CRM merge-route failure noted in §8 is unrelated). Line endings: `git diff --shortstat` equals `--ignore-cr-at-eol` (19 files, +329 −55 before this file); two test files had been saved with LF while the repo holds CRLF — converted back to CRLF.

**Not verified in this round:** no screen rendered (UpsellModal unchanged except its slab sentence now follows the night's slab); server mode against a live server with the real sync client; bill correction / cancel-and-reissue with these lines on the server; day close and locked periods; group members; the half-day-after-LCO case where the desk (not billing) records the LCO at the exact grace boundary (clock-dependent, covered by the 'late' test only through the real clock on the server and the simulated clock in the prototype).

---

# Fix round 2 (after `sf3-lcoupg-AUDIT2.md`, PASS WITH NOTES, finding A)

**A — fixed on both twins.** The night of a paid late check-out is again **the last night of the stay as it stands (`departure − 1`, never before arrival)** (`MeasUpsellRules.Night`, `mdUpsellNight`); the business date no longer picks it. The early-departure command already moves the departure to the business date, so after it that is the night departed. The upgrade rule is unchanged (business night, clamped).
* **Not built:** refusing a paid late check-out while the early departure is still unrecorded. It needs a "leaving early" signal the desk does not have (the business date being before the planned last night is also the normal "agreed in advance" case), so it is **listed, not guessed**: record the early departure first, then the late check-out.
* Tests that fail without the fix: prototype "which night" restored to day 0, 1, 2, 3 (last night Rs 8,000 = 18 %, recorded on any day) and the early-departure test now runs the real `STAY_EARLY_DEPARTURE` (before it: planned last night 5 %; after it: night 1 = 18 %); server Meas `Night` rule (any day → last night; departure moved to the business date → night departed); Billing SQL `…reaudit_A…` (night 1 posted at Rs 7,000, last night agreed at Rs 8,000, recorded on day 0 and day 1 → 18 %, upgrade control 5 %) and `…after_the_early_departure_command…` (reservation departure moved as `EarlyDeparture` does). Mutation: the previous rule put back on the prototype → 2 failing; server mutation (old night rule put back): Meas 1 + Billing 2 failing.
* The earlier "Fix round 1" text about finding 3 (night = earlier of last planned night and the night before the business date) is **superseded** by this rule.

**B — done (one line).** When the night's own line overrides the master's slab, the snapshot rule text now says so (`Slab of the room line of the night yyyy-MM-dd`) instead of keeping the master's tariff text.

**C — listed, not changed.** For a night not posted yet the prototype's tariff *figure* in the note is rate + bundled add-on, the server's is the rate alone (the slab is the same on both). Only the shown figure differs.

**D — done.** The half-day command now refuses in the same order with the same words on both twins: not past due-out → already decided (half-day or waived) → paid late check-out line live.

**E — listed, not changed.** The credit-note and discount tests use an upgrade whose rate equals its night's rate (by design every upsell line carries a night's slab), so they cannot tell "the line's rate" from "the night's rate"; making them differ needs a hand-edited line and was not done.

**Counts run** (through `Invoke-Serialized.ps1`): `tsc` exit 0; `npm test` 3662/3662; `dotnet build Hcc.slnx` 0 warnings, 0 errors; Meas 209/209, Billing 158/158, Integration 125/125.
