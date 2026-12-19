PASS WITH NOTES

# SF3 B2 `lcoupg` — Opus re-audit of fix round 1 (`ff907c9d..0c7d110d`)

Auditor: Opus (audit only, no product code or tests changed). Worktree `E:\Projects\HCC\worktrees\sf3-lcoupg`, branch `claude/sf3-lcoupg`, head `0c7d110d`. Read against my first audit `sf3-lcoupg-AUDIT.md` (verdict FIX) and the DONE file's section "Fix round 1". Fictional data only.

The blocker is fixed on both twins and its tests can fail, including the SQL clause the builder did not mutate. Findings 2, 4, 5 and 6 are fixed. Finding 3 was fixed by a rule that is wrong in the other direction; that is new finding A below, and part of the fault is mine (see A).

## Earlier findings, one by one

| # | Earlier finding | Now | How confirmed |
|---|---|---|---|
| 1 | **Blocker:** paid LCO + check-out half-day = the same lateness billed twice | **Fixed** | Code: server `DeskFieldService.cs` lines 158 and 170 read `SqlDeskFieldStore.PaidLateCheckoutLiveAsync` (line 129: a `service` line labelled `LCO1 ·` / `LCO2 ·` on any folio of the reservation, not a reversal and with no reversal). Prototype `desk-fields.ts` line 176 `deskPaidLateLive` feeds `deskLateDecided`, and `desk.ts` line 90 refuses `STAY_LATE_CHARGE`. The refusal words are the same on both sides. Tests: prototype `[audit 1, blocker]` and server Integration `…a_live_paid_late_checkout_IS_the_late_decision…` and `…a_reversed_paid_late_checkout_no_longer_decides…`. I ran both suites and both mutations below. |
| 2 | Bundled meal-plan night 18 %, charge 5 % | **Fixed** | Server `MeasUpsellRules.NightSlab` (`MeasUpsell.cs` line 74) and prototype `mdNightSlab` (`turnaway.ts` line 61) take the slab from the night's own live room line(s). An unposted night is priced at its rate plus the bundled add-on (`BillingService.cs` lines 188–195). Prototype test CP Rs 7,300 → 18 %, control 5 %; Billing test `…audit2_a_bundled_plan_night…`. |
| 3 | Which night (early departure) and the server fallback on the headline rate | **Rate part fixed; night part replaced by a new fault (finding A)** | The fallback now reads the night's agreed rate first (`IAgreedNightRateSource`), and refuses when there is none. The night rule: see A. |
| 4 | Half-day guard differs between twins | **Fixed** | Prototype `deskHalfDayLive` ignores a reversed half-day like the server's `HalfDayPosted`. Test through the real `STAY_LATE_CHARGE` + correction. |
| 5 | Migration 4976 not idempotent; `Hcc.slnx` line in the wrong block | **Fixed** | `IF COL_LENGTH(…) IS NULL` per column with `GO` between; the line is in its own `<!-- SF3-LCOUPG -->` block (`Hcc.slnx` lines 416–418). See note F on the re-hash. |
| 6 | Fixtures mirror the happy case | **Fixed** | My first-audit mutation (night tariff = booking headline rate, now applied to `mdNightSlab`'s live branch) fails **6** tests (it failed 1 before). |
| 7–11 | Notes (interplay, several paid lines, SAC / ledger, dead constants, twin differences) | 10 fixed (constants and their asserts removed); 7, 8, 9 still open for the owner / CA as the DONE file says; 11 see note D | Read the diff. |

## New findings

### A. Should fix — a late check-out recorded before the departure day now takes the wrong night (regression from the finding-3 fix)

`MeasUpsellRules.Night` (`MeasUpsell.cs` line 57) and `mdUpsellNight` (`turnaway.ts` line 54) now use "the earlier of the planned last night and the night before the business date". The desk can record a late check-out on any day: the form asks only "Guest leaves at" (a time, `UpsellModal.tsx` line 33), with no date and no departure-day check. So a late check-out agreed in advance gets the wrong night:

- Recorded on the evening before departure, it takes the second-last night.
- Recorded at arrival, it takes the first night.

When that night's slab differs from the last night's, the line carries the wrong GST rate on the tax invoice.

- **Confirmed by running it:** throwaway prototype test (deleted afterwards). Stay of 3 nights, the last night Rs 8,000 (18 %), the others Rs 7,000 (5 %), paid LCO2 Rs 1,000 recorded on business day 0, 1, 2, 3 → slab **5 %, 5 %, 5 %, 18 %**. Only the recording on the departure day itself is right.
- The first version's test used to assert 18 % for exactly this case recorded on day 0. Fix round 1 moved that assert to the departure day (`stream-sf3-lcoupg.mjs` line 70, `later(s1,3)`) instead of keeping it.
- The server unit test pins the same behaviour: `MeasUpsellTests.cs` line 169, "recorded on the arrival day … so the first night".

**Part of this is my fault.** My finding 3 said "departure − 1" is wrong after an early departure. That is true only if the late check-out is recorded *before* the early departure is processed. An early departure has its own command: prototype `STAY_EARLY_DEPARTURE` (`guests.ts` lines 157–170), server `EarlyDeparture` per its comment. That command sets the departure to the business date, "so checkout can follow". After it, "departure − 1" *is* the night actually departed. So the first version's rule was right for both cases once the early departure is recorded. The new rule is right only when the late check-out is recorded on the departure day.

**Fix expected (same on both twins):**
- Go back to "the last night of the stay as it stands" (departure − 1, never before arrival).
- If the lead wants the early-departure order covered too, refuse a paid LCO while the business date is before the planned last night ("Record the early departure first, then the late check-out"), instead of guessing the night from the business date.
- Restore the day-0 test as it was, and add an early-departure test that runs `STAY_EARLY_DEPARTURE` / `EarlyDeparture` before the LCO.

I did not run the server side of this case. It follows from the same rule and from the unit test at line 169, so it is confirmed by code reading only.

### B. Note — the server snapshot keeps the rule text of a slab it overrode

When the night is posted, `BillingService.cs` line 186 takes the GST master's answer for the night's tariff, then replaces only `Bps` with the night line's slab (`g with { Bps = posted.Bps }`). The `Rule` text of that `GstRate` is still the one for the tariff. For a bundled CP night at Rs 7,300 it can say "≤ Rs 7,500" while the snapshot rate is 18 %. `RecordGstAsync` (line 852) stores that text in the charge's GST snapshot. The money is right; only the snapshot's explanation can mislead an auditor or CA. The fix is to set the rule text too, for example "slab of night 2026-… (room line)". Code reading only.

### C. Note — the unposted-night "tariff" figure differs between twins

For a night not posted yet, the prototype's `mdNightSlab` returns tariff = rate **+** bundled add-on. The server returns `tariff = rate` (line 194) and adds the bundle only for the slab lookup. The slab is the same on both sides. Only the figure shown in the posting note and audit line ("tariff Rs …") and in `UpsellPosted.Tariff` differs.

### D. Note — refusal order on the half-day command differs between twins

For a stay with a live paid LCO, the prototype's `STAY_LATE_CHARGE` checks "paid LCO" before "already decided" and before "not past due-out". The server's `PostLateAsync` checks "not past due-out", then "already decided", then "paid LCO". The same request can therefore get different words:
- a stay with a paid LCO that is not yet past due-out;
- a stay with a waived decision and also a paid LCO.

Both refuse and nothing is posted. Code reading only.

### E. Note — the new credit-note and discount tests cannot tell "the line's rate" from "the night's rate"

Both new server tests (golden credit note 50,000 → 2,500 at 5 %; discount −40,000 → −2,000 at 5 %, `adjusts_charge_id` linked) use a 5 % upgrade on a 5 % night. They prove the adjustment does not fall to the 18 % "other services" rate. They cannot tell "takes the named line's rate" from "takes the stay's room rate", because by design the two are equal here. This is acceptable, since an upsell line always carries a night's slab. Hand check: 190,476 × 5 % = 9,523.8 → 9,524 (4,762 + 4,762); 50,000 × 5 % = 2,500 (1,250 + 1,250); −40,000 × 5 % = −2,000. All match the asserts.

### F. Note — the migration re-hash is sound; one merge point

The builder removed the 4976 lock line and re-added it with `--add`. That is sound:
- The file was never merged.
- `node tools/migrations-lock.mjs` says "in step (250 migrations)".
- The runner (`MigrationRunner.cs` line 220) throws "checksum drift" only on a database that already applied the *old* 4976. Test databases are made fresh, and the Integration and Platform runs pass.

Any lane or dev database that ran the first version of this branch must be recreated, not upgraded.

Merge point: the new `SF3-LCOUPG` block sits right after `/SF3-PAYCORRECT`. If paycorrect's own fix round touched its block, merging both into `claude/sf3` may conflict on these lines. Keep both blocks.

### G. Note — `cfgImportPlan` change: sound, as explained

`config.ts` line 452 counts a key as unchanged when the file's value is `undefined` and the system has no value. A real export file is written with `JSON.stringify` (`panels.tsx` line 86), which drops `undefined` keys, so in a real file the key is simply absent. The guard only affects in-memory export objects, which is what the two existing tests do. It cannot hide a real change: a value present in the file, or a value set in the system, still goes through validation. Keeping it is fine.

## What I ran myself

- Prototype `HCC_TEST_ONLY=sf3-lcoupg node tests/run.mjs` on `0c7d110d`: **86/86**.
- Prototype mutation 1: `deskPaidLateLive` ignores reversals → **1 fail** (`[audit 1, blocker]`, "asked again"). Restored.
- Prototype mutation 2 (my first-audit mutation): `mdNightSlab`'s live branch uses the booking's headline rate → **6 fail**. Restored.
- Throwaway prototype test for finding A (results above). The file was created in `tests/`, run, and deleted.
- Server, through `tools\Invoke-Serialized.ps1` (label `sf3-lcoupg-audit2`, one scratch script, one job):
  - `Hcc.Meas.Tests --filter MeasUpsell` **12/12**
  - `Hcc.Billing.Tests --filter LcoUpg` **14/14**
  - `Hcc.Integration.Tests --filter Sf3LcoUpg` **13/13**
  - **SQL mutation asked for by the lead:** removed `AND NOT EXISTS (SELECT 1 FROM bill.charge x WHERE x.reverses_charge_id = c.charge_id)` from `PaidLateCheckoutLiveAsync` → Integration **1 fail** (`SF3_LCOUPG_a_reversed_paid_late_checkout_no_longer_decides_check_out_asks_for_the_half_day_again`), 12 pass. Restored with `git checkout`.
- `node tools/migrations-lock.mjs`: in step.
- Line endings: `git diff --shortstat ff907c9d 0c7d110d` = with `--ignore-cr-at-eol` = 20 files, +366 −55. The whole lane `7ae003ff..0c7d110d`: 33 files, +1802 −48, both ways.
- The worktree was clean after every step; scratch files are outside the repo or deleted.

## What I did not run

- No full `npm test`, no full `dotnet test` of any project, no gate. The builder reports 3662/3662 and the project counts in the DONE file; I did not re-run them.
- Not run: `Hcc.Accounting.Tests`, `Hcc.Invoices.Tests`, `Hcc.Reporting.Tests`, `Hcc.Stays.Tests`, `Hcc.Platform.Tests`, `Hcc.Architecture.Tests`, `Hcc.Configuration.Tests`.
- No browser, no screen, no server mode against a live server, no emulator.
- Finding A on the server side, notes B–D and F's database point: code reading only.
- Bill correction, cancel and re-issue, day close, locked periods and group members with these lines: not checked in this round (as in round 1).

## Summary

**Verdict: PASS WITH NOTES. No blockers.**
- The double charge is closed on both twins, and its tests catch both the decision and the reversal clause.
- One should-fix: finding A. A late check-out recorded before the departure day takes the wrong night's slab, on both twins. It is a small change, and it should be made before the merge. My first finding 3 overstated the early-departure case: the early-departure command already moves the departure.
- Notes B–G are minor.

Head audited: `0c7d110d`.
