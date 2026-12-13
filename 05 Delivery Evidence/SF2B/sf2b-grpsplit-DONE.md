# SF2B lane `grpsplit` — DONE (SFQ-10: a split folio inside a group booking)

Branch `claude/sf2b-grpsplit` (cut from `claude/sf2b` 8ff5a54c). Design note first: `sf2b-grpsplit-DESIGN.md` (commit ba39110d). Builder: Sonnet. Audit: Opus (pending).

## What changed

**The rule now in force (owner 2 Dec 2026, SFQ-10; DEC-303 / DEC-304):** a group member may be split. `SF_GROUP_MEMBER` is gone on both sides. Only folio A talks to the group: the master share, group routing, re-routing, transfer and settlement see only the lines and receipts of the member's folio A; a line the split routing put on folio B–D belongs to that folio's payer, gets no `grp.line_route` row and cannot be re-routed. The group's own company may not also pay a folio of a member (`SF_GROUP_SAME_COMPANY`, on open and on attach); another company may. A line that holds a master share cannot be moved away from A until it is re-routed to the guest (`SF_MOVE_GROUP_ROUTED`). The organiser is never a folio payer (payer kind `group` stays `SF_PAYER_KIND`).

### Server (`08 Production`)
- `Hcc.Domain/Billing/SplitFolioRules.cs`: `GroupMember` constant replaced by `GroupSameCompany`; `MoveGroupRouted`; `EnsureCanOpen(..., groupCompanyId)` (the `groupMember` bool stays and now means "is a member"); texts `GroupSameCompanyMessage`, `MoveGroupRoutedText`.
- `Hcc.Application/Billing/SplitFolioService.cs`: `SplitFolioStay.GroupCompanyId`; `ISplitFolioStore.ChargeIsMasterRoutedAsync` (default `false`); `FolioChargeMoveService.PlanAsync` refuses a master-routed line of folio A (checked at the request and again at the approval).
- `Hcc.Infrastructure.SqlServer/Billing/SqlSplitFolioStore.cs`: `LockStayAsync` reads the company of the open group master (block group or attached member); `ChargeIsMasterRoutedAsync` reads the highest `grp.line_route` seq.
- `Hcc.Application/Groups/GroupPorts.cs`: `MemberCharge.Primary`, `MemberReceipt.Primary` (default true), `ReservationFacts.CompanyFolioCompanyIds`.
- `Hcc.Infrastructure.SqlServer/Groups/SqlGroupStore.cs`: the charge and receipt loads flag `folio_seq = 1`; `ReservationAsync` reads the live company folios of the stay.
- `Hcc.Application/Groups/GroupLedger.cs`: `Build` uses only `Primary` lines and receipts (this one filter fixes `ApplyRouting`, reroute, transfer, settle, `MasterExposure`, `GroupQueries`, `MasterSharesForFolioAsync`, group invoice data).
- `Hcc.Application/Groups/GroupCommands.cs`: `AttachMember` refuses a stay with a live company folio for the group's company; `Reroute` refuses a non-primary line (`GRP_LINE_NOT_ON_PRIMARY`).
- No migration (4969–4973 unused). No SQL change in `SqlCompanyCreditStore.FactsSql`: with the ledger filter and the same-company refusal the master side and the stay side never overlap (proved by test, see below).

### Prototype (`03 Prototype`)
- `domain/streams/folio-split.ts`: `SF_GROUP_MEMBER` → `SF_GROUP_SAME_COMPANY` in `SF_REASONS`; `sfBlockCompanyOf`, `sfGroupSameCompanyMsg`, `sfReceiptCompanyOf`; `sfCompanyLines` (company-business) gives the block company folio A's lines of a split member and each company folio its own.
- `domain/streams/groups.ts`: `sfStayExposureFor` (block company counts folio A of a split member, a company folio its own; a guest-only split no longer adds the guest's folio to the company), `grpReceivable` uses `sfReceiptCompanyOf`.
- `domain/reports/p2-b/company-credit.ts`: statement uses `sfReceiptCompanyOf`.
- `services/mock/handlers/folio-split.ts`: group-member refusal removed; `SF_GROUP_SAME_COMPANY` on a company folio for the block company.
- `services/mock/handlers/folio.ts`: `sfCreditFolios` (folio A of a block member carries company credit for the block company; company folios their own): `COMPANY_CREDIT_REQUEST`, the approval check and the check-out of a split member.
- Phone: `mobile/frontdesk/routing.ts` (note text), `BillRouting.tsx` (the editor opens for a member; the group note is shown above it). Both files were already in the FIT allow-list.

### Documents
`SF-CONTRACT.md` corrected (deviation 5, payer table, `SF_FOLIO_OPEN` row, rules file line, receipt table exception, exposure §7.2, I3 note) naming the owner answer. Report catalogue: no report changed meaning.

## Tests (counts at the head commit)
- New prototype file `tests/stream-sf2b-grpsplit.mjs`: 5 tests (open allowed / same-company refused / payer `group` refused; golden stay total = unsplit member and exposures A + B = whole stay; check-out of a split block member: A to the block company, B to its own, one invoice per folio, receivable and both reports count each once; line move A ↔ B for a member; phone editor opens).
- New server file `tests/Hcc.Groups.Tests/Sql/GroupSplitFolioSqlTests.cs`: 7 SQL tests (GB-1 golden with Dev split to a second company; settle with a split member; same-company refused on open for both members and on attach; reroute of a B line refused; move refused then allowed after re-route, a line moved to A follows the group rules; exposure of both companies worked by hand, no double count). `GroupWorld` gained `Split`, `Mover`, `SplitBilling`.
- Changed to the new rule: `SplitFolioTests.Open_rules_every_SF_reason` (pinned `SF_GROUP_MEMBER`).
- Results: prototype `npm test` 3544/3544 (4 processes), new file 5 tests; `dotnet build Hcc.slnx` 0 warnings 0 errors; Groups.Tests 58/58 (7 new); Billing.Tests 120/120; Invoices.Tests 63/63; `tsc --noEmit` clean.

## Not verified / Not built
- Not built: a group invoice (folio A's invoice still lists the master-routed lines), a group master as a prototype ledger, the organiser as a payer.
- Not run: the full server suite, the gate, an emulator.

## Defaults used (owner confirmed DEC-303 / DEC-304)
The organiser is never a folio payer; the same company as the group's folio refused; a master-routed line is re-routed before it moves.

## For the CA
Nothing new beyond the split-folio points.

## Open points
1. (Fixed in the fix round) `UpdateGroup` cannot change the company; the real hole was `CreateGroup` on a block whose pickup already had a company folio for the group's company: now refused `SF_GROUP_SAME_COMPANY`.
2. Pre-existing, left alone: the group-master transfer receipt has `company_id` NULL (not in the company statement's credits); the server company-business report credits a block member to `inv.reservation.company_id`, not to the group's company.
3. Prototype refusal `SF_MOVE_GROUP_ROUTED` does not exist (no routed lines there); the prototype `GRP_LINE_NOT_ON_PRIMARY` has no counterpart (no re-route command).
4. A prototype member with its own `company.account` different from the block company: the block company wins for exposure on a split member (not on the unsplit path).

## Shared files touched
`SF-CONTRACT.md`, `tests/Hcc.Groups.Tests/Harness/GroupWorld.cs` (marked block), `tests/Hcc.Billing.Tests/SplitFolioTests.cs` (one assertion). No `Hcc.slnx`, lock file, `navmap.ts`, `v22-fixes.css`, `types.ts`, FIT allow-list or fixture changed. No SCHEMA / APK change needed.

## Not verified (audit note 5)
- Pre-wave data: a stay split before it was attached (attach had no split check before this lane) may hold `grp.line_route` rows and transfers for B-D lines; the folio-A filter ignores them and `PendingTransfer` can go negative (treated as nothing to transfer). Nothing is installed yet, so no migration; not tested.

## Gate open list (audit notes 6-8)
- The transfer receipt has `company_id` NULL (pre-existing, `BillingGroupFolioPort.TransferToMasterAsync`).
- Server `CompanyBusinessReport` credits a block member to `inv.reservation.company_id`, not the group's company (pre-existing; later report wave).
- Folio A's invoice lists its master-routed lines (no group invoice exists; Not built).

## Fix round (audit PASS WITH NOTES)
1. `GroupCommands.CreateAsync`: block + company set and a pickup already holds a company folio for that company -> `SF_GROUP_SAME_COMPANY` (new `IGroupStore.BlockCompanyFolioCompanyIdsAsync`, read with UPDLOCK/HOLDLOCK); SQL test refused for X, allowed for Y.
2. Open point 1 replaced (above).
3. Attach reads the stay's company folios with `UPDLOCK, HOLDLOCK` (group lock is already held, so group -> folio order).
4. `MoveGroupRoutedText` now says that once the group is settled or closed its lines stay on folio A.
5. Pre-wave case listed under Not verified.
6-8. Carried to the gate open list.
Counts on the final code: see below.

Counts on the final code: Groups 59/59 (8 new SQL tests incl. the create-group one), Billing 120/120, Invoices 63/63, prototype npm test 3544/3544 in 4 processes.
