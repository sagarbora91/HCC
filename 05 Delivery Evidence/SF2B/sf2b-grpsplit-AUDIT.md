# SF2B lane `grpsplit` — AUDIT (Opus)

Branch `claude/sf2b-grpsplit` head 38d6ccf7, diff against base 8ff5a54c (21 files, +638 / -49). Read: SF2B-CONTRACT §1, §2, §4.6; DESIGN, DONE; server and prototype diff line by line.

## Verdict: PASS WITH NOTES

The SFQ-10 rule is built as briefed on both sides. `SF_GROUP_MEMBER` is gone (rules, reasons list, phone note, the one changed `SplitFolioTests` assertion is a minimal change to the new rule). The folio-A filter sits in the only place that matters: `SqlGroupStore` flags `folio_seq = 1` on the charge and receipt loads and `GroupLedger.Build` keeps only primary lines and receipts, so ApplyRouting (`RouteAsync` walks ledger lines), reroute, transfer (amount = ledger `PendingTransfer`, receipt on the member's folio 1 — `MemberRow.FolioId` is joined on `folio_seq = 1`), settle, `MasterExposure` and `GroupQueries` all see folio A only; no other consumer reads `s.Charges` / `s.Receipts` directly (grep). `GRP_LINE_NOT_ON_PRIMARY`, `SF_GROUP_SAME_COMPANY` (open + attach) and `SF_MOVE_GROUP_ROUTED` (request and approval, every picked line) each have a SQL-backed command test. Payer kind `group` still `SF_PAYER_KIND`. `FactsSql` needs no change: a member with a company folio for Y is excluded from X's whole-stay branch by the "no live company folio" clause, and X only reaches it through the master; same-company refusal keeps the two sides apart. Prototype: block-company credit applies to folio A only at check-out, `sfStayExposureFor` / `sfCompanyLines` / `sfReceiptCompanyOf` count each folio once, the phone editor opens for a member with the note above it. No migration, no golden, fixture, SCHEMA or FIT allow-list change; `--stat` equals `--stat --ignore-cr-at-eol`. No money arithmetic was added (shares and GST snapshots untouched).

## Findings

1. **MEDIUM — `CreateGroup` on an existing block is not checked for same-company folios.** `08 Production/src/Hcc.Application/Groups/GroupCommands.cs` ~71-85 (`CreateAsync`). A block's pickups can exist (and be split, with a company folio for X) before the group master is created; creating the master with `GroupBlockId` and `CompanyId = X` makes X count the folio and the master share of that stay — the exact double count rule 3 forbids. Right: when both `GroupBlockId` and `CompanyId` are set, read the live company folios (`payer_kind = 'company'`, `removed_utc IS NULL`) of the block's live pickups and refuse `SF_GROUP_SAME_COMPANY` naming the stay; add a SQL test (split pickup with folio X, then create group billed to X → refused; to Y → allowed).
2. **INFO — builder's open point 1 is moot; DONE file is wrong there.** `UpdateGroup` cannot change the company: `SqlGroupStore.UpdateGroupAsync` (~122-133) never sets `company_id` and `UpdateGroupRequest` carries none. Right: replace open point 1 in the DONE file with finding 1 (the real hole).
3. **LOW — attach / open race.** `GroupCommands.AttachMemberAsync` (~163-168) reads `CompanyFolioCompanyIds` without the stay's folio lock, and `SplitFolioService.OpenFolio` reads the group company without the group lock; run together they can both pass. Right: in attach, take the stay's folio lock (group → folio order, as `IGroupStore` documents) before reading the company folios, or read them with `UPDLOCK, HOLDLOCK`.
4. **LOW — closed group: a routed line can never move.** `SqlSplitFolioStore.ChargeIsMasterRoutedAsync` (~212-221) ignores the group's status; once the group is settled / closed the reroute it asks for is impossible, so `SF_MOVE_GROUP_ROUTED` is permanent while its text says "re-route it first". Right: either accept and change `MoveGroupRoutedText` to say a settled group's lines stay on folio A, or list it in DONE "Not built". Conservative choice: keep the refusal, fix the text.
5. **LOW — pre-wave data.** A stay split before it was attached (attach had no split check before this lane) may already hold `grp.line_route` rows and transfers for B–D lines; the new filter ignores those rows and `PendingTransfer` can go negative (treated as nothing to transfer). Nothing is installed yet, so no migration is needed; list it in DONE "Not verified".
6. **NOTE (accept) — transfer receipt `company_id` NULL.** Pre-existing (`BillingGroupFolioPort.TransferToMasterAsync`); the brief says leave it and list it. Carry to the gate's open list.
7. **NOTE (accept) — server `CompanyBusinessReport` credits a block member to `inv.reservation.company_id`, not the group's company.** Pre-existing, outside this lane's owned code; a split member is still counted once per folio there. Carry to a later report wave.
8. **NOTE (accept) — folio A's invoice lists its master-routed lines.** As brief §6 (no group invoice exists); stated under "Not built". Fine.
9. **NOTE — prototype has no attach path and no block-company edit** (`GRP_ROOMING` creates new bookings; `GRP_BLOCK_CREATE` fixes the company), so the server-only checks (`GRP_LINE_NOT_ON_PRIMARY`, `SF_MOVE_GROUP_ROUTED`, attach) have no prototype twin by construction; DONE open point 3 states this correctly.

## Not re-run by the auditor
No heavy job was run (the lock is shared with lane `cap`); test counts are the builder's (Groups 58/58, Billing 120/120, Invoices 63/63, npm 3544/3544). Claims checked by reading the tests: each new server test exercises the refusal through the command service against SQL.

## Re-check of fix round (eefe5282..de894014, Opus)
Verdict: **PASS**

| # | Status | Evidence |
|---|---|---|
| 1 | Closed | `CreateAsync` calls `IGroupStore.BlockCompanyFolioCompanyIdsAsync` (live pickups, live company folios, `UPDLOCK, HOLDLOCK`) after the company lock and refuses `SF_GROUP_SAME_COMPANY`; SQL test refuses X (no group row written) and allows Y. |
| 2 | Closed | DONE open point 1 replaced with the CreateGroup hole. |
| 3 | Closed | Attach reads the stay's company folios with `UPDLOCK, HOLDLOCK` under the group lock (group -> folio). No reverse path: `OpenFolio` locks folios via `LockStayAsync` and reads group company and company name without locks, so no folio -> group / folio -> company cycle; attach vs open and create vs open serialise on the folio rows. |
| 4 | Closed | `MoveGroupRoutedText` now says a settled / closed group's lines stay on folio A. |
| 5 | Closed | DONE "Not verified (audit note 5)". |
| 6-8 | Closed | DONE "Gate open list (audit notes 6-8)". |
| 9 | n/a | Note only. |

- CRLF: `git diff --stat` with and without `--ignore-cr-at-eol` match (6 files, +58 / -3).
- Hcc.Groups.Tests through the lock: 59/59 passed (2 m 15 s).
- Cosmetic: DONE fix section has "Counts on the final code: see below." followed by the counts line; harmless.
