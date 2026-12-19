# SF3 stage B + C merge check (report only; no file of the code changed)

Branch `claude/sf3`, head `9073eeda` (Stage A + B1 paycorrect, B2 lcoupg, B3 yieldtest, C1 compstay, C2 qrsurvey). Run 20 Dec 2026 on this PC by a Sonnet session, every heavy job through `tools\Invoke-Serialized.ps1`, one at a time, no emulator.

**Result: everything that was run passed. No failure, no flaky re-run needed.**

## 1. Tree and migrations
- `git status`: clean at `9073eeda`.
- `node tools/migrations-lock.mjs` (from `08 Production`): "migrations.lock.json is in step (256 migrations)".
- SF3 migrations 4970-4989 present on disk, in the lock and in `Hcc.slnx`, each exactly once: 4970, 4972, 4973, 4976, 4982, 4983, 4984, 4985, 4988, 4989. Unused reserved numbers (4971, 4974, 4975, 4977-4981, 4986, 4987) have no file, no lock entry and no slnx line, as they should.

## 2. Prototype (`03 Prototype`)
| Job | Result |
|---|---|
| `npx tsc --noEmit` | exit 0 |
| `npm run build` | exit 0 (dist 5,143 KB) |
| `npm test` (4 processes) | **3736 / 3736 passed** (901 + 960 + 936 + 939), including `[HIST-A]` budgets and every `[SF3-YT]` test |

## 3. Server (`08 Production`)
`dotnet build Hcc.slnx`: **0 warnings, 0 errors**. Every project under `tests`, whole, `-maxcpucount:1 --no-build`, one at a time:

| Project | Total | Passed | Failed | Skipped |
|---|---:|---:|---:|---:|
| Hcc.Access.Tests | 113 | 113 | 0 | 0 |
| Hcc.Accounting.Tests | 331 | 331 | 0 | 0 |
| Hcc.Architecture.Tests | 3 | 3 | 0 | 0 |
| Hcc.Billing.Tests | 181 | 181 | 0 | 0 |
| Hcc.Catalogue.Tests | 16 | 16 | 0 | 0 |
| Hcc.Closing.Tests | 120 | 120 | 0 | 0 |
| Hcc.Compliance.Tests | 36 | 36 | 0 | 0 |
| Hcc.Configuration.Tests | 47 | 47 | 0 | 0 |
| Hcc.Counter.Tests | 114 | 114 | 0 | 0 |
| Hcc.Customers.Tests | 136 | 136 | 0 | 0 |
| Hcc.Documents.Tests | 44 | 44 | 0 | 0 |
| Hcc.Egress.Tests | 47 | 47 | 0 | 0 |
| Hcc.Expenses.Tests | 70 | 70 | 0 | 0 |
| Hcc.FrontDeskMasters.Tests | 20 | 20 | 0 | 0 |
| Hcc.Groups.Tests | 59 | 59 | 0 | 0 |
| Hcc.GstIds.Tests | 56 | 56 | 0 | 0 |
| Hcc.GuestServices.Tests | 55 | 55 | 0 | 0 |
| Hcc.Hall.Tests | 38 | 38 | 0 | 0 |
| Hcc.Handover.Tests | 28 | 28 | 0 | 0 |
| Hcc.Import.Tests | 2039 | 2039 | 0 | 0 |
| Hcc.Integration.Tests | 130 | 130 | 0 | 0 |
| Hcc.Inventory.Tests | 46 | 46 | 0 | 0 |
| Hcc.Invoices.Tests | 66 | 66 | 0 | 0 |
| Hcc.Keys.Tests | 36 | 36 | 0 | 0 |
| Hcc.Legacy.Tests | 38 | 38 | 0 | 0 |
| Hcc.Maintenance.Tests | 18 | 18 | 0 | 0 |
| Hcc.Masters.Tests | 36 | 36 | 0 | 0 |
| Hcc.Meas.Tests | 227 | 227 | 0 | 0 |
| Hcc.Messaging.Tests | 38 | 38 | 0 | 0 |
| Hcc.MoneyMasters.Tests | 27 | 27 | 0 | 0 |
| Hcc.Operations.Tests | 60 | 60 | 0 | 0 |
| Hcc.OpsMasters.Tests | 26 | 26 | 0 | 0 |
| Hcc.Ota.Tests | 60 | 60 | 0 | 0 |
| Hcc.Payroll.Tests | 64 | 64 | 0 | 0 |
| Hcc.PeopleLists.Tests | 41 | 41 | 0 | 0 |
| Hcc.Platform.Tests | 84 | 84 | 0 | 0 |
| Hcc.Pos.Tests | 68 | 68 | 0 | 0 |
| Hcc.Reporting.Tests | 267 | 267 | 0 | 0 |
| Hcc.RoomMasters.Tests | 19 | 19 | 0 | 0 |
| Hcc.Stays.Tests | 116 | 116 | 0 | 0 |
| Hcc.Stock.Tests | 33 | 33 | 0 | 0 |
| Hcc.WebBooking.Tests | 25 | 25 | 0 | 0 |
| Hcc.Yield.Tests | 52 | 52 | 0 | 0 |
| **43 projects** | **5130** | **5130** | **0** | **0** |

`Hcc.Configuration.Tests` passed 47/47, including `Gated_command_routes…` (both lane A3 routes are pinned) and, this time, the timing-sensitive `Concurrent_changes…`.

## 4. Seams between lanes (read by hand, plus what the runs above prove)
Files touched by more than one lane at merge: B1 x C1 (folio handlers, `wire.ts`, `types.ts`, `BillingService.cs`, `SqlBillingStore.cs`, `SplitFolioEndpoints.cs`, `BillingContracts.cs`, report `catalogue.json` both copies, `stream-rbac-matrix.mjs`), B2 x C1 (`handlers/folio.ts`, `gstr1.ts`, `turnaway.ts`, `BillingService.cs`), B2 x C2 (`MeasCaptureEndpoints.cs`), B3 x C2 (`measure.ts`, `MeasurementCatalogue.cs`, `MeasurementGateTests.cs`, `navmap.ts`, `HccComposition.cs`), and the shared registries (`Hcc.slnx`, `migrations.lock.json`, `services/mock/index.ts`). Findings:
- **Settings twin, B3 + C2:** server `MeasurementCatalogue` and prototype `MEAS_OTHER` / `measSettingDefs` carry the same four new keys (`meas.survey.qrPublic` false, `qrDailyCap` 20 [1-500], `guestAddress` empty [120 chars], `yld.useRealCurve` false), all Owner-only. The pinned count `6 + 56 + 14 + 6 + 1 + 3` in `MeasurementGateTests` passes (227/227).
- **Report registry:** the prototype `catalogue.json` and `Hcc.Reporting.Tests/catalogue.json` are byte-identical (125 entries, `rpt.money.payment-corrections` present once); Reporting tests 267/267.
- **Pinned route list:** `FeatureGateHttpTests` passes with both A3 routes; no B/C lane added a gated route that the list lacks.
- **Permission matrices / role reads:** `RbacV2MatrixTests` / `RoleReadMatrixTests` run inside Access, Platform and Integration projects and the prototype `[RBAC]` streams (nav table has rows for `yield-backtest` and the lane pages): all pass.
- **Feature catalogue golden:** passes on both sides (the C1/C2 pages and `yield-backtest` are in `FeatureCatalog.cs` and the JSON).
- **Sync mapping:** `clients/sync/comp-stay.ts`, `money.ts` and `registry.ts` carry the B1 and C1 commands; the sync and client streams inside `npm test` pass. No lane-pair seam failed.
- **Twin words where two lanes touched one command:** the B2 x C1 line (late check-out / upgrade posted on a complimentary night) and the B1 x C1 line (payment correction on a free stay) are exercised by tests the lanes added at their fix rounds (`bff8295a` follow-up, C1 round 2 R1 tests), and those pass on both sides. I did not find a pair of lanes that disagree in wording; I did not re-derive every refusal text by hand.

## 5. Not run / not checked
- No gate (`Start-Gate`), no emulator, no APK or installer build, no `dotnet test Hcc.slnx` as one solution run (projects were run one by one instead, the same set).
- Secret scan and the FIT guard test were not run on their own; the FIT guard runs inside `npm test` and passed.
- No browser or phone look at any lane's screens (stage D).
- The seam review of refusal wording and sync tables is a read of the diff plus the passing tests, not a proof that no wording differs.
- Per-test timing was not examined beyond pass / fail.
