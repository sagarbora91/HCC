-- HCC migration 5014 · PAP lane 4: the outage of the software (paper form CC-01) and the paper day summaries (FO-23) typed in for it (design note HCC_Paper_Bills_Reentry_Design_v1 section 2.9).
-- One outage that is not Closed at a time (filtered unique index). Status Open (manual mode declared) -> Restored (HCC is back, re-entry runs) -> Closed (Manager / Owner, every paper document entered or cancelled,
-- number gaps explained, day totals agree; the Owner countersigns). Idempotent (SF3-CONTRACT rule 4).
IF OBJECT_ID(N'ivc.paper_outage', N'U') IS NULL
BEGIN
  CREATE TABLE ivc.paper_outage(
    outage_id BIGINT IDENTITY CONSTRAINT PK_ivc_paper_outage PRIMARY KEY,
    property_id INT NOT NULL CONSTRAINT FK_ivc_paper_outage_property REFERENCES inv.property,
    serial INT NOT NULL,
    start_date DATE NOT NULL,
    start_time CHAR(5) NULL,
    cause NVARCHAR(200) NOT NULL,
    first_invoice_no VARCHAR(16) NULL,
    first_receipt_no VARCHAR(10) NULL,
    first_grc_no NVARCHAR(20) NULL,
    declared_by INT NOT NULL,
    declared_utc DATETIME2(3) NOT NULL,
    status VARCHAR(8) NOT NULL CONSTRAINT CK_ivc_paper_outage_status CHECK (status IN ('Open','Restored','Closed')),
    restored_date DATE NULL,
    restored_time CHAR(5) NULL,
    restore_note NVARCHAR(200) NULL,
    restored_by INT NULL,
    closed_by INT NULL,
    closed_utc DATETIME2(3) NULL,
    close_reason NVARCHAR(200) NULL,
    countersigned_by INT NULL,
    countersigned_utc DATETIME2(3) NULL,
    row_ver ROWVERSION,
    CONSTRAINT UQ_ivc_paper_outage_serial UNIQUE (property_id, serial),
    CONSTRAINT CK_ivc_paper_outage_state CHECK ((status = 'Open' AND restored_date IS NULL) OR (status <> 'Open' AND restored_date IS NOT NULL)),
    CONSTRAINT CK_ivc_paper_outage_closed CHECK ((status = 'Closed' AND closed_by IS NOT NULL) OR (status <> 'Closed' AND closed_by IS NULL)));
  CREATE UNIQUE INDEX UX_ivc_paper_outage_open ON ivc.paper_outage(property_id) WHERE status <> 'Closed';
END;
GO
IF OBJECT_ID(N'ivc.paper_outage_day', N'U') IS NULL
BEGIN
  CREATE TABLE ivc.paper_outage_day(
    outage_id BIGINT NOT NULL CONSTRAINT FK_ivc_paper_outage_day REFERENCES ivc.paper_outage,
    day_date DATE NOT NULL,
    invoice_count INT NOT NULL CONSTRAINT CK_ivc_paper_outage_day_cnt CHECK (invoice_count >= 0),
    invoice_total_paise BIGINT NOT NULL CONSTRAINT CK_ivc_paper_outage_day_tot CHECK (invoice_total_paise >= 0),
    collections_paise BIGINT NOT NULL CONSTRAINT CK_ivc_paper_outage_day_col CHECK (collections_paise >= 0),
    entered_by INT NOT NULL,
    entered_utc DATETIME2(3) NOT NULL,
    CONSTRAINT PK_ivc_paper_outage_day PRIMARY KEY (outage_id, day_date));
END;
GO
