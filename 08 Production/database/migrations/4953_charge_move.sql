-- HCC migration 4953 · SF2B move (SFQ-5, owner 2 Dec 2026): a posted charge is moved to another folio of the same stay before check-out as a
-- reversal on the source folio plus an identical new line on the target folio (bill.charge stays append-only; a line never changes its folio).
-- bill.charge_move links the three rows (original, reversal, new), names both folios, the approval and the people, so every report can tell a move
-- from a correction or a void (it is neither). New approval action 'line-move' (Manager or Owner decides; folio-bound like 'discount').
-- Append-only like the other bill tables. Idempotent (SF2B-CONTRACT rule 4: safe to run twice).
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_approval_action' AND parent_object_id = OBJECT_ID(N'bill.approval') AND definition NOT LIKE N'%line-move%')
BEGIN
  ALTER TABLE bill.approval DROP CONSTRAINT CK_approval_action;
  ALTER TABLE bill.approval ADD CONSTRAINT CK_approval_action
    CHECK (action IN ('discount','refund','credit','correction','cash-difference','cash-banking','till-transfer','rate-change','bill-correction','guest-credit','counter-credit','line-move'));
END;
GO
IF OBJECT_ID(N'bill.charge_move', N'U') IS NULL
CREATE TABLE bill.charge_move(
  move_id BIGINT IDENTITY CONSTRAINT PK_charge_move PRIMARY KEY,
  property_id INT NOT NULL CONSTRAINT FK_charge_move_property REFERENCES inv.property,
  reservation_id BIGINT NOT NULL CONSTRAINT FK_charge_move_reservation REFERENCES inv.reservation,
  original_charge_id BIGINT NOT NULL CONSTRAINT FK_charge_move_original REFERENCES bill.charge,
  reversal_charge_id BIGINT NOT NULL CONSTRAINT FK_charge_move_reversal REFERENCES bill.charge,
  new_charge_id BIGINT NOT NULL CONSTRAINT FK_charge_move_new REFERENCES bill.charge,
  from_folio_id BIGINT NOT NULL CONSTRAINT FK_charge_move_from REFERENCES bill.folio,
  to_folio_id BIGINT NOT NULL CONSTRAINT FK_charge_move_to REFERENCES bill.folio,
  approval_id BIGINT NOT NULL CONSTRAINT FK_charge_move_approval REFERENCES bill.approval,
  reason NVARCHAR(200) NOT NULL CONSTRAINT CK_charge_move_reason CHECK (LEN(LTRIM(RTRIM(reason))) >= 10),
  moved_by INT NOT NULL,
  approved_by INT NOT NULL,
  moved_utc DATETIME2(3) NOT NULL,
  CONSTRAINT UQ_charge_move_original UNIQUE (original_charge_id),
  CONSTRAINT UQ_charge_move_reversal UNIQUE (reversal_charge_id),
  CONSTRAINT UQ_charge_move_new UNIQUE (new_charge_id),
  CONSTRAINT CK_charge_move_folios CHECK (from_folio_id <> to_folio_id));
GO
-- What a PENDING 'line-move' approval will do once a Manager or the Owner decides it: the folio to move to and the discount lines that move with the charge
-- (the approval itself names the charge: target_kind 'charge'). Written when the request is filed; append-only.
IF OBJECT_ID(N'bill.charge_move_request', N'U') IS NULL
CREATE TABLE bill.charge_move_request(
  approval_id BIGINT NOT NULL CONSTRAINT PK_charge_move_request PRIMARY KEY CONSTRAINT FK_charge_move_request_approval REFERENCES bill.approval,
  to_folio_id BIGINT NOT NULL CONSTRAINT FK_charge_move_request_to REFERENCES bill.folio,
  also_charge_ids VARCHAR(400) NOT NULL CONSTRAINT DF_charge_move_request_also DEFAULT '');   -- comma list of discount charge ids
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_charge_move_reservation' AND object_id = OBJECT_ID(N'bill.charge_move'))
CREATE INDEX IX_charge_move_reservation ON bill.charge_move(reservation_id);
GO
CREATE OR ALTER TRIGGER bill.TR_charge_move_append_only ON bill.charge_move AFTER UPDATE, DELETE
AS
BEGIN
  SET NOCOUNT ON;
  IF EXISTS (SELECT 1 FROM deleted) THROW 52353, 'bill.charge_move is append-only: the record of a move stays; move the charge again to change it.', 1;
END;
GO
CREATE OR ALTER TRIGGER bill.TR_charge_move_request_append_only ON bill.charge_move_request AFTER UPDATE, DELETE
AS
BEGIN
  SET NOCOUNT ON;
  IF EXISTS (SELECT 1 FROM deleted) THROW 52354, 'bill.charge_move_request is append-only.', 1;
END;
GO
