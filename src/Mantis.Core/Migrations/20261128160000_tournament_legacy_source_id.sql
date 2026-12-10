ALTER TABLE "Tournament" ADD COLUMN "legacySourceId" TEXT;
CREATE UNIQUE INDEX "Tournament_legacySourceId_key" ON "Tournament"("legacySourceId");
