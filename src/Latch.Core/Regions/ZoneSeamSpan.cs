namespace Latch.Core.Regions;

/// <summary>
/// Shift+Drag seam spanning: only span two zones when they share a border AND the same horizon
/// (aligned tops+bottoms for a vertical seam, or aligned lefts+rights for a horizontal seam).
/// Full-height beside half-height never spans.
/// </summary>
public static class ZoneSeamSpan
{
    public const double DefaultTolerancePx = 10;

    public readonly record struct SeamPick(IReadOnlyList<int> ZoneIndices, RegionRect? CombinedBounds);

    /// <summary>
    /// Prefer a same-horizon two-zone span when the cursor sits on a shared seam; otherwise the leaf under the cursor.
    /// </summary>
    public static SeamPick ResolveAtPoint(
        IReadOnlyList<RegionRect> leaves,
        double x,
        double y,
        double seamTolerancePx = DefaultTolerancePx)
    {
        if (TryFindSpanAtPoint(leaves, x, y, out var a, out var b, out var union, seamTolerancePx))
        {
            return new SeamPick([a, b], union);
        }

        var idx = ZoneNavigation.IndexContainingPoint(leaves, x, y);
        if (idx < 0)
        {
            return new SeamPick(Array.Empty<int>(), null);
        }

        return new SeamPick([idx], leaves[idx]);
    }

    public static RegionRect Union(RegionRect a, RegionRect b)
    {
        var left = Math.Min(a.X, b.X);
        var top = Math.Min(a.Y, b.Y);
        var right = Math.Max(a.Right, b.Right);
        var bottom = Math.Max(a.Bottom, b.Bottom);
        return new RegionRect(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// True when <paramref name="a"/> and <paramref name="b"/> share a vertical seam (left/right)
    /// with matching top and bottom edges (same horizontal horizon).
    /// </summary>
    public static bool SharesVerticalSeamSameHorizon(
        RegionRect a,
        RegionRect b,
        double tolerancePx = DefaultTolerancePx)
    {
        var abut =
            Math.Abs(a.Right - b.X) <= tolerancePx
            || Math.Abs(b.Right - a.X) <= tolerancePx;
        if (!abut)
        {
            return false;
        }

        return Math.Abs(a.Y - b.Y) <= tolerancePx
               && Math.Abs(a.Bottom - b.Bottom) <= tolerancePx;
    }

    /// <summary>
    /// True when <paramref name="a"/> and <paramref name="b"/> share a horizontal seam (top/bottom)
    /// with matching left and right edges (same vertical horizon).
    /// </summary>
    public static bool SharesHorizontalSeamSameHorizon(
        RegionRect a,
        RegionRect b,
        double tolerancePx = DefaultTolerancePx)
    {
        var abut =
            Math.Abs(a.Bottom - b.Y) <= tolerancePx
            || Math.Abs(b.Bottom - a.Y) <= tolerancePx;
        if (!abut)
        {
            return false;
        }

        return Math.Abs(a.X - b.X) <= tolerancePx
               && Math.Abs(a.Right - b.Right) <= tolerancePx;
    }

    /// <summary>
    /// If the cursor sits on a same-horizon shared seam, returns the two leaf indices and their union.
    /// </summary>
    public static bool TryFindSpanAtPoint(
        IReadOnlyList<RegionRect> leaves,
        double x,
        double y,
        out int indexA,
        out int indexB,
        out RegionRect union,
        double seamTolerancePx = DefaultTolerancePx)
    {
        indexA = -1;
        indexB = -1;
        union = default;

        for (var i = 0; i < leaves.Count; i++)
        {
            for (var j = i + 1; j < leaves.Count; j++)
            {
                var a = leaves[i];
                var b = leaves[j];

                if (SharesVerticalSeamSameHorizon(a, b, seamTolerancePx))
                {
                    var seamX = Math.Abs(a.Right - b.X) <= seamTolerancePx ? a.Right : b.Right;
                    var top = Math.Min(a.Y, b.Y);
                    var bottom = Math.Max(a.Bottom, b.Bottom);
                    if (Math.Abs(x - seamX) <= seamTolerancePx
                        && y >= top - seamTolerancePx
                        && y <= bottom + seamTolerancePx)
                    {
                        indexA = i;
                        indexB = j;
                        union = Union(a, b);
                        return true;
                    }
                }

                if (SharesHorizontalSeamSameHorizon(a, b, seamTolerancePx))
                {
                    var seamY = Math.Abs(a.Bottom - b.Y) <= seamTolerancePx ? a.Bottom : b.Bottom;
                    var left = Math.Min(a.X, b.X);
                    var right = Math.Max(a.Right, b.Right);
                    if (Math.Abs(y - seamY) <= seamTolerancePx
                        && x >= left - seamTolerancePx
                        && x <= right + seamTolerancePx)
                    {
                        indexA = i;
                        indexB = j;
                        union = Union(a, b);
                        return true;
                    }
                }
            }
        }

        return false;
    }
}
