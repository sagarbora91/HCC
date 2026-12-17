-- HCC migration 4972 · SF3 paycorrect (owner 2 Dec 2026, F8 answer RPQ-3; DEC-312..314 proposed): "Correct payment type".
-- A receipt entered under the wrong payment method (Cash instead of UPI) is corrected by a request that a Manager or the Owner approves, with a written reason.
-- pay.receipt is NEVER edited (append-only): each correction is one row of bill.receipt_method_change (old method, new method, reason, who asked, who approved, both
-- times, the business date of the approval = the books date, and the till / shift / cash movement when a leg is drawer cash). New approval action 'payment-type'
-- (folio-bound, target_kind 'receipt'; Manager or Owner decides). The request's new method and reference wait in bill.receipt_method_change_request until it is decided.
-- Append-only like the other bill tables. Idempotent (SF3-CONTRACT rule 4: safe to run twice). No new permission: PERM-PAY-001 asks, PERM-APR-001 decides, PERM-RPT-002 reads.
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_approval_action' AND parent_object_id = OBJECT_ID(N'bill.approval') AND definition NOT LIKE N'%payment-type%')
BEGIN
  ALTER TABLE bill.approval DROP CONSTRAINT CK_approval_action;
  ALTER TABLE bill.approval ADD CONSTRAINT CK_approval_action
    CHECK (action IN ('discount','refund','credit','correction','cash-difference','cash-banking','till-transfer','rate-change','bill-correction','guest-credit','counter-credit','line-move','payment-type'));
END;
GO
IF OBJECT_ID(N'bill.receipt_method_change', N'U') IS NULL
CREATE TABLE bill.receipt_method_change(
  change_id BIGINT IDENTITY CONSTRAINT PK_receipt_method_change PRIMARY KEY,
  property_id INT NOT NULL CONSTRAINT FK_receipt_method_change_property REFERENCES inv.property,
  receipt_id BIGINT NOT NULL CONSTRAINT FK_receipt_method_change_receipt REFERENCES pay.receipt,
  folio_id BIGINT NOT NULL CONSTRAINT FK_receipt_method_change_folio REFERENCES bill.folio,
  kind VARCHAR(16) NOT NULL CONSTRAINT CK_receipt_method_change_kind CHECK (kind IN ('payment','deposit')),
  from_method NVARCHAR(60) NOT NULL,
  to_method NVARCHAR(60) NOT NULL,
  amount_paise BIGINT NOT NULL CONSTRAINT CK_receipt_method_change_amount CHECK (amount_paise > 0 AND amount_paise <= 10000000000),
  receipt_date DATE NOT NULL,
  business_date DATE NOT NULL,                       -- the business date of the APPROVAL: the books date of the correction
  reason NVARCHAR(200) NOT NULL CONSTRAINT CK_receipt_method_change_reason CHECK (LEN(LTRIM(RTRIM(reason))) >= 10),
  reference NVARCHAR(120) NULL,                      -- the transaction reference of the new method, when it needs one
  approval_id BIGINT NOT NULL CONSTRAINT FK_receipt_method_change_approval REFERENCES bill.approval,
  requested_by INT NOT NULL,
  approved_by INT NOT NULL,
  requested_utc DATETIME2(3) NOT NULL,
  approved_utc DATETIME2(3) NOT NULL,
  from_cash BIT NOT NULL CONSTRAINT DF_receipt_method_change_from_cash DEFAULT 0,   -- the old method settled to a till (drawer cash)
  to_cash BIT NOT NULL CONSTRAINT DF_receipt_method_change_to_cash DEFAULT 0,       -- the new method settles to a till
  cash_till_id INT NULL CONSTRAINT FK_receipt_method_change_till REFERENCES pay.till,
  cash_shift_id BIGINT NULL CONSTRAINT FK_receipt_method_change_shift REFERENCES pay.shift,
  cash_movement_id BIGINT NULL CONSTRAINT FK_receipt_method_change_movement REFERENCES pay.cash_movement,
  CONSTRAINT UQ_receipt_method_change_approval UNIQUE (approval_id),
  CONSTRAINT CK_receipt_method_change_methods CHECK (from_method <> to_method));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_receipt_method_change_receipt' AND object_id = OBJECT_ID(N'bill.receipt_method_change'))
CREATE INDEX IX_receipt_method_change_receipt ON bill.receipt_method_change(receipt_id, change_id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_receipt_method_change_date' AND object_id = OBJECT_ID(N'bill.receipt_method_change'))
CREATE INDEX IX_receipt_method_change_date ON bill.receipt_method_change(property_id, business_date);
GO
-- What a PENDING 'payment-type' approval will do once a Manager or the Owner decides it (the approval itself names the receipt: target_kind 'receipt').
IF OBJECT_ID(N'bill.receipt_method_change_request', N'U') IS NULL
CREATE TABLE bill.receipt_method_change_request(
  approval_id BIGINT NOT NULL CONSTRAINT PK_receipt_method_change_request PRIMARY KEY CONSTRAINT FK_receipt_method_change_request_approval REFERENCES bill.approval,
  to_method NVARCHAR(60) NOT NULL,
  reference NVARCHAR(120) NULL,
  till_id INT NULL CONSTRAINT FK_receipt_method_change_request_till REFERENCES pay.till);   -- the till that takes the cash, when the new method is drawer cash
GO
CREATE OR ALTER TRIGGER bill.TR_receipt_method_change_append_only ON bill.receipt_method_change AFTER UPDATE, DELETE
AS
BEGIN
  SET NOCOUNT ON;
  IF EXISTS (SELECT 1 FROM deleted) THROW 52355, 'bill.receipt_method_change is append-only: the record of a correction stays; correct the payment type again to change it.', 1;
END;
GO
CREATE OR ALTER TRIGGER bill.TR_receipt_method_change_request_append_only ON bill.receipt_method_change_request AFTER UPDATE, DELETE
AS
BEGIN
  SET NOCOUNT ON;
  IF EXISTS (SELECT 1 FROM deleted) THROW 52356, 'bill.receipt_method_change_request is append-only.', 1;
END;
GO
