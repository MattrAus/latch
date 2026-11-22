namespace Latch.Core.Regions;

public static class RegionGeometry
{
    /// <summary>
    /// Flatten a layout into leaf rectangles inside <paramref name="bounds"/>.
    /// Uses integer pixel splits so adjacent panes share edges with no 1px gaps.
    /// </summary>
    public static IReadOnlyList<RegionRect> Flatten(RegionLayout layout, RegionRect bounds)
    {
        var pixelBounds = ToPixelBounds(bounds);
        if (layout.Splits is null)
        {
            return [pixelBounds];
        }

        var leaves = new List<RegionRect>();
        FlattenNode(layout.Splits, pixelBounds, leaves);
        return leaves;
    }

    public static RegionRect? HitTest(RegionLayout layout, RegionRect bounds, double x, double y)
    {
        foreach (var leaf in Flatten(layout, bounds))
        {
            if (leaf.Contains(x, y))
            {
                return leaf;
            }
        }

        return null;
    }

    public static int HitTestIndex(RegionLayout layout, RegionRect bounds, double x, double y)
    {
        var leaves = Flatten(layout, bounds);
        for (var i = 0; i < leaves.Count; i++)
        {
            if (leaves[i].Contains(x, y))
            {
                return i;
            }
        }

        return -1;
    }

    public static RegionRect ApplyGap(RegionRect rect, int gapPx)
    {
        if (gapPx <= 0)
        {
            return rect;
        }

        var inset = Math.Min(gapPx, (int)Math.Min(rect.Width, rect.Height) / 4);
        return new RegionRect(
            rect.X + inset,
            rect.Y + inset,
            Math.Max(1, rect.Width - inset * 2),
            Math.Max(1, rect.Height - inset * 2));
    }

    /// <summary>
    /// Collect divider hit targets (center line in parent bounds) for the editor.
    /// </summary>
    public static IReadOnlyList<DividerHit> CollectDividers(RegionLayout layout, RegionRect bounds)
    {
        var list = new List<DividerHit>();
        if (layout.Splits is null)
        {
            return list;
        }

        CollectDividersNode(layout.Splits, ToPixelBounds(bounds), path: [], list);
        return list;
    }

    public static IReadOnlyList<LeafHit> CollectLeaves(RegionLayout layout, RegionRect bounds)
    {
        var list = new List<LeafHit>();
        var pixel = ToPixelBounds(bounds);
        if (layout.Splits is null)
        {
            list.Add(new LeafHit([], pixel));
            return list;
        }

        CollectLeavesNode(layout.Splits, pixel, path: [], list);
        return list;
    }

    public static RegionLayout WithDistanceAtPath(RegionLayout layout, IReadOnlyList<int> path, double distance)
    {
        if (layout.Splits is null)
        {
            return layout;
        }

        return new RegionLayout
        {
            Name = layout.Name,
            Splits = ReplaceDistance(layout.Splits, path, 0, distance),
        };
    }

    public static RegionLayout SplitLeafAtPath(
        RegionLayout layout,
        IReadOnlyList<int> leafPath,
        SplitOrientation orientation,
        double distance = 0.5)
    {
        // leafPath indexes which child to follow; empty path means replace root leaf (null splits) or wrap.
        if (layout.Splits is null)
        {
            return RegionLayout.FromSplit(
                layout.Name,
                SplitNode.LeafSplit(orientation, distance));
        }

        return new RegionLayout
        {
            Name = layout.Name,
            Splits = SplitAtLeaf(layout.Splits, leafPath, 0, orientation, distance),
        };
    }

    /// <summary>
    /// Remove a leaf by collapsing its parent split into its sibling subtree.
    /// </summary>
    public static RegionLayout RemoveLeafAtPath(RegionLayout layout, IReadOnlyList<int> leafPath)
    {
        if (layout.Splits is null || leafPath.Count == 0)
        {
            return RegionLayout.FullMonitor(layout.Name);
        }

        var collapsed = RemoveAtLeaf(layout.Splits, leafPath, 0);
        return collapsed is null
            ? RegionLayout.FullMonitor(layout.Name)
            : RegionLayout.FromSplit(layout.Name, collapsed);
    }

    private static void FlattenNode(SplitNode node, RegionRect bounds, List<RegionRect> leaves)
    {
        var distance = SplitNode.ClampDistance(node.Distance);
        var (first, second) = SplitBounds(bounds, node.Orientation, distance);

        if (node.Child1 is null)
        {
            leaves.Add(first);
        }
        else
        {
            FlattenNode(node.Child1, first, leaves);
        }

        if (node.Child2 is null)
        {
            leaves.Add(second);
        }
        else
        {
            FlattenNode(node.Child2, second, leaves);
        }
    }

    private static void CollectDividersNode(
        SplitNode node,
        RegionRect bounds,
        List<int> path,
        List<DividerHit> list)
    {
        var distance = SplitNode.ClampDistance(node.Distance);
        var (first, second) = SplitBounds(bounds, node.Orientation, distance);

        list.Add(new DividerHit([.. path], node.Orientation, distance, bounds, first, second));

        if (node.Child1 is not null)
        {
            path.Add(0);
            CollectDividersNode(node.Child1, first, path, list);
            path.RemoveAt(path.Count - 1);
        }

        if (node.Child2 is not null)
        {
            path.Add(1);
            CollectDividersNode(node.Child2, second, path, list);
            path.RemoveAt(path.Count - 1);
        }
    }

    private static void CollectLeavesNode(
        SplitNode node,
        RegionRect bounds,
        List<int> path,
        List<LeafHit> list)
    {
        var distance = SplitNode.ClampDistance(node.Distance);
        var (first, second) = SplitBounds(bounds, node.Orientation, distance);

        if (node.Child1 is null)
        {
            list.Add(new LeafHit([.. path, 0], first));
        }
        else
        {
            path.Add(0);
            CollectLeavesNode(node.Child1, first, path, list);
            path.RemoveAt(path.Count - 1);
        }

        if (node.Child2 is null)
        {
            list.Add(new LeafHit([.. path, 1], second));
        }
        else
        {
            path.Add(1);
            CollectLeavesNode(node.Child2, second, path, list);
            path.RemoveAt(path.Count - 1);
        }
    }

    private static SplitNode ReplaceDistance(SplitNode node, IReadOnlyList<int> path, int index, double distance)
    {
        if (index >= path.Count)
        {
            return new SplitNode
            {
                Orientation = node.Orientation,
                Distance = SplitNode.ClampDistance(distance),
                Child1 = node.Child1,
                Child2 = node.Child2,
            };
        }

        if (path[index] == 0 && node.Child1 is not null)
        {
            return new SplitNode
            {
                Orientation = node.Orientation,
                Distance = node.Distance,
                Child1 = ReplaceDistance(node.Child1, path, index + 1, distance),
                Child2 = node.Child2,
            };
        }

        if (path[index] == 1 && node.Child2 is not null)
        {
            return new SplitNode
            {
                Orientation = node.Orientation,
                Distance = node.Distance,
                Child1 = node.Child1,
                Child2 = ReplaceDistance(node.Child2, path, index + 1, distance),
            };
        }

        return node;
    }

    private static SplitNode SplitAtLeaf(
        SplitNode node,
        IReadOnlyList<int> leafPath,
        int index,
        SplitOrientation orientation,
        double distance)
    {
        if (index >= leafPath.Count)
        {
            // At a leaf position under this node — shouldn't be called on internal without path.
            return node;
        }

        var side = leafPath[index];
        if (index == leafPath.Count - 1)
        {
            // Replace the leaf on this side with a new split.
            var newSplit = SplitNode.LeafSplit(orientation, distance);
            return new SplitNode
            {
                Orientation = node.Orientation,
                Distance = node.Distance,
                Child1 = side == 0 ? newSplit : node.Child1,
                Child2 = side == 1 ? newSplit : node.Child2,
            };
        }

        if (side == 0 && node.Child1 is not null)
        {
            return new SplitNode
            {
                Orientation = node.Orientation,
                Distance = node.Distance,
                Child1 = SplitAtLeaf(node.Child1, leafPath, index + 1, orientation, distance),
                Child2 = node.Child2,
            };
        }

        if (side == 1 && node.Child2 is not null)
        {
            return new SplitNode
            {
                Orientation = node.Orientation,
                Distance = node.Distance,
                Child1 = node.Child1,
                Child2 = SplitAtLeaf(node.Child2, leafPath, index + 1, orientation, distance),
            };
        }

        // Path pointed at a leaf (null child) mid-path: create split there.
        var created = SplitNode.LeafSplit(orientation, distance);
        return new SplitNode
        {
            Orientation = node.Orientation,
            Distance = node.Distance,
            Child1 = side == 0 ? created : node.Child1,
            Child2 = side == 1 ? created : node.Child2,
        };
    }

    private static SplitNode? RemoveAtLeaf(SplitNode node, IReadOnlyList<int> leafPath, int index)
    {
        if (index >= leafPath.Count)
        {
            return node;
        }

        var side = leafPath[index];
        if (index == leafPath.Count - 1)
        {
            // Removing child0 promotes child2 (null means whole parent becomes a leaf); removing child1 promotes child1.
            return side == 0 ? node.Child2 : node.Child1;
        }

        if (side == 0 && node.Child1 is not null)
        {
            return new SplitNode
            {
                Orientation = node.Orientation,
                Distance = node.Distance,
                Child1 = RemoveAtLeaf(node.Child1, leafPath, index + 1),
                Child2 = node.Child2,
            };
        }

        if (side == 1 && node.Child2 is not null)
        {
            return new SplitNode
            {
                Orientation = node.Orientation,
                Distance = node.Distance,
                Child1 = node.Child1,
                Child2 = RemoveAtLeaf(node.Child2, leafPath, index + 1),
            };
        }

        return node;
    }

    private static RegionRect ToPixelBounds(RegionRect bounds)
    {
        var x = (int)Math.Round(bounds.X);
        var y = (int)Math.Round(bounds.Y);
        var right = (int)Math.Round(bounds.X + bounds.Width);
        var bottom = (int)Math.Round(bounds.Y + bounds.Height);
        return new RegionRect(x, y, Math.Max(1, right - x), Math.Max(1, bottom - y));
    }

    private static (RegionRect First, RegionRect Second) SplitBounds(
        RegionRect bounds,
        SplitOrientation orientation,
        double distance)
    {
        return orientation switch
        {
            SplitOrientation.Horizontal => SplitHorizontal(bounds, distance),
            SplitOrientation.Vertical => SplitVertical(bounds, distance),
            _ => throw new ArgumentOutOfRangeException(nameof(orientation), orientation, null),
        };
    }

    private static (RegionRect First, RegionRect Second) SplitHorizontal(RegionRect bounds, double distance)
    {
        var total = (int)Math.Round(bounds.Width);
        var width1 = Math.Clamp((int)Math.Round(total * distance), 1, Math.Max(1, total - 1));
        var first = new RegionRect(bounds.X, bounds.Y, width1, bounds.Height);
        var second = new RegionRect(bounds.X + width1, bounds.Y, total - width1, bounds.Height);
        return (first, second);
    }

    private static (RegionRect First, RegionRect Second) SplitVertical(RegionRect bounds, double distance)
    {
        var total = (int)Math.Round(bounds.Height);
        var height1 = Math.Clamp((int)Math.Round(total * distance), 1, Math.Max(1, total - 1));
        var first = new RegionRect(bounds.X, bounds.Y, bounds.Width, height1);
        var second = new RegionRect(bounds.X, bounds.Y + height1, bounds.Width, total - height1);
        return (first, second);
    }
}

public sealed record DividerHit(
    IReadOnlyList<int> Path,
    SplitOrientation Orientation,
    double Distance,
    RegionRect ParentBounds,
    RegionRect First,
    RegionRect Second);

public sealed record LeafHit(IReadOnlyList<int> Path, RegionRect Bounds);
