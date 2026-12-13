-- HCC migration 4964 · SF2B cap (SFQ-2, owner 2 Dec 2026): a company folio may pay up to a fixed amount per night (before GST, whole rupees); the rest of the night goes to folio A.
-- bill.folio.night_cap_paise = the cap (NULL = none). bill.charge.night_rest_of_charge_id = on the REST line (the guest's share) the id of the cap line (the company's share) of the same night.
-- A rest line adds money, not a night: night counters skip rows with this column set. bill.charge stays append-only: the column is set at INSERT and never changes (the trigger compares it).
-- Idempotent (SF2B-CONTRACT rule 4).
IF COL_LENGTH('bill.folio', 'night_cap_paise') IS NULL
  ALTER TABLE bill.folio ADD night_cap_paise BIGINT NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_folio_night_cap' AND parent_object_id = OBJECT_ID(N'bill.folio'))
  ALTER TABLE bill.folio ADD CONSTRAINT CK_folio_night_cap CHECK (night_cap_paise IS NULL OR (night_cap_paise >= 100 AND night_cap_paise % 100 = 0));
GO
IF COL_LENGTH('bill.charge', 'night_rest_of_charge_id') IS NULL
  ALTER TABLE bill.charge ADD night_rest_of_charge_id BIGINT NULL CONSTRAINT FK_charge_night_rest REFERENCES bill.charge;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_charge_night_rest' AND object_id = OBJECT_ID(N'bill.charge'))
  CREATE INDEX IX_charge_night_rest ON bill.charge(night_rest_of_charge_id) WHERE night_rest_of_charge_id IS NOT NULL;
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
         OR EXISTS (SELECT d.folio_id, d.kind, d.service_date, d.label, d.amount_paise, d.tax_bps, d.tax_paise, d.reverses_charge_id, d.posted_utc, d.principal_id, d.approval_id, d.adjusts_charge_id, d.night_rest_of_charge_id
                    EXCEPT SELECT i.folio_id, i.kind, i.service_date, i.label, i.amount_paise, i.tax_bps, i.tax_paise, i.reverses_charge_id, i.posted_utc, i.principal_id, i.approval_id, i.adjusts_charge_id, i.night_rest_of_charge_id))
    THROW 51001, 'bill.charge is append-only; post a reversal line instead.', 1;
END;
GO
