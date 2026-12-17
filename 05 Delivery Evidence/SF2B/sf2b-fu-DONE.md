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

## Stage 4 - fit at text 1.0 and 1.3 for the cap screens (done, no fit error, no code change)
`tools/fit-screen-check.mjs` cannot reach these screens (`fit-modals.json` opens a dialog with one click; the cap field needs a company folio chosen and, for the edit row, a saved one). Deviation: a throw-away Playwright script drove the real built app instead (owner, in-house stay HCC-1041 for the desktop; check-in of HCC-1049 for the phone). Script and raw results are kept next to the screenshots: `fit-cap-20261217/capfit.mjs`, `capres.json` (38 PNGs, text 1 and 1.3).
States: Open-folio form (company + room: cap field empty, "2,000" typed, "12.5" bad), saved company folio edit row (cap shown, "0" bad), phone Who-pays card (collapsed, company without cap, "2000" typed, "12.5" bad). Viewports lap-1366, tab-land (1138x640), tab-port (711x1066), phone 390x844. Checks: page-scroll, page-sideways, modal-clipped, modal sideways, hidden action buttons, touch-size (44 px, 48 px primary), anything scrolling inside the dialog.
Result: **38 of 38 states PASS** (no page-scroll, no sideways, no modal-clipped, no hidden-action, no touch-size). The cap input has the same font size as every other input of its dialog (12 px laptop, 16 px tablet and phone at text 1; scaled with the text size at 1.3). Text was not shrunk anywhere.
Dialog scroll (DEC-213): on laptop and tablet-landscape the `sf-split` body (`modal-body`, the sanctioned `[data-fit-scroll]` panel) scrolls both with and without the cap field (823 px with, 773 px without, in a 625 px panel at text 1), so the cap adds about 50 px to a scroll that already existed; the actions stay in view, nothing else scrolls. Tablet-portrait scrolls only the folio-list part when a folio exists. Phone pages scroll naturally by design (DEC-213 is for the desktop layout).
The earlier builder's "err" probe (laptop-1366, tablet-land) was not a cap error: the screenshots showed an unrelated departed folio. No fit error was found on the cap screens.
