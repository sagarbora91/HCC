# Flaky end-to-end test room 105 - cause and fix (13 Dec 2026)

Test: `Hcc.Integration.Tests.EndToEndTests.Sign_in_book_check_in_post_nights_pay_check_out_clean_and_inspect_room_105`
Branch `claude/sf2b-flaky` (from `claude/sf2b` f5f549cc). Fails under load in full gates with "Expected: 1, Actual: 2" (fx gate 12 Nov, sf2b gate 13 Dec 07:32 trx, line 211 of the test).

## Cause: the test, not production

The failing assertion is `SELECT COUNT(*) FROM ops.hk_task WHERE stay_id = <stay>` expecting 1. Two different projectors write `ops.hk_task` rows with that `stay_id`:

- checkout clean (`HousekeepingTaskProjector`, on `StayDeparted`): exactly one per stay. Proven idempotent three ways: outbox consumer dedup, locked `causal_key` check (`hk:checkout:<stayId>`), filtered unique index `UX_hk_task_causal`. No double-create race exists.
- stay-over clean (`StayoverTaskProjector`, on `BusinessDateOpened`): one per in-house room per business date, `causal_key = hk:stayover:<room>:<yyyymmdd>`. Its handler skips the event as stale when `inv.property.business_date` is no longer the event's date.

The test closes 24 Oct (opens 25 Oct) and straight after closes 25 Oct. The stay (24 -> 26 Oct) is in house on 25 Oct. If the hosted worker (2 s poll) handles `BusinessDateOpened(25 Oct)` before the second close, a legitimate stay-over task is created and the stay has 2 rows; if the worker is slower than the second close the event is stale and skipped (1 row). Alone the test is fast so it usually skips; under load in a full gate the worker catches the date. Both outcomes are correct production behaviour (the hotel does want a stay-over clean for an in-house night); only the assertion counted every kind.

## Fix (test only, assertion not weakened)

`EndToEndTests.cs`: the one-per-stay assertion now counts `kind = 'checkout'` (still exactly 1), plus two new assertions: no task of any other kind than `stayover` exists for the stay, and a stay-over row can only be the one with causal key `hk:stayover:<room 105>:20261025` (0 or 1 rows). Any real duplicate checkout clean, or any unexpected task, still fails.

## Runs

Run through `tools\Invoke-Serialized.ps1` (label sf2b-flaky), `dotnet test tests/Hcc.Integration.Tests --filter Sign_in_book_check_in_post_nights`, after the first gate (07:00-08:16) ended:

| run | result |
|---|---|
| 1 (with build) | Passed 1/1, 15 s |
| 2 | Passed 1/1, 20 s |
| 3 (after the second gate ended) | Passed 1/1, 12 s |
| whole `Hcc.Integration.Tests` (`--logger trx`, serialized, 13:08-13:23) | Passed 105/105, 0 failed, 0 skipped, 14 m 29 s; trx `Sagar_WORKPC_2026-12-13_13_08_40_net10.0.trx` |

The first gate failed this test at 7 m 47 s into the Integration project (104 of 105 passed). The same project now passes 105/105 on this branch. The race itself cannot be forced from the test, so the evidence is the code reading above plus the full-project pass; the test now accepts both timings (0 or 1 stay-over row) and so cannot depend on them.
