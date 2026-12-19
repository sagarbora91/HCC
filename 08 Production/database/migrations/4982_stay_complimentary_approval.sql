-- HCC migration 4982 · SF3 compstay (DEC-266, owner 19 Dec 2026): new approval action 'stay-complimentary' (a Manager or the Owner decides; folio-bound like 'line-move' / 'payment-type').
-- The action column was VARCHAR(16) and 'stay-complimentary' has 18 characters, so the column is widened to VARCHAR(24): the objects that depend on it (IX_approval_folio, CK_approval_action,
-- CK_approval_scope, CK_approval_sod_refund) are dropped first and rebuilt with the SAME definitions (CK_approval_scope as 4679 left it; CK_approval_action = 4972 + the new code).
-- gst.stay_complimentary_request = what a PENDING approval will do once decided (direction set / revoke, first night it applies to, the scope word of the stay-rate feature).
-- Idempotent (SF3-CONTRACT rule 4: safe to run twice).
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'bill.approval') AND name = N'action' AND max_length < 24)
BEGIN
  IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_approval_folio' AND object_id = OBJECT_ID(N'bill.approval')) DROP INDEX IX_approval_folio ON bill.approval;
  IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_approval_action' AND parent_object_id = OBJECT_ID(N'bill.approval')) ALTER TABLE bill.approval DROP CONSTRAINT CK_approval_action;
  IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_approval_scope' AND parent_object_id = OBJECT_ID(N'bill.approval')) ALTER TABLE bill.approval DROP CONSTRAINT CK_approval_scope;
  IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_approval_sod_refund' AND parent_object_id = OBJECT_ID(N'bill.approval')) ALTER TABLE bill.approval DROP CONSTRAINT CK_approval_sod_refund;
  ALTER TABLE bill.approval ALTER COLUMN action VARCHAR(24) NOT NULL;
END;
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_approval_action' AND parent_object_id = OBJECT_ID(N'bill.approval') AND definition NOT LIKE N'%stay-complimentary%')
  ALTER TABLE bill.approval DROP CONSTRAINT CK_approval_action;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_approval_action' AND parent_object_id = OBJECT_ID(N'bill.approval'))
  ALTER TABLE bill.approval ADD CONSTRAINT CK_approval_action
    CHECK (action IN ('discount','refund','credit','correction','cash-difference','cash-banking','till-transfer','rate-change','bill-correction','guest-credit','counter-credit','line-move','payment-type','stay-complimentary'));
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_approval_scope' AND parent_object_id = OBJECT_ID(N'bill.approval'))
  ALTER TABLE bill.approval ADD CONSTRAINT CK_approval_scope
    CHECK ((action IN ('cash-difference','cash-banking','till-transfer') AND shift_id IS NOT NULL AND folio_id IS NULL)
        OR (action = 'counter-credit' AND target_kind = 'counter' AND folio_id IS NULL AND shift_id IS NULL)
        OR (action NOT IN ('cash-difference','cash-banking','till-transfer','counter-credit') AND folio_id IS NOT NULL AND shift_id IS NULL));
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_approval_sod_refund' AND parent_object_id = OBJECT_ID(N'bill.approval'))
  ALTER TABLE bill.approval ADD CONSTRAINT CK_approval_sod_refund CHECK (action <> 'refund' OR executed_by IS NULL OR executed_by <> requested_by);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_approval_folio' AND object_id = OBJECT_ID(N'bill.approval'))
  CREATE INDEX IX_approval_folio ON bill.approval(folio_id, action, status) WHERE folio_id IS NOT NULL;
GO
IF OBJECT_ID(N'gst.stay_complimentary_request', N'U') IS NULL
CREATE TABLE gst.stay_complimentary_request(
  approval_id BIGINT NOT NULL CONSTRAINT PK_stay_complimentary_request PRIMARY KEY CONSTRAINT FK_stay_complimentary_request_approval REFERENCES bill.approval,
  reservation_id BIGINT NOT NULL CONSTRAINT FK_stay_complimentary_request_reservation REFERENCES inv.reservation,
  direction VARCHAR(8) NOT NULL CONSTRAINT CK_stay_complimentary_request_direction CHECK (direction IN ('set','revoke')),
  from_date DATE NOT NULL,                                   -- the first night the change applies to (the scope resolved at the request)
  scope VARCHAR(12) NOT NULL CONSTRAINT CK_stay_complimentary_request_scope CHECK (scope IN ('next','today-next','all')));
GO
