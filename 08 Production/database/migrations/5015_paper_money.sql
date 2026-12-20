-- HCC migration 5015 · PAP lane 3: money taken on paper (design note section 2.7).
-- ivc.paper_receipt: an FO-09 receipt (R-0021) typed in, one row per pay.receipt it created; the number is unique per property. The receipt itself is an ordinary pay.receipt dated the paper date with NO till and NO shift
-- (so the live drawer never sees paper cash). ivc.paper_shift: an FO-10 sheet entered as a closed shift of its own (opening, handover, counted, expected, difference); ivc.paper_shift_receipt lists the cash receipts it holds
-- (each paper receipt on at most one shift). Idempotent (SF3-CONTRACT rule 4).
IF OBJECT_ID(N'ivc.paper_receipt', N'U') IS NULL
BEGIN
  CREATE TABLE ivc.paper_receipt(
    receipt_id BIGINT NOT NULL CONSTRAINT PK_ivc_paper_receipt PRIMARY KEY,
    property_id INT NOT NULL CONSTRAINT FK_ivc_paper_receipt_property REFERENCES inv.property,
    paper_no VARCHAR(10) NOT NULL,
    paper_date DATE NOT NULL,
    entered_by INT NOT NULL,
    entered_utc DATETIME2(3) NOT NULL,
    CONSTRAINT UQ_ivc_paper_receipt_no UNIQUE (property_id, paper_no),
    CONSTRAINT CK_ivc_paper_receipt_no CHECK (paper_no LIKE 'R-[0-9][0-9][0-9][0-9]%' AND paper_no NOT LIKE 'R-%[^0-9]%'));
  CREATE INDEX IX_ivc_paper_receipt_date ON ivc.paper_receipt(property_id, paper_date);
END;
GO
IF OBJECT_ID(N'ivc.paper_shift', N'U') IS NULL
BEGIN
  CREATE TABLE ivc.paper_shift(
    paper_shift_id BIGINT IDENTITY CONSTRAINT PK_ivc_paper_shift PRIMARY KEY,
    property_id INT NOT NULL CONSTRAINT FK_ivc_paper_shift_property REFERENCES inv.property,
    shift_date DATE NOT NULL,
    shift_name VARCHAR(7) NOT NULL CONSTRAINT CK_ivc_paper_shift_name CHECK (shift_name IN ('Morning','Evening','Night')),
    from_time CHAR(5) NULL,
    to_time CHAR(5) NULL,
    cashier NVARCHAR(60) NULL,
    opening_paise BIGINT NOT NULL,
    handover_paise BIGINT NOT NULL,
    counted_paise BIGINT NOT NULL,
    expected_paise BIGINT NOT NULL,
    difference_paise BIGINT NOT NULL,
    difference_reason NVARCHAR(200) NULL,
    paid_outs_json NVARCHAR(MAX) NULL CONSTRAINT CK_ivc_paper_shift_outs CHECK (paid_outs_json IS NULL OR ISJSON(paid_outs_json) = 1),
    entered_by INT NOT NULL,
    entered_utc DATETIME2(3) NOT NULL,
    CONSTRAINT UQ_ivc_paper_shift UNIQUE (property_id, shift_date, shift_name),
    CONSTRAINT CK_ivc_paper_shift_diff CHECK (difference_paise = counted_paise - expected_paise));
END;
GO
IF OBJECT_ID(N'ivc.paper_shift_receipt', N'U') IS NULL
BEGIN
  CREATE TABLE ivc.paper_shift_receipt(
    property_id INT NOT NULL,
    paper_no VARCHAR(10) NOT NULL,
    paper_shift_id BIGINT NOT NULL CONSTRAINT FK_ivc_paper_shift_receipt_shift REFERENCES ivc.paper_shift,
    CONSTRAINT PK_ivc_paper_shift_receipt PRIMARY KEY (property_id, paper_no),
    CONSTRAINT FK_ivc_paper_shift_receipt_receipt FOREIGN KEY (property_id, paper_no) REFERENCES ivc.paper_receipt(property_id, paper_no));
END;
GO
