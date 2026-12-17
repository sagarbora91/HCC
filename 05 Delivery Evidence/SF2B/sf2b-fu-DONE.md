# SF2B lane fu - DONE note (verification run 17 Dec 2026, after the 11:18 power loss)

Branch `claude/sf2b-fu`, contract section 4.7. Code head before this run: 1b82d6bf.

## Stage 1 - look (done)
- Tree at start: clean except untracked evidence under `05 Delivery Evidence/SF2B/fu/`.
- Surviving fit-check reports (pre-crash, whole-app pages, not the cap screens): text 1.3 at 10:54 (128 checks, 0 failing) and text 1 at 11:01 (134 checks, 0 failing, owner + reception). Kept (md + json) under `fit-tool/s1`, `fit-tool/s1.3`.
- The four `probe-*err*` screenshots (laptop-1366 and tablet-landscape, text 1 and 1.3) show a departed-folio dialog of an unrelated guest, no cap field and no visible error: junk, deleted. Per-run `screens-*` folders (git-ignored by the report's own note) and the duplicate `probe.png` deleted.
- No fit error is recorded in either surviving report; the cap screens themselves are re-checked in stage 4.

## Stage 2 - prototype (done, all green)
- `npx tsc --noEmit`: exit 0, no errors.
- `HCC_TEST_ONLY=sf2b-fu npm test`: 67/67 passed (the filter keeps the shared preamble tests); all 11 `[SF2B-FU]` tests PASS.
- Full `npm test` (4 processes, through the lock): **3582/3582 passed** (876 + 909 + 879 + 918), 0 FAIL = 3571 + 11 new. 59 `[FIT]` checks, all PASS.

## Stage 3 - server (done, all green)
`dotnet build Hcc.slnx -maxcpucount:1`: succeeded, 0 warnings, 0 errors (1 min 8 s). Each project run alone through the lock, `--no-build -maxcpucount:1`:

| Project | Passed | Failed |
|---|---|---|
| Billing | 128 | 0 |
| Invoices | 63 | 0 |
| Stays | 110 | 0 |
| Counter | 114 | 0 |
| Accounting | 324 | 0 |
| Groups | 59 | 0 |
| Reporting | 262 | 0 |
| Meas | 189 | 0 |
| Architecture | 3 | 0 |
| Integration (filter `Sf2b` or `Sf`) | 50 | 0 |

Note: the Integration filter was `FullyQualifiedName~Sf2b|FullyQualifiedName~Sf`; the full server suite was not run (not asked; the gate does that).
