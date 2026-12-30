using System.Numerics;
using Godot;

namespace Game.Godot.Resources;

internal static class TransparentEdges
{
    // Godot 4.7 FixAlphaEdges searches a 9x9 square. A strip fits in one
    // 64-bit row mask including the four pixels of overlap on each side.
    private const int Radius = 4;
    private const int Strip = 64 - 2 * Radius;
    private const int Window = (1 << (2 * Radius + 1)) - 1;
    private static readonly int[] Nearest = BuildNearestOffsets();

    private static int[] BuildNearestOffsets()
    {
        var offsets = new int[Window + 1];
        for (var mask = 1; mask <= Window; mask++)
        {
            // Prefer the left pixel on ties, matching row-major traversal.
            for (var d = 0; d <= Radius; d++)
            {
                if ((mask & (1 << (Radius - d))) != 0) { offsets[mask] = -d; break; }
                if ((mask & (1 << (Radius + d))) != 0) { offsets[mask] = d; break; }
            }
        }
        return offsets;
    }

    public static void Fix(Image image)
    {
        if (image.GetFormat() != Image.Format.Rgba8) return;
        var width = image.GetWidth();
        var height = image.GetHeight();
        var pixels = image.GetData();
        var rows = new ulong[height];
        var changed = false;
        for (var start = 0; start < width; start += Strip)
        {
            var left = Math.Max(0, start - Radius);
            var right = Math.Min(width, start + Strip + Radius);
            var valid = (1UL << Math.Min(Strip, width - start)) - 1;
            for (var y = 0; y < height; y++)
            {
                ulong mask = 0;
                for (var x = left; x < right; x++)
                    if (pixels[(y * width + x) * 4 + 3] >= 20)
                        mask |= 1UL << (x - start + Radius);
                rows[y] = mask;
            }

            for (var y = 0; y < height; y++)
            {
                var targets = valid & ~(rows[y] >> Radius);
                if (targets == 0) continue;
                var top = Math.Max(0, y - Radius);
                var bottom = Math.Min(height - 1, y + Radius);
                ulong nearby = 0;
                for (var sy = top; sy <= bottom; sy++) nearby |= rows[sy];
                // A target needs color only if any of its nine columns has a source.
                nearby |= nearby >> 1;
                nearby |= nearby >> 2;
                nearby |= nearby >> 4;
                targets &= nearby | (nearby >> 1);
                while (targets != 0)
                {
                    var bit = BitOperations.TrailingZeroCount(targets);
                    targets &= targets - 1;
                    var source = -1;
                    var distance = int.MaxValue;
                    for (var sy = top; sy <= bottom; sy++)
                    {
                        var mask = (int)(rows[sy] >> bit) & Window;
                        if (mask == 0) continue;
                        var dx = Nearest[mask];
                        var dy = sy - y;
                        var d = dx * dx + dy * dy;
                        if (d >= distance) continue;
                        distance = d;
                        source = (sy * width + start + bit + dx) * 4;
                    }
                    var target = (y * width + start + bit) * 4;
                    pixels[target] = pixels[source];
                    pixels[target + 1] = pixels[source + 1];
                    pixels[target + 2] = pixels[source + 2];
                    changed = true;
                }
            }
        }
        if (changed) image.SetData(width, height, image.HasMipmaps(), Image.Format.Rgba8, pixels);
    }
}
