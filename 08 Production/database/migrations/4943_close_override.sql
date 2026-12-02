-- HCC migration 4943 · SF2A closeblock (QWQ-1): the record of a day close that passed the three overridable blockers.
-- One row per business date and close run: who, when, which of the three were open (pos / keys / backup, with their items as text),
-- and the written reason (at least 10 characters). Append-only like the other cls tables; the audit log carries the same fact
-- (DAY_CLOSE_OVERRIDE) and the owner digest of that date prints it.
CREATE TABLE cls.close_override(
  override_id BIGINT IDENTITY CONSTRAINT PK_close_override PRIMARY KEY,
  property_id INT NOT NULL,
  business_date DATE NOT NULL,
  run_id BIGINT NOT NULL,
  overridden_by INT NOT NULL,
  overridden_utc DATETIME2(3) NOT NULL,
  open_checks VARCHAR(40) NOT NULL,       -- comma list of the check ids that were open and passed: pos, keys, backup
  detail NVARCHAR(1000) NOT NULL,         -- plain text of what was open (rooms, checks, backup state)
  reason NVARCHAR(300) NOT NULL CONSTRAINT CK_close_override_reason CHECK (LEN(LTRIM(RTRIM(reason))) >= 10),
  CONSTRAINT FK_close_override_day FOREIGN KEY (property_id, business_date) REFERENCES cls.business_day(property_id, business_date),
  CONSTRAINT UQ_close_override_run UNIQUE (run_id));
CREATE INDEX IX_close_override_day ON cls.close_override(property_id, business_date);
