-- HCC migration 4991 · leftovers2 (fix7 recheck R7-5): bill.charge_round_off = the mark of the paper bill's round-off line (DEC-332), so that no reader has to find it by its words. A reversal is a round-off
-- line when the line it reverses is marked (read at query time), so only the original is marked. A side table, not a column of bill.charge (append-only; a new column means rebuilding its trigger).
-- Rows that already exist are marked from what only the paper entry writes: a correction line with no GST, at most Rs 0.50 either way, whose words START with "Round-off · paper invoice " (a charge typed
-- by a person is never of kind correction). Append-only. Idempotent (SF3-CONTRACT rule 4).
IF OBJECT_ID(N'bill.charge_round_off', N'U') IS NULL
CREATE TABLE bill.charge_round_off(
  charge_id BIGINT NOT NULL CONSTRAINT PK_charge_round_off PRIMARY KEY CONSTRAINT FK_charge_round_off_charge REFERENCES bill.charge);
GO
INSERT bill.charge_round_off(charge_id)
SELECT c.charge_id FROM bill.charge c
 WHERE c.kind = 'correction' AND c.reverses_charge_id IS NULL AND c.tax_bps = 0 AND c.tax_paise = 0 AND c.amount_paise BETWEEN -50 AND 50
   AND c.label LIKE N'Round-off ' + NCHAR(183) + N' paper invoice %'
   AND NOT EXISTS (SELECT 1 FROM bill.charge_round_off r WHERE r.charge_id = c.charge_id);
GO
CREATE OR ALTER TRIGGER bill.TR_charge_round_off_append_only ON bill.charge_round_off AFTER UPDATE, DELETE
AS
BEGIN
  SET NOCOUNT ON;
  IF EXISTS (SELECT 1 FROM deleted) THROW 52363, 'bill.charge_round_off is append-only: the mark of a round-off line stays with its line.', 1;
END;
GO
