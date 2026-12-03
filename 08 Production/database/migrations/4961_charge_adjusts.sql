-- HCC migration 4961 · SF2B meals20 (SFQ-20, owner 2 Dec 2026): a discount or credit line may name the posted charge it reduces (line-by-line adjustment on a mixed-rate
-- folio with no room night). bill.charge.adjusts_charge_id links the discount / credit line to that charge; the line takes the charge's tax_bps snapshot and the
-- charge's remaining net (its amount less the live discounts and credit lines naming it) caps it. NULL = an adjustment of the folio as a whole (today). bill.charge stays
-- append-only: the column is set at INSERT and never changes (the trigger now also compares it). Idempotent (SF2B-CONTRACT rule 4).
IF COL_LENGTH('bill.charge', 'adjusts_charge_id') IS NULL
  ALTER TABLE bill.charge ADD adjusts_charge_id BIGINT NULL CONSTRAINT FK_charge_adjusts REFERENCES bill.charge;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_charge_adjusts' AND object_id = OBJECT_ID(N'bill.charge'))
  CREATE INDEX IX_charge_adjusts ON bill.charge(adjusts_charge_id) WHERE adjusts_charge_id IS NOT NULL;
GO
CREATE OR ALTER TRIGGER bill.TR_charge_append_only ON bill.charge AFTER UPDATE, DELETE
AS
BEGIN
  SET NOCOUNT ON;
  IF NOT EXISTS (SELECT 1 FROM deleted) RETURN;
  IF NOT EXISTS (SELECT 1 FROM inserted) THROW 51001, 'bill.charge is append-only; post a reversal line instead.', 1;
  IF EXISTS (
      SELECT 1 FROM deleted d JOIN inserted i ON i.charge_id = d.charge_id
      WHERE d.reversed_by_charge_id IS NOT NULL OR i.reversed_by_charge_id IS NULL
         OR NOT EXISTS (SELECT 1 FROM bill.charge r WHERE r.charge_id = i.reversed_by_charge_id AND r.reverses_charge_id = i.charge_id)
         OR EXISTS (SELECT d.folio_id, d.kind, d.service_date, d.label, d.amount_paise, d.tax_bps, d.tax_paise, d.reverses_charge_id, d.posted_utc, d.principal_id, d.approval_id, d.adjusts_charge_id
                    EXCEPT SELECT i.folio_id, i.kind, i.service_date, i.label, i.amount_paise, i.tax_bps, i.tax_paise, i.reverses_charge_id, i.posted_utc, i.principal_id, i.approval_id, i.adjusts_charge_id))
    THROW 51001, 'bill.charge is append-only; post a reversal line instead.', 1;
END;
GO
