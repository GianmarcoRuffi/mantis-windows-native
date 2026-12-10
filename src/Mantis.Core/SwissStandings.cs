namespace Mantis.Core;

internal static class SwissStandings
{
    private sealed class Score(string id, string name)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public int GamesWon { get; set; }
        public int GamesLost { get; set; }
        public int Wins { get; set; }
        public int Losses { get; set; }
        public int Tiebreaker1 { get; set; }
        public int Tiebreaker2 { get; set; }
        public int Tiebreaker3 { get; set; }
        public List<string> Opponents { get; } = [];
    }

    internal static Standing[] Calculate(IEnumerable<(string Id, string Name)> players, IEnumerable<SwissMatch> matches)
    {
        var scores = players.Select(p => new Score(p.Id, p.Name)).ToArray();
        var byId = scores.ToDictionary(p => p.Id, StringComparer.Ordinal);
        foreach (var match in matches)
        {
            if (match.Result == "PENDING")
                continue;
            Add(match.Player1Id, match.IsBye ? "BYE" : match.Player2Id, match.GamesWon1, match.GamesWon2, match.RoundNumber);
            Add(match.Player2Id, match.Player1Id, match.GamesWon2, match.GamesWon1, match.RoundNumber);
        }

        foreach (var score in scores)
            score.Tiebreaker1 = score.Opponents.Sum(id => byId.TryGetValue(id, out var opponent)
                ? Math.Max(-3, opponent.Wins - opponent.Losses) : 0);

        foreach (var score in scores)
            score.Tiebreaker2 = score.Opponents.Sum(id => byId.GetValueOrDefault(id)?.Tiebreaker1 ?? 0);

        return scores.OrderByDescending(s => s.GamesWon)
            .ThenByDescending(s => s.Tiebreaker1)
            .ThenByDescending(s => s.Tiebreaker2)
            .ThenByDescending(s => s.Tiebreaker3)
            .Select((s, i) => new Standing(s.Id, s.Name, i + 1, s.GamesWon, s.Tiebreaker1,
                s.Tiebreaker2, s.Tiebreaker3, s.GamesLost)).ToArray();

        void Add(string? player, string? opponent, int won, int lost, int round)
        {
            if (player is null || !byId.TryGetValue(player, out var score))
                return;
            score.GamesWon += won;
            score.GamesLost += lost;
            if (won > lost)
                score.Wins++;
            if (lost > won)
            {
                score.Losses++;
                score.Tiebreaker3 += round * round;
            }
            if (opponent is not null)
                score.Opponents.Add(opponent);
        }
    }
}
