# Wave CE (Saagar CoreEngine inside HCC) — contract

Written 19 Dec 2026 by the planning session (Fable) from the code of `claude/sf3` head `7ae003ff` and from the Engine project `E:\Projects\Engine` as it stood that day (branch `local/windows-verification`, `9ecc939`, read only). The lane briefs are in `02 Planning/agents/CE_Briefs.md`; the session schedule is in `02 Planning/agents/CE_Agent_Plan.md`. This file is the contract both stand on. Structure follows `SF3-CONTRACT.md`. **This is a plan: nothing in it is built, and no session was started.**

---

## For the owner — one page

**What the wave gives the hotel**

- **Excel files where only CSV works today.** The masters import and the bank statement import take an `.xlsx` file. The server turns it into the same text the CSV import reads, so every existing check still runs.
- **PDFs that print ₹ and Hindi / Marathi text correctly.** Today the server's PDF writer prints "Rs." and turns every non-Latin letter into "?". The engine's writer is put behind a switch, report by report, starting with one internal test report.
- **A second check on HCC's own QR codes.** The survey-card QR that SF3 draws is read back by the engine's independent reader, so a card that will not scan is caught on this PC, not at the hotel.
- **Later, when their conditions are met:** invoices, receipts, credit notes and payslips through the new PDF writer (you approve each page); a UPI payment QR on the invoice; and reading the ID number off an ID photo.

Everything ships **switched OFF**. With the switches OFF, or with no engine installed, HCC behaves exactly as today. Rolling back is one setting.

**What it needs from you**

1. **The engine must be released first.** Its own records say version 0.1.0 is *not released*, its installer was never run, and that you decided on 7 Dec that HCC is wired only after the release build and the clean-PC test. Only one preparation lane (`pdfseam`) can run before that.
2. **Twelve decisions** (section 12), each with a recommended default. Two are needed before the main work starts: may a second program sit on the hotel PC in an admin-only folder (OD-2), and the switch design (OD-3).
3. **Your eyes on printed pages.** Each PDF moved to the new writer is approved by you page by page before its switch may be turned on at the hotel.
4. **For the later lanes:** the hotel's UPI id and payee name; your rule on ID photo size and who confirms what the reader found.

**How long**

- About **seven working days** on this PC for the unblocked part: one day can be done now (after SF3 is gated), six only after the engine is released.
- The later lanes add about one to two and a half days each.
- The earliest finish is therefore set by the Engine project: its release date plus about seven working days.

**What was dropped from the list of ten, and why**

| Item | Verdict |
|---|---|
| Calculation engine in the report computed-column hook | Not in this wave. The engine recalculates a whole workbook file, not one expression; the browser twin cannot call it; one report uses the hook today. |
| Indian number format and amount in words | Not an engine item. HCC has both; the engine has them only as an internal library with no operation. |
| Zip archives | Not at all. .NET writes zip files itself. |
| E-mail through Outlook, tablet share sheet | Not in this wave. The share sheet already exists; Outlook needs a logged-in desktop and HCC runs as a Windows service. |
| PDF tables and bill photo reading | A later wave (CE2): it needs new screens to review what was read. |

---

**Roles (owner rule of 3 Dec 2026).** Fable orchestrates (plans, briefs, merges, gates). **Sonnet builds and executes every lane, money lanes included. Opus only audits** and never edits a lane's code. **Haiku is a clerk** for the eight mechanical jobs of `CE_Agent_Plan.md` section 2 and nothing in its section 3. Each worker runs in its own sub session, cleaned up and archived when done. One heavy job at a time through `tools\Invoke-Serialized.ps1`; at most three builders; one emulator at a time; nothing new at 90 % weekly usage; nothing to GitHub `main` without the owner's word.

**Base.** `claude/ce` is cut from `main` if SF3 is on `main` by then, otherwise from the gated head of `claude/sf3`. Lane branches `claude/ce-<lane>` are cut from the then-current `claude/ce` head of their stage; worktrees `E:\Projects\HCC\worktrees\ce-<lane>`. Nothing in this wave touches `main`.

**How to read the marks.** **[C]** = checked in HCC code at `7ae003ff` by this session. **[EC]** = read in an Engine project file (code, schema, lock file). **[E]** = a claim of the Engine project's documents, not checked against a running engine. **[NV]** = not verified (section 13).

---

## 0. Scope

### 0.1 In scope

| Lane | What | Scope item |
|---|---|---|
| P1 `pdfseam` $ | Document PDFs take their renderer from the composition instead of `new PdfRenderer()`; a text-reading port for PDF tests; **no output byte changes** | 2 (preparation) |
| A1 `host` S | The only place in HCC that may start the engine; pin check; switch group "Document engine"; call log; System health block; fake engine for tests | all |
| A2 `deploy` S | Optional engine component in the server setup and install script; verified from outside; nothing run | all |
| B1 `xlsimport` $ | Excel workbook → the CSV text the existing masters and bank imports read | 3 |
| B2 `pdfuni` $ | Engine PDF writer behind `IReportRenderer` for the report ids in a switch list; pilot report | 2 |
| B3 `qrcheck` | Server port for QR / barcode through the engine; read-back of HCC's own QR | 5 |
| C1 `idocr` S (**blocked**) | Engine behind `IIdOcrEngine`; capture and review in the production client | 1, 8 |
| C2 `pdfdocs` $ (**blocked**) | Invoice, receipt, credit note, payslip through the engine writer, kind by kind | 2 |
| C3 `upiqr` $ S (**blocked**) | UPI payment QR on the printed invoice | 5 |
| D | Screens pass, real-engine contract check, gate, APK v28, setup build, documents | — |

### 0.2 The ten scope items, verified against both code bases

| # | Item | HCC today [C] | Seam | Engine operation | Switch (default) | Rollback | Main risks | Verdict |
|---|---|---|---|---|---|---|---|---|
| 1 | ID OCR | `IIdOcrEngine` `DocumentPorts.cs:53-59`; Production gets `NotConfigured` (`SimulatedAdapters.cs:16-26`); client sends only `docKind:'photo'` (`guestphoto.ts:41`); review screen is demo only | `IIdOcrEngine` | the engine's text-reading operation (exact name from the pin sheet, NV) + `ocr.extractFields` (kinds gstin, pan, aadhaar, ifsc, date, amount, invoiceNumber, regex; **no name, passport, licence or voter kind**; `experimental`) + `id.check` [EC] | `engine.ocr.id` (OFF) | Switch OFF → `NotConfigured`, ID typed by hand as today | No install profile fits (ED-4); Tesseract 5.4.0 advisories open (ED-5); ID photo cap 153,600 bytes is small for OCR; OCR runs **inside the DB transaction** today (`DocumentService.cs:92`) | **This wave, blocked: C1** |
| 2 | Unicode PDF | `MinimalPdfWriter.cs:22` ₹ → "Rs.", `:28` non-Latin-1 → "?"; `IReportRenderer` `ReportContracts.cs:70-74`; documents bypass it: `Documents/DocumentService.cs:34` `new PdfRenderer()` | `IReportRenderer` (one renderer per format, `ReportService.cs:85`) | `pdf.render` report-v1, preset `noto`, `generatedAt` pins the clock, `options.missingGlyph`; shaping ON (`packages/shaper/src/gate.js:7`) [EC] | `engine.pdf.reports`, `engine.pdf.documents` (empty lists) | Empty list or engine off → today's writer, byte-identical | A changed page on a money document; goldens read text with HCC's own minimal reader; process start per PDF | **This wave: P1, B2; documents C2 blocked** |
| 3 | Excel → CSV | Imports take CSV text only: `ImportService.cs:89-98` (`req.CsvText`), `BankRecon.cs:131, 366`, `AccountingYearBankEndpoints.cs:50, 90`; limits `CsvTable.cs:17-18` (2,000,000 chars, 5,000 rows) | In front of `PlanText` / `Parse`, nothing behind them changes | `sheet.import` (typed cells as a JSONL artifact), `sheet.readStatement` [EC, schema fields NV] | `engine.sheets.import` (OFF) | Switch OFF → the Excel choice is not offered; CSV unchanged | A number passing through a floating-point value; formula cells; dates; macros; file size | **This wave: B1** |
| 4 | Calc engine in OP-13 hook | `IComputedColumnEngine` `ReportContracts.cs:83-87`; `FixedCodeEngine.cs:9` (add, sub, div, pct, neg); **one** report uses it (`RevenueByCategoryTenderReport.cs:22`); twin `computed.ts:8-31` | — | `sheet.evaluate` recalculates a **workbook file** [EC] | — | — | One process per report run; the browser twin cannot call the engine, so prototype and server would differ | **Not in this wave.** Later option: write Excel formulas into exports and check them with `sheet.evaluate` in a golden test |
| 5 | QR / barcode | None on `7ae003ff`; SF3 lane C2 (`claude/sf3-qrsurvey`, not merged) adds `domain/qr.ts` (byte mode, level L, versions 1-6, max 134 bytes) [read through a sub-agent, NV]; invoice model carries QR **text** only (`DocumentModel.cs:19-20, 63`) | New `ICodeImageService` | `code.generate` (qr, datamatrix, code128, ean13 … as svg / png / matrix), `code.read` (JPEG, PNG, TIFF, WebP) [EC] | `engine.codes` (OFF), `engine.upiQr` (OFF) | OFF → the port refuses; SF3's own drawing is untouched | The browser cannot call the engine, so the survey card keeps SF3's code; `code.generate` is **not** on the client's retry list (ED-9) | **This wave: B3; UPI C3 blocked** |
| 6 | Indian format, amount in words | Both exist: `Paise.cs:58-69`, `PrintModel.cs:24`, words `InvoiceRules.cs:95`, `PayrollFiles.cs:141`; prototype `money.ts:3-5`, `staff.ts:823-832` | — | None: `format-in` is a library with no operation; V1 is feature-frozen [EC] | — | — | — | **Not at all.** Follow-up outside CE: the prototype invoice has no amount-in-words line, the server's has (a twin gap) |
| 7 | PDF tables, bill photo OCR | No PDF or image input anywhere; bill OCR was planned as F1-Fn "gl-ocr" (migrations 4550-4554) | New ports + review screens | the engine's PDF-table and OCR operations (names not checked, NV) | — | — | Review screens do not exist; every value needs a person's confirmation | **Later wave CE2** |
| 8 | Image preparation | Device canvas re-encodes to JPEG (`slipPhoto.ts:18-20, 78`), which already drops metadata; caps 102,399 and 153,600 bytes | — | the engine's image operations (names not checked, NV) | — | — | — | **Only inside C1** (prepare the ID photo for reading) |
| 9 | Delivery (share sheet, Outlook) | Share sheet is native already (`native.ts:125-198`); no e-mail sender; digest drafts always held (`DigestDrafts.cs:13, 24`, DEC-247) | — | `delivery.*`; reasons include `NO_INTERACTIVE_SESSION` [EC] | — | — | HCC is a Windows service: no desktop for Outlook; would need a desk-side helper and a person test | **Not in CE** (OD-10) |
| 10 | Zip | `ZipArchive` in three places (`ComplianceQueries.cs:183-192`, `StatementExports.cs:86-91`, `OpenXmlExporter.cs:72`); prototype `zip.ts` | — | engine pack format differs [E] | — | — | — | **Not at all** |

Also **not** in CE: Excel export through the engine (`OpenXmlExporter` stays); Hindi labels on HCC documents (OD-11); turning any switch ON; the installer trial; real-device runs; signing; pushing `main`.

### 0.3 One correction to the task's premise

The task says the engine runs "through the existing script-runner path". That runner (`ProcessScriptRunner`, `src/Hcc.Operations/ScriptBackupGate.cs:30-47`) has no timeout, does not kill the child when the call is cancelled, and joins the two output streams [C]. The engine therefore runs as a child process **in the same way** (argument list, no shell, no network), but through the engine's own .NET client, which has a timeout, a kill on cancel and a job object [EC]. The existing runner is not changed.

---

## 1. Rules for every builder

As `SF3-CONTRACT.md` §1 rules 1-15, with `ce` for `sf3` and `CE-<LANE>` for the block marker. The numbering is kept; **CE additions are marked new.** Rule 13 is the hand-back.

1. **Where you work.** Only `E:\Projects\HCC\worktrees\ce-<lane>` on `claude/ce-<lane>`. Junction `03 Prototype\node_modules` to `worktrees\fixwave-a` as in SF3. Never another worktree, `main`, the main checkout, `fixwave-a`, `.claude/launch.json`. Never bare `git stash`, never `git reset --hard`. **New: `E:\Projects\Engine` is read only. Never write there, never run its tests, never start its engine from a lane** (stage D2 alone starts it, section 9).
2. **Files.** Only what the brief lists (section 3). Shared files by appending inside `CE-<LANE>` blocks: `Hcc.slnx`, the migrations lock, `BuiltinSettings.cs`, `ConfigCatalog.cs`, `ReportingModule.cs`, `Program.cs`, the report catalogue, `clients/errors.ts`, `v22-fixes.css`, `navmap.ts`, `FROM_MAIN`, `types.ts`, `tools/ce-contract-check.ps1`, `third-party/*.json`. Keep line endings (`git diff --stat` with and without `--ignore-cr-at-eol` agree).
3. **FIT guard.** As SF3 (DEC-213).
4. **Migrations.** Reserved ranges of section 5 only; idempotent; lock `--add` (with `--accept-out-of-order "CE <lane>: reserved range"` if needed) and a `Hcc.slnx` line. Use one only if needed.
5. **New permission.** None is planned: the engine settings are Owner-only through the existing settings permission. If a brief asks for one, SF3 rule 5 holds.
6. **Heavy jobs** only through the lock, as SF3. Do not end a turn while a run is going.
7. **Tests.** Own new tests; the area's existing tests; `npx tsc --noEmit`; `dotnet build Hcc.slnx` (0 warnings, 0 errors); the full `npm test` once before hand-back; never `dotnet test Hcc.slnx`. **New: lane tests use the fake engine (rule 16), never the real one.**
8. **Code rules.** As SF3: integer paise, simulated clock, fictional data, **no new npm or NuGet package**, mutations through `execute`, typed `HccError` with the same code and words on both sides, tokens for colour, Owner-only for these settings, no `SCHEMA` bump, no APK version bump. Prototype and server end with the same rule.
9. **Invariants.** No existing golden moves unless the brief names it. **New: with every `engine.*` switch at its default, every output of HCC is byte-identical to the base.** Each lane proves this with a test.
10. **No emulator, APK build, installer build or push to `main`** in a lane. **New: no installer or deployment script is ever run on this PC**, in any stage.
11. **Do not edit** `HANDOFF.md`, `CLAUDE.md`, `Resume.md`, `00resume.md`, `inventory.md`, the Decision Register, owner-answer files, memory, graph output, the vault. DEC proposals go in the DONE file.
12. **Defaults, not questions.** As SF3. A blocked lane (section 10, 12) does not start, or stops at the named step.
13. **Hand-back = all of:** work committed (message ends `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`), branch pushed, `05 Delivery Evidence/CE/ce-<lane>-DONE.md` committed with these headings: What changed (files) · The rule now in force · Switches and their defaults · Tests run (start and end counts) · Mutation checks · **Engine facts relied on (operation, field, where read, checked against the fake only or the real engine)** · Not verified · Defaults used · For the CA · Open questions · Shared files touched · Contract paragraphs corrected · Decisions proposed. The final reply repeats the head hash and the counts.
14. **Honesty.** As SF3, including one mutation check per money or security rule.
15. **Clean up.** As SF3; also remove the lane's fake-engine work folders.

**New rules for this wave**

16. **One door.** Only the project `Hcc.CoreEngine` may start the engine, and only through the copied client. No other project references the client types. No `HttpClient`, socket or localhost API anywhere: the egress architecture test stays as it is, and lane A1 adds a second one for this rule.
17. **Fail closed.** Engine use is allowed only when **all** hold: path configured, package verified against the pinned manifest hash, `engine.enabled` ON, the use's own switch ON, the operation in the engine's capabilities. Otherwise the caller gets a typed refusal and takes today's path (or refuses the Excel file). Never a silent partial result.
18. **A completed answer is not yet a good answer.** Success is only `status == completed`. Then `requiresReview`, every warning outside the lane's allow-list, and every `artifacts[].requiresReview` turn the answer into `ENGINE_NEEDS_REVIEW`. For money lanes that means: refuse and fall back.
19. **No number through a float.** Amounts, quantities and identifiers cross the engine boundary as exact strings or integers. A lane that finds a value arrives only as a JSON floating-point number stops and reports.
20. **Files stay inside.** Input and output files go through a per-call folder under `Hcc:CoreEngine:WorkDirectory`, passed as the client's input roots; the folder is removed after the call, also on failure. Nothing personal is written to the call log: operation, result code, duration, byte counts only.
21. **Engine facts are pinned, not remembered.** A brief's engine facts come from the pin sheet (section 11). A builder who needs a field name reads the pinned engine's schema file, read only, and lists it under "Engine facts relied on".

## 2. Integration points (verified)

Every row [C] at `7ae003ff` unless marked. Haiku job H1 re-reads this table against the wave base before any lane starts; the orchestrator corrects it.

| # | Point | File and line | Lane |
|---|---|---|---|
| 1 | Document PDFs build their own renderer | `08 Production/src/Hcc.Reporting/Documents/DocumentService.cs:34` | P1, C2 |
| 2 | Renderer seam and registration | `src/Hcc.Application/Reporting/Rpt/ReportContracts.cs:10, 70-74`; `src/Hcc.Reporting/ReportingModule.cs:33-37`; `ReportService.cs:85` (one renderer per format) | P1, B2 |
| 3 | PDF writer and its text reader | `src/Hcc.Reporting/MinimalPdfWriter.cs:18-32, 95-107`; `Renderers.cs:95-156` | P1, B2 |
| 4 | Tests that read PDF text | `tests/Hcc.Reporting.Tests/RendererTests.cs:96-130`, `Documents/DocumentTests.cs:175`, `Documents/DocumentSqlTests.cs:141`, `MeasStudyPackTests.cs:80`; `tools/pdf-drift.mjs:8-13` | P1 |
| 5 | Egress ban list (no `Process`) | `tests/Hcc.Architecture.Tests/EgressTests.cs:24-37` | A1 |
| 6 | Existing child-process starts | `src/Hcc.Operations/ScriptBackupGate.cs:30-47`; `src/Hcc.Api/Endpoints/EgressEndpoints.cs:158` | A1 (allow-list of its architecture test) |
| 7 | Settings: boolean example, groups | `src/Hcc.Application/Configuration/BuiltinSettings.cs:144`; `src/Hcc.Domain/Configuration/ConfigCatalog.cs:23, 29, 67, 71` | A1 |
| 8 | Internet switches (left unchanged) | `src/Hcc.Infrastructure.Egress/EgressModel.cs:7-15`; `EgressEndpoints.cs:28-51` (`:40` `net.ocr`); `NetSettingCommands.cs:31-34`; prototype `domain/streams/egress.ts:8-12, 47-60` | A1 (must not touch) |
| 9 | Health: separate-endpoint pattern | `EgressEndpoints.cs:74-80`; `SystemHealthService.cs:102-155` | A1 |
| 10 | Options binding | `src/Hcc.Api/Program.cs:29-30` | A1 |
| 11 | Installer file list, optional-media pattern | `deployment/windows/installer/Hcc.iss:81-102`; `Build-Installer.ps1:19-26, 326-335, 353`; `Install-HccServer.ps1:609`; `tests/Test-HccDeployment.ps1:324, 1424`; `appsettings.Production.sample.json:21-22` | A2 |
| 12 | Package and reuse records | `Directory.Packages.props`; `third-party/packages.json`, `source-reuse.json` | A1, A2 |
| 13 | Masters import entry | `src/Hcc.Application/Import/ImportService.cs:81, 89, 98`; `src/Hcc.Contracts/Import/ImportContracts.cs:11`; `src/Hcc.Domain/Import/CsvTable.cs:17-18` | B1 |
| 14 | Bank statement import entry | `src/Hcc.Application/Accounting/BankRecon.cs:25, 58, 131, 366`; `src/Hcc.Api/Endpoints/AccountingYearBankEndpoints.cs:50, 90` | B1 |
| 15 | Prototype import screens | `03 Prototype/src/features/masters/MastersIo.tsx:60, 83`; `features/accounting/acc4-ui.tsx:130` | B1 |
| 16 | Prototype error list, switch example | `clients/errors.ts:42`; `domain/streams/measure.ts:172, 188`; `domain/streams/config.ts:508-509` | A1 |
| 17 | QR text on documents | `src/Hcc.Reporting/Documents/DocumentModel.cs:19-20, 63`; `DocumentBuilders.cs:32, 37-202`; prototype `domain/reports/documents/folio.ts:3-70`, `model.ts:23, 48` | C3 |
| 18 | SF3's QR drawing | `03 Prototype/src/domain/qr.ts` on `claude/sf3-qrsurvey` [NV: read through a sub-agent] | B3, C3 |
| 19 | ID OCR port, chooser, pins | `src/Hcc.Application/Documents/DocumentPorts.cs:46-133`; `src/Hcc.Api/Hosting/SimulatedAdapters.cs:16-26`; `DocumentsEndpoints.cs:23-44`; `tests/Hcc.Messaging.Tests/Kernel/NotConfiguredAdapterTests.cs:77-125` | C1 |
| 20 | ID capture service and rules | `src/Hcc.Application/Documents/DocumentService.cs:58-106, 259`; `src/Hcc.Domain/Documents/DocumentRules.cs:12, 23, 33, 35` | C1 |
| 21 | Prototype ID capture | `clients/sync/guestphoto.ts:41`; `clients/sync/runtime.ts:39-42`; `app/slipPhoto.ts:18-20, 78`; `features/messaging/shared.tsx:66`, `Documents.tsx:9-43` | C1 |
| 22 | Content policy has no WebAssembly allowance | `03 Prototype/tools/csp.mjs:32` | (reason the browser cannot host the engine) |
| 23 | Engine client | `E:\Projects\Engine\adapters\dotnet\Saagar.CoreEngine.Client\CoreEngineClient.cs` (net10.0, no NuGet, one process per call, job object); retry list `adapters/client-retry-v1.json` (41 operations) [EC] | A1 |
| 24 | Engine install profiles | `scripts/package-contents.json`, `scripts/tools-lock.json`, `docs/deployment/windows.md` [EC] | A2, C1 |

## 3. Lanes, owned files, and what may run together

Paths relative to the worktree root; server paths under `08 Production/`, prototype paths under `03 Prototype/src/`. "Owns" = no other lane **of the same stage** edits it. **(find)** = not confirmed in the tree: search first and name the real file in the DONE file. A lane that needs another lane's file stops and tells the orchestrator.

### Stage P — one lane

| Lane | Owns | Tests |
|---|---|---|
| **P1 `pdfseam` $** | `src/Hcc.Reporting/Documents/DocumentService.cs` (constructor only), `src/Hcc.Reporting/ReportingModule.cs` (registration), `src/Hcc.Reporting/MinimalPdfWriter.cs` (**only** to let `PdfText` implement the new port; the writer is not touched), new `src/Hcc.Application/Reporting/Rpt/PdfTextPorts.cs`, `tools/pdf-drift.mjs` | the four test files of row 4 (switch to the port, expectations unchanged); new `tests/Hcc.Reporting.Tests/CePdfSeamTests.cs` |

### Stage A — two lanes in parallel

| Lane | Owns (server) | Owns (prototype / other) | Tests |
|---|---|---|---|
| **A1 `host` S** | new project `src/Hcc.CoreEngine/` (`Client/` = the three copied engine files, unchanged; `EngineHost.cs`; `EnginePin.cs`; `EngineOptions.cs`); new `src/Hcc.Application/Engine/EnginePorts.cs`; new `src/Hcc.Api/Endpoints/EngineEndpoints.cs`; new `src/Hcc.Infrastructure.SqlServer/Engine/SqlEngineCallLog.cs`; append blocks in `Program.cs`, `BuiltinSettings.cs`, `ConfigCatalog.cs`, `src/Hcc.Api/appsettings.json` (find); migrations 5000-5004; `third-party/source-reuse.json` (block) | new `domain/streams/engine.ts`; the Master configuration group and the System health block (find the two screen files; text and rows only); `clients/errors.ts` (block); new `clients/sync/engine.ts`; new `tools/ce-contract-check.ps1` (skeleton with `CE-<LANE>` blocks for later lanes) | new project `tests/Hcc.CoreEngine.Tests` and new console project `tests/Hcc.FakeEngine`; new `tests/Hcc.Architecture.Tests/EngineDoorTests.cs`; new `03 Prototype/tests/stream-ce-host.mjs` |
| **A2 `deploy` S** | `deployment/windows/installer/Hcc.iss`, `Build-Installer.ps1`, `Install-HccServer.ps1`, the uninstall and upgrade scripts beside them (find), `appsettings.Production.sample.json`, deployment README (find), `third-party/packages.json` (block) | — | `tests/Test-HccDeployment.ps1` (new checks only) |

**Why A1 and A2 can run together:** server code against deployment scripts; no file in common. The names they share are fixed in section 6 (`Hcc:CoreEngine:*`), so neither waits for the other.

### Stage B — three lanes in parallel (only if the PC is free)

| Lane | Owns (server) | Owns (prototype) | Tests |
|---|---|---|---|
| **B1 `xlsimport` $** | new `src/Hcc.Application/Import/SheetToCsv.cs`; `ImportService.cs` (`UploadAsync` entry only); `ImportContracts.cs` (new optional fields); `AccountingYearBankEndpoints.cs` (`ImportBody` + the import route's entry only); migrations 5005-5009 (expected: none) | `features/masters/MastersIo.tsx`, `features/accounting/acc4-ui.tsx` (file choice and messages only), the two import clients under `clients/sync/` (find), `clients/errors.ts` (block), fixtures `03 Prototype/tests/fixtures/ce/` | new files in the import and accounting test projects (find names); new `tests/stream-ce-xlsimport.mjs` |
| **B2 `pdfuni` $** | new `src/Hcc.Reporting/EnginePdfRenderer.cs` and `EngineReportModel.cs`; `ReportingModule.cs` (block: the PDF registration becomes the chooser); the export log store (find) + migration 5010-5014; new report `rpt.admin.engine-test` (class + catalogue block) | the same report on the prototype side (new file under `domain/reports/` + catalogue block) | new `tests/Hcc.Reporting.Tests/EnginePdf*.cs` and text goldens `tests/Hcc.Reporting.Tests/Goldens/ce-*.txt`; new `tests/stream-ce-pdfuni.mjs` |
| **B3 `qrcheck`** | new `src/Hcc.Application/Engine/CodePorts.cs`; new `src/Hcc.CoreEngine/EngineCodeService.cs`; migrations 5015-5017 (expected: none) | new `03 Prototype/tools/ce-qr-png.mjs` (writes a PNG from the QR matrix with Node's own zlib; no package); `domain/qr.ts` is **read only** | new `tests/Hcc.CoreEngine.Tests/CodeServiceTests.cs`; new `tests/stream-ce-qrcheck.mjs`; block in `tools/ce-contract-check.ps1` |

**Why B1, B2, B3 can run together:** imports; reporting; codes. No file in common. `ReportingModule.cs` is B2's alone in this stage (P1 is merged). `Hcc.CoreEngine` gains one **new file** from B3 and none from B1 or B2 (they use the port of A1). `clients/errors.ts`, `Hcc.slnx`, the lock and `ce-contract-check.ps1` are append blocks.

### Stage C — blocked lanes

| Lane | Owns | Note |
|---|---|---|
| **C1 `idocr` S** | new `src/Hcc.CoreEngine/EngineIdOcr.cs`; `SimulatedAdapters.cs` (chooser); `src/Hcc.Application/Documents/DocumentService.cs` (OCR moves **out of** the transaction); `DocumentRules.cs` (only if OD-4 raises the ID-scan cap); `DocumentsEndpoints.cs`; `NotConfiguredAdapterTests.cs` (the pinned cases); prototype `clients/sync/guestphoto.ts`, `runtime.ts`, `app/slipPhoto.ts`, `features/messaging/Documents.tsx`, `shared.tsx`; migrations 5020-5029 | Step 1 is a design note; then stop |
| **C2 `pdfdocs` $** | `src/Hcc.Reporting/Documents/DocumentService.cs` (render path), new `Documents/EngineDocumentPdf.cs`; migrations 5030-5034 | After B2 and OD-6 |
| **C3 `upiqr` $ S** | new `src/Hcc.Domain/Invoices/UpiPayload.cs`; `Documents/DocumentBuilders.cs` and `DocumentModel.cs` (QR fields only); prototype new `domain/upi.ts`, `domain/reports/documents/folio.ts` and `model.ts` (QR only); settings block for `brand.upiId`, `brand.upiPayee`; migrations 5035-5039 | After C2, B3 and OD-7 |

C2 and C3 both edit the document builders' neighbourhood, so they run **in that order, never together**. C1 shares no file with either and may run beside one of them.

## 4. Stages and order

```
P   P1 pdfseam                         needs: SF3 gated (E-1), OD-1. Needs nothing from the engine.
A   A1 host ‖ A2 deploy                needs: E-3 engine released, E-4 pin sheet, E-5 (OD-2, OD-3)
B   B1 xlsimport ‖ B2 pdfuni ‖ B3 qrcheck   from the merged head of A; B3 also needs E-2
C   C2 pdfdocs → C3 upiqr ; C1 idocr beside   each when its own condition is met
D   screens → real-engine check → gate → APK v28 + setup build → documents
```

- **Serial between stages:** every stage starts from the merged, checked head of the one before, because B needs A1's port and switch group, and C needs B2's renderer and B3's codes port.
- **Parallel inside a stage** only where section 3 shows disjoint files, never more than three builders, and never while another project is testing on this PC.
- **Merge order:** P1; A2 then A1; B3, B1, B2 (smallest first); C lanes one at a time.
- **A blocked lane does not hold the wave.** If C1, C2 or C3 is still blocked at stage D, the wave closes without it and the HANDOFF says "not built, waiting for …".

## 5. Reserved numbers

Checked 19 Dec: the migrations lock's highest number is **4973**; SF3 reserves up to **4990**. The Decision Register's highest row is **DEC-311**; SF3 reserves up to **DEC-325**. The orchestrator re-checks both when it opens the wave (session S01).

| Lane | Migrations | DEC |
|---|---|---|
| left free above SF3 | 4991-4999 | 326-335 |
| Owner decisions OD-1…OD-12 | — | 336-347 |
| A1 `host` | 5000-5004 | 348-350 |
| A2 `deploy` | — | 351-352 |
| P1 `pdfseam` | — | 353 |
| B1 `xlsimport` | 5005-5009 | 354-356 |
| B2 `pdfuni` | 5010-5014 | 357-359 |
| B3 `qrcheck` | 5015-5017 | 360-361 |
| C1 `idocr` | 5020-5029 | 362-366 |
| C2 `pdfdocs` | 5030-5034 | 367-369 |
| C3 `upiqr` | 5035-5039 | 370-372 |
| spare | 5018-5019, 5040-5049 | 373-379 |

Planned migrations: 5000 `engine_settings_seed` (the keys of section 6, all OFF / empty), 5001 `ops_engine_call_log`; 5010 export log column `renderer`. Every other number is used only if the lane proves it must.

## 6. Switches and settings (shared names: no lane may change them)

### 6.1 Server configuration (appsettings, set by the installer, not by a screen)

| Key | Meaning | Default |
|---|---|---|
| `Hcc:CoreEngine:Path` | Full path of the engine's `node.exe` in the admin-only folder | empty = **not configured** |
| `Hcc:CoreEngine:Script` | Full path of the engine's CLI script | empty |
| `Hcc:CoreEngine:ManifestSha256` | The pinned hash of the package manifest | empty |
| `Hcc:CoreEngine:EngineVersion` | The pinned engine version | empty |
| `Hcc:CoreEngine:WorkDirectory` | Folder for per-call files, service account only | empty |

Emptying `Path` is the full rollback: no process is ever started.

### 6.2 Switches (group "Document engine", Owner-only, both sides, **not** in the Internet group)

| Key | Type | Default | Lane | OFF means |
|---|---|---|---|---|
| `engine.enabled` | on / off | OFF | A1 | Nothing uses the engine |
| `engine.sheets.import` | on / off | OFF | B1 | Excel files are not offered; CSV as today |
| `engine.pdf.reports` | list of report ids | empty | B2 | Every report PDF from today's writer |
| `engine.pdf.documents` | list of document kinds | empty | C2 | Every document PDF from today's writer |
| `engine.codes` | on / off | OFF | B3 | The codes port refuses |
| `engine.ocr.id` | on / off | OFF | C1 | ID typed by hand as today |
| `engine.upiQr` | on / off | OFF | C3 | No UPI QR on the invoice |
| `brand.upiId`, `brand.upiPayee` | text | empty | C3 | No UPI QR while either is empty |

`net.ocr` keeps its meaning (an internet OCR service) and is not touched: the engine works without the internet, so it is not an Internet switch (owner's answer Q-3 of 7 Dec as recorded in the Engine project; to be confirmed as OD-3).

**Effective use** = configured **and** verified **and** `engine.enabled` **and** the use's switch **and** the operation is in the engine's capabilities. In the demo (no server) every use shows "needs the hotel server".

### 6.3 Error codes (same code and words on both sides)

| Code | Words |
|---|---|
| `ENGINE_NOT_CONFIGURED` | "The document engine is not installed on the hotel server." |
| `ENGINE_OFF` | "The document engine is switched off in Master configuration." |
| `ENGINE_FAILED` | "The document engine could not finish. Nothing was changed. Try again, or use the old way." |
| `ENGINE_NEEDS_REVIEW` | "The document engine is not sure about this file. Nothing was imported." |
| `XLS_FORMULAS` | "This Excel file has formula cells. Save the sheet as values, or as CSV, and try again." |
| `XLS_MACROS` | "Excel files with macros are not accepted." |
| `XLS_TOO_LARGE` | "This Excel file is too large. The limit is 2 MB and 5,000 rows." |
| `XLS_SHEET_CHOICE` | "This workbook has more than one sheet with data. Choose the sheet." |

## 7. Tests and goldens per lane

Every lane: the "switch at default = byte-identical" test (rule 9) and one mutation check per money or security rule (rule 14). All figures below are invented.

| Lane | Tests it adds | Golden |
|---|---|---|
| **P1** | Document service takes the composed renderer (a counting test renderer sees every document kind); no `new PdfRenderer(` outside the composition (source scan); the four existing test files pass unchanged in meaning | **Every existing PDF golden and every document PDF byte-identical** to the base (sha256 of each kind before and after, table in the DONE file) |
| **A1** | Path empty → no process (a fake engine that writes a marker file must leave none); wrong manifest hash → refused before the first call; each switch OFF → typed refusal; time-out kills the child; cancel kills the child; output over the cap → `ENGINE_FAILED`; a `completed` answer with `requiresReview` → `ENGINE_NEEDS_REVIEW`; work folder gone after success and after failure; the call log holds no file name and no content; architecture test: engine client types only in `Hcc.CoreEngine`, `Process.Start` only in the named allow-list; settings seed: every key OFF / empty; prototype twin of the switch group | — |
| **A2** | Text checks in `Test-HccDeployment.ps1` (PowerShell 5.1 and 7): setup script without an engine folder is unchanged; with one, the files section, the rights step, the outside hash check, the settings write and the uninstall step are present and in that order; no step starts the engine | A setup built **without** an engine folder has the same file list as today |
| **B1** | Golden below; formula cell → `XLS_FORMULAS`; macro workbook → `XLS_MACROS`; 2 MB + 1 byte → `XLS_TOO_LARGE`; 5,001 rows → refused by the existing row limit; two data sheets → `XLS_SHEET_CHOICE`; a file that is not a workbook by content → refused; review flag → `ENGINE_NEEDS_REVIEW` and nothing stored; switch OFF → field ignored and refused; leading zeros kept; a date cell becomes the template's date text | **Masters:** one fictional workbook and one CSV with the same 12 rows (codes `007`, `0100`; an amount cell showing 1,18,000.50) give an **identical plan** (same row count, same per-row actions, same hash of the planned values) and the amount is **11,800,050 paise** in both. **Bank:** six rows, deposits Rs 2,36,001.00 = 23,600,100 paise, withdrawals Rs 59,000.50 = 5,900,050 paise, identical from CSV and from Excel |
| **B2** | List empty → PDF bytes equal today's for every report format test; report in the list and engine fine → engine PDF, export log `renderer = engine`; engine refuses / fails / needs review → today's PDF, log `renderer = builtin`, reason logged; clock pinned (two runs, same bytes); a glyph the font lacks → fallback, not a blank | `rpt.admin.engine-test`: text lines read from the engine PDF equal the built-in text golden **except** "Rs." → "₹" and the fictional Devanagari sample line (which the built-in prints as "?"). Totals lines identical character for character |
| **B3** | Port refuses when OFF; with the fake engine: request shape for qr / code128, PNG and SVG; `code.generate` failure → `ENGINE_FAILED`, no retry; PNG writer round trip (matrix → PNG → matrix) | Six survey-card payload shapes (shortest, longest at 134 bytes, with `%`, with `?` and `&`, digits only, mixed case) → matrix → PNG; the **real** read-back of the six PNGs is a block of the stage D2 check |
| **C1** | (after the design note) OCR outside the transaction; nothing stored without a person's confirmation; a read number that fails `id.check` is shown as "check this"; switch OFF → today's behaviour and the pinned `NotConfigured` tests still pass; no ID text in any log | Fictional test cards only, drawn by the lane; no real ID image in the repo |
| **C2** | Per document kind: list without the kind → byte-identical; with it → text lines equal the built-in golden except the rupee sign; totals, tax lines and amount in words identical | The existing document goldens (Deccan Agro stay of SF-CONTRACT) per kind |
| **C3** | Payload golden below; balance zero or negative → no QR; either brand key empty → no QR; payload over 134 bytes → no QR and a health note; prototype and server build the **same string**; server reads its own QR back before printing | Invoice `HPE/2627/0001`, balance 1,130,000 paise, id `hotel.demo@upi`, payee `Demo Hotel` → `upi://pay?pa=hotel.demo@upi&pn=Demo%20Hotel&am=11300.00&cu=INR&tn=HPE%2F2627%2F0001` |

## 8. Audits and merge order

**Auditors (Opus, audit only).** Audited: P1 ($), A1 (S), A2 (S), B1 ($ S), B2 ($), C1 (S), C2 ($), C3 ($ S). **B3 is not audited** (no money, no personal data, no security surface of its own: it uses A1's audited door); the orchestrator reviews its diff. Template and lane-specific checks at the end of `CE_Briefs.md`. Verdict `PASS`, `PASS WITH NOTES` or `FIX` in `05 Delivery Evidence/CE/ce-<lane>-AUDIT.md`; fix round by the same Sonnet builder; re-check `AUDIT2` (at most `AUDIT3`, then the owner). The loop is drawn in `CE_Agent_Plan.md` section 5.

**Before each merge:** Haiku H5 (facts) and H6 (format) reports; the orchestrator reads the whole diff; merge order of section 4.

## 9. Stage checks, stage D, gate, APK and installer, exit

**Stage checks** (a Sonnet executor through the lock; the orchestrator reads the logs; written to `05 Delivery Evidence/CE/ce-stage<X>-check.md`):

| Stage | Runs |
|---|---|
| P | `npx tsc --noEmit`; `dotnet build Hcc.slnx`; `Hcc.Reporting.Tests`, `Hcc.Invoices.Tests`; `npm test`; document PDF hashes against the base |
| A | `dotnet build`; `Hcc.Architecture.Tests`, `Hcc.CoreEngine.Tests`, `Hcc.Platform.Tests`; `Test-HccDeployment.ps1` (5.1 and 7); `npm test`; line-ending check |
| B | `dotnet build`; `Hcc.Reporting.Tests`, the import and accounting test projects, `Hcc.CoreEngine.Tests`, `Hcc.Architecture.Tests`; `npm test`; Haiku H8 switch table; goldens of section 7 |
| C | as B for the lane's area, plus `Hcc.Invoices.Tests`, `Hcc.Billing.Tests` for C2, C3 |

**Stage D**

- **D1 screens.** One phone and one tablet emulator (one at a time), text size 1.0 and 1.3: Excel file choice and every refusal message, the "Document engine" group, the System health block, and the ID review screen if C1 is in.
- **D2 real-engine contract check.** `tools/ce-contract-check.ps1` against the pinned package folder on this PC: manifest hash equals the pin; capabilities list the operations each merged lane uses; one call per lane block (a fictional workbook → cells; the pilot report → a PDF whose text is read back; the six QR PNGs read back). Opt-in, through the HCC lock, and only at a time the Engine project's lead session has agreed. **If no package folder is on this PC the result is "not run", never "pass"**, and the HANDOFF says so.
- **Gate.** `Start-Gate.ps1 -Wave ce` on a clean `claude/ce`. The gate uses the fake engine: a green gate proves HCC's side of the door, not the engine.
- **APK.** The prototype changes (settings group, Excel choice, health block), so the APK is rebuilt: **v28, versionCode 29** (the next after SF3's v27 / 28; if SF3 ends on another number, CE takes the next one). Demo and server variants, emulator report.
- **Installer.** `Build-Installer.ps1` builds the server setup with the optional engine component if a released package folder exists, without it otherwise; the client setup is unchanged. **Built, never run here.** The installer trial on the VM stays the owner's separate, paused item; CE adds one line to its list: "install with the engine component, check the folder rights and the health block".
- **Documents.** Module status, HANDOFF, `CLAUDE.md` paragraph, DEC rows, `inventory.md`, memory, graph and vault, by the orchestrator.

**Exit conditions**

1. Every started lane merged with its audit `PASS` (or notes resolved), or listed as not built with its reason.
2. Gate report PASS; counts in the HANDOFF.
3. H8 table: every switch OFF / empty on both sides, in every seed.
4. D2 report present: a result per lane block, or "not run" with the reason.
5. APK v28 built and emulator-checked; setup built and hashed, not run.
6. Sub sessions cleaned and archived; worktrees removed after the owner is told.
7. The owner's go for `main` asked for, not assumed.

## 10. Entry conditions

| # | Condition | State on 19 Dec 2026 |
|---|---|---|
| **E-1** | SF3 gated (its stage D done), so CE has a stable base | **Not met** (SF3 is in stage B) |
| **E-2** | SF3 lane C2 `qrsurvey` merged (B3 reads its `qr.ts`) | **Not met** (branch exists, server route blocked on an owner decision) |
| **E-3** | Engine released: release build made, clean-PC test passed, version and commit named | **Not met** (V1 0.1.0 not released; installer never run) |
| **E-4** | Pin sheet filled (section 11) from Haiku job H4 and the orchestrator's own reading | Not met (depends on E-3) |
| **E-5** | OD-2 and OD-3 answered | Not met |
| **E-6** | The released package folder is on this PC for D2 (optional: without it D2 is "not run") | Not met |

Stage P needs only **E-1 and OD-1**. Stage A needs **E-3, E-4, E-5**. B3 also needs **E-2**; if E-2 is still open at stage B, B3 moves to stage C and B1, B2 run without it.

## 11. Dependencies on the Engine project

**Version seen:** Saagar CoreEngine **V1 0.1.0, not released**, feature-frozen since 3 Dec 2026; read at `local/windows-verification` `9ecc939` on 19 Dec 2026. 55 operations, all `beta` except `ocr.extractFields` (`experimental`). Ships Node 24.22.2. **HCC pins the release commit, not this one.**

| # | HCC needs | State |
|---|---|---|
| **ED-1** | A release: version, commit, clean-PC test record | Open in the Engine project [E] |
| **ED-2** | The client source files `CoreEngineClient.cs`, `CoreEngineCodes.g.cs`, `CoreEngineRetry.g.cs`, copied unchanged (net10.0, no NuGet) | Exist [EC] |
| **ED-3** | The `core` install profile as a folder, its manifest hash, and `verify-package.ps1` usable from outside the folder | Described [E]; never installed anywhere |
| **ED-4** | For ID reading: a profile with Tesseract, `pdftoppm` and the fonts, **without** ImageMagick, Ghostscript and Python | **Does not exist**: `id-ocr` lacks fonts and shaper, `full` carries the tools the engine's own ruling keeps off the hotel PC [EC] |
| **ED-5** | The Tesseract 5.4.0 advisories answered (the engine's item P-16) | Open [E] |
| **ED-6** | A native reader's check of Hindi / Marathi output before any such text goes on a guest document | Open [E] |
| **ED-7** | Answers to: do artifacts survive between two CLI calls; the exact fields of the import, export and report schemas at the pin | Not read [NV] |
| **ED-8** | A run under a Windows service account, started by a host application | Never done [E] |
| **ED-9** | `code.generate` is not on the client's retry list: after the known Node fault there is no answer | Fact [EC]; HCC treats it as a failure and does not retry |

The engine's known in-process fault (exit `0xC0000005`, about 0.012 % of calls under load [E]) is absorbed by the client's single retry for 41 listed operations; HCC adds none of its own.

**Pin sheet** (`05 Delivery Evidence/CE/ce-h4-engine-pin.md`, filled by H4, decided by the orchestrator): engine version · release commit · manifest sha256 of the `core` profile · operation count and registry digest · the operations CE uses and their status · retry list digest · Node version · where each value was read.

## 12. Owner decisions (each with a recommended default)

| # | Decision | Recommended default | Blocks |
|---|---|---|---|
| **OD-1** | May `pdfseam` run before the engine is released? | Yes: it changes no output and is useful alone | P1 |
| **OD-2** | A second program on the hotel PC: the engine in an admin-only folder beside the HCC server, `core` profile | Yes (as your answer Q-2 of 7 Dec in the Engine project) | A1, A2 |
| **OD-3** | Switch design: a separate "Document engine" group, Owner-only, all OFF; `net.ocr` keeps its meaning | Yes (as Q-3) | A1 |
| **OD-4** | ID photo size and retention for reading | Measure first; raise the ID-scan cap only if needed, to at most 600 KB / 2,000 px; retention unchanged (DEC-071) | C1 |
| **OD-5** | Who confirms what the reader found | The person holding the capture permission; nothing is saved without a confirmation | C1 |
| **OD-6** | Pilot for the new PDF writer and the approval rule | `rpt.admin.engine-test`, then one rooms report without money; then, page by page with your approval: receipt → payslip → invoice → credit note | B2 (pilot), C2 |
| **OD-7** | UPI id, payee name, and whether the amount is in the code | Balance due in the code, the invoice number as the note, switch OFF | C3 |
| **OD-8** | Formula cells in an uploaded Excel file | Refuse the file with a plain message | B1 |
| **OD-9** | The two-week trial record (your answer Q-4) | `ops.engine_call_log`: operation, result code, duration and counts only | A1 |
| **OD-10** | E-mail through Outlook | Later, as its own design (a desk-side helper), not in CE | — |
| **OD-11** | Hindi / Marathi labels on HCC documents | Not in CE; after ED-6 | — |
| **OD-12** | "₹" instead of "Rs." on PDFs moved to the new writer | Yes, only for the switched reports | B2, C2 |

Until an answer arrives the default is **not** assumed for OD-2, OD-3, OD-4, OD-5, OD-6 (documents) and OD-7: those block. OD-8, OD-9, OD-12 are built at the default and listed under "Defaults used".

## 13. Not verified

1. **The engine has never been driven by a host application or under a service account** (the Engine project says so itself). Every HCC-side statement about its behaviour comes from its documents and source, not from a run.
2. No real Excel file, bank statement or ID image was opened or tried.
3. The field lists of the engine's import, export and report schemas were not opened; whether a cell's number arrives exactly is therefore unknown (rule 19 makes B1 check it first).
4. Whether artifacts survive between two CLI calls.
5. Whether the `core` profile really runs `sheet.*`, `pdf.render` with the `noto` preset and `code.*`: read from the package list, not run.
6. The engine client's limits on attached input (size, count).
7. Whether the HCC service account may start a child process from the admin-only folder with the rights A2 sets.
8. SF3's `domain/qr.ts` was read through a sub-agent's report, not by this session, and has not been scanned with a phone.
9. Whether `IReportRenderer` hands the renderer the report id (B2 needs it; the brief has a fallback).
10. The files marked (find) in section 3.
11. Whether classic Outlook is on the hotel PCs (only matters for OD-10).
12. The owner's answers of 7 Dec are recorded in the Engine project (`.scratch/W6I/integration-pack/OWNER-ANSWERS.md`), **not in HCC's Decision Register**; this contract treats them as recommended defaults to be confirmed, not as HCC decisions.
13. All time and usage figures are estimates from SF2B and SF3 lanes of similar size.
