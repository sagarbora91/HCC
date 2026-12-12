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
1. An `UpdateGroup` that later sets the group's company to a company that already holds a folio on a member is not checked (the folio and the master both count that company; exposure would double count that stay).
2. Pre-existing, left alone: the group-master transfer receipt has `company_id` NULL (not in the company statement's credits); the server company-business report credits a block member to `inv.reservation.company_id`, not to the group's company.
3. Prototype refusal `SF_MOVE_GROUP_ROUTED` does not exist (no routed lines there); the prototype `GRP_LINE_NOT_ON_PRIMARY` has no counterpart (no re-route command).
4. A prototype member with its own `company.account` different from the block company: the block company wins for exposure on a split member (not on the unsplit path).

## Shared files touched
`SF-CONTRACT.md`, `tests/Hcc.Groups.Tests/Harness/GroupWorld.cs` (marked block), `tests/Hcc.Billing.Tests/SplitFolioTests.cs` (one assertion). No `Hcc.slnx`, lock file, `navmap.ts`, `v22-fixes.css`, `types.ts`, FIT allow-list or fixture changed. No SCHEMA / APK change needed.
