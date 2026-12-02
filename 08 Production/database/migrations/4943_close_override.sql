-- HCC migration 4943 · SF2A closeblock (QWQ-1): the record of a day close that passed the overridable blockers.
-- One row per close run: who, when, which of the three were open (pos / keys / backup, with their items as text), and the written reason
-- (at least 10 characters). Append-only like the other cls tables (trigger below); the audit log carries the same fact (DAY_CLOSE_OVERRIDE) and
-- the owner digest of that date prints it. Idempotent (SF2A-CONTRACT rule 4).
IF OBJECT_ID(N'cls.close_override', N'U') IS NULL
CREATE TABLE cls.close_override(
  override_id BIGINT IDENTITY CONSTRAINT PK_close_override PRIMARY KEY,
  property_id INT NOT NULL,
  business_date DATE NOT NULL,
  run_id BIGINT NOT NULL CONSTRAINT FK_close_override_run REFERENCES cls.close_run(run_id),
  overridden_by INT NOT NULL,
  overridden_utc DATETIME2(3) NOT NULL,
  open_checks VARCHAR(40) NOT NULL,       -- comma list of the check ids that were open and passed: pos, keys, backup
  detail NVARCHAR(1000) NOT NULL,         -- plain text of what was open (rooms, checks, backup state)
  reason NVARCHAR(300) NOT NULL CONSTRAINT CK_close_override_reason CHECK (LEN(LTRIM(RTRIM(reason))) >= 10),
  CONSTRAINT FK_close_override_day FOREIGN KEY (property_id, business_date) REFERENCES cls.business_day(property_id, business_date),
  CONSTRAINT UQ_close_override_run UNIQUE (run_id));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_close_override_day' AND object_id = OBJECT_ID(N'cls.close_override'))
CREATE INDEX IX_close_override_day ON cls.close_override(property_id, business_date);
GO
CREATE OR ALTER TRIGGER cls.TR_close_override_append_only ON cls.close_override AFTER UPDATE, DELETE
AS
BEGIN
  SET NOCOUNT ON;
  IF EXISTS (SELECT 1 FROM deleted) THROW 51501, 'cls.close_override is append-only: the record of an override stays.', 1;
END;
GO
