using System.Collections.Concurrent;
using Latch.App.Native;

namespace Latch.App.Services;

public enum WindowLifecycleKind
{
    Shown,
    Hidden,
    Destroyed,
    Maximized,
    Foreground,
    MoveSizeStart,
    MoveSizeEnd,
    Restored,
}

public sealed record WindowLifecycleEvent(WindowLifecycleKind Kind, IntPtr Hwnd);

/// <summary>
/// Out-of-process SetWinEventHook hub. No SetWindowsHookEx / DLL injection.
/// </summary>
public sealed class WinEventHub : IDisposable
{
    private readonly NativeMethods.WinEventProc _callback;
    private readonly List<IntPtr> _hooks = [];
    private readonly ConcurrentDictionary<IntPtr, bool> _zoomed = new();
    private readonly ConcurrentDictionary<IntPtr, byte> _knownShown = new();

    public WinEventHub()
    {
        _callback = OnWinEvent;
    }

    public event Action<WindowLifecycleEvent>? Lifecycle;

    /// <summary>Most recent snappable external window that had foreground focus.</summary>
    public IntPtr LastExternalForeground { get; private set; }

    /// <summary>Returns true if this hwnd was not already tracked as shown.</summary>
    public bool TryTrackShown(IntPtr hwnd) => _knownShown.TryAdd(WindowPlacement.GetRoot(hwnd), 0);

    public bool TryUntrack(IntPtr hwnd)
    {
        hwnd = WindowPlacement.GetRoot(hwnd);
        _zoomed.TryRemove(hwnd, out _);
        return _knownShown.TryRemove(hwnd, out _);
    }

    public IReadOnlyCollection<IntPtr> TrackedWindows => _knownShown.Keys.ToArray();

    public void Start()
    {
        if (_hooks.Count > 0)
        {
            return;
        }

        // Seed LastExternalForeground if an external window is currently active.
        var currentFg = NativeMethods.GetForegroundWindow();
        if (IsExternalSnappable(currentFg))
        {
            LastExternalForeground = WindowPlacement.GetRoot(currentFg);
        }

        AddHook(NativeMethods.EVENT_OBJECT_CREATE, NativeMethods.EVENT_OBJECT_HIDE);
        AddHook(NativeMethods.EVENT_OBJECT_STATECHANGE, NativeMethods.EVENT_OBJECT_STATECHANGE);
        AddHook(NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND);
        AddHook(NativeMethods.EVENT_SYSTEM_MOVESIZESTART, NativeMethods.EVENT_SYSTEM_MOVESIZEEND);
        AddHook(NativeMethods.EVENT_SYSTEM_MINIMIZEEND, NativeMethods.EVENT_SYSTEM_MINIMIZEEND);
        AddHook(NativeMethods.EVENT_OBJECT_CLOAKED, NativeMethods.EVENT_OBJECT_UNCLOAKED);
    }

    private void AddHook(uint min, uint max)
    {
        var hook = NativeMethods.SetWinEventHook(
            min,
            max,
            IntPtr.Zero,
            _callback,
            0,
            0,
            // Include this process so MainWindow gets move/size and maximize events.
            // IsSnappable still drops every other Latch HWND.
            NativeMethods.WINEVENT_OUTOFCONTEXT);
        if (hook != IntPtr.Zero)
        {
            _hooks.Add(hook);
        }
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (hwnd == IntPtr.Zero
            || idObject != NativeMethods.OBJID_WINDOW
            || idChild != NativeMethods.CHILDID_SELF)
        {
            return;
        }

        hwnd = WindowPlacement.GetRoot(hwnd);

        switch (eventType)
        {
            case NativeMethods.EVENT_OBJECT_SHOW:
            case NativeMethods.EVENT_OBJECT_UNCLOAKED:
                if (!WindowSnapper.IsSnappable(hwnd))
                {
                    return;
                }

                if (_knownShown.TryAdd(hwnd, 0))
                {
                    Raise(WindowLifecycleKind.Shown, hwnd);
                }

                TrackZoom(hwnd);
                break;

            case NativeMethods.EVENT_OBJECT_HIDE:
            case NativeMethods.EVENT_OBJECT_CLOAKED:
                if (_knownShown.TryRemove(hwnd, out _))
                {
                    Raise(WindowLifecycleKind.Hidden, hwnd);
                }

                _zoomed.TryRemove(hwnd, out _);
                break;

            case NativeMethods.EVENT_OBJECT_DESTROY:
                _knownShown.TryRemove(hwnd, out _);
                _zoomed.TryRemove(hwnd, out _);
                if (LastExternalForeground == hwnd)
                {
                    LastExternalForeground = IntPtr.Zero;
                }

                Raise(WindowLifecycleKind.Destroyed, hwnd);
                break;

            case NativeMethods.EVENT_OBJECT_CREATE:
                break;

            case NativeMethods.EVENT_OBJECT_STATECHANGE:
                TrackZoom(hwnd);
                break;

            case NativeMethods.EVENT_SYSTEM_FOREGROUND:
                if (WindowSnapper.IsSnappable(hwnd))
                {
                    if (!WindowSnapper.IsLatchMainWindow(hwnd))
                    {
                        LastExternalForeground = hwnd;
                    }

                    Raise(WindowLifecycleKind.Foreground, hwnd);
                }

                break;

            case NativeMethods.EVENT_SYSTEM_MOVESIZESTART:
                if (WindowSnapper.IsSnappable(hwnd))
                {
                    if (!WindowSnapper.IsLatchMainWindow(hwnd))
                    {
                        LastExternalForeground = hwnd;
                    }

                    Raise(WindowLifecycleKind.MoveSizeStart, hwnd);
                }

                break;

            case NativeMethods.EVENT_SYSTEM_MOVESIZEEND:
                Raise(WindowLifecycleKind.MoveSizeEnd, hwnd);
                break;

            case NativeMethods.EVENT_SYSTEM_MINIMIZEEND:
                if (WindowSnapper.IsSnappable(hwnd))
                {
                    Raise(WindowLifecycleKind.Restored, hwnd);
                }

                break;
        }
    }

    private static bool IsExternalSnappable(IntPtr hwnd) =>
        WindowSnapper.IsSnappable(hwnd) && !WindowSnapper.IsLatchMainWindow(hwnd);

    private void TrackZoom(IntPtr hwnd)
    {
        if (!WindowSnapper.IsSnappable(hwnd))
        {
            return;
        }

        var zoomed = NativeMethods.IsZoomed(hwnd);
        var prev = _zoomed.GetValueOrDefault(hwnd, false);
        _zoomed[hwnd] = zoomed;
        if (!prev && zoomed)
        {
            Raise(WindowLifecycleKind.Maximized, hwnd);
        }
    }

    private void Raise(WindowLifecycleKind kind, IntPtr hwnd)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        var evt = new WindowLifecycleEvent(kind, hwnd);
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            Lifecycle?.Invoke(evt);
            return;
        }

        _ = dispatcher.BeginInvoke(() => Lifecycle?.Invoke(evt));
    }

    public void Dispose()
    {
        foreach (var hook in _hooks)
        {
            NativeMethods.UnhookWinEvent(hook);
        }

        _hooks.Clear();
    }
}
