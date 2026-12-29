namespace DL2Trainer.Core;

public sealed record Patch(ulong Offset, byte[] Original, byte[] Changed)
{
    /// <summary>What the site looks like while the patch is on.</summary>
    public byte[] Patched { get; } = [.. Changed, .. Original.Skip(Changed.Length)];
}

/// <summary>Small changes to the game's code. Several cheats can share one; it is removed with the last of them.</summary>
public sealed class PatchSet(Game game)
{
    public static readonly IReadOnlyDictionary<string, Patch> All = new Dictionary<string, Patch>
    {
        ["craftCount"] = P(0xC29EB0, "48 8B C4 48 89 58", "B8 63 00 00 00 C3"),
        ["craftConsume"] = P(0xC73A80, "48 8B C4", "B0 01 C3"),
        ["uvLight"] = P(0x1AC16B9, "F3 0F 5C C8 0F 2F CE F3 0F 11 8E A0 01 00 00", "0F 1F 40 00"),
        ["questTimer"] = P(0x10C3356, "F3 0F 5C C1 F3 0F 11 43 78", "0F 1F 40 00"),
        ["challengeTimer"] = P(0xC83930, "F3 0F 58 B3 48 03 00 00", "F3 0F 10 B3 48 03 00 00"),
        ["moneyCost"] = P(0xDFA5BC, "2B C6 89 03", "90 90"),
        ["agentCost"] = P(0x19B1DFE, "41 FF D6 48 8B 4B 08", "90 90 90"),
        ["lockpick"] = P(0xA4C8E5, "48 85 C0 74 2B", "EB 75"),
        // Combination safes only: the dial counts as solved as soon as the player can turn it.
        ["safe"] = P(0xA0229E, "0F B6 83 57 01 00 00 84 C0 75 08 8B 8B 58 01 00 00 EB 05",
            "48 8B 83 20 01 00 00 83 B8 D4 00 00 00 02 0F 94 C0 EB B1"),
        ["finisher"] = P(0xAB24C1, "0F 94 C0 48 83 C4 20 5B", "B0 01 90"),
        // A shot no longer takes its round from the magazine, only from the total, which includes the loaded rounds.
        // Once the total is below what is loaded, the game itself lowers the magazine to it, so the last rounds still run out.
        ["magazine"] = P(0x15E826C, "FF CA 48 8D 48 10 E8 39 75 41 00", "66 90"),
        ["chase"] = P(0xAB2D70, "40 53 48 83 EC 30 80 79 14 00 48 8B D9", "32 C0 C3"),
        ["skillCost"] = P(0x141CF45, "0F BF 41 16 C3", "31 C0 C3"),
        ["upgradeMenu"] = P(0x16A3763, "42 8B 44 C1 08", "31 C0 90 90 90"),
        ["upgradeCheck"] = P(0xFA4917, "44 0F AF 7C C1 08", "45 31 FF 90 90 90"),
        ["upgradePay"] = P(UpgradePay, "E8 41 51 04 00", "0F 1F 44 00 00"),
        ["upgradePayHub"] = P(0x1A2A42F, "E8 DC 7E 5B FF", "0F 1F 44 00 00"),
        ["upgradePayShop"] = P(0x1A2A5F6, "E8 15 7D 5B FF", "0F 1F 44 00 00"),
    };
    public const ulong UpgradePay = 0xF9D1CA;

    private readonly Dictionary<string, HashSet<string>> users = [];

    private static Patch P(ulong at, string original, string changed) => new(at, Hex(original), Hex(changed));
    internal static byte[] Hex(string s) => Convert.FromHexString(s.Replace(" ", ""));

    public void On(string user, IReadOnlyList<string> names)
    {
        foreach (var name in names)
        {
            if (users.ContainsKey(name)) continue;
            var p = All[name];
            var now = game.Memory.Bytes(game.Dll + p.Offset, p.Original.Length);
            // The patch itself is also accepted: it stays behind if a trainer is closed by force.
            if (now is null || !(now.SequenceEqual(p.Original) || now.SequenceEqual(p.Patched)))
                throw new TrainerException("The game's code is different from what this cheat expects, so nothing was changed.");
        }
        foreach (var name in names)
        {
            var p = All[name];
            if (!users.TryGetValue(name, out var set))
            {
                if (!game.Memory.WriteProtected(game.Dll + p.Offset, p.Changed))
                {
                    Off(user);
                    throw new TrainerException("Windows did not allow the game to be changed.");
                }
                users[name] = set = [];
            }
            set.Add(user);
        }
    }

    public void Off(string user)
    {
        foreach (var name in users.Keys.ToList())
        {
            if (!users[name].Remove(user) || users[name].Count > 0) continue;
            users.Remove(name);
            var p = All[name];
            game.Memory.WriteProtected(game.Dll + p.Offset, p.Original);
        }
    }
}
