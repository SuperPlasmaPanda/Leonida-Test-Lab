-- 3.0: Linux Labs. Every result and stats event says the system it ran on; Linux and Windows results are never on one
-- board. Rows from before are Windows ones. Run once on the live database (Max's step; nothing here deploys it):
--   npx wrangler d1 execute ltl-results --remote --file=migrate-3.0-system.sql
ALTER TABLE results ADD COLUMN system TEXT NOT NULL DEFAULT 'windows';
ALTER TABLE stats ADD COLUMN system TEXT NOT NULL DEFAULT 'windows';
