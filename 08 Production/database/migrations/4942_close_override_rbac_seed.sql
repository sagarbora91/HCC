-- HCC migration 4942 · SF2A closeblock (owner answer QWQ-1, 2 Dec 2026): the Owner or the Manager may close the day past three blockers
-- (open POS checks, key cards not cancelled for departed rooms, backup not OK) with a written reason.
-- PERM-CLS-005 = close.override. Owner and Manager only (not money; the override passes no money check). tests/Hcc.Access.Tests RbacV2MatrixTests
-- pins every cell (LaterPermissions). Idempotent (SF2A-CONTRACT rule 4).
INSERT plat.permission(permission_id, resource_action, kind, is_money)
SELECT 'PERM-CLS-005', 'close.override (close the day past open POS checks, key cards or backup with a written reason)', 'ACTION', 0
WHERE NOT EXISTS (SELECT 1 FROM plat.permission WHERE permission_id = 'PERM-CLS-005');
INSERT plat.role_grant(role_code, permission_id, mode, scope, limit_value, limit_unit)
SELECT v.role_code, 'PERM-CLS-005', 'A', 'P', NULL, NULL FROM (VALUES ('OWN'), ('MGR')) v(role_code)
WHERE NOT EXISTS (SELECT 1 FROM plat.role_grant g WHERE g.role_code = v.role_code AND g.permission_id = 'PERM-CLS-005');
