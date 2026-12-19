# Wave CE — lane briefs (paste-ready)

Written 19 Dec 2026 for `02 Planning/agents/CE-CONTRACT.md` (scope, file ownership, migrations 5000+, DEC-336+, switches, goldens, order, gate) and `02 Planning/agents/CE_Agent_Plan.md` (who runs when). One brief per lane. The orchestrator pastes **the standard block and one brief** into one sub session started from `E:\Projects\HCC`, after replacing `<lane>`, `<LANE>` and `<base>`.

**Order:** Stage P: P1 `pdfseam`. Stage A: A1 `host` ‖ A2 `deploy`. Stage B: B1 `xlsimport` ‖ B2 `pdfuni` ‖ B3 `qrcheck`. Stage C (**blocked**): C2 `pdfdocs` → C3 `upiqr`; C1 `idocr` beside. Stage D: orchestrator and executors.
**Models:** builds = Sonnet, effort medium (fix rounds high). Audits = Opus, effort high. Haiku jobs = Haiku, effort low.
**`<base>`** = the `claude/ce` head of the lane's stage; the orchestrator fills it in.

---

## Standard set-up and rules (paste in front of every builder brief)

- You are a **Sonnet builder**. You build and run your lane. You never audit your own lane for the owner, never merge, never ask the owner. Opus audits; the orchestrator merges and gates.
- **Worktree and branch.** Create them from `E:\Projects\HCC\worktrees\ce` (git commands with that folder as working directory): `git worktree add "E:\Projects\HCC\worktrees\ce-<lane>" -b claude/ce-<lane> <base>`. Then: `cmd /c mklink /J "E:\Projects\HCC\worktrees\ce-<lane>\03 Prototype\node_modules" "E:\Projects\HCC\worktrees\fixwave-a\03 Prototype\node_modules"`. Work only there. Never touch another worktree, `main`, `E:\Projects\HCC\Hotel Control Centre`, `worktrees\fixwave-a`, `.claude/launch.json`. Never bare `git stash`, never `git reset --hard`.
- **The Engine project `E:\Projects\Engine` is read only.** Never write there, never run its tests, never start its engine. Your tests use HCC's **fake engine** (`08 Production/tests/Hcc.FakeEngine`, built by lane A1). Engine facts come from the pin sheet `05 Delivery Evidence/CE/ce-h4-engine-pin.md`; if you need a field name, read the pinned engine's schema file and list it in your DONE file under "Engine facts relied on".
- **Heavy jobs only through the lock**, one at a time, PowerShell 7: `pwsh -NoProfile -File "E:\Projects\HCC\worktrees\ce-<lane>\tools\Invoke-Serialized.ps1" -WorkingDirectory "E:\Projects\HCC\worktrees\ce-<lane>\<03 Prototype|08 Production>" -Label ce-<lane> -Command "<command>"` (`npm test`, `npm run build`, `dotnet build`, `dotnet test`). Exit 75 = wait and call again; never kill a job that holds the lock. `npx tsc --noEmit` and single-file `node tests/<file>.mjs` need no lock. No heavy job while another project is testing on this PC. **Do not end your turn while a run is going**; read counts from the logs.
- **Commit and push after every stage** of your work (`git push -u origin claude/ce-<lane>`). Messages end with `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`.
- **Rules of the code.** Integer paise; simulated clock; fictional data, no real guest name or mobile; **no new npm or NuGet package**; prototype mutations through `execute(state, uid, cmd)`; typed `HccError` with the same code and words on both sides (contract §6.3); new state fields optional; no `SCHEMA` bump; no golden change unless this brief names it; colours as tokens; DEC-213; Owner-only for the engine settings; phone 48 px targets, 16 px text. **Prototype and server end with the same rule.**
- **Rules of this wave (contract §1 rules 16-21).** Only `Hcc.CoreEngine` starts the engine. No `HttpClient`, socket or localhost API. Fail closed: not configured, not verified, any switch OFF, or operation missing → typed refusal and today's path. A `completed` answer with `requiresReview` or an unknown warning is `ENGINE_NEEDS_REVIEW`. No amount or identifier through a floating-point number. Files only in the per-call work folder, removed afterwards. Nothing personal in the call log. **With every `engine.*` switch at its default, every output is byte-identical to `<base>`: prove it with a test.**
- **Shared files** (`Hcc.slnx`, migrations lock, `BuiltinSettings.cs`, `ConfigCatalog.cs`, `ReportingModule.cs`, `Program.cs`, report catalogue, `clients/errors.ts`, `v22-fixes.css`, `navmap.ts`, `FROM_MAIN`, `types.ts`, `tools/ce-contract-check.ps1`, `third-party/*.json`) only by appending inside a block marked `CE-<LANE>`. Keep line endings: `git diff --stat` and `git diff --stat --ignore-cr-at-eol` show the same numbers.
- **Migrations:** only your reserved numbers; idempotent; `node tools/migrations-lock.mjs --add` from `08 Production` (add `--accept-out-of-order "CE <lane>: reserved range"` if it refuses) and a line in `Hcc.slnx`. Use one only if needed.
- **Checks before hand-back:** `npx tsc --noEmit`; `dotnet build Hcc.slnx` (0 warnings, 0 errors); your area's test projects with `-maxcpucount:1`; your own new tests; the full `npm test` once (no summary line = failed run). Never `dotnet test Hcc.slnx`. Report start and end counts measured on your own branch.
- **Do not edit** `HANDOFF.md`, `CLAUDE.md`, `Resume.md`, `00resume.md`, `inventory.md`, the Decision Register, owner-answer files, memory, graph output, the vault. Decision proposals (your reserved DEC numbers) go in the DONE file.
- **Defaults, not questions,** except where this brief says the lane is blocked or tells you to stop.
- **Honesty.** A failing or skipped test is reported as such. Never weaken an existing test. Every new test must fail when the code it covers is removed: one mutation check per money or security rule, result in the DONE file, mutation never committed.
- **Hand-back = all of:** committed, pushed, and `05 Delivery Evidence/CE/ce-<lane>-DONE.md` with the headings of contract §1 rule 13. Your final reply repeats the head hash and the counts, and says the `node_modules` junction is still in place.

---

## Brief P1 — `pdfseam` ($): document PDFs take their renderer from the composition

**Goal in plain words.** Reports get their PDF writer from one place (`IReportRenderer`). Invoices, receipts, credit notes and payslips do not: their service builds its own writer with `new PdfRenderer()`. Remove that one exception, and give the PDF tests a text-reading port, so that a later lane can put a second writer behind a switch. **Not one byte of any PDF may change.**

**Reserved:** no migration; DEC-353. **Needs nothing from the Engine project.**

**Read first:** contract §1, §2 rows 1-4, §3 (P1), §7 (P1); `02 Planning/agents/RPT-ARCHITECTURE.md` §4.3 and §10. Code: `08 Production/src/Hcc.Reporting/Documents/DocumentService.cs` (line 34), `ReportingModule.cs` (33-37), `ReportService.cs` (85), `Renderers.cs` (95-156), `MinimalPdfWriter.cs` (18-32, 95-107), `src/Hcc.Application/Reporting/Rpt/ReportContracts.cs` (70-74); tests `tests/Hcc.Reporting.Tests/RendererTests.cs`, `Documents/DocumentTests.cs`, `Documents/DocumentSqlTests.cs`, `MeasStudyPackTests.cs`; `tools/pdf-drift.mjs`.

**Files you may change.** Contract §3 (P1 row), nothing else.

**Steps.**
1. Start counts. Then, **before any edit**, render every document kind and every report PDF test fixture and record the sha256 of each (a small test or script of your own; table in the DONE file).
2. `Documents/DocumentService.cs`: take the PDF renderer through the constructor from the composition. Register it in `ReportingModule.cs` so that the same instance type as today is used.
3. New `PdfTextPorts.cs`: `IPdfTextReader` with one method (bytes → text lines). `PdfText` in `MinimalPdfWriter.cs` implements it; the writer code is not touched. The four test files read text through the port.
4. `tools/pdf-drift.mjs`: accept a second, named reader (a function slot with today's as the default), no behaviour change.
5. New `CePdfSeamTests.cs`: (a) a counting test renderer is called for every document kind; (b) a source scan finds no `new PdfRenderer(` outside the composition; (c) the hashes of step 1 are unchanged.
6. Mutation check: put `new PdfRenderer()` back in the service → test (a) fails. Commit, push, DONE file.

**Golden:** every hash of step 1 identical after the change.
**Must not:** change `MinimalPdfWriter`'s output, any layout, any golden, any report; add the engine or any switch; touch the prototype.
**Done looks like:** hand-back as the standard block; decision proposed DEC-353 ("document PDFs use the composed renderer").

---

## Brief A1 — `host` (S, security lane): the one door to the engine

**Goal in plain words.** Give HCC one small project that is the **only** place allowed to start the document engine, as a child process without network. It checks that the installed engine is the pinned one before first use, obeys the Owner's switches, logs each call without content, and reports its state on the System health screen. Ship a fake engine so that every other lane can be tested without the real one. With no path configured, HCC must behave exactly as today.

**Reserved:** migrations 5000-5004 (planned: 5000 settings seed, 5001 `ops.engine_call_log`); DEC-348-350.

**Read first:** contract §0.3, §1 (rules 16-21), §2 rows 5-10, 12, 16, 23, §3 (A1), §6 (all of it: these names are fixed), §7 (A1), §11; the pin sheet. Engine, read only: `adapters/dotnet/Saagar.CoreEngine.Client/CoreEngineClient.cs` and the two generated files beside it, `adapters/client-retry-v1.json`, `docs/api/MODULE_CONTRACT.md`. HCC code: `tests/Hcc.Architecture.Tests/EgressTests.cs`, `src/Hcc.Operations/ScriptBackupGate.cs`, `src/Hcc.Api/Endpoints/EgressEndpoints.cs` (28-80, 158), `src/Hcc.Application/Configuration/BuiltinSettings.cs` (144), `src/Hcc.Domain/Configuration/ConfigCatalog.cs`, `src/Hcc.Api/Program.cs` (29-30), `SystemHealthService.cs` (102-155); prototype `domain/streams/egress.ts`, `domain/streams/measure.ts` (172, 188), `clients/errors.ts`.

**Files you may change.** Contract §3 (A1 row).

**Steps.**
1. Start counts.
2. New project `src/Hcc.CoreEngine` (net10.0, no package reference). Copy the three client files **unchanged** into `Client/`; record them in `third-party/source-reuse.json` (source path, engine version and commit from the pin sheet, sha256 of each file).
3. `EnginePorts.cs` in `Hcc.Application/Engine`: `IDocumentEngine` with `Status()` and `ExecuteAsync(use, operation, input, files, ct)` returning a typed result (ok with output and artifact paths, or one of the four `ENGINE_*` refusals). No engine client type appears outside `Hcc.CoreEngine`.
4. `EngineHost.cs`: the gate of contract §6.2 in this order: configured → verified → `engine.enabled` → the use's switch → operation in capabilities. Per-call work folder under `WorkDirectory`, passed as the input root, removed in a `finally`. Timeout from options (default 60 s for CE's uses), kill on cancel, output cap. Result mapping of rule 18. One call at a time per server (a semaphore), so that a burst cannot start many processes.
5. `EnginePin.cs`: before the first call after start, compute the sha256 of the package manifest file and compare with `ManifestSha256`; compare the version from capabilities with `EngineVersion`. A mismatch refuses every call until restart and shows on health. The result is cached; the file is not re-hashed per call.
6. Settings: the switch group "Document engine" and the keys of §6.2 in `BuiltinSettings.cs` / `ConfigCatalog.cs` (Owner-only, OFF / empty), migration 5000. **Do not touch any `net.*` key or text.**
7. Call log: migration 5001 `ops.engine_call_log` (time, use, operation, result code, duration ms, bytes in, bytes out, retried yes / no). No file name, no content, no user text.
8. `EngineEndpoints.cs`: `GET /system/engine` (Owner, System admin): configured, verified, version, each switch, last result code, counts of the last 14 days. Follow the separate-endpoint pattern of `EgressEndpoints.cs:74-80`; do not edit `SystemHealthService.cs`.
9. Fake engine `tests/Hcc.FakeEngine`: a console program that speaks the engine's request / response envelope from canned files and can be told to delay, fail, exit with `0xC0000005`, answer `requiresReview`, or write a marker file. **It must never be part of a setup:** add a deployment text check line for lane A2 to pick up (name it in your DONE file) and an architecture test that no `src` project references it.
10. `EngineDoorTests.cs` (architecture): engine client types only in `Hcc.CoreEngine`; `Process.Start` / `ProcessStartInfo` in `src` only in an allow-list of the files that have it today plus `Hcc.CoreEngine/Client`.
11. Prototype twin: `domain/streams/engine.ts` (same keys, defaults, Owner-only), the settings group, the health block reading `GET /system/engine`, "needs the hotel server" in the demo, the four error texts.
12. `tools/ce-contract-check.ps1`: skeleton that takes a package folder, checks the manifest hash against a given pin, asks capabilities, and has empty `CE-<LANE>` blocks. It prints "not run" and exits 0 with that word when no folder is given. **Do not run it against the real engine.**
13. Tests of contract §7 (A1). Mutation checks: remove the pin comparison; remove the `engine.enabled` test; remove the folder clean-up. Commit, push, DONE file.

**Must not:** edit `Hcc.Infrastructure.Egress` or the egress architecture test; change `ProcessScriptRunner`; add any business use of the engine; turn any switch on in any seed; write to the Engine tree; log content.
**Done looks like:** standard hand-back; "Engine facts relied on" lists every envelope field you used and where you read it; decisions proposed DEC-348-350 (the door, the pin check, the call log).

---

## Brief A2 — `deploy` (S, security lane): the engine as an optional setup component

**Goal in plain words.** Teach the server setup and the install script to place a **verified** engine folder beside the HCC server, readable by the service and writable only by administrators, and to write the five settings. A setup built without an engine folder must be exactly today's setup. **Nothing is run on this PC: you write scripts and text checks only.**

**Reserved:** no migration; DEC-351-352.

**Read first:** contract §2 rows 11, 12, 24, §3 (A2), §6.1, §7 (A2), §11 (ED-3, ED-8). Engine, read only: `docs/deployment/windows.md`, `scripts/package-contents.json`, `scripts/tools-lock.json`. HCC: `08 Production/deployment/windows/installer/Hcc.iss` (81-102: the optional SQL media `#ifdef` pattern), `Build-Installer.ps1` (19-26, 326-335, 353), `Install-HccServer.ps1` (around 609), `tests/Test-HccDeployment.ps1` (324, 1424), `appsettings.Production.sample.json`.

**Steps.**
1. `Build-Installer.ps1`: optional parameter for a released engine package folder. When given: verify its manifest hash against a parameter the caller must also give (no default), then define the Inno symbol. When not given: no change.
2. `Hcc.iss`: an `#ifdef` block that copies the folder to `{app}\engine`; component named "Document engine (optional)".
3. `Install-HccServer.ps1`: a step that (a) sets the folder's rights: administrators full, the service account read and execute, nobody else; (b) verifies the manifest hash **from outside the folder** against the value carried by the setup; (c) creates the work directory with rights for the service account only; (d) writes `Hcc:CoreEngine:*`; (e) adds an outbound **block** firewall rule for the engine's `node.exe`. A failed check leaves the settings empty and says so in plain words; the HCC install still succeeds.
4. Upgrade: replace the folder as a whole, re-verify, rewrite the pin. Uninstall: remove folder, work directory, rule and settings.
5. `appsettings.Production.sample.json`: the five keys, empty. `third-party/packages.json`: the engine package as a shipped component with its bundled tools (from the pin sheet).
6. `Test-HccDeployment.ps1`: the checks of contract §7 (A2), plus "no step starts the engine" and "no file of `Hcc.FakeEngine` is in the file list". Run it under Windows PowerShell 5.1 and PowerShell 7 (it is a text check and is light).

**Must not:** run a setup, the install script or any deployment step; copy an engine package into the repo; put a hash, password or path of this PC in a script; edit server code (lane A1 runs beside you).
**Done looks like:** standard hand-back; "Not verified" states plainly that nothing was installed anywhere; decisions proposed DEC-351-352.

---

## Brief B1 — `xlsimport` ($ money lane, with a security side): Excel in front of the two CSV imports

**Goal in plain words.** Where staff must save a sheet as CSV today (masters import, bank statement import), let them pick the Excel file. The server asks the engine for the cells, writes **the same CSV text** a person would have saved, and hands it to the import that exists. Nothing behind that point changes: same planner, same parser, same checks, same totals. If anything about the file is doubtful, refuse it with a plain message.

**Reserved:** migrations 5005-5009 (expected: none); DEC-354-356.

**Read first:** contract §1 (rules 17-20), §2 rows 13-15, §3 (B1), §6, §7 (B1), §12 (OD-8); `ce-h2-inventory.md`; the fixtures manifest of Haiku job H3. Engine, read only, at the pin: the `sheet.import` input and output schemas. HCC code: `ImportService.cs` (81-98), `ImportContracts.cs`, `CsvTable.cs`, `BankRecon.cs` (25, 58, 131, 366), `AccountingYearBankEndpoints.cs` (50, 90); prototype `features/masters/MastersIo.tsx`, `features/accounting/acc4-ui.tsx`.

**Steps.**
1. Start counts. Write `05 Delivery Evidence/CE/ce-xlsimport-fixture-request.md` (which masters template and which bank layout, their header order and date form) and push, so that Haiku job H3 can write the fixture files while you go on. **First question, before code:** how does a number cell arrive from `sheet.import` at the pin (exact text, integer, or a JSON floating-point number)? Write the answer with the schema line in the DONE file. If only a floating-point number is available, **stop and report**: the lane is not buildable under rule 19.
2. `SheetToCsv.cs`: workbook bytes → engine (`sheet.import`, use `engine.sheets.import`) → CSV text. Rules: one sheet with data, or the caller names the sheet (`XLS_SHEET_CHOICE`); any formula cell → `XLS_FORMULAS`; macro workbook → `XLS_MACROS`; over 2 MB or over the existing row limit → `XLS_TOO_LARGE`; the file must be a workbook by its content, not its name; text cells kept exactly (leading zeros); amounts written as plain digits with a dot and two decimals, no grouping; dates written in the template's date form; empty cell → empty field; quoting as the existing CSV reader expects. Review flag or unknown warning → `ENGINE_NEEDS_REVIEW`.
3. Entry points: an optional workbook field (base64) and sheet name on the masters upload request and on the bank import body. When present and the use is effective: convert, then call the **existing** `PlanText` / `Parse` unchanged. When present and not effective: the typed refusal. Nothing of a refused file is stored.
4. Prototype: the two file choices accept `.xlsx` when the server says the use is effective; every refusal message of §6.3; in the demo "Excel files need the hotel server". The prototype does **not** parse Excel itself.
5. Tests and golden of contract §7 (B1), with the fake engine fed from the fixtures. Mutation checks: let a formula cell through; format an amount with grouping; skip the review flag.
6. Add your block to `tools/ce-contract-check.ps1` (one fictional workbook → cells → the CSV equals the fixture CSV). Do not run it.

**Golden:** contract §7 (B1): identical plan from CSV and Excel; 11,800,050 paise; bank totals 23,600,100 and 5,900,050 paise.
**Must not:** change a rule of the planner or the bank parser, a limit in `CsvTable.cs`, a template, a posted figure; accept `.xls`, `.xlsm` or `.csv` through the new field; keep the uploaded file.
**Done looks like:** standard hand-back; "For the CA": none expected; decisions proposed DEC-354-356.

---

## Brief B2 — `pdfuni` ($ money lane): the engine's PDF writer behind the report seam

**Goal in plain words.** HCC's PDF writer prints "Rs." for ₹ and "?" for every Hindi or Marathi letter. Put the engine's writer behind the existing renderer seam, used **only** for the report ids the Owner lists (the list ships empty), with today's writer as the fallback on any doubt. Prove it on one internal test report. No figure, total or rounding of any report changes; with the list empty every PDF is byte-identical.

**Reserved:** migrations 5010-5014 (planned: 5010 export log column `renderer`); DEC-357-359.

**Read first:** contract §1, §2 rows 2-4, §3 (B2), §6, §7 (B2), §12 (OD-6, OD-12); `RPT-ARCHITECTURE.md` §4.3, §10; P1's DONE file. Engine, read only, at the pin: the `pdf.render` report-v1 schema (blocks, presets, `generatedAt`, `options.missingGlyph`). HCC code: `ReportContracts.cs`, `ReportingModule.cs`, `ReportService.cs` (85), `Renderers.cs`, `PrintModel.cs`.

**Steps.**
1. Start counts. Check whether the renderer is handed the report id. If not, carry it on the print model as a new optional field (smallest change; list it in the DONE file).
2. `EnginePdfRenderer.cs`: **the** registered PDF renderer becomes a chooser that wraps today's `PdfRenderer` (one renderer per format stays true, `ReportService.cs:85`). If the report id is in `engine.pdf.reports` and the use is effective: map the print model to report-v1 (`EngineReportModel.cs`), preset `noto`, `generatedAt` from HCC's clock, page size from the model; call the engine; on anything but a clean result use today's writer. Record `renderer` (`engine` / `builtin`) and the fallback reason in the export log.
3. Money text: every amount string is produced by HCC (`CellText.Rupees` and friends) and passed as text. The engine formats nothing. The only wanted difference is the rupee sign.
4. New report `rpt.admin.engine-test` on both sides (Owner, System admin): a fixed table of fictional rows with ₹ amounts, a totals line, and one line of fictional Devanagari sample text. On the prototype it prints through the normal browser path.
5. Text golden through P1's `IPdfTextReader` port: add a second implementation that reads the engine PDF's text (the engine's own text extraction through the door, or, for the fake-engine tests, canned text). Golden of contract §7 (B2).
6. Tests of §7 (B2). Mutation checks: ignore the list (engine for all) → the byte-identical test fails; drop the fallback → the failure test fails.
7. Block in `tools/ce-contract-check.ps1`: render the pilot report with the real engine, read its text back, compare with the golden. Do not run it.

**Must not:** touch `MinimalPdfWriter`'s output; move any document PDF (lane C2); put any report id in the list in any seed; change a report's figures or layout rules; let the engine compute or format a number.
**Done looks like:** standard hand-back; a note for the owner's page-by-page approval (which pages to look at for OD-6); decisions proposed DEC-357-359.

---

## Brief B3 — `qrcheck`: a codes port, and a second opinion on HCC's own QR

**Goal in plain words.** SF3 draws the survey-card QR with HCC's own small encoder, which has never been checked by an independent reader. Build (1) a server port that makes a QR or barcode through the engine, for later lanes, and (2) a check that turns the QR HCC draws into PNG files which the engine's reader will read back in stage D. **You do not change the survey page or the encoder.** A defect you find is reported, not patched.

**Reserved:** migrations 5015-5017 (expected: none); DEC-360-361. **Entry:** SF3 lane C2 is merged in `<base>` (contract E-2); if `03 Prototype/src/domain/qr.ts` is not there, stop and tell the orchestrator.

**Read first:** contract §2 rows 17-18, 23, §3 (B3), §7 (B3), §11 (ED-9). Engine, read only, at the pin: `code.generate` and `code.read` schemas. HCC: `domain/qr.ts`, `features/services/QrSurvey.tsx`, A1's `EnginePorts.cs`.

**Steps.**
1. `CodePorts.cs`: `ICodeImageService` with `MakeAsync(kind, text, format)` and `ReadAsync(png)`; `EngineCodeService.cs` in `Hcc.CoreEngine` implements it through the door with use `engine.codes`. `code.generate` is not retried: a missing answer is `ENGINE_FAILED`.
2. `03 Prototype/tools/ce-qr-png.mjs`: QR matrix (from `qrEncode`) → PNG with a quiet zone, using only Node's built-in `zlib`. A round-trip test reads the PNG back into the matrix.
3. `tests/stream-ce-qrcheck.mjs`: the six payload shapes of contract §7 (B3) → PNG files under a temp folder; structure checks (size, quiet zone, finder patterns present).
4. Block in `tools/ce-contract-check.ps1`: make the six PNGs, have the real engine read each, compare the decoded bytes with the payload. Do not run it.
5. Server tests with the fake engine (contract §7).

**Must not:** edit `domain/qr.ts`, the survey page, any SF3 file; add a package; draw a UPI code (lane C3).
**Done looks like:** standard hand-back (no audit: the orchestrator reviews the diff); a list of anything in `qr.ts` you think is wrong, with the payload that shows it.

---

## Brief C1 — `idocr` (S, security and personal data) — **BLOCKED after the design note**

**Blocked on:** OD-4, OD-5 (owner), ED-4 (an engine profile the hotel PC may hold that can read images), ED-5 (Tesseract advisories). **Step 1 may start; then stop.**

**Goal in plain words.** At check-in, staff photograph the guest's ID. Let the hotel server read the ID **number** off the photo with the engine, check its check digit, and show it to the staff member to confirm or correct. Nothing the reader found is saved without a person's confirmation; name and date of birth stay typed by hand (the engine has no field kind for them).

**Reserved:** migrations 5020-5029; DEC-362-366.

**Read first:** contract §0.2 row 1 and 8, §2 rows 19-21, §3 (C1), §7 (C1), §11, §12; `02 Planning` decisions DEC-054, DEC-068, DEC-071, DEC-201. HCC code as in rows 19-21.

**Step 1 — design note only** (`05 Delivery Evidence/CE/ce-idocr-DESIGN.md`), then hand back and stop:
- how OCR moves **out of** the database transaction (`DocumentService.cs:92`) without losing the seal of the stored image;
- which ID kinds can be read at all with the engine's field kinds (PAN, Aadhaar) and which stay manual;
- how an Aadhaar number is shown and stored under HCC's existing rule (find it; do not invent one);
- a measurement plan for photo size: fictional test cards at 153,600 bytes and at larger caps, what read rate decides OD-4;
- the review screen in the production client (today it is demo only), with DEC-213;
- what is never logged; what is deleted when;
- the files it would touch and the tests it would add.

**Step 2 — build, only when the orchestrator writes that every block is lifted.** The engine behind `IIdOcrEngine` (`EngineIdOcr.cs`), chooser in `SimulatedAdapters.cs` (effective → engine; otherwise `NotConfigured` as today, the pinned tests still pass), capture and review on both sides, switch `engine.ocr.id` OFF.

**Must not (both steps):** use a real ID image; store OCR text beside the sealed image without confirmation; touch `net.ocr`; build step 2 early.

---

## Brief C2 — `pdfdocs` ($ money lane) — **BLOCKED on OD-6 and on B2 merged**

**Goal in plain words.** Move the guest documents to the engine's PDF writer, **one kind at a time**, each behind its own entry in `engine.pdf.documents` (ships empty): receipt, then payslip, then invoice, then credit note. For each kind the owner sees the old and the new page side by side and approves before the hotel may switch it on. Every amount, tax line, total and amount in words stays character for character.

**Reserved:** migrations 5030-5034; DEC-367-369.

**Read first:** contract §2 rows 1, 17, §3 (C2), §7 (C2); B2's DONE and AUDIT files; `Documents/DocumentService.cs`, `DocumentModel.cs`, `DocumentBuilders.cs`.

**Steps.** (1) Start counts and the hashes of every document kind. (2) `EngineDocumentPdf.cs`: document model → report-v1, all text from HCC. (3) The render path of the document service asks B2's chooser with the document kind. (4) Per kind: list without it → byte-identical; with it → text golden equal except the rupee sign. (5) A side-by-side pack for the owner: built-in and engine page of the SF-CONTRACT golden stay, per kind, as files under the evidence folder, **made in stage D2 with the real engine, not in the lane**. (6) Mutation checks per kind.

**Must not:** change a figure, a tax line, the words line, invoice numbering, the document layout rules; add the UPI code (lane C3); list any kind in any seed.

---

## Brief C3 — `upiqr` ($ money lane, S) — **BLOCKED on OD-7, on C2 and B3 merged**

**Goal in plain words.** Print a UPI payment QR on the invoice so a guest can pay the balance by scanning. The code carries the hotel's UPI id, payee name, the **balance due to the paisa** and the invoice number. A wrong amount or a wrong payee in that code is a money loss, so the string is built by one small rule that exists identically on both sides, and the server reads its own QR back before printing.

**Reserved:** migrations 5035-5039; DEC-370-372.

**Read first:** contract §2 rows 17-18, §3 (C3), §6.2, §7 (C3), §12 (OD-7); `DocumentModel.cs` (19-20, 63), `DocumentBuilders.cs` (32), prototype `domain/reports/documents/folio.ts`, `model.ts`, `domain/qr.ts`.

**Steps.** (1) `UpiPayload.cs` and `domain/upi.ts`: one pure function (id, payee, balance in paise, invoice number) → string; amount as digits, a dot, two decimals, from integer paise; percent-encoding fixed by the golden. (2) No QR when: switch OFF, either brand key empty, balance ≤ 0, or the string is longer than the survey encoder's 134 bytes. (3) Server: QR image through `ICodeImageService`, then `ReadAsync` of the image must give the same string, else no QR and a health note. Prototype: the same string drawn with `domain/qr.ts`. (4) The invoice shows the QR in place of the "QR text:" line only when all of (2) pass. (5) Settings `brand.upiId`, `brand.upiPayee` (Owner-only, empty). (6) Tests and golden of contract §7 (C3); twin test: both sides give the same string for twenty fictional invoices. (7) Mutation checks: amount from rupees as a floating-point value; skip the read-back.

**Golden:** `upi://pay?pa=hotel.demo@upi&pn=Demo%20Hotel&am=11300.00&cu=INR&tn=HPE%2F2627%2F0001` for 1,130,000 paise.
**Must not:** take the amount from anything but the invoice's balance in paise; print a QR for a paid invoice; store a UPI id in code or a seed; change invoice totals.

---

## Audit brief template (Opus, audit only) — for P1, A1, A2, B1, B2, C1, C2, C3

Paste into one **Opus** sub session (effort high), replacing `<lane>` and `<base>`. You audit. You **never edit the lane's code**, never merge, never push to any branch but the lane's own (your AUDIT file only).

**Your worktree.** The lane's worktree `E:\Projects\HCC\worktrees\ce-<lane>` (read only for code) on `claude/ce-<lane>`. Do not create others. `E:\Projects\Engine` is read only; do not start the engine.

**Read:** `02 Planning/agents/CE-CONTRACT.md` (§1, §3 the lane's files, §6, §7 the lane's golden, §11, §13), the lane's brief, `05 Delivery Evidence/CE/ce-<lane>-DONE.md`, `git diff <base>..claude/ce-<lane>` (and `--stat` with and without `--ignore-cr-at-eol`), the Haiku reports `ce-h5-<lane>-checks.md` and `ce-h6-<lane>-format.md` (facts, not verdicts: re-check anything you rely on).

**Check line by line:**
1. **Scope and file ownership:** any file outside the lane's list; any edit outside its marked blocks.
2. **Default = today:** with every `engine.*` switch at its default and with no path configured, is every output byte-identical? Open the test that claims it; is the comparison on bytes, and on every kind?
3. **The door:** is the engine started only in `Hcc.CoreEngine`; any `HttpClient`, socket, shell string, or string-built command line; arguments as a list; input roots limited to the per-call folder.
4. **Fail closed:** the order configured → verified → enabled → use switch → capability; every branch has a test; no partial result is used after a failure, a time-out, a review flag or an unknown warning.
5. **Money:** integer paise end to end; no amount or identifier through a floating-point value; the engine formats and computes nothing; do the golden's arithmetic yourself.
6. **Personal data:** nothing personal in the call log, the export log or an error text; work folder removed on every path; nothing of a refused file kept.
7. **Prototype and server agree:** same keys, defaults, Owner-only, same error codes and words.
8. **Server:** idempotent migrations, `Hcc.slnx` line, lock entry, transactions (no engine call inside a database transaction).
9. **Test quality:** run one of the lane's mutation checks yourself (light commands; heavy jobs only through `tools\Invoke-Serialized.ps1` and only when a claim cannot be checked otherwise); counts in the DONE file against the logs.
10. **Claims in the DONE file against the branch**, above all "Engine facts relied on": is each fact in the pinned engine's file where the builder says, and is it marked honestly as checked against the fake only?
11. **Goldens untouched** unless the brief names them.
12. **Line endings** and the FIT allow-list.
13. **§1 breaches:** stash, junction removed, push elsewhere, edits to HANDOFF / CLAUDE.md / register, new package, hex colour, real clock, `SCHEMA` bump, any write under `E:\Projects\Engine`, any switch ON in a seed, any `net.*` edit.
14. **Lane-specific:**
    - **P1:** the hash table covers every document kind and was taken before the first edit; `MinimalPdfWriter`'s writing code is unchanged.
    - **A1:** pin check before the first call and not bypassable by a switch; a mismatch refuses until restart; the fake engine cannot reach a setup or a `src` project; the semaphore; time-out and cancel really kill the child (read the test); the log's columns.
    - **A2:** hash verified from outside the folder before the settings are written; folder rights; a failed check leaves HCC installed and the engine unconfigured; uninstall removes everything; no step would run on a development PC; no value of this PC in a script.
    - **B1:** how a number cell arrives (step 1 of the brief) and whether the code matches that answer; formula, macro, size, sheet and content-type refusals; the existing planner and parser are byte-for-byte unchanged; the golden's paise.
    - **B2:** one renderer per format still holds; fallback on every failure path; the list is empty in every seed; the only golden difference is the rupee sign and the sample line; clock pinned.
    - **C1:** OCR outside the transaction; nothing saved without confirmation; no real ID image; the pinned `NotConfigured` tests unchanged in meaning; Aadhaar handling follows the existing rule.
    - **C2:** per kind byte-identical when not listed; totals, tax and words lines character for character; no kind listed in a seed.
    - **C3:** the string rule identical on both sides; amount from integer paise; no QR for balance ≤ 0, empty keys or an over-long string; read-back before print; no UPI id in code.

**Write** `05 Delivery Evidence/CE/ce-<lane>-AUDIT.md`, commit and push it on the lane branch (message ends with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`). Verdict `PASS`, `PASS WITH NOTES` or `FIX`, then a numbered list: file, line, what is wrong, what right looks like, severity (Blocker / Should-fix / Note). After a fix round by the same Sonnet builder you re-check only the difference in `ce-<lane>-AUDIT2.md`. **Reply** with the verdict, the list and the commit hash of your file. Delete your own scratch files; the orchestrator archives the session.

---

## Haiku job briefs (Haiku, effort low)

**Paste this block in front of every Haiku brief.**

- You are a **clerk**. You read, list, count and copy. You never judge: never write PASS, FAIL, "fine" or "does not matter".
- You write **only** the report file this brief names (job H3: only its fixture folder and manifest), on the branch named, and push only that.
- You never edit code, tests, migrations, the contract, the briefs, `CLAUDE.md`, `HANDOFF.md` or the Decision Register. A correction you think a document needs goes in your report as "proposed edit: file, line, old, new".
- You never run a heavy job (`npm test`, `npm run build`, `dotnet build`, `dotnet test`, the gate, an emulator, any build of an APK or setup) and never call `Invoke-Serialized.ps1`. Only the light commands listed in your brief.
- You never delete anything, never merge, rebase or resolve a conflict.
- `E:\Projects\Engine` is read only and you never start the engine. You never open `E:\Projects\HCC\Existing Software`.
- No money, tax, permission, security or privacy rule is yours to state or decide. If a row needs judgement, write "needs a Sonnet / the orchestrator" beside it and go on.
- A case this brief does not cover goes under "Not covered". Then stop. No questions to the owner, no new sessions.
- Commit message ends with `Co-Authored-By: Claude Haiku 5.5 <noreply@anthropic.com>`. Your final reply: the report path, the number of rows, the number of rows that are not as expected.

**H1 `reverify`.** Worktree `E:\Projects\HCC\worktrees\ce`, branch `claude/ce`. For every row of the table in `02 Planning/agents/CE-CONTRACT.md` section 2 (rows 1-22; rows 23-24 are Engine files: check only that the file exists): open the file at the line or range given. Write `05 Delivery Evidence/CE/ce-h1-reverify.md`, one row per reference: row number · path · line · state (`MATCH` = the thing the table names is at that line; `MOVED → <new line>`; `CHANGED` with the old words from the table and the text now there; `GONE`) · the first 80 characters of the line you saw.

**H2 `inventory`.** Same worktree. With `Grep`, one table per pattern (path · line · the matching text) and a count: (a) `type="file"` and `accept=` under `03 Prototype/src`; (b) `CsvText` under `08 Production/src`; (c) `imageBase64` or `ImageBase64` under both; (d) `ReportFormat.Pdf` under `08 Production/src`; (e) `printDocument(` and `saveBinaryFile(` under `03 Prototype/src`; (f) `Process.Start` and `ProcessStartInfo` under `08 Production/src`; (g) `new PdfRenderer(` under `08 Production`. Report `05 Delivery Evidence/CE/ce-h2-inventory.md`.

**H3 `fixtures`.** Worktree `E:\Projects\HCC\worktrees\ce-xlsimport`, branch `claude/ce-xlsimport` (the builder creates it first). Read the import templates the B1 builder names in `05 Delivery Evidence/CE/ce-xlsimport-fixture-request.md` (header order, date form). Write invented CSV files in `03 Prototype/tests/fixtures/ce/`: one masters file of 12 rows and one bank statement of 6 rows, headers exactly as the template, containing these cases: a code `007` and a code `0100`; an amount written `118000.50`; a date; an empty field; a field with a comma inside quotes. Names of people and firms are plainly invented; no mobile number. Write `fixtures-manifest.md`: file · rows · sha256 (`Get-FileHash`) · which case is in which row. **Do not total or check any amount.**

**H4 `enginefacts`.** Read only, under `E:\Projects\Engine`. Copy into `05 Delivery Evidence/CE/ce-h4-engine-pin.md` (worktree `ce`), each value with file and line: the first status paragraph of `docs/STATUS.md`; the status line of `docs/RELEASE-NOTES.md`; the operation count and digest in `schemas/registry-v1.json`; the status of these operations in the registry: `sheet.import`, `sheet.readStatement`, `pdf.render`, `code.generate`, `code.read`, `ocr.extractFields`, `id.check`; the profile table of `docs/deployment/windows.md`; the tools per profile in `scripts/tools-lock.json`; the list in `adapters/client-retry-v1.json` and whether each of the operations above is on it; the Node version; the output of `git -C E:\Projects\Engine log -1 --format=%H%n%D` (light, read only). If a release package folder is named in your brief: its version file and manifest file path. A value you cannot find: "not found", with where you looked.

**H5 `lightchecks`.** Worktree and base given by the orchestrator. Run and copy command, exit code and output lines, no verdict: `git status --short`; `git diff --stat <base>..HEAD`; the same with `--ignore-cr-at-eol`; `node tools/migrations-lock.mjs --check` from `08 Production`; `Grep` for `CE-<LANE>` (list every opening and closing marker per file); `Grep` in the files changed since `<base>` for: `HttpClient`, `net.ocr`, `SCHEMA`, `#[0-9a-fA-F]{3,6}` in `.css`, `E:\\Projects\\Engine`, `Process.Start`. Report `05 Delivery Evidence/CE/ce-h5-<lane>-checks.md`.

**H6 `evidenceformat`.** For the DONE (or AUDIT) file named: list which headings of contract §1 rule 13 (or of the audit template's "Write" paragraph) are present and which are missing; for every path the file names, whether it exists on the branch; for every test count, the log file it names and the count that log shows. Report `ce-h6-<lane>-format.md`: rows of missing heading / dead path / count differs. Do not comment on content.

**H7 `cleanuplist`.** For the merged lane named: list (path · kind · size) its worktree folder, the `node_modules` junction inside it, files under its fake-engine work folders, scratch files it named in its DONE file, and its branch name. Report `ce-h7-<lane>-cleanup.md`. **Remove nothing.** `worktrees\fixwave-a` is never on your list.

**H8 `switchsync`.** Worktree `ce` after stage B. For every key of contract §6.2: the declaration on the server (`BuiltinSettings.cs` and the settings seed migration) and in the prototype (`domain/streams/engine.ts`): key · type · default · Owner-only, three columns (contract, server, prototype), each with path and line. Report `ce-h8-switchsync.md`. Mark a row "differs" when the three are not the same text; say nothing more.
