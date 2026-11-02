using System;
using System.IO;
using System.Text.Json;

namespace DOL.GS;

/// <summary>Immutable model-table Tall values; loaded only with the collision snapshot.</summary>
internal sealed class ServerLosModelHeights
{
    internal static readonly ServerLosModelHeights Empty = new(new ushort[16384], new short[16384]);
    private readonly ushort[] _tall;
    private readonly short[] _visualOffset;
    private ServerLosModelHeights(ushort[] tall, short[] visualOffset) { _tall = tall; _visualOffset = visualOffset; }

    // Client chooses an independent random integer per spawn. Use the lower midpoint
    // of its half-open range, without RNG, client input, or NPC Size scaling.
    internal int VisualOffset(int model) => _visualOffset[model & 0x3fff];

    internal int EyeHeight(int model, int size)
    {
        int tall = _tall[model & 0x3fff];
        // Native model height, then native eye-height conversion: preserve both truncations.
        long scaled = (long)tall * size / 50;
        long eye = scaled * 4 / 5;
        return scaled <= short.MaxValue && eye > 0 && eye <= int.MaxValue ? (int)eye : 64;
    }

    internal static ServerLosModelHeights Load(string path)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
        JsonElement root = document.RootElement;
        if (!root.TryGetProperty("Version", out var version) || version.GetInt32() != 1 ||
            !root.TryGetProperty("Models", out var models) || models.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Unsupported LoS model-height asset.");
        ushort[] heights = new ushort[16384];
        short[] offsets = new short[16384];
        bool[] seen = new bool[16384];
        foreach (JsonElement row in models.EnumerateArray())
        {
            int model = row.GetProperty("Model").GetInt32();
            int tall = row.GetProperty("Tall").GetInt32();
            bool hasMin = row.TryGetProperty("FloatMin", out var minValue);
            bool hasMax = row.TryGetProperty("FloatMax", out var maxValue);
            int min = 0, max = 0;
            if (hasMin != hasMax || (hasMin && (minValue.ValueKind != JsonValueKind.Number || maxValue.ValueKind != JsonValueKind.Number ||
                !minValue.TryGetInt32(out min) || !maxValue.TryGetInt32(out max))) ||
                min < short.MinValue || max > short.MaxValue || max < min)
                throw new InvalidDataException("Invalid LoS model visual-offset range.");
            if (model < 0 || model >= heights.Length || tall < 0 || tall > short.MaxValue || seen[model])
                throw new InvalidDataException("Invalid or duplicate LoS model-height entry.");
            seen[model] = true;
            heights[model] = (ushort)tall;
            offsets[model] = (short)(max == 0 ? 0 : max == min ? min : min + (max - min - 1) / 2);
        }
        return new ServerLosModelHeights(heights, offsets);
    }
}
