using System.Runtime.InteropServices;
using System.Windows.Threading;
using Latch.App.Native;
using Latch.Core.Regions;

namespace Latch.App.Services;

/// <summary>
/// Out-of-process WH_KEYBOARD_LL handler for Win+Arrow zone navigation.
/// Does not inject a DLL into other processes — the callback runs in Latch.
/// RegisterHotKey cannot claim Win+Arrow (reserved by the shell).
/// </summary>
public sealed class WinArrowSnapService : IDisposable
{
    private static readonly int InputStructSize = Marshal.SizeOf<NativeMethods.INPUT>();

    private readonly ConfigService _config;
    private readonly WindowSnapper _snapper;
    private readonly BorderlessForceService _borderless;
    private readonly WinEventHub _winEvents;
    private readonly NativeMethods.LowLevelKeyboardProc _proc;
    private readonly HashSet<uint> _swallowedArrows = [];
    private IntPtr _hook;
    private bool _lWinDown;
    private bool _rWinDown;
    private bool _winMaskSent;
    private bool _disposed;

    public WinArrowSnapService(
        ConfigService config,
        WindowSnapper snapper,
        BorderlessForceService borderless,
        WinEventHub winEvents)
    {
        _config = config;
        _snapper = snapper;
        _borderless = borderless;
        _winEvents = winEvents;
        // Keep delegate rooted so the GC cannot collect the hook callback.
        _proc = HookCallback;
    }

    public event Action<string>? StatusChanged;

    /// <summary>Temporarily true while the user is recording a shortcut in Settings.</summary>
    public bool IsSuppressed { get; set; }

    public void Start()
    {
        if (_hook != IntPtr.Zero || _disposed)
        {
            return;
        }

        _hook = NativeMethods.SetWindowsHookEx(
            NativeMethods.WH_KEYBOARD_LL,
            _proc,
            NativeMethods.GetModuleHandle(null),
            0);
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _config.General.WinArrowSnap && !IsSuppressed)
        {
            var msg = wParam.ToInt32();
            var info = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
            var injected = (info.flags & NativeMethods.LLKHF_INJECTED) != 0;

            if (!injected && TryHandle(msg, info.vkCode))
            {
                return (IntPtr)1;
            }
        }

        return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private bool TryHandle(int msg, uint vk)
    {
        var isDown = msg is NativeMethods.WM_KEYDOWN or NativeMethods.WM_SYSKEYDOWN;
        var isUp = msg is NativeMethods.WM_KEYUP or NativeMethods.WM_SYSKEYUP;
        if (!isDown && !isUp)
        {
            return false;
        }

        // CRITICAL: Never swallow VK_LWIN or VK_RWIN key-down OR key-up!
        // Swallowing VK_LWIN key-up leaves the Windows key stuck "down" in win32k so every subsequent
        // keystroke acts like Win+<Key> until the user taps Win again.
        // Instead, let Win pass through cleanly and inject an unassigned mask key (0xE8) when an arrow
        // chord fires so Explorer does not open the Start Menu on Win release.
        if (vk == NativeMethods.VK_LWIN)
        {
            _lWinDown = isDown;
            if (!_lWinDown && !_rWinDown)
            {
                _winMaskSent = false;
            }

            return false;
        }

        if (vk == NativeMethods.VK_RWIN)
        {
            _rWinDown = isDown;
            if (!_lWinDown && !_rWinDown)
            {
                _winMaskSent = false;
            }

            return false;
        }

        if (!IsArrow(vk))
        {
            return false;
        }

        if (isUp)
        {
            // Swallow arrow key-up if (and only if) we swallowed its matching key-down,
            // even if the user released Win before releasing the arrow key.
            return _swallowedArrows.Remove(vk);
        }

        var winDown = _lWinDown
                      || _rWinDown
                      || NativeMethods.IsKeyDown(NativeMethods.VK_LWIN)
                      || NativeMethods.IsKeyDown(NativeMethods.VK_RWIN);
        if (!winDown)
        {
            return false;
        }

        // Leave Ctrl+Win+Arrow (Windows Virtual Desktop switching) and Alt+Win+Arrow untouched.
        if (NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL)
            || NativeMethods.IsKeyDown(NativeMethods.VK_MENU))
        {
            return false;
        }

        _swallowedArrows.Add(vk);

        if (!_winMaskSent)
        {
            _winMaskSent = true;
            SendStartMenuMaskKey();
        }

        var direction = ToDirection(vk);
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return true;
        }

        _ = dispatcher.BeginInvoke(
            DispatcherPriority.Input,
            () =>
            {
                if (_snapper.TryMoveFocusedInDirection(direction, _borderless, _winEvents.LastExternalForeground))
                {
                    StatusChanged?.Invoke($"Moved window {DirectionLabel(direction)}.");
                }
            });

        return true;
    }

    /// <summary>
    /// Taps an unassigned virtual key (0xE8) while Win is held so Explorer knows Win was used as a
    /// chord modifier and suppresses Start Menu activation when the user releases the physical Win key.
    /// </summary>
    internal static void SendStartMenuMaskKey()
    {
        var inputs = new NativeMethods.INPUT[2];
        inputs[0].type = NativeMethods.INPUT_KEYBOARD;
        inputs[0].u.ki.wVk = NativeMethods.VK_UNASSIGNED_MASK;

        inputs[1].type = NativeMethods.INPUT_KEYBOARD;
        inputs[1].u.ki.wVk = NativeMethods.VK_UNASSIGNED_MASK;
        inputs[1].u.ki.dwFlags = NativeMethods.KEYEVENTF_KEYUP;

        _ = NativeMethods.SendInput(2, inputs, InputStructSize);
    }

    private static bool IsArrow(uint vk) =>
        vk is NativeMethods.VK_LEFT or NativeMethods.VK_RIGHT or NativeMethods.VK_UP or NativeMethods.VK_DOWN;

    private static ZoneNavDirection ToDirection(uint vk) =>
        vk switch
        {
            NativeMethods.VK_LEFT => ZoneNavDirection.Left,
            NativeMethods.VK_RIGHT => ZoneNavDirection.Right,
            NativeMethods.VK_UP => ZoneNavDirection.Up,
            NativeMethods.VK_DOWN => ZoneNavDirection.Down,
            _ => throw new ArgumentOutOfRangeException(nameof(vk), vk, null),
        };

    private static string DirectionLabel(ZoneNavDirection direction) =>
        direction switch
        {
            ZoneNavDirection.Left => "left",
            ZoneNavDirection.Right => "right",
            ZoneNavDirection.Up => "up",
            ZoneNavDirection.Down => "down",
            _ => "across zones",
        };

    public void Dispose()
    {
        _disposed = true;
        _swallowedArrows.Clear();
        if (_hook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }
}
