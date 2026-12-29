namespace DL2Trainer.Core;

/// <summary>Where the target is from the player's point of view.</summary>
/// <param name="Angle">Degrees to turn: 0 is straight ahead, positive is to the right, up to 180.</param>
/// <param name="Distance">Metres in a straight line.</param>
/// <param name="Height">Metres the target is above the player, negative when it is below.</param>
public readonly record struct Direction(double Angle, float Distance, float Height)
{
    public string DistanceText => $"{MathF.Round(Distance):0} m";
    public string HeightText => MathF.Round(Height) switch { >= 2 and var up => $"{up:0} m up", <= -2 and var down => $"{-down:0} m down", _ => "same level" };
}

/// <summary>Points the way to one place at a time. It only reads the game. Not thread-safe: use it from one thread.</summary>
public sealed class Finder
{
    private readonly Trainer trainer;
    private int sinceCheck, lost;
    private Game? read;
    private QuestLog? log;
    /// <summary>For so many seconds a quest may have no next step before the arrow goes away: the game takes a moment between two steps.</summary>
    private const int Patience = 10;

    internal Finder(Trainer trainer) => this.trainer = trainer;

    /// <summary>The place the arrow points to, or null.</summary>
    public Place? Target { get; private set; }
    /// <summary>The target was collected or the step done: the message.</summary>
    public event Action<string>? Found;
    public event Action? TargetChanged;

    /// <summary>The map the player is on if there is anything to find on it, or null.</summary>
    public string? Map => trainer.Ready && trainer.Game!.Map() is Places.City or Places.Opera ? trainer.Game!.Map() : null;

    public void Follow(Place place)
    {
        ArgumentNullException.ThrowIfNull(place);
        sinceCheck = lost = 0;
        Set(place);
    }

    /// <summary>How far the quests are, or null if the game does not say.</summary>
    private QuestLog? Log()
    {
        if (trainer.Game is not { } game || !trainer.Ready) return null;
        if (game != read) (read, log) = (game, new QuestLog(game));
        return log!.Refresh() ? log : null;
    }

    /// <summary>False when the lists of quests cannot leave out what is finished.</summary>
    internal bool KnowsQuests => Log() is not null;

    /// <summary>How many quests of a list are finished, of those that start on a map.</summary>
    internal int FinishedQuests(string set, string map) => Log() is not { } l ? 0
        : trainer.Places!.All.Count(p => p.Set == set && p.Map == map && trainer.Places.Quests.TryGetValue(p.Id, out var q) && l.Finished(q) == true);

    /// <summary>
    /// The quests that are not finished: those that have started at their next steps, and before the others, which are at their start.
    /// </summary>
    private IEnumerable<Place> Quests(string set, string map, QuestLog l)
    {
        var starts = trainer.Places!.All.Where(p => p.Set == set).ToDictionary(p => p.Id);
        var (begun, waiting) = (new List<Place>(), new List<Place>());
        foreach (var quest in trainer.Places.Quests.Values.Where(q => q.Set == set))
        {
            if (l.Finished(quest) == true) continue;
            var next = l.Next(quest);
            begun.AddRange(next.Where(p => p.Map == map));
            if (next.Count > 0 || !starts.TryGetValue(quest.Id, out var start) || start.Map != map) continue;
            if (l.Started(quest)) begun.Add(start with { Title = $"{quest.Title}: started, next place not known (this is the start)" });
            else waiting.Add(start);
        }
        return Map == map ? [.. begun.OrderBy(Distance), .. waiting.OrderBy(Distance)] : [.. begun, .. waiting];
    }

    private float Distance(Place place) => To(place)?.Distance ?? float.MaxValue;

    public void Stop() => Set(null);

    private void Set(Place? place)
    {
        if (place == Target) return;
        Target = place;
        TargetChanged?.Invoke();
    }

    /// <summary>The way to the target, or null when there is none or the player is on another map.</summary>
    public Direction? Point() => Target is { } place && Map == place.Map ? To(place) : null;

    /// <summary>The way to a place, or null if the player cannot be read. The caller checks the map.</summary>
    internal Direction? To(Place place)
    {
        if (trainer.Game is not { } game || game.Memory.Bytes(game.PlayerMatrix(), 48) is not { } body) return null;
        var (x, y, z) = Landing.Position(body);
        if (!float.IsFinite(x + y + z)) return null;
        var (dx, dy, dz) = (place.X - x, place.Y - y, place.Z - z);
        // The view follows the mouse. The body, whose own X points left, is close to it.
        var (rx, rz) = game.ViewRight((x, y, z)) ?? (-BitConverter.ToSingle(body, 0), -BitConverter.ToSingle(body, 0x20));
        var angle = Math.Atan2(dx * rx + dz * rz, dx * rz - dz * rx) * 180 / Math.PI;
        return new Direction(angle, MathF.Sqrt(dx * dx + dy * dy + dz * dz), dy);
    }

    /// <summary>
    /// The places of a set on a map that are still to be collected, nearest first when the player is on that map.
    /// If the game does not say what was collected, all of them. Quests are left while they are not finished.
    /// </summary>
    internal IReadOnlyList<Place> Left(string set, string map, IReadOnlySet<string>? collected)
    {
        if (Places.HasQuests(set) && Log() is { } l) return [.. Quests(set, map, l)];
        var left = trainer.Places!.All.Where(p => p.Set == set && p.Map == map && collected?.Contains(p.Id) != true);
        return Map == map ? [.. left.OrderBy(Distance)] : [.. left];
    }

    /// <summary>Call about 4 times a second. Once a second it looks whether the target was collected or the step done, and goes on to the next one.</summary>
    internal void Tick()
    {
        if (Target is not { } target || ++sinceCheck < 4) return;
        sinceCheck = 0;
        if (Places.HasQuests(target.Set)) { FollowQuest(target); return; }
        if (trainer.Game!.Collected(Places.Prefix) is not { } collected || !collected.Contains(target.Id)) return;
        // Only the same set, because the places of New Game+ are empty in a normal one.
        var next = Left(target.Set, target.Map, collected).FirstOrDefault();
        Set(next);
        Found?.Invoke(next is null ? $"{target.Title} collected. That was the last one." : $"{target.Title} collected. Next: {next.Title}.");
    }

    /// <summary>Stays with one quest until it is finished.</summary>
    private void FollowQuest(Place target)
    {
        if (Log() is not { } l || !trainer.Places!.Quests.TryGetValue(target.Id, out var quest) || l.Finished(quest) is not { } finished) return;
        if (finished) { Set(null); Found?.Invoke($"{quest.Title} finished."); return; }
        var steps = l.Next(quest);
        if (steps.Any(s => s.Step == target.Step) || target.Step == 0 && steps.Count == 0) { lost = 0; return; }
        if (steps.Count == 0)
        {
            if (++lost < Patience) return;
            Set(null);
            Found?.Invoke($"{quest.Title}: the next step has no known place. Follow the game's own marker.");
            return;
        }
        lost = 0;
        var next = steps.OrderBy(s => s.Map == Map ? 0 : 1).ThenBy(Distance).First();
        Set(next);
        Found?.Invoke(next.Map == Map ? $"Next: {next.Title}." : $"Next: {next.Title}, in {Places.MapName(next.Map)}.");
    }
}
