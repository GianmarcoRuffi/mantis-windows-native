BEGIN;
CREATE TABLE "TournamentRoundRecovery" (
 "id" TEXT NOT NULL PRIMARY KEY, "tournamentId" TEXT NOT NULL, "roundNumber" INTEGER NOT NULL,
 "data" TEXT NOT NULL, "baseline" TEXT NOT NULL,
 FOREIGN KEY ("tournamentId") REFERENCES "Tournament"("id") ON DELETE CASCADE ON UPDATE CASCADE
);
CREATE UNIQUE INDEX "TournamentRoundRecovery_tournamentId_key" ON "TournamentRoundRecovery"("tournamentId");
CREATE TABLE "new_TournamentSnapshot" (
 "sequence" INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, "id" TEXT NOT NULL,
 "tournamentId" TEXT NOT NULL, "reason" TEXT NOT NULL, "roundNumber" INTEGER,
 "data" TEXT NOT NULL, "createdAt" DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
 FOREIGN KEY ("tournamentId") REFERENCES "Tournament"("id") ON DELETE RESTRICT ON UPDATE CASCADE
);
INSERT INTO "new_TournamentSnapshot" ("id","tournamentId","reason","roundNumber","data","createdAt")
SELECT s."id",s."tournamentId",s."reason",s."roundNumber",s."data",s."createdAt"
FROM "TournamentSnapshot" s JOIN "Tournament" t ON t."id"=s."tournamentId"
WHERE coalesce(s."roundNumber",0)<=t."currentRound"
AND CASE WHEN json_valid(s."data") THEN json_extract(s."data",'$.tournament.currentRound')<=t."currentRound" ELSE 0 END
ORDER BY s."createdAt",s.rowid;
DROP TABLE "TournamentSnapshot";
ALTER TABLE "new_TournamentSnapshot" RENAME TO "TournamentSnapshot";
CREATE UNIQUE INDEX "TournamentSnapshot_id_key" ON "TournamentSnapshot"("id");
CREATE INDEX "TournamentSnapshot_tournamentId_sequence_idx" ON "TournamentSnapshot"("tournamentId","sequence");
COMMIT;
