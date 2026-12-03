-- HCC migration 4957 · SF2B twoco (owner 2 Dec 2026, SFQ-14): two different companies may each pay a part of one stay.
-- Migration 4350 allowed one live company folio per reservation (UX_folio_one_company). It is replaced by one live folio PER COMPANY per
-- reservation: the same company cannot hold two live folios of one stay, two different companies can. At most four folios (A is always the guest)
-- stays enforced by the application and CK_folio_seq. Every existing stay has at most one live company folio, so the new index holds on existing data.
-- Idempotent (SF2B-CONTRACT rule 4: safe to run twice). Original HCC design.
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_folio_one_company' AND object_id = OBJECT_ID(N'bill.folio'))
  DROP INDEX UX_folio_one_company ON bill.folio;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_folio_one_per_company' AND object_id = OBJECT_ID(N'bill.folio'))
  CREATE UNIQUE INDEX UX_folio_one_per_company ON bill.folio(reservation_id, payer_company_id) WHERE payer_kind = 'company' AND removed_utc IS NULL;
GO
