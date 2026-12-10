BEGIN;

DROP TRIGGER "Player_temporary_ude_id_insert";
DROP TRIGGER "Player_temporary_ude_id_update";
DROP TABLE "TemporaryUdeSequence";

-- Draw another code if the first one is already in use. SQLite serializes
-- writes, so the availability check and assignment use the same write lock.
CREATE VIEW "AvailableTemporaryUdeCode" AS
WITH RECURSIVE candidates(code) AS (
    VALUES (NULL)
    UNION ALL
    SELECT printf('%04d%s%04d',
        (random() & 4294967295) % 10000,
        char(65 + (random() & 4294967295) % 26),
        (random() & 4294967295) % 10000)
    FROM candidates
    WHERE code IS NULL OR EXISTS (SELECT 1 FROM "Player" WHERE upper("udeId") = candidates.code)
)
SELECT code FROM candidates
WHERE code IS NOT NULL AND NOT EXISTS (SELECT 1 FROM "Player" WHERE upper("udeId") = candidates.code)
LIMIT 1;

CREATE TRIGGER "Player_temporary_ude_id_insert"
AFTER INSERT ON "Player"
WHEN NEW."udeId" IS NULL
BEGIN
    UPDATE "Player" SET "udeId" = (SELECT code FROM "AvailableTemporaryUdeCode")
    WHERE "id" = NEW."id";
END;

CREATE TRIGGER "Player_temporary_ude_id_update"
AFTER UPDATE OF "udeId" ON "Player"
WHEN NEW."udeId" IS NULL
BEGIN
    UPDATE "Player" SET "udeId" = (SELECT code FROM "AvailableTemporaryUdeCode")
    WHERE "id" = NEW."id";
END;

COMMIT;
