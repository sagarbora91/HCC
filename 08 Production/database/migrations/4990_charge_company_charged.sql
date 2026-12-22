-- HCC migration 4990 · fix round 8 (DEC-331): bill.charge_company_charged = the mark of a night that a free night became when it was charged to the company (DEC-328 "Charge the company"), and of the guest's rest
-- line of a capped pair (DEC-333). A rate change never re-prices a marked night, whatever happens to the complimentary record afterwards (a revoke does not change what the line is). A later move of the line to
-- another folio copies the mark to the new line (like bill.charge_memo). A side table, not a column of bill.charge (that table is append-only and a new column means rebuilding its trigger).
-- Append-only. Idempotent (SF3-CONTRACT rule 4).
IF OBJECT_ID(N'bill.charge_company_charged', N'U') IS NULL
CREATE TABLE bill.charge_company_charged(
  charge_id BIGINT NOT NULL CONSTRAINT PK_charge_company_charged PRIMARY KEY CONSTRAINT FK_charge_company_charged_charge REFERENCES bill.charge);
GO
CREATE OR ALTER TRIGGER bill.TR_charge_company_charged_append_only ON bill.charge_company_charged AFTER UPDATE, DELETE
AS
BEGIN
  SET NOCOUNT ON;
  IF EXISTS (SELECT 1 FROM deleted) THROW 52362, 'bill.charge_company_charged is append-only: the mark of a night charged to the company stays with its line.', 1;
END;
GO
