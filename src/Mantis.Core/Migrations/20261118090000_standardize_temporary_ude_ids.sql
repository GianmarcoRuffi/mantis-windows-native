BEGIN;

ALTER TABLE "Player" ADD COLUMN "legacyUdeId" TEXT;

CREATE TABLE "TemporaryUdeSequence" (
    "id" INTEGER NOT NULL PRIMARY KEY,
    "nextNumber" INTEGER NOT NULL CHECK ("nextNumber" BETWEEN 0 AND 260000000)
);

-- Resume after any existing code that already uses the reserved format.
INSERT INTO "TemporaryUdeSequence" ("id", "nextNumber")
SELECT 1, COALESCE(MAX(
    CAST(substr("udeId", 1, 4) || substr("udeId", 6, 4) AS INTEGER) * 26
    + instr('ABCDEFGHIJKLMNOPQRSTUVWXYZ', upper(substr("udeId", 5, 1)))
), 0)
FROM "Player"
WHERE upper("udeId") GLOB '0[0-9][0-9][0-9][A-Z][0-9][0-9][0-9][0-9]';

WITH candidates AS MATERIALIZED (
    SELECT "Player"."id", "nextNumber" + ROW_NUMBER() OVER (ORDER BY "createdAt", "Player"."id") - 1 AS number
    FROM "Player" CROSS JOIN "TemporaryUdeSequence"
    WHERE "TemporaryUdeSequence"."id" = 1 AND (
        COALESCE(trim("udeId"), '') = '' OR lower(trim("udeId")) GLOB 'atmp*'
    )
)
UPDATE "Player"
SET "legacyUdeId" = NULLIF(trim("Player"."udeId"), ''),
    "udeId" = printf('%04d%s%04d', number / 260000, substr('ABCDEFGHIJKLMNOPQRSTUVWXYZ', number % 26 + 1, 1), (number / 26) % 10000)
FROM candidates
WHERE "Player"."id" = candidates."id";

UPDATE "TemporaryUdeSequence" SET "nextNumber" = "nextNumber" + changes() WHERE "id" = 1;

UPDATE "Player"
SET "firstName" = CASE WHEN lower(substr(rtrim("firstName"), -6)) = '(mock)'
        THEN rtrim(substr(rtrim("firstName"), 1, length(rtrim("firstName")) - 6)) ELSE "firstName" END,
    "lastName" = CASE WHEN lower(substr(rtrim("lastName"), -6)) = '(mock)'
        THEN rtrim(substr(rtrim("lastName"), 1, length(rtrim("lastName")) - 6)) ELSE "lastName" END
WHERE lower(substr(rtrim("firstName"), -6)) = '(mock)'
   OR lower(substr(rtrim("lastName"), -6)) = '(mock)';

-- Keep allocation inside the SQLite write, including writes from concurrent clients.
CREATE TRIGGER "Player_temporary_ude_id_insert"
AFTER INSERT ON "Player"
WHEN NEW."udeId" IS NULL
BEGIN
    UPDATE "Player"
    SET "udeId" = (
        SELECT printf('%04d%s%04d', "nextNumber" / 260000,
            substr('ABCDEFGHIJKLMNOPQRSTUVWXYZ', "nextNumber" % 26 + 1, 1), ("nextNumber" / 26) % 10000)
        FROM "TemporaryUdeSequence" WHERE "id" = 1
    )
    WHERE "id" = NEW."id";
    UPDATE "TemporaryUdeSequence" SET "nextNumber" = "nextNumber" + 1 WHERE "id" = 1;
END;

CREATE TRIGGER "Player_temporary_ude_id_update"
AFTER UPDATE OF "udeId" ON "Player"
WHEN NEW."udeId" IS NULL
BEGIN
    UPDATE "Player"
    SET "udeId" = (
        SELECT printf('%04d%s%04d', "nextNumber" / 260000,
            substr('ABCDEFGHIJKLMNOPQRSTUVWXYZ', "nextNumber" % 26 + 1, 1), ("nextNumber" / 26) % 10000)
        FROM "TemporaryUdeSequence" WHERE "id" = 1
    )
    WHERE "id" = NEW."id";
    UPDATE "TemporaryUdeSequence" SET "nextNumber" = "nextNumber" + 1 WHERE "id" = 1;
END;

COMMIT;
