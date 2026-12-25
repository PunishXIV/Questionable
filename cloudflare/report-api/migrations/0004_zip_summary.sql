-- Fields from the zip's report.json, so zips can be grouped by error. Older clients send none; their rows stay null.
ALTER TABLE zips ADD COLUMN sequence INTEGER;
ALTER TABLE zips ADD COLUMN step INTEGER;
ALTER TABLE zips ADD COLUMN path TEXT;
ALTER TABLE zips ADD COLUMN interaction TEXT;
ALTER TABLE zips ADD COLUMN territory INTEGER;
ALTER TABLE zips ADD COLUMN task TEXT;
ALTER TABLE zips ADD COLUMN error TEXT;
-- The error with numbers and positions taken out; zips with the same one failed the same way.
ALTER TABLE zips ADD COLUMN error_group TEXT;

CREATE INDEX zips_by_error ON zips (error_group, created_at);
