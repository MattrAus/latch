namespace Latch.Core.Aspect;

public readonly record struct AspectRatio(int Width, int Height, string Name)
{
    public double Value => (double)Width / Height;

    public override string ToString() => $"{Name} ({Width}:{Height})";
}
