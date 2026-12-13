import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { existsSync, statSync } from "node:fs";
import { createRequire } from "node:module";
import path from "node:path";

const [mode, cloneArg, databaseArg] = process.argv.slice(2);
if (!["create", "verify", "legacy-undo", "verify-recovery"].includes(mode) || !cloneArg || !databaseArg)
  throw new Error("Uso: node tools/reference-fixture.mjs create|verify|legacy-undo|verify-recovery MANTIS_CLONE ARCHIVIO.db");

const clone = path.resolve(cloneArg);
const database = path.resolve(databaseArg);
const revision = "fa06701f11cd316196543e00540b19acb72beaf4";
const git = (...args) => execFileSync("git", ["-C", clone, ...args], { encoding: "utf8" }).trim();
assert.equal(git("rev-parse", "HEAD"), revision, "Usa il checkout Mantis Clone v2.0.6");
assert.equal(git("status", "--porcelain", "--untracked-files=no", "--", "prisma", "src/lib"), "",
  "Per la verifica usa i sorgenti originali della 2.0.6");

if (mode === "create")
  assert(!existsSync(database), "Scegli un percorso SQLite nuovo.");
else
  assert(statSync(database).isFile(), "Il backup da verificare deve esistere.");

const require = createRequire(path.join(clone, "package.json"));
const url = "file:" + database.replaceAll("\\", "/");
process.env.DATABASE_URL = url;
process.env.CHECKPOINT_DISABLE = "1";
if (mode === "create") {
  execFileSync(process.execPath, [path.join(path.dirname(require.resolve("prisma/package.json")), "build/index.js"), "migrate", "deploy", "--schema",
    path.join(clone, "prisma/schema.prisma")], { cwd: clone, stdio: "inherit" });
}

const { PrismaClient } = require("@prisma/client");
const prisma = new PrismaClient({ datasourceUrl: url });
const { register } = require("tsx/cjs/api");
const unregister = register();
const { calculateStandings } = require(path.join(clone, "src/lib/standings.ts"));

try {
  const id = "event";
  const players = ["a", "b", "c", "d"];
  if (mode === "create") {
    await prisma.$transaction(async tx => {
      await tx.player.createMany({ data: players.map((player, index) => ({
        id: player, firstName: ["Alfa", "Beta", "Gamma", "Delta"][index],
        lastName: "Test", udeId: `A10000000${index + 1}`,
      })) });
      await tx.tournament.create({ data: { id, name: "Swiss sintetico", currentRound: 1 } });
      await tx.enrollment.createMany({ data: players.map(playerId => ({
        id: `e${playerId}`, playerId, tournamentId: id,
      })) });
      await tx.match.createMany({ data: [
        { id: "m1", tournamentId: id, roundNumber: 1, tableNumber: 1, player1Id: "a", player2Id: "b",
          result: "P1_WIN", gamesWon1: 1 },
        { id: "m2", tournamentId: id, roundNumber: 1, tableNumber: 2, player1Id: "c", player2Id: "d" },
      ] });
    });
    console.log("Fixture sintetica pronta. Al tavolo 2 registra la vittoria di Test Delta.");
  } else if (mode === "legacy-undo") {
    const { captureTournament, tournamentFingerprint } =
      require(path.join(clone, "src/lib/tournament-snapshots.ts"));
    await prisma.$transaction(async tx => {
      const before = await captureTournament(id, tx);
      assert.equal(before?.tournament.currentRound, 1);
      const start = await tx.tournamentSnapshot.findFirst({ where: { tournamentId: id } });
      assert(start === null, "Usa una copia nuova della fixture");
      await tx.match.deleteMany({ where: { tournamentId: id, roundNumber: { gte: 1 } } });
      await tx.standing.deleteMany({ where: { tournamentId: id, roundNumber: { gte: 1 } } });
      await tx.tournament.update({ where: { id }, data: { currentRound: 0, progress: "ACTIVE", swissFinalized: false } });
      const baseline = tournamentFingerprint(await captureTournament(id, tx));
      await tx.tournamentRoundRecovery.create({
        data: { tournamentId: id, roundNumber: 1, data: JSON.stringify(before), baseline },
      });
    });
    console.log("Recupero da 2.0.6 pronto per la nativa.");
  } else if (mode === "verify-recovery") {
    const { captureTournament, tournamentFingerprint, applyTournamentSnapshot } =
      require(path.join(clone, "src/lib/tournament-snapshots.ts"));
    const recoveries = await prisma.tournamentRoundRecovery.findMany();
    assert.equal(recoveries.length, 1);
    const recovery = recoveries[0];
    try {
      await prisma.$transaction(async tx => {
        assert.equal(recovery.baseline, tournamentFingerprint(await captureTournament(recovery.tournamentId, tx)));
        await applyTournamentSnapshot(recovery.tournamentId, recovery.data, tx);
        assert.equal(JSON.stringify(await captureTournament(recovery.tournamentId, tx)), recovery.data);
        throw new Error("ROLLBACK_FIXTURE_VERIFICATION");
      });
    } catch (error) {
      if (error.message !== "ROLLBACK_FIXTURE_VERIFICATION") throw error;
    }
    console.log("Il recupero nativo è leggibile e ripristinabile dalla 2.0.6.");
  } else {
    const matches = await prisma.match.findMany({
      where: { tournamentId: id }, orderBy: [{ roundNumber: "asc" }, { tableNumber: "asc" }],
    });
    const result = matches.find(match => match.id === "m2");
    assert.equal(result?.result, "P2_WIN");
    assert.equal(result?.gamesWon2, 1);
    const expected = calculateStandings(players, matches).map(({ history, ...standing }, index) => ({
      ...standing, rank: index + 1,
    }));
    const stored = await prisma.standing.findMany({
      where: { tournamentId: id, roundNumber: 1 }, orderBy: { rank: "asc" },
      omit: { id: true, tournamentId: true, roundNumber: true },
    });
    assert.deepEqual(stored, expected);
    const checkpoint = await prisma.tournamentSnapshot.findFirstOrThrow({
      where: { tournamentId: id }, orderBy: { sequence: "desc" },
    });
    assert.equal(checkpoint.reason, "BEFORE_UPDATE_MATCH_RESULT");
    assert(checkpoint.createdAt instanceof Date);
    const tournament = await prisma.tournament.findUniqueOrThrow({ where: { id } });
    assert(tournament.updatedAt instanceof Date);

    // Check native rollback compatibility using the original code against a disposable copy.
    const { prisma: legacyClient } = require(path.join(clone, "src/lib/db.ts"));
    try {
      await legacyClient.$transaction(async tx => {
        const { restoreTournamentSnapshot } = require(path.join(clone, "src/lib/tournament-snapshots.ts"));
        await restoreTournamentSnapshot(checkpoint.id, tx);
        assert.equal((await tx.match.findUniqueOrThrow({ where: { id: "m2" }})).result, "PENDING");
        assert.equal(await tx.standing.count({ where: { tournamentId: id, roundNumber: 1 } }), 0);
        throw new Error("ROLLBACK_FIXTURE_VERIFICATION");
      });
    } catch (error) {
      if (error.message !== "ROLLBACK_FIXTURE_VERIFICATION") throw error;
    } finally {
      await legacyClient.$disconnect();
    }
    console.log("La 2.0.6 legge risultato e classifica e ripristina il checkpoint.");
  }
} finally {
  unregister();
  await prisma.$disconnect();
}
