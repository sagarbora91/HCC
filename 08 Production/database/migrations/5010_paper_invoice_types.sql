-- HCC migration 5010 · PAP lanes 1-2 paper bills re-entry (design note 02 Planning/HCC_Paper_Bills_Reentry_Design_v1.md; owner rulings DEC-326 / 327, 20 Dec 2026).
-- The manual bill-book series (HPE/2627/M0001 …) is a second invoice series 'MAN'. HCC never generates a number of it: the desk types it from the paper copy; ivc.series keeps only the
-- highest number typed (the series row the invoice table's foreign key needs). A paper invoice keeps the figures AS ISSUED ON PAPER, including the round-off line, so
-- total = taxable + CGST + SGST + IGST + round_off. Every existing invoice gets round_off 0, so the old rule (total = parts) holds for them unchanged.
-- Idempotent (SF3-CONTRACT rule 4).
IF COL_LENGTH('ivc.invoice', 'round_off_paise') IS NULL
  ALTER TABLE ivc.invoice ADD round_off_paise BIGINT NOT NULL CONSTRAINT DF_ivc_invoice_round_off DEFAULT 0;
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_ivc_series_type' AND parent_object_id = OBJECT_ID('ivc.series'))
  ALTER TABLE ivc.series DROP CONSTRAINT CK_ivc_series_type;
ALTER TABLE ivc.series ADD CONSTRAINT CK_ivc_series_type CHECK (doc_type IN ('INV','BOS','CRN','RST','MAN'));
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_ivc_invoice_type' AND parent_object_id = OBJECT_ID('ivc.invoice'))
  ALTER TABLE ivc.invoice DROP CONSTRAINT CK_ivc_invoice_type;
ALTER TABLE ivc.invoice ADD CONSTRAINT CK_ivc_invoice_type CHECK (doc_type IN ('INV','BOS','RST','MAN'));
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_ivc_invoice_total' AND parent_object_id = OBJECT_ID('ivc.invoice'))
  ALTER TABLE ivc.invoice DROP CONSTRAINT CK_ivc_invoice_total;
ALTER TABLE ivc.invoice ADD CONSTRAINT CK_ivc_invoice_total CHECK (total_paise = taxable_paise + cgst_paise + sgst_paise + igst_paise + round_off_paise);
GO
