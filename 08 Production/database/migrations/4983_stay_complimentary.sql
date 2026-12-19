-- HCC migration 4983 · SF3 compstay (DEC-266): gst.stay_complimentary = the append-only record of a complimentary stay. Every approved MARK (kind 'set') and every approved STOP (kind 'revoke')
-- is one row: the stay, the first night it applies to, the reason (10 to 200 characters), who asked, who approved, both times and the approval. The stay's state for a night = the LAST row whose
-- from_date is on or before that night (a 'set' means free). The agreed rate is never touched; the memo value (the rate x the nights covered at the time) is kept for the report only.
-- Append-only like the other gst / bill record tables. Idempotent (SF3-CONTRACT rule 4).
IF OBJECT_ID(N'gst.stay_complimentary', N'U') IS NULL
CREATE TABLE gst.stay_complimentary(
  record_id BIGINT IDENTITY CONSTRAINT PK_stay_complimentary PRIMARY KEY,
  property_id INT NOT NULL CONSTRAINT FK_stay_complimentary_property REFERENCES inv.property,
  stay_id BIGINT NULL CONSTRAINT FK_stay_complimentary_stay REFERENCES gst.stay,        -- NULL while the booking has not checked in (a Confirmed stay can be marked: the record is keyed by the reservation)
  reservation_id BIGINT NOT NULL CONSTRAINT FK_stay_complimentary_reservation REFERENCES inv.reservation,
  kind VARCHAR(8) NOT NULL CONSTRAINT CK_stay_complimentary_kind CHECK (kind IN ('set','revoke')),
  from_date DATE NOT NULL,
  reason NVARCHAR(200) NOT NULL CONSTRAINT CK_stay_complimentary_reason CHECK (LEN(LTRIM(RTRIM(reason))) >= 10),
  requested_by INT NOT NULL,
  approved_by INT NOT NULL,
  requested_utc DATETIME2(3) NOT NULL,
  approved_utc DATETIME2(3) NOT NULL,
  approval_id BIGINT NOT NULL CONSTRAINT FK_stay_complimentary_approval REFERENCES bill.approval,
  memo_paise BIGINT NULL CONSTRAINT CK_stay_complimentary_memo CHECK (memo_paise IS NULL OR memo_paise >= 0),
  CONSTRAINT UQ_stay_complimentary_approval UNIQUE (approval_id));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_stay_complimentary_stay' AND object_id = OBJECT_ID(N'gst.stay_complimentary'))
CREATE INDEX IX_stay_complimentary_stay ON gst.stay_complimentary(reservation_id, from_date, record_id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_stay_complimentary_property' AND object_id = OBJECT_ID(N'gst.stay_complimentary'))
CREATE INDEX IX_stay_complimentary_property ON gst.stay_complimentary(property_id, from_date);
GO
CREATE OR ALTER TRIGGER gst.TR_stay_complimentary_append_only ON gst.stay_complimentary AFTER UPDATE, DELETE
AS
BEGIN
  SET NOCOUNT ON;
  IF EXISTS (SELECT 1 FROM deleted) THROW 52360, 'gst.stay_complimentary is append-only: the record of an approval stays; request the change again to undo it.', 1;
END;
GO
