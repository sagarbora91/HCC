# SF2A lane f8small - DONE

## What changed
1. **QWQ-5 (advances held red after 30 days, was 90).** `03 Prototype/src/domain/streams/advances.ts`: the one named constant `ADV_RED_DAYS` is now 30. Rule kept: red when age is strictly MORE than the constant, so 29 and exactly 30 days are not red, 31 is red. The UI text in `src/features/cashier/AdvancesHeld.tsx` and the red reason read the constant, so they say "30 days" without edits. `02 Planning/agents/F8_Briefs.md` line on QWQ-5 updated. Test `03 Prototype/tests/stream-advances-view.mjs` moved to 29 / 30 / 31 (and 90 still red).
   **Server side: nothing to change.** The Advances held view is prototype-only (no server read model, report or constant for it exists in `08 Production`; searched for the view, red reason, age threshold).
2. **RPQ-6 (Manager sees licence expiry).** PERM-CMP-001 also guards the compliance calendar on both sides (prototype `clients/sync/accounting.ts`, `clients/sync/reads.ts`; server `ComplianceCommands` / `CompliancePorts.Use` / `ComplianceQueries`), so it was NOT widened. The report now has any-of view permissions `['PERM-CMP-001','PERM-ACC-001']` (PERM-ACC-001 = Owner, Manager, Accountant; Cashier's grant was removed in 3700):
   - prototype `src/domain/reports/p2-b/licence-expiry.ts` (comment in `grants.ts`);
   - server `08 Production/src/Hcc.Reporting/Reports/P2B/P2BReports.cs` (`LicenceExpiryReport.Definition.ViewPerms`);
   - regenerated `03 Prototype/src/domain/reports/catalogue.json` and its copy `08 Production/tests/Hcc.Reporting.Tests/catalogue.json` with `node tools/rpt-catalogue.mjs --write`;
   - `02 Planning/HCC_Report_Catalogue_v1.md` licence-expiry row now states the any-of permission (role text already read Owner, Manager, Accountant).
   - No seed change was needed (PERM-ACC-001 is already granted to OWN, MGR, ACC in 1001 + 3700), so **migration 4940 was not used**. Company credit report unchanged.
3. Tests: `03 Prototype/tests/stream-rpt-p2-b.mjs` (Manager allowed in catalogue and run; Reception, Cashier, Housekeeper refused), `stream-rpt-tax.mjs` (comment only), server `P2BReportsTests.cs` (definition assertion + new `Licence_expiry_is_visible_to_Owner_Manager_Accountant_only_and_PERM_CMP_001_is_not_widened`: Owner, Manager, Accountant allowed; Reception, Cashier, Supervisor, Housekeeping, Maintenance refused; Manager still lacks PERM-CMP-001).

## Existing tests changed to the new rule (owner answers 2 Dec 2026)
- `stream-advances-view.mjs` boundary 89/90/91 -> 29/30/31 (QWQ-5).
- `stream-rpt-p2-b.mjs`: Manager moved from FORBIDDEN to allowed on licence expiry (RPQ-6).

## Tests run (all through the lock, label sf2a-f8small)
- `npx tsc --noEmit`: clean.
- `HCC_TEST_ONLY='advances|rpt|role|catalogue'; npm test`: **434/434 passed**, 0 failed (includes advances view, rpt-p2-b, rpt-tax, report catalogue check, role-read suites).
- `dotnet test tests/Hcc.Reporting.Tests -maxcpucount:1 --filter P2BReportsTests|Catalogue|EngineTests`: **31 passed, 0 failed** (includes the catalogue.json = ReportCatalogue comparison).

## NOT verified
- Full `npm test` and full server suite not run (rule 6). Not run against SQL (change is definition-only; the grant PERM-ACC-001 for MGR was checked in the seed files, not against a live database).
- FIT guard: no phone-layout file touched, `stream-fit` not run.
- The live server `plat.role_grant` of an installed hotel was not inspected.

## Defaults used
- Any-of permission chosen is PERM-ACC-001 (existing, already Owner + Manager + Accountant on both sides) instead of a new permission, so no migration.
- Age rule: strictly greater than 30 days is red (same inclusive/exclusive rule as before).

## Open questions
None. Note: DEC-291 in the register still says 90 days (register is not editable by this lane); orchestrator may correct it with QWQ-5.

## Shared files touched
`catalogue.json` (both copies, regenerated), `HCC_Report_Catalogue_v1.md`, `F8_Briefs.md`. No migrations, no stream-fit allow-list, no CSS, no navmap.
