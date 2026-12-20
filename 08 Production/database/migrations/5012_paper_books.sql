-- HCC migration 5012 · PAP lanes 1-2: the bill books of the manual series (paper form CC-02) and the cancelled / spoilt numbers (FO-23 "Cancelled Nos.").
-- A recorded book is a range of the 4-digit sequence for a financial year; once any book exists for a year a typed number must lie inside one. A cancelled number can carry no invoice
-- and shows as cancelled in GSTR-1 table 13. Idempotent (SF3-CONTRACT rule 4).
IF OBJECT_ID(N'ivc.paper_book', N'U') IS NULL
BEGIN
  CREATE TABLE ivc.paper_book(
    book_id BIGINT IDENTITY CONSTRAINT PK_ivc_paper_book PRIMARY KEY,
    property_id INT NOT NULL CONSTRAINT FK_ivc_paper_book_property REFERENCES inv.property,
    fy_code CHAR(4) NOT NULL CONSTRAINT CK_ivc_paper_book_fy CHECK (fy_code NOT LIKE '%[^0-9]%'),
    from_seq INT NOT NULL,
    to_seq INT NOT NULL,
    issued_to NVARCHAR(60) NULL,
    issued_on DATE NOT NULL,
    recorded_by INT NOT NULL,
    recorded_utc DATETIME2(3) NOT NULL,
    CONSTRAINT CK_ivc_paper_book_range CHECK (from_seq >= 1 AND to_seq <= 9999 AND from_seq <= to_seq));
  CREATE INDEX IX_ivc_paper_book_fy ON ivc.paper_book(property_id, fy_code);
END;
GO
IF OBJECT_ID(N'ivc.paper_cancelled', N'U') IS NULL
BEGIN
  CREATE TABLE ivc.paper_cancelled(
    property_id INT NOT NULL CONSTRAINT FK_ivc_paper_cancelled_property REFERENCES inv.property,
    invoice_no VARCHAR(16) NOT NULL,
    fy_code CHAR(4) NOT NULL,
    seq INT NOT NULL,
    reason NVARCHAR(200) NOT NULL,
    cancelled_by INT NOT NULL,
    cancelled_utc DATETIME2(3) NOT NULL,
    CONSTRAINT PK_ivc_paper_cancelled PRIMARY KEY (property_id, invoice_no));
END;
GO
