-- Once, before deploying the relay that groups by upscaler (Lab 2.0.13: XeSS and FSR runs kept apart from DLSS ones):
--   npx wrangler d1 execute ltl-results --remote --file=migrate-2.0.13-upscaler.sql
-- Every row stored before it came from a DLSS run.
ALTER TABLE results ADD COLUMN upscaler TEXT NOT NULL DEFAULT 'dlss';
