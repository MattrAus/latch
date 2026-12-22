using System.Text.Json;
using Latch.Core.Regions;

namespace Latch.Core.Layout;

public readonly record struct FancyZonesImportResult(bool Success, string? ErrorMessage, RegionLayout? Layout);

public static class FancyZonesImporter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static FancyZonesImportResult TryImport(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new FancyZonesImportResult(false, "Empty FancyZones JSON.", null);
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in root.EnumerateArray())
                {
                    var result = TryImportElement(item);
                    if (result.Success)
                    {
                        return result;
                    }
                }

                return new FancyZonesImportResult(false, "No supported FancyZones layout found in array.", null);
            }

            return TryImportElement(root);
        }
        catch (JsonException)
        {
            return new FancyZonesImportResult(false, "Invalid JSON.", null);
        }
    }

    private static FancyZonesImportResult TryImportElement(JsonElement root)
    {
        var type = root.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String
            ? typeEl.GetString()?.Trim().ToLowerInvariant()
            : null;

        if (string.IsNullOrWhiteSpace(type))
        {
            return new FancyZonesImportResult(false, "FancyZones layout must include a type.", null);
        }

        if (type is "priority-grid" or "blank" or "custom" or "canvas")
        {
            return new FancyZonesImportResult(
                false,
                $"FancyZones layout type “{type}” is freeform and cannot be imported. Use columns, rows, or grid.",
                null);
        }

        var name = root.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
            ? nameEl.GetString()?.Trim()
            : null;
        name = string.IsNullOrWhiteSpace(name) ? "Imported FancyZones" : name;

        if (!root.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Object)
        {
            return new FancyZonesImportResult(false, "FancyZones layout is missing info.", null);
        }

        SplitNode? splits = type switch
        {
            "columns" => BuildColumns(info),
            "rows" => BuildRows(info),
            "grid" => BuildGrid(info),
            _ => null,
        };

        if (splits is null)
        {
            return new FancyZonesImportResult(
                false,
                $"Unsupported or invalid FancyZones type “{type}”.",
                null);
        }

        return new FancyZonesImportResult(true, null, RegionLayout.FromSplit(name, splits));
    }

    private static SplitNode? BuildColumns(JsonElement info)
    {
        var count = ReadCount(info, "columns", "zone_count");
        if (count < 2 || count > 24)
        {
            return null;
        }

        var percents = ReadPercentages(info, "columns_percentage");
        return percents is { Count: >= 2 }
            ? BuildHorizontalFromCumulative(percents)
            : BuildEqualColumns(count);
    }

    private static SplitNode? BuildRows(JsonElement info)
    {
        var count = ReadCount(info, "rows", "zone_count");
        if (count < 2 || count > 24)
        {
            return null;
        }

        var percents = ReadPercentages(info, "rows_percentage");
        return percents is { Count: >= 2 }
            ? BuildVerticalFromCumulative(percents)
            : BuildEqualRows(count);
    }

    private static SplitNode? BuildGrid(JsonElement info)
    {
        var rows = ReadCount(info, "rows", fallback: 2);
        var cols = ReadCount(info, "columns", fallback: 2);
        if (rows < 1 || rows > 12 || cols < 1 || cols > 12)
        {
            return null;
        }

        return BuildUniformGrid(rows, cols);
    }

    private static int ReadCount(JsonElement info, string primary, string? secondary = null, int fallback = 0)
    {
        if (info.TryGetProperty(primary, out var p) && p.TryGetInt32(out var v) && v > 0)
        {
            return v;
        }

        if (secondary is not null
            && info.TryGetProperty(secondary, out var s)
            && s.TryGetInt32(out var sv)
            && sv > 0)
        {
            return sv;
        }

        return fallback;
    }

    private static List<double>? ReadPercentages(JsonElement info, string name)
    {
        if (!info.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var list = new List<double>();
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Number)
            {
                list.Add(item.GetDouble());
            }
        }

        return list.Count >= 2 ? list : null;
    }

    private static SplitNode BuildEqualColumns(int count)
    {
        if (count == 2)
        {
            return SplitNode.LeafSplit(SplitOrientation.Horizontal, 0.5);
        }

        return new SplitNode
        {
            Orientation = SplitOrientation.Horizontal,
            Distance = 1.0 / count,
            Child1 = null,
            Child2 = BuildEqualColumns(count - 1),
        };
    }

    private static SplitNode BuildEqualRows(int count)
    {
        if (count == 2)
        {
            return SplitNode.LeafSplit(SplitOrientation.Vertical, 0.5);
        }

        return new SplitNode
        {
            Orientation = SplitOrientation.Vertical,
            Distance = 1.0 / count,
            Child1 = null,
            Child2 = BuildEqualRows(count - 1),
        };
    }

    private static SplitNode BuildUniformGrid(int rows, int cols)
    {
        if (rows == 1)
        {
            return BuildEqualColumns(cols);
        }

        if (rows == 2)
        {
            return new SplitNode
            {
                Orientation = SplitOrientation.Vertical,
                Distance = 0.5,
                Child1 = BuildEqualColumns(cols),
                Child2 = BuildEqualColumns(cols),
            };
        }

        return new SplitNode
        {
            Orientation = SplitOrientation.Vertical,
            Distance = 1.0 / rows,
            Child1 = BuildEqualColumns(cols),
            Child2 = BuildUniformGrid(rows - 1, cols),
        };
    }

    private static SplitNode BuildHorizontalFromCumulative(IReadOnlyList<double> percents)
    {
        if (percents.Count == 2)
        {
            var total = percents.Sum();
            return SplitNode.LeafSplit(SplitOrientation.Horizontal, percents[0] / total);
        }

        var sum = percents.Sum();
        return new SplitNode
        {
            Orientation = SplitOrientation.Horizontal,
            Distance = percents[0] / sum,
            Child1 = null,
            Child2 = BuildHorizontalFromCumulative(percents.Skip(1).ToList()),
        };
    }

    private static SplitNode BuildVerticalFromCumulative(IReadOnlyList<double> percents)
    {
        if (percents.Count == 2)
        {
            var total = percents.Sum();
            return SplitNode.LeafSplit(SplitOrientation.Vertical, percents[0] / total);
        }

        var sum = percents.Sum();
        return new SplitNode
        {
            Orientation = SplitOrientation.Vertical,
            Distance = percents[0] / sum,
            Child1 = null,
            Child2 = BuildVerticalFromCumulative(percents.Skip(1).ToList()),
        };
    }
}