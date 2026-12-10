ALTER TABLE "Tournament" ADD COLUMN "ratingConflict" INTEGER;

-- Prisma writes Unix milliseconds. SQLite's CURRENT_TIMESTAMP default writes text.
UPDATE "Tournament" SET "date" = unixepoch(date("date" / 1000.0, 'unixepoch')) * 1000
WHERE typeof("date") IN ('integer','real');
UPDATE "Tournament" SET "date" = unixepoch(date("date")) * 1000
WHERE typeof("date") = 'text';
