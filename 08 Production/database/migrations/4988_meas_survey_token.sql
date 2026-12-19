-- HCC migration 4988 · SF3 lane C2 qrsurvey (owner decision D-4, 19 Dec 2026): one survey token per room, printed on the room's QR card.
-- The token identifies the ROOM only, never a guest or a stay: the public survey route maps it to the room's type and stores nothing else about it
-- (meas.survey still has no column for a room number, a name, a phone, an ID or a stay). A token is a 128-bit random value (22 characters, base64url),
-- created by the Owner / Manager command MeasSurveyCardsIssue; "rotate" replaces it (the old card stops working). No expiry: the card stays in the room.
-- Idempotent (SF3-CONTRACT rule 4).
IF OBJECT_ID(N'meas.survey_token', N'U') IS NULL
BEGIN
  CREATE TABLE meas.survey_token(
    property_id INT NOT NULL CONSTRAINT FK_meas_survey_token_property REFERENCES inv.property,
    room_id INT NOT NULL CONSTRAINT FK_meas_survey_token_room REFERENCES inv.room,
    token VARCHAR(32) NOT NULL,
    issued_utc DATETIME2(3) NOT NULL CONSTRAINT DF_meas_survey_token_issued DEFAULT SYSUTCDATETIME(),
    issued_by INT NULL,
    CONSTRAINT PK_meas_survey_token PRIMARY KEY (property_id, room_id),
    CONSTRAINT UQ_meas_survey_token UNIQUE (token),
    CONSTRAINT CK_meas_survey_token_shape CHECK (LEN(token) BETWEEN 16 AND 32 AND token NOT LIKE '%[^A-Za-z0-9_-]%'));
END;
GO
