namespace Latch.Core.Aspect;

public static class CommonAspectRatios
{
    public static IReadOnlyList<AspectRatio> All { get; } =
    [
        new(1, 1, "Square"),
        new(5, 4, "5:4"),
        new(4, 3, "4:3"),
        new(3, 2, "3:2"),
        new(16, 10, "16:10"),
        new(16, 9, "16:9"),
        new(2, 1, "2:1"),
        new(21, 9, "21:9"),
        new(32, 9, "32:9"),
        // Portrait mirrors for tall panes
        new(9, 16, "9:16"),
        new(10, 16, "10:16"),
        new(3, 4, "3:4"),
        new(2, 3, "2:3"),
        new(9, 21, "9:21"),
    ];
}
