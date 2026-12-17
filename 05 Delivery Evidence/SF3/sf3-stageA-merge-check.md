# SF3 Stage A merge check

Run 18 Dec 2026 on `claude/sf3` in worktree `E:\Projects\HCC\worktrees\sf3`, head **9d61eab0** (merge of lanes smallfix, moveview, measlegacy). No code changed. Every job ran through `tools\Invoke-Serialized.ps1`, one at a time, in this order. **Result: all jobs PASS.**

| # | Job | Result | Duration |
|---|---|---|---|
| 1 | `git status` clean, head 9d61eab0 | clean, head 9d61eab0 | - |
| 1 | line endings: `git diff --stat ae11e740` vs `--ignore-cr-at-eol` | equal: 83 files changed, 3367 insertions, 162 deletions on both | - |
| 2 | `npx tsc --noEmit` (03 Prototype) | clean | 50 s |
| 2 | `npm test` | **3609/3609** (39 async, 4 processes) | 9 m 32 s |
| 2 | `npm run build` | OK, `dist/index.html` 5082 KB | 22 s |
| 3 | `node tools/migrations-lock.mjs` (verify mode, run in 08 Production) | "migrations.lock.json is in step (247 migrations)"; 4970 is in the lock; `4970_crm_merge_dismissal.sql` is listed in `Hcc.slnx` (line 410) and the file exists | 22 s |
| 4 | `dotnet build Hcc.slnx -maxcpucount:1` | 0 warnings, 0 errors | 1 m 39 s |
| 5 | Hcc.Customers.Tests | 136/136 | 4 m 19 s (job), 3 m 51 s (test) |
| 5 | Hcc.Closing.Tests | 119/119 | 4 m 58 s (job), 4 m 30 s (test) |
| 5 | Hcc.Platform.Tests | 84/84 | 1 m 15 s (job), 46 s (test) |
| 5 | Hcc.Billing.Tests | 133/133 | 1 m 11 s (job), 39 s (test) |
| 5 | Hcc.Invoices.Tests | 63/63 | 2 m 6 s (job), 1 m 38 s (test) |
| 5 | Hcc.Accounting.Tests | 325/325 | 1 m 57 s (job), 1 m 28 s (test) |
| 5 | Hcc.Integration.Tests | 111/111 | 14 m 22 s (job), 13 m 54 s (test) |
| 5 | Hcc.Meas.Tests | 197/197 | 52 s (job), 23 s (test) |
| 5 | Hcc.Reporting.Tests | 263/263 | 2 m 13 s (job), 1 m 44 s (test) |
| 5 | Hcc.Legacy.Tests | 38/38 | 1 m 30 s (job), 1 m 2 s (test) |

**Prototype count:** the expected 3585 + smallfix 7 + moveview 6 + measlegacy 11 = 3609 matches the measured 3609 exactly. (The measlegacy lane alone went from 3585 to 3596 on its branch, +11.) No difference to explain.

**Not run (as instructed):** the full `dotnet test Hcc.slnx`, the other 33 server test projects, the gate (`Start-Gate.ps1`), the legacy golden harness (needs the extract; last run on the lane at 7219ca3c), any emulator or APK build.

The `node_modules` junction of this worktree (to fixwave-a) was left alone.
