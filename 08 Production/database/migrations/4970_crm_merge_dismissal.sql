-- HCC migration 4970 · SF3 smallfix (D-6): "Not the same person" on the server.
-- A pair of customer keys the Owner / Manager has marked as two different people is stored here and is never proposed as a duplicate again.
-- One row per decision; the Owner can reverse a dismissal (reversed_* columns), which makes the pair proposable again. Rows are never deleted.
-- The pair is stored ordered (key_a before key_b, ordinal; checked by the command, not by a CHECK that would depend on the collation) so the same two people are one pair whichever way they were picked. Idempotent (SF3-CONTRACT rule 4).
-- SF3-SMALLFIX
IF OBJECT_ID(N'crm.merge_dismissal', N'U') IS NULL
CREATE TABLE crm.merge_dismissal(
  dismissal_id BIGINT IDENTITY CONSTRAINT PK_crm_merge_dismissal PRIMARY KEY,
  property_id INT NOT NULL CONSTRAINT FK_crm_merge_dismissal_property REFERENCES inv.property,
  key_a NVARCHAR(80) NOT NULL,
  key_b NVARCHAR(80) NOT NULL,
  name_a NVARCHAR(200) NOT NULL,
  name_b NVARCHAR(200) NOT NULL,
  dismissed_by INT NOT NULL,
  dismissed_utc DATETIME2(3) NOT NULL,
  reversed_by INT NULL,
  reversed_utc DATETIME2(3) NULL,
  CONSTRAINT CK_crm_merge_dismissal_reversal CHECK ((reversed_by IS NULL AND reversed_utc IS NULL) OR (reversed_by IS NOT NULL AND reversed_utc IS NOT NULL)));
GO
-- one LIVE dismissal per pair (a reversed one stays as history and the pair can be dismissed again)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_crm_merge_dismissal_live' AND object_id = OBJECT_ID(N'crm.merge_dismissal'))
CREATE UNIQUE INDEX UX_crm_merge_dismissal_live ON crm.merge_dismissal(property_id, key_a, key_b) WHERE reversed_utc IS NULL;
GO
