-- 20 Dec 2026: the board's * (what a run changed from its build's defaults). Run once on the live database:
--   npx wrangler d1 execute ltl-results --remote --file=migrate-changes.sql
ALTER TABLE results ADD COLUMN changes TEXT;
