-- 3.2: the benchmark (the camera flight and the deck spin in one run) has its parts' own numbers with it. Run once on the live
-- database, before the relay goes live (put-online.sh does both; Max's step, nothing here deploys it):
--   npx wrangler d1 execute ltl-results --remote --file=migrate-3.2-parts.sql
ALTER TABLE results ADD COLUMN parts TEXT;
