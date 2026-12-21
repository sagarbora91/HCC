-- HCC migration 5013 · PAP lanes 1-2: PERM-INV-007 = invoices.paper.confirm (confirm or reject a paper invoice typed from the manual bill book, record bill books, mark a paper number cancelled).
-- Owner and Manager only; entering a paper invoice reuses PERM-INV-002 (invoices.issue). PERM-INV-006 stays reserved for e-invoice. tests/Hcc.Access.Tests RbacV2MatrixTests pins every cell
-- (LaterPermissions). The rows are VALUES tuples because PermissionSeedCoverageTests reads the seed files by that shape. Idempotent.
INSERT plat.permission(permission_id, resource_action, kind, is_money)
SELECT v.permission_id, v.resource_action, v.kind, v.is_money FROM (VALUES
  ('PERM-INV-007', 'invoices.paper.confirm (confirm / reject a paper invoice, record bill books, cancel a paper number)', 'ACTION', 0)
) v(permission_id, resource_action, kind, is_money)
WHERE NOT EXISTS (SELECT 1 FROM plat.permission p WHERE p.permission_id = v.permission_id);
INSERT plat.role_grant(role_code, permission_id, mode, scope, limit_value, limit_unit)
SELECT v.role_code, v.permission_id, v.mode, v.scope, v.limit_value, v.limit_unit FROM (VALUES
  ('OWN', 'PERM-INV-007', 'A', 'P', NULL, NULL), ('MGR', 'PERM-INV-007', 'A', 'P', NULL, NULL)
) v(role_code, permission_id, mode, scope, limit_value, limit_unit)
WHERE NOT EXISTS (SELECT 1 FROM plat.role_grant g WHERE g.role_code = v.role_code AND g.permission_id = v.permission_id);
