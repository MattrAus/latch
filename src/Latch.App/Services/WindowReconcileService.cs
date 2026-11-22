using System.Windows.Threading;
using Latch.App.Native;

namespace Latch.App.Services;

/// <summary>
/// Periodic EnumWindows safety net for missed WinEvents (no injection).
/// </summary>
public sealed class WindowReconcileService : IDisposable
{
    private readonly WinEventHub _hub;
    private readonly RecipeEngine _recipes;
    private readonly DispatcherTimer _timer;

    public WindowReconcileService(WinEventHub hub, RecipeEngine recipes)
    {
        _hub = hub;
        _recipes = recipes;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _timer.Tick += (_, _) => Reconcile();
    }

    public void Start() => _timer.Start();

    private void Reconcile()
    {
        var live = new HashSet<IntPtr>();
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!WindowSnapper.IsSnappable(hwnd))
            {
                return true;
            }

            var root = WindowPlacement.GetRoot(hwnd);
            live.Add(root);
            if (_hub.TryTrackShown(root))
            {
                _recipes.Handle(new WindowLifecycleEvent(WindowLifecycleKind.Shown, root));
            }

            return true;
        }, IntPtr.Zero);

        foreach (var tracked in _hub.TrackedWindows)
        {
            if (live.Contains(tracked) || NativeMethods.IsWindow(tracked))
            {
                continue;
            }

            if (_hub.TryUntrack(tracked))
            {
                _recipes.Handle(new WindowLifecycleEvent(WindowLifecycleKind.Destroyed, tracked));
            }
        }
    }

    public void Dispose() => _timer.Stop();
}
