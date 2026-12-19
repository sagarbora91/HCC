-- HCC migration 4976 · SF3 B2 lcoupg: a PAID upgrade / late check-out now posts a real folio line (MEAS_CHARGE_NOT_WIRED is gone). The append-only extras log keeps the link:
-- the folio charge it posted and the net amount typed (paise, before GST). NULL for a waiver and for a booked-type-only note. No data is changed. Idempotent (a second run changes nothing).
IF COL_LENGTH('meas.booking_extra_log', 'charge_id') IS NULL
  ALTER TABLE meas.booking_extra_log ADD charge_id BIGINT NULL;
GO
IF COL_LENGTH('meas.booking_extra_log', 'amount_paise') IS NULL
  ALTER TABLE meas.booking_extra_log ADD amount_paise BIGINT NULL CONSTRAINT CK_meas_booking_extra_log_amount CHECK (amount_paise IS NULL OR amount_paise > 0);
GO
