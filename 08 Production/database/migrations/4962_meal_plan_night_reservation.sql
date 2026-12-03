-- HCC migration 4962 · SF2B meals20 fix round 1 (audit finding 4): bill.meal_plan_night was keyed by (folio, night), so a night moved to another folio (stage 1) could get a second
-- plan line when the plan nights ran again for that date. The idempotency test is now per reservation + night: the table carries the reservation (backfilled from the folio) and an
-- index for the lookup. The primary key (folio_id, service_date) stays as it was (no row is changed or removed). Idempotent (SF2B-CONTRACT rule 4).
IF COL_LENGTH('bill.meal_plan_night', 'reservation_id') IS NULL
  ALTER TABLE bill.meal_plan_night ADD reservation_id BIGINT NULL;
GO
UPDATE n SET n.reservation_id = f.reservation_id
  FROM bill.meal_plan_night n JOIN bill.folio f ON f.folio_id = n.folio_id
 WHERE n.reservation_id IS NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_meal_plan_night_reservation' AND object_id = OBJECT_ID(N'bill.meal_plan_night'))
  CREATE INDEX IX_meal_plan_night_reservation ON bill.meal_plan_night(reservation_id, service_date);
GO
