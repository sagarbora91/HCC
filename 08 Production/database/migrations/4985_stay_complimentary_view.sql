-- HCC migration 4985 · SF3 compstay (DEC-266): gst.v_stay_complimentary_now = the LATEST record of each stay (kind 'set' = complimentary now, 'revoke' = stopped), with its approver and reason.
-- The readers (zero-rate study, inventory exceptions, flash, digest) join this view so none of them re-implements "latest row wins"; the NIGHTS and the memo value come from bill.charge_memo
-- (a live Rs 0 room line with a memo row), so a stay that was complimentary and then stopped still lists the nights that were free.
CREATE OR ALTER VIEW gst.v_stay_complimentary_now
AS
SELECT c.record_id, c.property_id, c.stay_id, c.reservation_id, c.kind, c.from_date, c.reason, c.requested_by, c.approved_by, c.requested_utc, c.approved_utc, c.approval_id, c.memo_paise
  FROM gst.stay_complimentary c
 WHERE c.record_id = (SELECT TOP (1) l.record_id FROM gst.stay_complimentary l WHERE l.stay_id = c.stay_id ORDER BY l.from_date DESC, l.record_id DESC);
GO
