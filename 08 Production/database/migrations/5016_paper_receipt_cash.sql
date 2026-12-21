-- HCC migration 5016 · PAP lanes 3-4 fix round 1 (audit S4): a paper receipt records whether its tender settles to a till (cash), so the Rs 2,00,000 cash-per-day guard counts paper cash in both directions
-- (a paper cash receipt in the day total of a later live cash receipt, and the paper entry itself checked against it) without guessing from the tender's name. Existing rows are not cash (there are none in use).
-- Idempotent (SF3-CONTRACT rule 4).
IF COL_LENGTH('ivc.paper_receipt', 'is_cash') IS NULL
  ALTER TABLE ivc.paper_receipt ADD is_cash BIT NOT NULL CONSTRAINT DF_ivc_paper_receipt_cash DEFAULT 0;
GO
