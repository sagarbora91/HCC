# SF2A lane `f8small` — audit (Opus)

Branch `claude/sf2a-f8small`, head eab42114, base a5f35b70. Auditor: Opus, 2 Dec 2026. Read: SF2A-CONTRACT §1–§3.1, F8 owner answers (QWQ-5, RPQ-6), the DONE file, `git diff a5f35b70..HEAD`, the real code paths on both sides.

## Verdict: **PASS**

## What was checked
1. **Scope / files.** 13 files, all inside the brief: `advances.ts` constant, licence-expiry definition on both sides, both `catalogue.json` copies (regenerated, identical blob 41e1e9c2 on both sides), catalogue row, F8_Briefs line, tests. No migration (4940 not needed, see 3), no SCHEMA / APK bump, no phone-layout file, no FIT allow-list change needed. Line endings: `git diff --stat` = `--ignore-cr-at-eol`.
2. **QWQ-5 (30 days).** One named constant `ADV_RED_DAYS=30`; rule unchanged (`ageDays > ADV_RED_DAYS`, strictly older). The UI sentence (`features/cashier/AdvancesHeld.tsx` line 20) and the red reason read the constant, so no "90 days" text is left (searched `src`, SF-CONTRACT, F8_Briefs, `06 Training`). Test moved to 29 / 30 (not red, age 30) / 31 (red, reason "30 days") plus 90 still red; it fails on the old constant (`assert.equal(ADV_RED_DAYS,30)` and `aged(31).red`).
   **Server:** confirmed there is no advances-held view, read model, report or threshold in `08 Production` (only the revenue-by-category "advances held at start / end" balance rows, which have no age rule). Nothing to change there.
3. **RPQ-6 (Manager sees licence expiry).** PERM-CMP-001 really guards more than this report (compliance calendar commands / queries on the server, `reads.ts` / `accounting.ts` sync on the prototype), so not widening it is right. Any-of `['PERM-CMP-001','PERM-ACC-001']` on both sides.
   - **Who holds PERM-ACC-001.** Server seeds: `1001_accounting_rbac_seed.sql` grants OWN, MGR, CSH, ACC; `3700_access_v2_rbac_seed.sql` line 29 deletes CSH; no later migration grants it to anyone else (searched every `role_grant` insert / copy). → Owner, Manager, Accountant. Prototype: `domain/reports/mask.ts` `RPT_V2_GRANTS['PERM-ACC-001']=['Owner','Manager','Accountant']`. Same three roles on both sides; no other role (Reception, Cashier, Supervisor, Housekeeping, Maintenance, Restaurant, TechAdmin) gains the report. On the server an Owner who later grants PERM-ACC-001 to another role in the role editor also gives that role this report — expected behaviour of any-of, not a defect.
   - **What the Manager sees.** Licence name, number (FSSAI / lodging licence), expiry, days left, renewal-card flag. No money, no PAN / bank / tax data; the server's `IComplianceReadStore.SnapshotAsync` is read in memory but only `LicenceCards` fields reach the rows. Nothing a Manager must not see.
   - **Semantics.** The server test runs the real `ReportRunner.CanViewAsync` (with a fake policy) and the prototype test runs the real catalogue / `runReport`; both would fail without the change (Manager asserted allowed) and both pin Reception / Cashier / Housekeeping refused. The server test also proves the Manager still lacks PERM-CMP-001.
   - Company-credit report untouched. Catalogue row text matches what is built.

## Notes (no action needed in this lane)
- Decision Register DEC-291 still says 90 days (register not editable by lanes; orchestrator to record QWQ-5).
- Server grant check was against the seed files and a fake policy, not a live `plat.role_grant` (as the DONE file says).
- Claims in the DONE file match the branch. Test counts were not re-run by the auditor (light change; no heavy job needed).
