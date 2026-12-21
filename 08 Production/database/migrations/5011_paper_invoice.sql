-- HCC migration 5011 · PAP lanes 1-2: the paper invoice of a stay's folio while it is typed in and until a Manager or the Owner confirms it.
-- One row per folio. status: Needed = the stay checked out on paper and its paper invoice number is not typed yet (or an entry was rejected: the number is free again);
-- Pending = typed, waiting for confirmation; Confirmed = the invoice exists (ivc.invoice, doc_type MAN, figures as issued on paper). The paper lines, HCC's own figures and the
-- per-slab variance are kept as JSON next to the typed totals. While Needed or Pending (with a paper date on or before the business date) the day close is refused.
-- Idempotent (SF3-CONTRACT rule 4).
IF OBJECT_ID(N'ivc.paper_invoice', N'U') IS NULL
BEGIN
  CREATE TABLE ivc.paper_invoice(
    paper_id BIGINT IDENTITY CONSTRAINT PK_ivc_paper_invoice PRIMARY KEY,
    property_id INT NOT NULL CONSTRAINT FK_ivc_paper_invoice_property REFERENCES inv.property,
    folio_id BIGINT NOT NULL,
    status VARCHAR(9) NOT NULL CONSTRAINT CK_ivc_paper_invoice_status CHECK (status IN ('Needed','Pending','Confirmed')),
    needed_date DATE NULL,
    invoice_no VARCHAR(16) NULL,
    fy_code CHAR(4) NULL,
    seq INT NULL,
    paper_date DATE NULL,
    paper_time CHAR(5) NULL,
    copy_tick VARCHAR(20) NULL,
    supply_type VARCHAR(3) NULL,
    buyer_name NVARCHAR(120) NULL,
    buyer_gstin CHAR(15) NULL,
    buyer_address NVARCHAR(200) NULL,
    lines_json NVARCHAR(MAX) NULL CONSTRAINT CK_ivc_paper_invoice_lines CHECK (lines_json IS NULL OR ISJSON(lines_json) = 1),
    hcc_json NVARCHAR(MAX) NULL CONSTRAINT CK_ivc_paper_invoice_hcc CHECK (hcc_json IS NULL OR ISJSON(hcc_json) = 1),
    variance_json NVARCHAR(MAX) NULL CONSTRAINT CK_ivc_paper_invoice_variance CHECK (variance_json IS NULL OR ISJSON(variance_json) = 1),
    over_band BIT NOT NULL CONSTRAINT DF_ivc_paper_invoice_over DEFAULT 0,
    variance_reason NVARCHAR(200) NULL,
    round_off_paise BIGINT NULL,
    total_paise BIGINT NULL,
    entered_by INT NULL,
    entered_utc DATETIME2(3) NULL,
    confirmed_by INT NULL,
    confirmed_utc DATETIME2(3) NULL,
    invoice_id BIGINT NULL CONSTRAINT FK_ivc_paper_invoice_invoice REFERENCES ivc.invoice,
    row_ver ROWVERSION,
    CONSTRAINT UQ_ivc_paper_invoice_folio UNIQUE (property_id, folio_id),
    CONSTRAINT CK_ivc_paper_invoice_shape CHECK (
      (status = 'Needed' AND invoice_no IS NULL AND invoice_id IS NULL)
      OR (status = 'Pending' AND invoice_no IS NOT NULL AND paper_date IS NOT NULL AND total_paise IS NOT NULL AND entered_by IS NOT NULL AND invoice_id IS NULL)
      OR (status = 'Confirmed' AND invoice_no IS NOT NULL AND paper_date IS NOT NULL AND total_paise IS NOT NULL AND confirmed_by IS NOT NULL AND invoice_id IS NOT NULL)));
  -- a typed paper number is held by one row at a time (a rejected entry returns to Needed with the number cleared, so it is free again)
  CREATE UNIQUE INDEX UX_ivc_paper_invoice_no ON ivc.paper_invoice(property_id, invoice_no) WHERE invoice_no IS NOT NULL;
  CREATE INDEX IX_ivc_paper_invoice_status ON ivc.paper_invoice(property_id, status, paper_date);
END;
GO
