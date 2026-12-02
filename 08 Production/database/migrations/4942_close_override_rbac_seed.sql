-- HCC migration 4942 · SF2A closeblock (owner answer QWQ-1, 2 Dec 2026): the Owner or the Manager may close the day past three blockers
-- (open POS checks, key cards not cancelled for departed rooms, backup not OK) with a written reason.
-- PERM-CLS-005 = close.override. Owner and Manager only (not money; the override passes no money check). tests/Hcc.Access.Tests RbacV2MatrixTests
-- pins every cell (LaterPermissions). Idempotent (SF2A-CONTRACT rule 4). The rows are written as VALUES tuples because
-- PermissionSeedCoverageTests reads the seed files by that shape.
INSERT plat.permission(permission_id, resource_action, kind, is_money)
SELECT v.permission_id, v.resource_action, v.kind, v.is_money FROM (VALUES
  ('PERM-CLS-005', 'close.override (close the day past open POS checks, key cards or backup with a written reason)', 'ACTION', 0)
) v(permission_id, resource_action, kind, is_money)
WHERE NOT EXISTS (SELECT 1 FROM plat.permission p WHERE p.permission_id = v.permission_id);
INSERT plat.role_grant(role_code, permission_id, mode, scope, limit_value, limit_unit)
SELECT v.role_code, v.permission_id, v.mode, v.scope, v.limit_value, v.limit_unit FROM (VALUES
  ('OWN', 'PERM-CLS-005', 'A', 'P', NULL, NULL), ('MGR', 'PERM-CLS-005', 'A', 'P', NULL, NULL)
) v(role_code, permission_id, mode, scope, limit_value, limit_unit)
WHERE NOT EXISTS (SELECT 1 FROM plat.role_grant g WHERE g.role_code = v.role_code AND g.permission_id = v.permission_id);
