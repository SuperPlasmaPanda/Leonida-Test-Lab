-- 3.0.1: camera flights from older Labs are put right when they arrive (flights.js). Run once on the live database, BEFORE the deploy:
--   npx wrangler d1 execute ltl-results --remote --file=migrate-3.0.1-flights.sql
-- (results stored before this are not touched: the Windows flights among them were put right from their recordings on 23 Dec 2026)
ALTER TABLE results ADD COLUMN timing TEXT;
ALTER TABLE results ADD COLUMN original TEXT;
