namespace DL2Trainer.Core;

/// <summary>How far a step of the story is, as the game stores it.</summary>
public enum StepState : byte { Waiting, Active, Done, Skipped }

/// <summary>A quest and what tells how far it is.</summary>
/// <param name="Id">The file name of the quest, which is also the id of the place where it starts.</param>
/// <param name="Node">The step of the story that stands for the whole quest.</param>
internal sealed record Quest(string Id, string Set, ulong Node, string Title, IReadOnlyList<Quest.Objective> Objectives, IReadOnlyList<Quest.Goal> Goals)
{
    /// <summary>A task from the quest log, with the steps that start and complete it.</summary>
    internal sealed record Objective(ulong[] Starts, ulong[] Ends, string Text);
    /// <summary>A step that has a place. It is the next thing to do while it is active.</summary>
    /// <param name="Marked">The game marks it on the map. Others can also be things that may happen on the way.</param>
    /// <param name="Text">The objective it is for, or empty.</param>
    /// <param name="Name">Tells it apart from other steps for the same objective, or empty.</param>
    internal sealed record Goal(ulong Node, bool Marked, string Text, string Name, string Map, float X, float Y, float Z);

    /// <summary>
    /// Lines of quest (id, kind, step, key of the title), and below each its objectives (starting steps, completing steps, key)
    /// and steps (id, marked, key of the objective, name, map, x, y, z), with tabs between the fields.
    /// </summary>
    internal static IReadOnlyDictionary<string, Quest> Table(string table, Func<string, string> text)
    {
        var found = new Dictionary<string, Quest>();
        var (objectives, goals) = (new List<Objective>(), new List<Goal>());
        string Shown(string key) => key.Length > 0 ? text(key).Trim() : "";
        static ulong[] Ids(string list) => [.. list.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(ulong.Parse)];
        foreach (var line in table.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = line.TrimEnd('\r').Split('\t');
            float At(int i) => float.Parse(f[i], System.Globalization.CultureInfo.InvariantCulture);
            switch (f[0])
            {
                case "quest":
                    (objectives, goals) = ([], []);
                    var title = Shown(f[4]);
                    found.Add(f[1], new Quest(f[1], Places.TableKinds[f[2]], ulong.Parse(f[3]), title.Length > 0 ? title : f[1].Replace('_', ' '), objectives, goals));
                    break;
                case "objective": objectives.Add(new Objective(Ids(f[1]), Ids(f[2]), Shown(f[3]))); break;
                case "step": goals.Add(new Goal(ulong.Parse(f[1]), f[2].Length > 0, Shown(f[3]), f[4], f[5], At(6), At(7), At(8))); break;
                default: throw new InvalidDataException("Unknown line in the table of quests");
            }
        }
        return found;
    }
}

/// <summary>Reads from the running game how far the player is in each quest. It never writes. Not thread-safe.</summary>
internal sealed class QuestLog(Game game)
{
    private readonly Dictionary<ulong, ulong> steps = [];
    private (ulong Items, int Count) source;

    /// <summary>Finds the steps again if the game has loaded them anew. False if the story cannot be read.</summary>
    public bool Refresh()
    {
        var now = game.StorySteps();
        if (now.Items != 0 && now == source) return true;
        steps.Clear();
        source = default;
        if (now.Items == 0 || game.Memory.Bytes(now.Items, now.Count * 16) is not { } raw) return false;
        for (var i = 0; i < now.Count; i++)
            steps[BitConverter.ToUInt64(raw, i * 16)] = BitConverter.ToUInt64(raw, i * 16 + 8) & MemoryExtensions.PointerMask;
        source = now;
        return true;
    }

    /// <summary>Null if the step is not known or no longer where it was.</summary>
    public StepState? State(ulong id)
    {
        if (!steps.TryGetValue(id, out var at) || at == 0 || game.Memory.Bytes(at, Layout.StepState + 1) is not { } raw) return null;
        var state = raw[Layout.StepState];
        return BitConverter.ToUInt64(raw, Layout.StepId) == id && state <= (byte)StepState.Skipped ? (StepState)state : null;
    }

    /// <summary>True once the quest is over, whichever way it ended. Null if that is not known.</summary>
    public bool? Finished(Quest quest) => State(quest.Node) is { } s ? s is StepState.Done or StepState.Skipped : null;

    /// <summary>True once the player got the first objective.</summary>
    public bool Started(Quest quest) => quest.Objectives.Any(o => o.Starts.Any(s => State(s) == StepState.Done));

    /// <summary>What can be done now in a quest that has started, on any map. Empty if nothing has a place.</summary>
    public IReadOnlyList<Place> Next(Quest quest)
    {
        if (State(quest.Node) != StepState.Active || !Started(quest)) return [];
        var active = quest.Goals.Where(g => State(g.Node) == StepState.Active).ToList();
        if (active.Any(g => g.Marked)) active.RemoveAll(g => !g.Marked);
        // Most steps do not name their objective, so say what is open.
        var open = quest.Objectives.Where(o => o.Text.Length > 0 && o.Starts.Any(s => State(s) == StepState.Done) && !o.Ends.Any(e => State(e) is StepState.Done or StepState.Skipped)).ToList();
        var task = open.Count is 1 or 2 ? string.Join(" / ", open.Select(o => o.Text)) : "next step";
        // The name comes first, because the arrow has no room for a long title.
        string Say(Quest.Goal g) => (g.Text.Length > 0 ? g.Text : task) is var what && g.Name.Length > 0 ? $"{g.Name} ({what})" : what;
        return [.. active.Select(g => new Place(quest.Id, quest.Set, $"{quest.Title}: {Say(g)}", g.Map, g.X, g.Y, g.Z, g.Node))];
    }
}
