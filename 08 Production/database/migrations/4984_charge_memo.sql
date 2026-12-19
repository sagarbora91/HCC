-- HCC migration 4984 · SF3 compstay (DEC-266): bill.charge_memo = the memo value of a complimentary night: the agreed rate that was NOT charged, on the Rs 0 room line.
-- A side table, not a column of bill.charge (that table is append-only and a new column means rebuilding its trigger): a Rs 0 night WITH a row here is a complimentary night; a Rs 0 night without one
-- (a legacy zero-rate edit) is not. The memo is never a ledger entry and never part of revenue. Append-only. Idempotent (SF3-CONTRACT rule 4).
IF OBJECT_ID(N'bill.charge_memo', N'U') IS NULL
CREATE TABLE bill.charge_memo(
  charge_id BIGINT NOT NULL CONSTRAINT PK_charge_memo PRIMARY KEY CONSTRAINT FK_charge_memo_charge REFERENCES bill.charge,
  memo_paise BIGINT NOT NULL CONSTRAINT CK_charge_memo_amount CHECK (memo_paise > 0 AND memo_paise <= 10000000000),
  record_id BIGINT NOT NULL CONSTRAINT FK_charge_memo_record REFERENCES gst.stay_complimentary);
GO
CREATE OR ALTER TRIGGER bill.TR_charge_memo_append_only ON bill.charge_memo AFTER UPDATE, DELETE
AS
BEGIN
  SET NOCOUNT ON;
  IF EXISTS (SELECT 1 FROM deleted) THROW 52361, 'bill.charge_memo is append-only: the memo value of a complimentary night stays with its line.', 1;
END;
GO
