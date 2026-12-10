using System.Globalization;
using System.Numerics;

namespace Mantis.Core;

public sealed record PairingPlayer(string PlayerId, int MatchPoints, IReadOnlyList<string> History,
    string? FirstName = null, string? LastName = null, bool Dropped = false);

public sealed record Pairing(string Player1Id, string? Player2Id)
{
    public bool IsBye => Player2Id is null;
}

public sealed record PairingPlan(IReadOnlyList<Pairing> Tables, string Method, bool RequiresRepair);

public static class PairingRules
{
    private static readonly CompareInfo Italian = CultureInfo.GetCultureInfo("it-IT").CompareInfo;
    public static IReadOnlyList<(int First, int Second)> QuarterfinalSeeds { get; } =
        Array.AsReadOnly(new[] { (1, 8), (4, 5), (2, 7), (3, 6) });

    public static int EliminationRounds(int entrants) => entrants <= 1 ? 0 : BitOperations.Log2((uint)(entrants - 1)) + 1;
    public static int AutomaticRounds(int entrants) => entrants <= 2 ? 1 :
        entrants == 3 ? 2 : Math.Clamp(EliminationRounds(entrants), 3, 11);

    public static PairingPlan Swiss(IReadOnlyList<PairingPlayer> entries, Func<double>? draw = null)
    {
        if (entries.Select(p => p.PlayerId).Distinct(StringComparer.Ordinal).Count() != entries.Count ||
            entries.Any(p => string.IsNullOrEmpty(p.PlayerId) || p.PlayerId == "BYE" || p.MatchPoints < 0))
            throw new InvalidDataException("Giocatori o punti non validi per gli abbinamenti.");

        return new SwissDraw(entries, draw ?? Random.Shared.NextDouble).Run();
    }

    public static Pairing[] Elimination(IReadOnlyList<string> entrants, bool firstRound, Func<double>? draw = null)
    {
        var players = entrants.ToArray();
        if (firstRound)
        {
            draw ??= Random.Shared.NextDouble;
            for (int i = players.Length - 1; i > 0; i--)
            {
                int selected = DrawIndex(draw, i + 1);
                (players[i], players[selected]) = (players[selected], players[i]);
            }
        }

        long byes = (1L << EliminationRounds(players.Length)) - players.Length;
        var tables = new List<Pairing>();
        for (int i = 0; i < players.Length;)
        {
            string first = players[i++];
            tables.Add(new Pairing(first, tables.Count < byes ? null : players[i++]));
        }
        return tables.ToArray();
    }

    public static string[] EliminationEntrants(int currentRound, IEnumerable<string> activePlayers,
        IReadOnlyList<SwissMatch> matches)
    {
        var active = activePlayers.ToHashSet(StringComparer.Ordinal);
        if (currentRound == 0)
            return activePlayers.Distinct(StringComparer.Ordinal).ToArray();

        foreach (var match in matches)
        {
            string? loser = match.Result switch { "P1_WIN" => match.Player2Id, "P2_WIN" => match.Player1Id, _ => null };
            if (loser is not null)
                active.Remove(loser);
        }

        var entrants = new List<string>();
        foreach (var match in matches.Where(m => m.RoundNumber == currentRound).OrderBy(m => m.TableNumber ?? 0))
        {
            string? winner = match.Result switch { "P1_WIN" => match.Player1Id, "P2_WIN" => match.Player2Id, _ => null };
            if (winner is not null && active.Remove(winner))
                entrants.Add(winner);
        }
        return entrants.ToArray();
    }

    public static Pairing[] NextPlayoff(IReadOnlyList<string> orderedWinners, int stage)
    {
        int count = stage switch { 1 => 4, 2 => 2, _ => 0 };
        if (count == 0 || orderedWinners.Count != count || orderedWinners.Distinct(StringComparer.Ordinal).Count() != count)
            throw new InvalidDataException("La fase playoff deve avere tutti i vincitori.");
        var pairs = new Pairing[count / 2];
        for (int i = 0; i < pairs.Length; i++)
            pairs[i] = new Pairing(orderedWinners[i * 2], orderedWinners[i * 2 + 1]);
        return pairs;
    }

    private static int DrawIndex(Func<double> random, int length)
    {
        double value = random();
        if (!(value >= 0 && value < 1))
            throw new InvalidDataException("Sorteggio non valido.");
        return (int)(value * length);
    }

    private sealed class Player(PairingPlayer entry)
    {
        public PairingPlayer Entry { get; } = entry;
        public string Id => Entry.PlayerId;
        public int Points => Entry.MatchPoints;
        public bool Paired { get; set; }
        public bool Locked { get; set; }
        public bool Played(string opponent) => Entry.History.Contains(opponent, StringComparer.Ordinal);
    }

    private sealed class Match(Player first, Player? second)
    {
        public Player First { get; set; } = first;
        public Player? Second { get; set; } = second;
    }

    private sealed class SwissDraw
    {
        private readonly Func<double> random;
        private readonly List<Player> players = [];
        private readonly List<Match> matches = [];

        public SwissDraw(IReadOnlyList<PairingPlayer> entries, Func<double> random)
        {
            this.random = random;
            foreach (var group in entries.GroupBy(p => p.MatchPoints).OrderByDescending(g => g.Key))
            {
                var remaining = group.ToList();
                while (remaining.Count > 0)
                {
                    int index = DrawIndex(random, remaining.Count);
                    var picked = remaining[index];
                    remaining.RemoveAt(index);
                    if (!picked.Dropped)
                        players.Add(new Player(picked));
                }
            }
        }

        public PairingPlan Run()
        {
            string method = "standard";
            if (!Standard())
            {
                Clear();
                method = "recursive";
                if (!Recurse(players.Count, force: false))
                {
                    Clear();
                    method = "forced";
                    if (!Recurse(players.Count, force: true))
                        throw new InvalidDataException("Impossibile completare gli abbinamenti.");
                }
            }
            var tables = matches.Select(m => new Pairing(m.First.Id, m.Second?.Id)).ToArray();
            var ids = tables.SelectMany(p => p.Player2Id is null ? [p.Player1Id] : new[] { p.Player1Id, p.Player2Id }).ToArray();
            if (ids.Length != players.Count || ids.Distinct(StringComparer.Ordinal).Count() != players.Count)
                throw new InvalidDataException("Abbinamenti incompleti o duplicati: turno non creato.");

            return new PairingPlan(tables, method, matches.Any(m => m.First.Played(m.Second?.Id ?? "BYE")));
        }

        private void Clear()
        {
            matches.Clear();
            foreach (var player in players)
                player.Paired = player.Locked = false;
        }

        private Match Add(Player first, Player? second)
        {
            if (second is not null && first.Entry.LastName is not null && second.Entry.LastName is not null &&
                Compare(first.Entry, second.Entry) > 0)
                (first, second) = (second, first);
            var match = new Match(first, second);
            matches.Add(match);
            return match;
        }

        private static int Compare(PairingPlayer left, PairingPlayer right)
        {
            int byLast = Italian.Compare(left.LastName, right.LastName);
            if (byLast != 0) return byLast;
            int byFirst = Italian.Compare(left.FirstName ?? "", right.FirstName ?? "");
            return byFirst != 0 ? byFirst : Italian.Compare(left.PlayerId, right.PlayerId);
        }

        private Player? SimplePair(Player player, int points, bool dig)
        {
            // Empty point levels consume no random draws.
            var groups = players.Where(p => p != player && !p.Paired && p.Points <= points)
                .GroupBy(p => p.Points).OrderByDescending(group => group.Key);
            foreach (var group in groups)
            {
                var candidates = group.Where(p => !player.Played(p.Id)).ToArray();
                if (candidates.Length != 0)
                {
                    var opponent = candidates[DrawIndex(random, candidates.Length)];
                    player.Paired = opponent.Paired = true;
                    return opponent;
                }
                if (!dig)
                    return null;
            }
            return null;
        }

        private Player? Swap(Player player)
        {
            var candidates = new List<(Player Out, Match Match)>();
            foreach (var match in matches)
            {
                if (match.Second is null)
                    continue;
                Consider(match.First, match.Second, match);
                Consider(match.Second, match.First, match);
            }
            if (candidates.Count == 0)
                return null;

            var (outgoing, table) = candidates[DrawIndex(random, candidates.Count)];
            outgoing.Paired = false;
            player.Paired = player.Locked = true;
            if (table.First == outgoing) table.First = player;
            else table.Second = player;
            return outgoing;

            void Consider(Player outgoing, Player other, Match match)
            {
                if (!outgoing.Locked && outgoing.Points == player.Points && !player.Played(other.Id))
                    candidates.Add((outgoing, match));
            }
        }

        private bool Standard()
        {
            int remaining = players.Count;
            foreach (var player in players)
            {
                if (player.Paired)
                    continue;
                if (remaining == 1)
                {
                    var bye = player;
                    while (bye.Played("BYE") && Swap(bye) is { } displaced)
                        bye = displaced;
                    Add(bye, null);
                    return true;
                }

                Player? current = player;
                Player? opponent = SimplePair(player, player.Points, false);
                while (opponent is null)
                {
                    var previous = current;
                    current = Swap(previous);
                    if (current is not null)
                    {
                        opponent = SimplePair(current, current.Points, false);
                        continue;
                    }
                    current = previous;
                    opponent = SimplePair(previous, previous.Points - 1, true);
                    if (opponent is null)
                        return false;
                }
                Add(current, opponent);
                remaining -= 2;
            }
            return true;
        }

        private bool Recurse(int remaining, bool force)
        {
            if (remaining == 0)
                return true;
            var first = players.Find(p => !p.Paired);
            if (first is null)
                return false;
            first.Paired = true;
            if (remaining == 1)
            {
                if (force || !first.Played("BYE"))
                {
                    Add(first, null);
                    return true;
                }
                first.Paired = false;
                return false;
            }
            foreach (var other in players)
            {
                if (other.Paired || first.Played(other.Id))
                    continue;
                var match = Add(first, other);
                other.Paired = true;
                if (Recurse(remaining - 2, force))
                    return true;
                matches.Remove(match);
                other.Paired = false;
            }
            if (force && players.Find(p => !p.Paired) is { } fallback)
            {
                Add(first, fallback);
                fallback.Paired = true;
                return Recurse(remaining - 2, true);
            }
            first.Paired = false;
            return false;
        }
    }
}
