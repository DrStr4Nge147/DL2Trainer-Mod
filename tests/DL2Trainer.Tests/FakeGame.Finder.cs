using DL2Trainer.Core;

namespace DL2Trainer.Tests;

/// <summary>The part of the stand-in game that the Finder reads.</summary>
internal sealed unsafe partial class FakeGame
{
    /// <summary>Replaces the list of what was collected. The upper half of an entry holds something else.</summary>
    public void SetCollected(params uint[] indexes)
    {
        var box = At<ulong>(Player + Layout.Backpack);
        var list = New(0x68);
        At<ulong>(list) = Dll + Layout.CollectiblesType;
        if (indexes.Length > 0)
        {
            var data = New(indexes.Length * 8);
            for (var i = 0; i < indexes.Length; i++) At<ulong>(data + (ulong)i * 8) = 0x5100_0101UL << 32 | indexes[i];
            // Bits above the address that do not belong to it, as in the game.
            At<ulong>(list + 0x38) = data | 0x69UL << 48; At<uint>(list + 0x40) = (uint)indexes.Length;
        }
        At<ulong>(box + Layout.Collectibles) = list;
    }

    public void SetMap(string path)
    {
        var level = At<ulong>(At<ulong>(At<ulong>(Dll + Layout.Core) + 0x140) + 0x1440);
        At<ulong>(level + Layout.MapPath) = Text(path) | 1UL << 61;
    }

    /// <summary>Puts the player somewhere, with the X column of the body pointing to (leftX, leftZ).</summary>
    public void Stand(float x, float y, float z, float leftX, float leftZ)
    {
        float[] m = [leftX, 0, -leftZ, x, 0, 1, 0, y, leftZ, 0, leftX, z];
        for (var i = 0; i < 12; i++) At<float>(Matrix + (ulong)i * 4) = m[i];
    }

    /// <summary>The matrix from the world to the screen for an eye and its directions.</summary>
    public void SetView((float X, float Y, float Z) right, (float X, float Y, float Z) up, (float X, float Y, float Z) ahead, (float X, float Y, float Z) eye)
    {
        void Row(int row, (float X, float Y, float Z) d, float zoom)
        {
            var at = Engine + Layout.View + (ulong)row * 16;
            (At<float>(at), At<float>(at + 4), At<float>(at + 8)) = (d.X * zoom, d.Y * zoom, d.Z * zoom);
            At<float>(at + 12) = -zoom * (d.X * eye.X + d.Y * eye.Y + d.Z * eye.Z);
        }
        Row(0, right, 1); Row(1, up, 1.778f); Row(3, ahead, 1);
    }
}
