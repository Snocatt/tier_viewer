namespace TierViewer;

/// <summary>A knockout ("World Cup") bracket: two entries at a time, the winner goes on.</summary>
public sealed class Tournament
{
    sealed record State(List<MediaItem> Current, List<MediaItem> Next, int Match, int Round, Dictionary<MediaItem, int> Out, MediaItem Winner, MediaItem Loser);

    readonly Dictionary<MediaItem, (int Wins, int Losses)> _record = new();
    public (int Wins, int Losses) RecordOf(MediaItem item) => _record.GetValueOrDefault(item);

    /// <summary>The last match taken back by <see cref="Undo"/>: winner and loser.</summary>
    public (MediaItem Winner, MediaItem Loser)? LastUndone { get; private set; }

    List<MediaItem> _current;
    List<MediaItem> _next = new();
    int _match, _round;
    readonly Dictionary<MediaItem, int> _out = new();
    readonly Stack<State> _history = new();

    /// <param name="seeded">Entries come best first: with a power of two they meet as in a seeded bracket (1 v 8, 4 v 5, 2 v 7, 3 v 6),
    /// so the top seeds can only meet late. Otherwise the draw is random.</param>
    public Tournament(IEnumerable<MediaItem> entries, bool seeded = false)
    {
        var list = entries.ToList();
        _current = seeded && list.Count >= 4 && (list.Count & (list.Count - 1)) == 0
            ? SeedOrder(list.Count).Select(s => list[s]).ToList()
            : list.OrderBy(_ => Random.Shared.Next()).ToList();
        Size = _current.Count;
        SkipByes();
    }

    /// <summary>Bracket positions of seeds 0..n-1 (n a power of two): [0,7,3,4,1,6,2,5] for 8.</summary>
    static List<int> SeedOrder(int n)
    {
        var order = new List<int> { 0 };
        for (int size = 2; size <= n; size *= 2)
            order = order.SelectMany(s => new[] { s, size - 1 - s }).ToList();
        return order;
    }

    public int Size { get; }
    public MediaItem? Champion { get; private set; }
    public bool Finished => Champion != null;
    public int Round => _round;

    /// <summary>Total rounds: 8 entries make 3 (quarterfinal, semifinal, final).</summary>
    public int Rounds => (int)Math.Ceiling(Math.Log2(Math.Max(2, Size)));

    public (MediaItem A, MediaItem B) Pair => (_current[_match * 2], _current[_match * 2 + 1]);

    public int MatchNumber => _match + 1;
    public int MatchesThisRound => _current.Count / 2;

    public string RoundName
    {
        get
        {
            int left = Rounds - _round;
            return left switch
            {
                1 => L.T("tournament.Final", "Final"),
                2 => L.T("tournament.Semifinal", "Semifinal"),
                3 => L.T("tournament.Quarterfinal", "Quarterfinal"),
                _ => L.F("tournament.Round of {}", "Round of {0}", 1 << left),
            };
        }
    }

    public bool CanUndo => _history.Count > 0;

    /// <summary>Every match played so far: winner and loser.</summary>
    public IEnumerable<(MediaItem Winner, MediaItem Loser)> Matches => _history.Select(s => (s.Winner, s.Loser));

    public void Pick(MediaItem winner)
    {
        if (Finished) return;
        var (a, b) = Pair;
        if (winner != a && winner != b) return;
        var loser = winner == a ? b : a;
        _history.Push(new State(_current.ToList(), _next.ToList(), _match, _round, new Dictionary<MediaItem, int>(_out), winner, loser));
        _out[loser] = _round;
        var w = RecordOf(winner); _record[winner] = (w.Wins + 1, w.Losses);
        var l = RecordOf(loser); _record[loser] = (l.Wins, l.Losses + 1);
        _next.Add(winner);
        _match++;
        SkipByes();
    }

    public void Undo()
    {
        if (_history.Count == 0) return;
        var s = _history.Pop();
        var wr = RecordOf(s.Winner); _record[s.Winner] = (wr.Wins - 1, wr.Losses);
        var lr = RecordOf(s.Loser); _record[s.Loser] = (lr.Wins, lr.Losses - 1);
        LastUndone = (s.Winner, s.Loser);
        _current = s.Current;
        _next = s.Next;
        _match = s.Match;
        _round = s.Round;
        _out.Clear();
        foreach (var (k, v) in s.Out) _out[k] = v;
        Champion = null;
    }

    /// <summary>After a pick: an odd one out goes on without playing, a finished round starts the next.</summary>
    void SkipByes()
    {
        while (true)
        {
            if (_match < _current.Count / 2) return;
            if (_current.Count % 2 == 1) _next.Add(_current[^1]);
            if (_next.Count <= 1)
            {
                Champion = _next.FirstOrDefault() ?? _current.FirstOrDefault();
                return;
            }
            _current = _next;
            _next = new List<MediaItem>();
            _match = 0;
            _round++;
        }
    }

    /// <summary>
    /// How far each entry got, best first: champion, then by the round it went out in.
    /// <c>Depth</c> counts rounds from the end: 0 = lost the final, 1 = lost a semifinal, ...; -1 = champion.
    /// </summary>
    public List<(MediaItem Item, int Depth)> Ranking()
    {
        int last = _round;
        var list = _out.Select(p => (Item: p.Key, Depth: last - p.Value)).ToList();
        if (Champion != null) list.Add((Champion, -1));
        return list.OrderBy(p => p.Depth).ToList();
    }

}
