# Wave CE — agent plan (who does what, in what order)

Written 19 Dec 2026 by the planning session (Fable) for `02 Planning/agents/CE-CONTRACT.md` (the contract) and `02 Planning/agents/CE_Briefs.md` (paste-ready briefs). This file is the schedule: every session the orchestrator starts, in order, with model, effort, inputs, outputs, checks, time and usage. Nothing here is started by this planning session.

**Read the contract first.** Lane names, file ownership, migration and DEC numbers, switches and entry conditions are defined there; this file only schedules them.

---

## 1. The four roles

| Role | Model | Does | Never does |
|---|---|---|---|
| **Orchestrator** | Fable (the main session), effort high | Plans, writes and corrects the contract and briefs, checks entry conditions, starts and archives sub sessions, reviews every diff before a merge, merges, runs the stage checks and the gate through executors, relays owner decisions, enters DEC rows, writes HANDOFF / CLAUDE.md / memory / inventory at the end | Builds lane code; audits its own merges for the owner; pushes `main` without the owner's word; starts a lane whose entry condition is not met |
| **Builder / executor** | Sonnet | Builds and runs every lane, money and security lanes included; fix rounds; mechanical executions with judgement (merge checks, gate run, emulator pass, APK and setup build, the real-engine contract check) | Audits its own lane; merges; edits HANDOFF / CLAUDE.md / the register; asks the owner |
| **Auditor** | Opus, effort high | Audits every money ($) and security (S) lane and nothing else; writes the AUDIT file; re-checks after a fix round | Edits a lane's code or tests; merges; fixes what it finds |
| **Clerk** (new in this wave) | Haiku, effort low | Mechanical, low-judgement jobs with a fixed output table: re-verifying file and line references, inventories of call sites, synthetic fixture text, reading named facts out of documents, running a named **light** check and copying its counts, format checks of evidence files, clean-up lists | Everything in section 3 |

**Effort levels used:** low = mechanical run with a fixed script (gate, merge check, clean-up, every Haiku job); medium = lane builds and documents; high = audits, fix rounds on money or security findings, the orchestrator's merge reviews.

**Standing rules that bind every session (owner):** each worker in its own sub session, started from `E:\Projects\HCC` with the worktree path in its brief; cleaned up and archived when its job is done and checked, then the owner is told it is safe to delete; one heavy job at a time through `tools\Invoke-Serialized.ps1`; at most three builders at once; one emulator at a time; usage checked before each lane, stage and gate, nothing new at 90 % weekly usage; no HCC heavy job while another project is testing on this PC unless the owner allowed it that day; commit and push after every stage of work; nothing to GitHub `main` without the owner's word each time; installers and deployment scripts are never run on this PC.

---

## 2. What Haiku is used for (the safe list)

A job is given to Haiku only when **all four** hold: (1) the output is a table or a file whose every row can be checked against a source by reading; (2) no rule of money, tax, permission, security or privacy is decided; (3) nothing outside its own report file (or its own fixture folder) is written; (4) a wrong row is caught by the sampling check before anything is built on it.

| Job | What Haiku does | Output | Checked by | How |
|---|---|---|---|---|
| **H1 `reverify`** | Re-reads every row of the contract's integration points table (section 2) against the wave base head: is the file there, is the quoted line at that line number, has the text changed | `05 Delivery Evidence/CE/ce-h1-reverify.md`: one row per reference with `MATCH` / `MOVED → new line` / `CHANGED` (old and new text) / `GONE` | Orchestrator | Opens 5 random `MATCH` rows and **every** non-MATCH row itself; corrects the contract table from them |
| **H2 `inventory`** | Lists call sites by fixed search patterns: every file input and its `accept`, every endpoint that takes a `CsvText` or `imageBase64` field, every place that asks for `ReportFormat.Pdf`, every `printDocument` / `saveBinaryFile` call, every `Process.Start` in `08 Production/src` | `ce-h2-inventory.md`: tables with path, line, the matching text, a count per pattern | Orchestrator | Re-runs two of the patterns with `Grep` and compares counts; a count that differs voids the table |
| **H3 `fixtures`** | Writes fictional CSV text for the import templates named in brief B1 (rows of invented masters and an invented bank statement), in the template's exact header order, with the awkward cases the brief lists (leading zeros, 1,18,000.50, a date cell, an empty cell, a quoted comma) | `03 Prototype/tests/fixtures/ce/*.csv` and `fixtures-manifest.md` (file, rows, sha256, which awkward case is in which row) | B1 builder (Sonnet) | The builder's own test loads every file; a file that fails HCC's existing CSV parser or a missing awkward case sends the job back once, then the builder writes the file itself |
| **H4 `enginefacts`** | Reads named facts out of the Engine project, read only: the first status paragraph of `docs/STATUS.md`, the status line of `docs/RELEASE-NOTES.md`, the operation count and digest of `schemas/registry-v1.json`, the profile table of `docs/deployment/windows.md`, the tools per profile in `scripts/tools-lock.json`, the retry list `adapters/client-retry-v1.json`, the version and commit of the release package if one exists | `ce-h4-engine-pin.md`: the "engine pin sheet" of contract section 11, every value with the file and line it came from | Orchestrator | Opens three values at their source; fills in the pin only after its own reading of the release state (the pin is a decision, the sheet is not) |
| **H5 `lightchecks`** | Runs a named list of **light** commands in a named worktree and copies the result lines: `git status --short`, `git diff --stat <base>..HEAD` with and without `--ignore-cr-at-eol`, `node tools/migrations-lock.mjs --check` (from `08 Production`), the marked-block scan (every `CE-<LANE>` block opens and closes), a search for hex colours in changed CSS, a search for the words the contract bans in a lane's diff (`HttpClient`, `net.ocr` edits, `SCHEMA` bump) | `ce-h5-<lane>-checks.md`: command, exit code, the output lines copied, no verdict | Orchestrator, before each merge | Reads the table; any non-zero exit or any hit is looked at by the orchestrator; Haiku never writes PASS |
| **H6 `evidenceformat`** | Checks a DONE or AUDIT file against the required headings of contract rule 13 and the audit template; checks that every path the file names exists on the branch; checks that test counts in the DONE file are the counts in the named log file | `ce-h6-<lane>-format.md`: missing heading / dead path / count mismatch rows | Orchestrator | Mismatch rows go back to the lane's builder; an empty table is spot-checked on two paths |
| **H7 `cleanuplist`** | After a lane is merged: lists the lane's worktree, its `node_modules` junction, its scratch files, its fake-engine work folders, its branch | `ce-h7-<lane>-cleanup.md`: a list, nothing removed | Sonnet executor or orchestrator | The remover checks each path is the lane's own before removing; `fixwave-a` is never on a list |
| **H8 `switchsync`** | Compares the switch table of contract section 6 with the switch declarations in code on both sides (key, type, default, Owner-only) after stage B | `ce-h8-switchsync.md`: one row per key, prototype value, server value, contract value | Orchestrator | Every row whose three values differ is opened; any default that is not OFF / empty is a stop |

**Sampling rule for every Haiku job:** the checker opens at least five rows or 10 % of the rows, whichever is more, and every row Haiku marked as different from expected. One wrong row found by the check means the whole job is redone by a Sonnet executor at low effort and that job type is not given to Haiku again in this wave. The result of each sampling check is one line in `05 Delivery Evidence/CE/ce-haiku-ledger.md` (job, rows, rows checked, wrong rows, who checked), kept by the orchestrator, so that the owner can see after the wave whether Haiku was worth using.

---

## 3. What Haiku must never do

1. **No money, tax or accounting rule:** nothing that touches paise, GST, rounding, folios, invoices, receipts, payslips, the UPI payload, a bank statement amount or a ledger. It does not even restate such a rule in its report.
2. **No security or privacy work:** the engine host, the manifest hash check, process starting, the switches' gating code, permissions and their seed rows, the egress gate, ID images, OCR text, retention, sealing, the installer scripts.
3. **No judgement on results:** it never writes PASS, FAIL, "looks fine" or a verdict; it never audits, never summarises an audit, never decides that a difference "does not matter". It copies and counts.
4. **No merges, no conflict resolution, no rebase, no cherry-pick, no push** of anything but its own report file on the branch its brief names.
5. **No edits to code, tests, migrations, `Hcc.slnx`, the migrations lock, the catalogue, CSS, `types.ts`**, and no edits to `CLAUDE.md`, `HANDOFF.md`, the Decision Register, the contract or the briefs. Corrections it thinks a document needs go into its report as "proposed edit: file, line, old, new".
6. **No heavy job and no lock:** it never calls `Invoke-Serialized.ps1`, never runs `npm test`, `npm run build`, `dotnet build`, `dotnet test`, the gate, an emulator, an APK or installer build. Light commands only, and only the ones its brief lists.
7. **No deletion** of any file, folder, junction, worktree or branch. It lists; someone else removes.
8. **Nothing in the Engine project but reading**, and it does not start the engine.
9. **No real data:** it never opens `E:\Projects\HCC\Existing Software`, a legacy extract, a backup, a real ID or guest file; its fixtures are invented and carry no real name or mobile number.
10. **No defaults, no decisions, no questions to the owner, no new sub sessions.** If its brief does not cover a case, it writes the case in its report under "not covered" and stops.

A Haiku session that meets something it would have to judge writes "needs a Sonnet / the orchestrator" beside that row and goes on with the next row.

---

## 4. The sessions, in order

Legend: **Model/effort** as in section 1. **Time** = wall clock on this PC under the one-heavy-job rule, with the lane's own test runs. **Usage** = rough share of one week's budget of that model (Sonnet builds are the large items; the figures are estimates taken from the SF2B and SF3 lanes of similar size and must be re-read against `get_usage` before each start). A session marked **(blocked)** is not started until its condition in contract section 10 or 12 is met.

### Stage P — preparation (HCC only; no engine file is needed)

| # | Session | Model / effort | Reads | Does | Produces | Must not touch | Done looks like | Checked by, how | Hands to | Time | Usage |
|---|---|---|---|---|---|---|---|---|---|---|---|
| S01 | Orchestrator: open the wave | Fable / high | contract, briefs, this file, `00resume.md`, SF3 gate report, usage | Confirms entry conditions E-1 and E-2 (contract §10); cuts `claude/ce` and its worktree; merges `claude/ce-plan` into it; checks reserved numbers against the lock and the register again | `claude/ce` pushed; a line in `ce-wave-log.md` | `main`; SF3 worktrees | Branch exists, tree clean, numbers confirmed | Itself (two git commands in the log) | S02, S03, S04 | 30 min | Fable 2 % |
| S02 | **H1 `reverify`** | Haiku / low | contract §2 table; the `claude/ce` tree | Section 2 job H1 | `ce-h1-reverify.md` | everything but its report | Every row has a state | Orchestrator, sampling rule | S05 (table corrected) | 30-40 min | Haiku small |
| S03 | **H2 `inventory`** | Haiku / low | brief H2 patterns; the tree | Section 2 job H2 | `ce-h2-inventory.md` | as S02 | Every pattern has a table and a count | Orchestrator re-runs two patterns | S05, later briefs B1, B2 | 30 min | Haiku small |
| S04 | **H4 `enginefacts`** | Haiku / low | the Engine files named in the brief, read only | Section 2 job H4 | `ce-h4-engine-pin.md` | the Engine tree (no write, no run) | Every value has a source line | Orchestrator opens three values | S05 | 20 min | Haiku small |
| S05 | Orchestrator: correct the contract | Fable / medium | S02-S04 reports | Corrects the integration table and the briefs' line numbers; decides whether stage A may start (E-3…E-6) or only P1 | commit on `claude/ce` | lane code | Table matches the tree | Itself | S06 | 45 min | Fable 2 % |
| S06 | **P1 `pdfseam`** build | Sonnet / medium | brief P1; contract §1, §3, §7 | Document PDFs take their renderer from the composition; a text-reading port for the goldens; the drift tool learns a second reader; **no output byte changes** | branch `claude/ce-pdfseam`, `ce-pdfseam-DONE.md` | every file outside brief P1; goldens | Goldens unchanged byte for byte; `dotnet build` 0 warnings; Reporting and Invoices tests green; `npm test` green | S07 audit; H5 and H6 before merge | S07 | 4-6 h | Sonnet 6-8 % |
| S07 | P1 audit | Opus / high | audit template + P1 block; DONE file; diff | Audits: is any printed document different, is the seam really the only construction site, are goldens untouched | `ce-pdfseam-AUDIT.md`, verdict | lane code | Verdict with numbered findings | Orchestrator reads the verdict | S08 or S09 | 1-1.5 h | Opus 4-5 % |
| S08 | P1 fix round (only after `FIX`) | Sonnet / high | the AUDIT file | Fixes the numbered findings as new commits; updates the DONE file | commits, DONE "Fix round 1" | anything not in a finding | Every finding answered | S07's session re-checks (`AUDIT2`) | S09 | 1-2 h | Sonnet 2 % |
| S09 | Merge P1 | Fable / high (review) + H5, H6 (Haiku) | diff, AUDIT, H5 and H6 reports | Reviews the diff, merges into `claude/ce`, runs `tsc`, has an executor run `dotnet build` and the Reporting tests through the lock | merge commit; line in `ce-wave-log.md` | `main` | Stage P check written in `ce-stageP-check.md` | Itself | Stage A | 1 h | Fable 2 % |

Stage P needs nothing from the Engine project and no owner decision except OD-1 (may it start before the engine is released; default yes). It is useful on its own: it removes the one place where a document PDF is built outside the composition.

### Stage A — the engine's place in HCC (needs entry conditions E-3 to E-6)

A1 and A2 may run together: their files are disjoint (server code against deployment scripts); the names they share are fixed in contract section 6.

| # | Session | Model / effort | Reads | Does | Produces | Must not touch | Done looks like | Checked by, how | Hands to | Time | Usage |
|---|---|---|---|---|---|---|---|---|---|---|---|
| S10 | **A1 `host`** build (S) | Sonnet / medium | brief A1; contract §1, §3, §6, §11; the pinned engine client source, read only | New project that holds the copied client file and is the only place that may start the engine; the port, the pin check, the switch group "Document engine" on both sides, the System health block, the fake engine for tests, the architecture tests | `claude/ce-host`, `ce-host-DONE.md` | the Engine tree; `Hcc.Infrastructure.Egress`; any business module | With the path empty no process is ever started (test); with a wrong manifest hash the engine is refused (test); every switch OFF in every seed; architecture tests green | S12 audit; H5, H6 | S12 | 8-10 h | Sonnet 12-15 % |
| S11 | **A2 `deploy`** build (S) | Sonnet / medium | brief A2; `deployment/windows/*`; the engine's `docs/deployment/windows.md`, read only | Installer and install script gain an optional step that places the verified engine folder beside the server, sets its rights, checks it from outside, writes the path and hash settings; firewall rule covers the engine's `node.exe`; deployment text checks; **nothing is run** | `claude/ce-deploy`, `ce-deploy-DONE.md` | running any setup or deployment script; the engine package | `Test-HccDeployment.ps1` checks added and green under PowerShell 5.1 and 7; a setup built without an engine folder is unchanged | S13 audit; H5, H6 | S13 | 5-7 h | Sonnet 8-10 % |
| S12 | A1 audit | Opus / high | audit template + A1 block | Security audit: process start, argument array, input roots, temp folder rights, pin check order, what is logged, fail-closed behaviour, the fake engine cannot ship | `ce-host-AUDIT.md` | lane code | Verdict | Orchestrator | S14 / fix | 2 h | Opus 6-8 % |
| S13 | A2 audit | Opus / high | audit template + A2 block | Security audit: folder rights, hash verified from outside the folder before first use, upgrade and uninstall, no secret in a script, no step that would run on a development PC | `ce-deploy-AUDIT.md` | lane code | Verdict | Orchestrator | S14 / fix | 1.5 h | Opus 5 % |
| S14 | Fix rounds A1 / A2 (as needed) | Sonnet / high | AUDIT files | As S08, same builder sessions | commits | — | Findings answered; Opus `AUDIT2` | Opus re-check | S15 | 1-3 h each | Sonnet 3-5 % |
| S15 | Merge A2 then A1; stage A check | Fable / high + Sonnet executor / low + H5, H6 | diffs, audits | Merge; executor runs `dotnet build`, `Hcc.Architecture.Tests`, the new `Hcc.CoreEngine.Tests`, `Hcc.Platform.Tests`, `npm test` through the lock; line-ending check | `ce-stageA-check.md` | `main` | All named runs green with counts | Orchestrator reads the logs | Stage B | 2 h | Fable 3 %, Sonnet 2 % |

### Stage B — the first three uses (from the merged head of stage A; up to three builders if the PC is free)

| # | Session | Model / effort | Reads | Does | Produces | Must not touch | Done looks like | Checked by, how | Hands to | Time | Usage |
|---|---|---|---|---|---|---|---|---|---|---|---|
| S16 | **H3 `fixtures`** | Haiku / low | brief H3; the import templates named there | Section 2 job H3 | fixture CSVs + manifest on `claude/ce-xlsimport` | code, tests | Files and manifest exist | B1 builder's test | S17 | 30 min | Haiku small |
| S17 | **B1 `xlsimport`** build ($) | Sonnet / medium | brief B1; S03 inventory; S16 fixtures | An Excel workbook may be picked where a CSV is taken today (masters import, bank statement import); the server turns it into the same CSV text and hands it to the existing planner and parser; refusal rules; switch OFF | `claude/ce-xlsimport`, `ce-xlsimport-DONE.md` | the planner's and the bank parser's rules; any figure | The golden: the same data as CSV and as Excel gives an identical plan and identical paise totals; with the switch OFF nothing changes | S20 audit; H5, H6 | S20 | 8-10 h | Sonnet 12-15 % |
| S18 | **B2 `pdfuni`** build ($) | Sonnet / medium | brief B2; S03 inventory | A second PDF writer behind the existing renderer seam for the report ids named in a switch list (empty by default); real text reading for its goldens; fallback to today's writer on any doubt | `claude/ce-pdfuni`, `ce-pdfuni-DONE.md` | every figure, total and rounding of a report; the document PDFs (lane C2) | With the list empty every PDF is byte-identical to today; for the pilot report the text lines equal the golden except the rupee sign | S21 audit; H5, H6 | S21 | 8-10 h | Sonnet 12-15 % |
| S19 | **B3 `qrcheck`** build | Sonnet / medium | brief B3; the QR file of SF3 lane C2 | A server port for making a QR or barcode through the engine (used by later lanes), and a check that reads back, with the engine's independent reader, the QR codes HCC's own drawing makes | `claude/ce-qrcheck`, `ce-qrcheck-DONE.md` | the survey page's behaviour; `domain/qr.ts` rules (a defect found is reported, not patched here) | Every survey-card payload shape decodes to the same bytes; the port refuses when the engine is off | Sonnet self-check + orchestrator diff review (no money, no personal data); H5, H6 | S22 | 4-5 h | Sonnet 6-8 % |
| S20 | B1 audit | Opus / high | audit template + B1 block | Money and security audit: exact strings, no number passes through a double, refusal on review or unknown warning, upload size, file type by content, nothing stored that was refused | `ce-xlsimport-AUDIT.md` | lane code | Verdict | Orchestrator | fix / merge | 2 h | Opus 6-8 % |
| S21 | B2 audit | Opus / high | audit template + B2 block | Print audit: totals identical, fallback complete, list empty = byte-identical, golden change named and limited to the rupee sign, no personal data in engine logs | `ce-pdfuni-AUDIT.md` | lane code | Verdict | Orchestrator | fix / merge | 2 h | Opus 6-8 % |
| S22 | Fix rounds B1 / B2 / B3 (as needed) | Sonnet / high | AUDIT files | As S08 | commits | — | Opus `AUDIT2` for B1, B2 | Opus re-check | S23 | 1-3 h each | Sonnet 4-6 % |
| S23 | Merge B3 → B1 → B2; stage B check; **H8 `switchsync`** | Fable / high + Sonnet executor / low + Haiku | diffs, audits, H5, H6, H8 | Merge in that order (smallest first); executor runs the stage check list of contract §9 through the lock | `ce-stageB-check.md`, `ce-h8-switchsync.md` | `main` | Named runs green; every switch default OFF on both sides | Orchestrator | Stage C or D | 3 h | Fable 4 %, Sonnet 3 % |

### Stage C — lanes that wait for a named condition (contract §10 and §12)

Each lane starts only when the orchestrator has written in `ce-wave-log.md` which condition was met and how. A lane that is still blocked when stage D starts is listed in the HANDOFF as "not built, waiting for …" and the wave closes without it.

| # | Session | Model / effort | Blocked on | Does | Produces | Audit | Time | Usage |
|---|---|---|---|---|---|---|---|---|
| S24 | **C1 `idocr`** design note, then build (S) | Sonnet / medium (design), medium (build) | OD-4 (retention and photo size), OD-5 (new switch wording), ED-4 (an engine package with Tesseract that the hotel PC may hold), ED-5 (the Tesseract advisories answered) | Step 1: design note and a measurement plan for ID photo size, then stop. Step 2 after release: the engine behind `IIdOcrEngine`, the capture and review screen in the production client, the new switch, OFF | `ce-idocr-DESIGN.md`; later `claude/ce-idocr`, DONE | Opus / high, security and personal data (S25), 2-3 h, Opus 8-10 % | design 3 h; build 10-12 h | Sonnet 16-20 % |
| S26 | **C2 `pdfdocs`** build ($) | OD-6 (the owner has seen and approved the pilot report pages of B2) and B2 merged | Invoice, receipt, credit note and payslip PDFs through the engine writer, one document kind per switch entry, OFF; the owner approves each kind page by page | `claude/ce-pdfdocs`, DONE | Opus / high (S27), 2-3 h, Opus 8 % | 8-10 h | Sonnet 12-15 % |
| S28 | **C3 `upiqr`** build ($, S) | OD-7 (the hotel's UPI id and payee name, whether the amount is in the code) and C2 merged, B3 merged | A UPI payment QR on the printed invoice, built from the invoice balance to the paisa, read back before printing, OFF | `claude/ce-upiqr`, DONE | Opus / high (S29), 2 h, Opus 6 % | 5-6 h | Sonnet 8-10 % |

C1, C2 and C3 do not share files (documents capture; reporting documents; invoice document model and codes port), but C3 needs C2's document path, so the order is C2 → C3; C1 may run beside either.

### Stage D — close (orchestrator, Sonnet executors, one at a time)

| # | Session | Model / effort | Does | Produces | Checked by | Time | Usage |
|---|---|---|---|---|---|---|---|
| S30 | **D1 `screens`** | Sonnet / low-medium | One phone and one tablet emulator pass (one emulator at a time), text size 1.0 and 1.3, over the new screens: Excel file picker and refusal messages, "Document engine" settings group, System health block, and the ID review screen if C1 is in | screenshots in `05 Delivery Evidence/CE/screens/`, `ce-screens.md` | Orchestrator looks at every screenshot | 3 h | Sonnet 4 % |
| S31 | **D2 `enginecheck`** | Sonnet / low | The real-engine contract check `tools/ce-contract-check.ps1` against the pinned engine package folder, through the HCC lock and only after the Engine project's lead session has agreed the time (its run-token rule); if no package folder is on this PC it reports **not run**, never pass | `ce-enginecheck-<date>.md` with the engine version, manifest hash, per-operation result | Orchestrator; the pinned hash must be the one in the pin sheet | 1 h | Sonnet 2 % |
| S32 | **Full gate** | Sonnet / low | `Start-Gate.ps1 -Wave ce` on a clean `claude/ce`, when no other project is testing | `05 Delivery Evidence/Gates/ce-gate-<stamp>.md` | Orchestrator reads counts from the report | 1 h 40 min | Sonnet 3 % |
| S33 | **APK v28** (versionCode 29) and **server setup** build | Sonnet / low-medium | APK demo + server, emulator report; `Build-Installer.ps1` builds the setups (built, **never run**), with the engine folder if E-3 gave one, without it otherwise | APK and setup files in `E:\Projects\HCC\Builds\<date>\` and `E:\Projects\HCC\Installers\`, `APK_v28_Emulator_Report.md` | Orchestrator; hashes in the report | 3-4 h | Sonnet 5 % |
| S34 | **H6 / H7 sweep** | Haiku / low | Evidence format check of every DONE and AUDIT file; clean-up lists for every lane | reports | Orchestrator; a Sonnet executor removes what is on the lists | 40 min | Haiku small |
| S35 | Orchestrator: documents and the owner's go | Fable / high | Wave summary for the owner; asks for the go for `main` (secret scan first); after it: HANDOFF session, CLAUDE.md paragraph, Decision Register rows from the DONE files, memory, `inventory.md`, `00resume.md`, graph and vault refresh; archives every sub session | documents; tag `wave/ce` | The owner | 2-3 h | Fable 5 % |

---

## 5. The fix-round loop (the same for every audited lane)

```
Sonnet build ──► DONE file ──► Haiku H5 + H6 (facts only) ──► Opus audit (AUDIT.md)
                                                               │
                         PASS / PASS WITH NOTES ◄──────────────┤
                                  │                            └─► FIX (numbered findings)
                                  │                                   │
                                  │                     same Sonnet builder, effort high:
                                  │                     new commits on top (never amend),
                                  │                     DONE file "Fix round n", mutation check again
                                  │                                   │
                                  │                     same Opus session re-checks only the
                                  │                     difference ──► AUDIT2.md (AUDIT3 at most)
                                  ▼
                 orchestrator reads the diff and the notes, merges, runs the stage check
```

Rules of the loop: the auditor never edits the lane; the builder never argues a finding away in the DONE file (it fixes it, or writes "not fixed: reason" and the orchestrator decides); a should-fix note of a `PASS WITH NOTES` is fixed before the merge unless the orchestrator records why not; after the third audit of one lane the orchestrator stops the lane and takes the question to the owner; a fixer does not touch the lane while its audit is running; a finding that changes a rule (not a defect) goes to the orchestrator as a decision, with a default.

---

## 6. Hand-offs in one picture

```
Haiku H1, H2, H4 ─► orchestrator corrects contract ─► P1 (Sonnet) ─► Opus ─► merge
                                                         │
     entry E-3…E-6 met ─► A1 ‖ A2 (Sonnet) ─► Opus ‖ Opus ─► merge A2, A1 ─► stage A check
                                                         │
     Haiku H3 ─► B1 ‖ B2 ‖ B3 (Sonnet) ─► Opus (B1, B2) ─► merge B3, B1, B2 ─► Haiku H8 ─► stage B check
                                                         │
     conditions met? ─► C1 / C2 → C3 (Sonnet) ─► Opus each ─► merge ─► stage C check
                                                         │
     D1 screens ─► D2 real-engine check ─► gate ─► APK v28 + setup build ─► Haiku H6, H7 ─► owner's go ─► documents
```

What each hand-off carries: a builder hands the auditor the branch name, the base commit, the DONE file path and nothing else (the auditor reads the code, not the builder's opinion); the auditor hands back a verdict and numbered findings; Haiku hands a table; the orchestrator hands the next lane the merged head hash. No agent hands work to another agent directly: every hand-off goes through the orchestrator, which is the only session that starts sessions.

---

## 7. Rough calendar on one PC

Assumptions: the PC is shared with ETP and the Engine project (no HCC heavy job while another project tests, unless the owner allows it that day); a full `npm test` is about 12 minutes, a server test project 5-30 minutes, the gate about 1 h 40 min; the weekly usage resets on Saturday 15:30 IST; the 90 % stop rule holds.

| Day | Work | Heavy jobs that day (through the lock, one at a time) |
|---|---|---|
| **Day 0** (any time after SF3 is gated) | S01-S05: open the wave, three Haiku jobs, contract corrected | none |
| **Day 1** | S06-S09: P1 build, audit, fix, merge | P1's test runs (about 1.5 h in all) |
| *wait* | **Stage A waits for the engine's release build and clean-PC test (E-3) and the owner's answers OD-2, OD-3.** The wait may be days or weeks; nothing of the wave runs meanwhile | — |
| **Day 2** | S10, S11 builds side by side | A1's builds and tests; A2 has no heavy job (PowerShell text checks are light) |
| **Day 3** | S12, S13 audits (they read; they need no lock), S14 fixes, S15 merge and stage A check | stage A check (about 1.5 h) |
| **Day 4** | S16, S17, S18, S19: three builders | the three lanes queue for the lock: expect each builder to wait; this is the slowest day |
| **Day 5** | S20, S21 audits, S22 fixes, S23 merges, stage B check | stage B check (about 2 h) |
| **Day 6** | S30-S33: screens, real-engine check, gate, APK and setup build | emulator (alone), gate (alone, 1 h 40), APK build |
| **Day 7** | S34, S35: sweep, summary, the owner's go, documents | none |
| **Later, per lane** | C2 `pdfdocs` 1.5 days, C3 `upiqr` 1 day, C1 `idocr` 2-2.5 days, each with its audit, then a second gate and APK if any of them is merged | as above |

**Total for the unblocked part (stages P, A, B, D):** about seven working days, of which one (day 1) can be done now and six only after the engine is released. **Usage, rough:** Sonnet 85-110 % of one week spread over two weeks (so the wave crosses at least one weekly reset: plan the stop at 90 % between stage A and stage B, or between stage B and stage D); Opus 35-45 % of one week; Fable 20-25 %; Haiku small. The blocked lanes together add about Sonnet 40-50 % and Opus 20-25 %.

**The earliest possible finish** is therefore not set by HCC: it is the Engine project's release date plus about seven working days.

---

## 8. What the orchestrator checks before each start (the short list)

1. Usage (`get_usage`): below 90 % weekly, and enough of the five-hour window for the session to reach its hand-back.
2. The lane's entry condition is written as met in `ce-wave-log.md`, with the evidence (a commit, a file, the owner's words quoted).
3. No more than three builders alive; no other project testing (or the owner's word for that day); no gate running.
4. The base head of the stage is pushed and the brief's base commit is replaced by it.
5. For an audited lane: an Opus slot is free for the same day (a lane is not left unaudited overnight with a merge waiting).
6. Sub sessions are started from `E:\Projects\HCC`, with the full worktree path in the brief, and only on a turn the owner began (the app refuses otherwise: ask on his next message).
