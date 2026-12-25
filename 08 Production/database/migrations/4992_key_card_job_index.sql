-- HCC migration 4992 · room keys: every job read looks up its cards by job_id.
CREATE INDEX IX_key_card_job ON ops.key_card(job_id) INCLUDE (status, card_no);
