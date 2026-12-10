BEGIN;

DROP TRIGGER "Player_temporary_ude_id_insert";
DROP TRIGGER "Player_temporary_ude_id_update";

-- The prefix format has its own sequence. Reserve codes already in use.
DROP TABLE "TemporaryUdeSequence";
CREATE TABLE "TemporaryUdeSequence" (
    "id" INTEGER NOT NULL PRIMARY KEY,
    "nextNumber" BIGINT NOT NULL CHECK ("nextNumber" BETWEEN 0 AND 2600000000)
);

INSERT INTO "TemporaryUdeSequence" ("id", "nextNumber")
SELECT 1, COALESCE(MAX(
    CAST(substr("udeId", 2) AS INTEGER) * 26
    + instr('ABCDEFGHIJKLMNOPQRSTUVWXYZ', upper(substr("udeId", 1, 1)))
), 0)
FROM "Player"
WHERE upper("udeId") GLOB '[A-Z][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]';

-- Allocation and advancement are part of the same SQLite write.
CREATE TRIGGER "Player_temporary_ude_id_insert"
AFTER INSERT ON "Player"
WHEN NEW."udeId" IS NULL
BEGIN
    UPDATE "Player"
    SET "udeId" = (
        SELECT char(65 + "nextNumber" % 26) || printf('%08d', "nextNumber" / 26)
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
        SELECT char(65 + "nextNumber" % 26) || printf('%08d', "nextNumber" / 26)
        FROM "TemporaryUdeSequence" WHERE "id" = 1
    )
    WHERE "id" = NEW."id";
    UPDATE "TemporaryUdeSequence" SET "nextNumber" = "nextNumber" + 1 WHERE "id" = 1;
END;

COMMIT;
