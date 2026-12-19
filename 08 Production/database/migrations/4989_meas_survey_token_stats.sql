-- HCC migration 4989 · SF3 lane C2 qrsurvey, fix round 1 (audit findings 2 and 4): what staff can see next to each room card, and a daily cap counted from stored data.
--  * meas.survey_token gains made_utc, renewed_utc, last_used_utc and retired_attempts (answers presented with a token that was renewed away, since the renewal).
--  * meas.survey_token_retired remembers the tokens a renewal replaced, so an attempt with an old printed card can be COUNTED (the guest still gets the normal thanks, nothing is stored).
--  * meas.survey_token_day counts, per room card and UTC day, the answers accepted and the answers dropped over the daily cap (setting meas.survey.qrDailyCap).
-- None of these tables is joined to meas.survey: an answer still carries no room, token or person. Idempotent (SF3-CONTRACT rule 4).
IF COL_LENGTH('meas.survey_token', 'made_utc') IS NULL ALTER TABLE meas.survey_token ADD made_utc DATETIME2(3) NULL;
IF COL_LENGTH('meas.survey_token', 'renewed_utc') IS NULL ALTER TABLE meas.survey_token ADD renewed_utc DATETIME2(3) NULL;
IF COL_LENGTH('meas.survey_token', 'last_used_utc') IS NULL ALTER TABLE meas.survey_token ADD last_used_utc DATETIME2(3) NULL;
IF COL_LENGTH('meas.survey_token', 'retired_attempts') IS NULL ALTER TABLE meas.survey_token ADD retired_attempts INT NOT NULL CONSTRAINT DF_meas_survey_token_retired DEFAULT 0;
GO
UPDATE meas.survey_token SET made_utc = issued_utc WHERE made_utc IS NULL;
GO
IF OBJECT_ID(N'meas.survey_token_retired', N'U') IS NULL
BEGIN
  CREATE TABLE meas.survey_token_retired(
    property_id INT NOT NULL,
    token VARCHAR(32) NOT NULL,
    room_id INT NOT NULL CONSTRAINT FK_meas_survey_token_retired_room REFERENCES inv.room,
    retired_utc DATETIME2(3) NOT NULL CONSTRAINT DF_meas_survey_token_retired_utc DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_meas_survey_token_retired PRIMARY KEY (property_id, token));
END;
GO
IF OBJECT_ID(N'meas.survey_token_day', N'U') IS NULL
BEGIN
  CREATE TABLE meas.survey_token_day(
    property_id INT NOT NULL,
    room_id INT NOT NULL CONSTRAINT FK_meas_survey_token_day_room REFERENCES inv.room,
    day DATE NOT NULL,
    accepted INT NOT NULL CONSTRAINT DF_meas_survey_token_day_acc DEFAULT 0,
    refused INT NOT NULL CONSTRAINT DF_meas_survey_token_day_ref DEFAULT 0,
    CONSTRAINT PK_meas_survey_token_day PRIMARY KEY (property_id, room_id, day));
END;
GO
