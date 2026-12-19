-- HCC migration 4973 · SF3 paycorrect: pay.receipt_books = every receipt as the BOOKS read it (owner 2 Dec 2026, RPQ-3).
-- A receipt is read at its ORIGINAL method on its own business day (the closed day is never edited) plus, for each correction (bill.receipt_method_change), a pair of
-- signed rows dated the business date of the approval: minus the amount on the old method, plus it on the new one. The pair sums to zero, so receipt totals, stay balances and the
-- guest ledger do not move; reports that group receipts by method and date (closing summary, collection detail, receipts and deposits, revenue by tender, the cash-limit guard) read this
-- view instead of pay.receipt. The pair carries the till / shift of the drawer leg (shift_id is NOT NULL exactly for cash legs, as on pay.receipt). method_change_id is NULL on a real receipt.
CREATE OR ALTER VIEW pay.receipt_books
AS
SELECT r.receipt_id, r.folio_id, r.kind, r.method, r.amount_paise, r.refund_of, r.business_date, r.till_id, r.shift_id, r.reference, r.principal_id, r.recorded_utc,
       r.approval_id, r.company_id, CAST(NULL AS BIGINT) AS method_change_id
  FROM pay.receipt r
UNION ALL
SELECT c.receipt_id, c.folio_id, c.kind, c.from_method, -c.amount_paise, CAST(NULL AS BIGINT), c.business_date,
       CASE WHEN c.from_cash = 1 THEN c.cash_till_id END, CASE WHEN c.from_cash = 1 THEN c.cash_shift_id END,
       CAST(LEFT(N'Payment type corrected: ' + c.from_method + N' to ' + c.to_method, 120) AS NVARCHAR(120)), c.approved_by, c.approved_utc,
       c.approval_id, CAST(NULL AS BIGINT), c.change_id
  FROM bill.receipt_method_change c
UNION ALL
SELECT c.receipt_id, c.folio_id, c.kind, c.to_method, c.amount_paise, CAST(NULL AS BIGINT), c.business_date,
       CASE WHEN c.to_cash = 1 THEN c.cash_till_id END, CASE WHEN c.to_cash = 1 THEN c.cash_shift_id END,
       CAST(LEFT(N'Payment type corrected: ' + c.from_method + N' to ' + c.to_method, 120) AS NVARCHAR(120)), c.approved_by, c.approved_utc,
       c.approval_id, CAST(NULL AS BIGINT), c.change_id
  FROM bill.receipt_method_change c;
GO
