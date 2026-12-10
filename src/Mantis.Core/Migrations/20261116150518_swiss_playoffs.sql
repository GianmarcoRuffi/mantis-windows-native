-- CreateTable
CREATE TABLE "PlayoffSeed" (
    "id" TEXT NOT NULL PRIMARY KEY,
    "tournamentId" TEXT NOT NULL,
    "playerId" TEXT NOT NULL,
    "seed" INTEGER NOT NULL,
    CONSTRAINT "PlayoffSeed_tournamentId_fkey" FOREIGN KEY ("tournamentId") REFERENCES "Tournament" ("id") ON DELETE CASCADE ON UPDATE CASCADE
);

-- CreateTable
CREATE TABLE "PlayoffMatch" (
    "id" TEXT NOT NULL PRIMARY KEY,
    "tournamentId" TEXT NOT NULL,
    "stage" INTEGER NOT NULL,
    "tableNumber" INTEGER NOT NULL,
    "player1Id" TEXT NOT NULL,
    "player2Id" TEXT NOT NULL,
    "winnerId" TEXT,
    CONSTRAINT "PlayoffMatch_tournamentId_fkey" FOREIGN KEY ("tournamentId") REFERENCES "Tournament" ("id") ON DELETE CASCADE ON UPDATE CASCADE
);

-- RedefineTables
PRAGMA defer_foreign_keys=ON;
PRAGMA foreign_keys=OFF;
CREATE TABLE "new_Tournament" (
    "id" TEXT NOT NULL PRIMARY KEY,
    "name" TEXT NOT NULL,
    "type" TEXT NOT NULL DEFAULT 'SWISS',
    "format" TEXT NOT NULL DEFAULT 'CONSTRUCTED',
    "gameId" INTEGER NOT NULL DEFAULT 1,
    "roundCount" INTEGER NOT NULL DEFAULT 4,
    "roundCountMode" TEXT NOT NULL DEFAULT 'MANUAL',
    "swissFinalized" BOOLEAN NOT NULL DEFAULT false,
    "currentRound" INTEGER NOT NULL DEFAULT 0,
    "progress" TEXT NOT NULL DEFAULT 'ACTIVE',
    "date" DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    "createdAt" DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    "updatedAt" DATETIME NOT NULL
);
INSERT INTO "new_Tournament" ("createdAt", "currentRound", "date", "format", "gameId", "id", "name", "progress", "roundCount", "type", "updatedAt") SELECT "createdAt", "currentRound", "date", "format", "gameId", "id", "name", "progress", "roundCount", "type", "updatedAt" FROM "Tournament";
DROP TABLE "Tournament";
ALTER TABLE "new_Tournament" RENAME TO "Tournament";
PRAGMA foreign_keys=ON;
PRAGMA defer_foreign_keys=OFF;

-- CreateIndex
CREATE UNIQUE INDEX "PlayoffSeed_tournamentId_seed_key" ON "PlayoffSeed"("tournamentId", "seed");

-- CreateIndex
CREATE UNIQUE INDEX "PlayoffSeed_tournamentId_playerId_key" ON "PlayoffSeed"("tournamentId", "playerId");

-- CreateIndex
CREATE UNIQUE INDEX "PlayoffMatch_tournamentId_stage_tableNumber_key" ON "PlayoffMatch"("tournamentId", "stage", "tableNumber");
