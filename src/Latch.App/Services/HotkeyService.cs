using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Latch.App.Native;
using Latch.Core.Config;

namespace Latch.App.Services;

public sealed class HotkeyService : IDisposable
{
    public const int HotkeyHighlight = 1;
    public const int HotkeyCycle = 2;
    public const int HotkeySnap = 3;
    public const int HotkeyAspect = 4;
    public const int HotkeyForceBorderless = 5;
    public const int HotkeyUnpin = 6;
    public const int HotkeyPinToggle = 7;
    public const int HotkeyEditRegions = 8;
    public const int HotkeyCyclePrevious = 9;
    public const int HotkeyCenter = 10;
    public const int HotkeyExpand = 11;
    public const int HotkeyContract = 12;
    public const int HotkeySwap = 13;
    public const int HotkeyZoneCycle = 14;
    public const int HotkeyMonitorNext = 15;
    public const int HotkeyMonitorPrev = 16;
    public const int HotkeyShowLatch = 17;
    public const int HotkeyTileAll = 18;
    public const int HotkeyAlwaysOnTop = 19;
    public const int HotkeyOpacityDown = 20;
    public const int HotkeyOpacityUp = 21;
    public const int HotkeySnapUndo = 22;
    public const int HotkeyZoneBase = 100; // 101..109 => zone 1..9

    private readonly LayoutController _layouts;
    private readonly WindowSnapper _snapper;
    private readonly BorderlessForceService _borderless;
    private readonly MonitorService _monitors;
    private readonly WinEventHub _winEvents;
    private readonly ConfigService _config;
    private readonly WinArrowSnapService? _winArrow;
    private readonly NativeMethods.LowLevelKeyboardProc _captureProc;
    private readonly Dictionary<int, string> _registeredActionByHotkeyId = [];
    private readonly HashSet<string> _unavailableActions = [];
    private readonly HashSet<uint> _swallowedCaptureKeys = [];

    private HwndSource? _source;
    private IntPtr _hwnd;
    private IntPtr _captureHook;
    private string? _capturingActionId;
    private int _heldCaptureMods;
    private bool _captureWinMaskSent;
    private bool _disposed;

    public HotkeyService(
        LayoutController layouts,
        WindowSnapper snapper,
        BorderlessForceService borderless,
        MonitorService monitors,
        WinEventHub winEvents,
        ConfigService config,
        WinArrowSnapService? winArrow = null)
    {
        _layouts = layouts;
        _snapper = snapper;
        _borderless = borderless;
        _monitors = monitors;
        _winEvents = winEvents;
        _config = config;
        _winArrow = winArrow;
        _captureProc = OnCaptureKeyboardHook;
    }

    public event Action<string>? StatusChanged;

    /// <summary>Fired whenever native shortcut capture starts, updates held modifiers, or ends.</summary>
    public event Action<CaptureStateSnapshot>? CaptureStateChanged;

    /// <summary>Fired when a capture attempt finishes (saved, cleared, or failed with conflict/hint).</summary>
    public event Action<SetBindingResult>? CaptureCompleted;

    public sealed record CaptureStateSnapshot(
        string? ActionId,
        string[] HeldModifiers,
        string? Hint);

    public bool IsCapturing => _capturingActionId is not null;

    public string? CapturingActionId => _capturingActionId;

    public int UnavailableCount => _unavailableActions.Count;

    public IReadOnlyList<string> RegistrationFailures =>
        _unavailableActions
            .Select(id =>
            {
                var def = HotkeyCatalog.Find(id);
                var binding = HotkeyCatalog.Resolve(id, _config.Shortcuts);
                var label = def?.Label ?? id;
                return $"{HotkeyCatalog.FormatDisplay(binding)} ({label}) unavailable";
            })
            .ToList();

    public bool IsUnavailable(string actionId) =>
        _unavailableActions.Contains(actionId);

    public void Register(System.Windows.Window window)
    {
        var helper = new WindowInteropHelper(window);
        helper.EnsureHandle();
        _hwnd = helper.Handle;
        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);

        RegisterAllConfigured();
    }

    public void RefreshAfterResume()
    {
        if (_hwnd == IntPtr.Zero || _disposed)
        {
            return;
        }

        RegisterAllConfigured();
    }

    private void RegisterAllConfigured()
    {
        UnregisterAllFromOs();
        _unavailableActions.Clear();

        var shortcuts = _config.PrivilegedActionsTrusted
            ? _config.Shortcuts
            : new Dictionary<string, HotkeyBindingDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var action in HotkeyCatalog.Actions)
        {
            var binding = HotkeyCatalog.Resolve(action.Id, shortcuts);
            if (binding.VirtualKey <= 0)
            {
                continue;
            }

            if (!TryRegisterAction(action.Id, action.HotkeyId, binding))
            {
                _unavailableActions.Add(action.Id);
            }
        }
    }

    private void UnregisterAllFromOs()
    {
        if (_hwnd != IntPtr.Zero)
        {
            foreach (var id in _registeredActionByHotkeyId.Keys.ToList())
            {
                NativeMethods.UnregisterHotKey(_hwnd, id);
            }
        }

        _registeredActionByHotkeyId.Clear();
    }

    public sealed record BindingSnapshot(
        string Id,
        string Label,
        string Group,
        string[] Keys,
        string Display,
        bool Unavailable,
        bool IsCustom,
        bool IsDisabled);

    public IReadOnlyList<BindingSnapshot> GetBindingSnapshots()
    {
        var shortcuts = _config.Shortcuts;
        return HotkeyCatalog.Actions.Where(a => a.ShowInUi)
            .Select(action =>
            {
                var binding = HotkeyCatalog.Resolve(action.Id, shortcuts);
                var isDefault = HotkeyCatalog.IsDefaultBinding(action.Id, binding);
                return new BindingSnapshot(
                    action.Id,
                    action.Label,
                    action.Group,
                    HotkeyCatalog.DisplayParts(binding),
                    HotkeyCatalog.FormatDisplay(binding),
                    _unavailableActions.Contains(action.Id),
                    IsCustom: !isDefault,
                    IsDisabled: binding.VirtualKey <= 0);
            })
            .ToList();
    }

    public bool BeginCapture(string actionId)
    {
        if (_disposed || HotkeyCatalog.Find(actionId) is null)
        {
            return false;
        }

        StopCaptureHookOnly();

        // Temporarily release global OS hotkeys and pause Win+Arrow while recording so any
        // key chord (including Alt+Win+1 or Win+Z) is captured instead of executing!
        UnregisterAllFromOs();
        if (_winArrow is not null)
        {
            _winArrow.IsSuppressed = true;
        }

        _capturingActionId = actionId;
        _heldCaptureMods = 0;
        _captureWinMaskSent = false;
        _swallowedCaptureKeys.Clear();

        _captureHook = NativeMethods.SetWindowsHookEx(
            NativeMethods.WH_KEYBOARD_LL,
            _captureProc,
            NativeMethods.GetModuleHandle(null),
            0);

        if (_captureHook == IntPtr.Zero)
        {
            _capturingActionId = null;
            if (_winArrow is not null)
            {
                _winArrow.IsSuppressed = false;
            }

            RegisterAllConfigured();
            return false;
        }

        CaptureStateChanged?.Invoke(new CaptureStateSnapshot(actionId, [], null));
        return true;
    }

    public void CancelCapture()
    {
        if (_capturingActionId is null && _captureHook == IntPtr.Zero)
        {
            return;
        }

        StopCaptureAndRestoreHotkeys();
        CaptureStateChanged?.Invoke(new CaptureStateSnapshot(null, [], null));
    }

    private void StopCaptureHookOnly()
    {
        if (_captureHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_captureHook);
            _captureHook = IntPtr.Zero;
        }

        _heldCaptureMods = 0;
        _captureWinMaskSent = false;
    }

    private void StopCaptureAndRestoreHotkeys()
    {
        StopCaptureHookOnly();
        _capturingActionId = null;
        if (_winArrow is not null)
        {
            _winArrow.IsSuppressed = false;
        }

        RegisterAllConfigured();
    }

    private IntPtr OnCaptureKeyboardHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var msg = wParam.ToInt32();
            var info = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
            var injected = (info.flags & NativeMethods.LLKHF_INJECTED) != 0;

            if (!injected && TryProcessCaptureKey(msg, info.vkCode))
            {
                return (IntPtr)1;
            }
        }

        return NativeMethods.CallNextHookEx(_captureHook, nCode, wParam, lParam);
    }

    private bool TryProcessCaptureKey(int msg, uint vk)
    {
        var isDown = msg is NativeMethods.WM_KEYDOWN or NativeMethods.WM_SYSKEYDOWN;
        var isUp = msg is NativeMethods.WM_KEYUP or NativeMethods.WM_SYSKEYUP;
        if (!isDown && !isUp)
        {
            return false;
        }

        // Swallow matching KEYUP for any non-modifier key whose KEYDOWN we swallowed,
        // even after capture has already transitioned.
        if (isUp && _swallowedCaptureKeys.Remove(vk))
        {
            return true;
        }

        var actionId = _capturingActionId;
        if (actionId is null)
        {
            return false;
        }

        // Never swallow modifier key-down/key-up so OS modifier state never sticks!
        var modFlag = ModifierBitForVk(vk);
        if (modFlag != 0)
        {
            var prevMods = _heldCaptureMods;
            if (isDown)
            {
                _heldCaptureMods |= modFlag;
                if (modFlag == HotkeyCatalog.ModWin && !_captureWinMaskSent)
                {
                    _captureWinMaskSent = true;
                    WinArrowSnapService.SendStartMenuMaskKey();
                }
            }
            else
            {
                _heldCaptureMods &= ~modFlag;
                if ((_heldCaptureMods & HotkeyCatalog.ModWin) == 0)
                {
                    _captureWinMaskSent = false;
                }
            }

            if (_heldCaptureMods != prevMods)
            {
                var heldLabels = HotkeyCatalog.ModifierParts(_heldCaptureMods);
                DispatchUi(() =>
                {
                    if (_capturingActionId == actionId)
                    {
                        CaptureStateChanged?.Invoke(new CaptureStateSnapshot(actionId, heldLabels, null));
                    }
                });
            }

            return false;
        }

        if (!isDown)
        {
            return false;
        }

        // 1. Escape always cancels immediately regardless of DOM/window focus!
        if (vk == NativeMethods.VK_ESCAPE)
        {
            _swallowedCaptureKeys.Add(vk);
            DispatchUi(CancelCapture);
            return true;
        }

        var currentMods = ComputeEffectiveCaptureModifiers();

        // 2. Backspace / Delete (without modifiers) clears/disables the shortcut.
        if (currentMods == 0 && (vk == NativeMethods.VK_BACK || vk == NativeMethods.VK_DELETE))
        {
            _swallowedCaptureKeys.Add(vk);
            DispatchUi(() => CompleteCaptureWithBinding(actionId, 0, 0));
            return true;
        }

        // 3. Bare key without Ctrl/Alt/Shift/Win -> keep listening and show helpful inline prompt!
        if (currentMods == 0)
        {
            _swallowedCaptureKeys.Add(vk);
            DispatchUi(() =>
            {
                if (_capturingActionId == actionId)
                {
                    CaptureStateChanged?.Invoke(new CaptureStateSnapshot(
                        actionId,
                        [],
                        "Include Ctrl, Alt, Shift, or Win + a key (Esc cancels)"));
                }
            });
            return true;
        }

        if (!IsSupportedTriggerVk(vk))
        {
            return false;
        }

        // Prevent Win+<Key> from triggering Start Menu or Explorer shell shortcuts on release.
        if ((currentMods & HotkeyCatalog.ModWin) != 0)
        {
            WinArrowSnapService.SendStartMenuMaskKey();
        }

        _swallowedCaptureKeys.Add(vk);
        var capturedVk = (int)vk;
        DispatchUi(() => CompleteCaptureWithBinding(actionId, currentMods, capturedVk));
        return true;
    }

    private void CompleteCaptureWithBinding(string actionId, int modifiers, int virtualKey)
    {
        StopCaptureHookOnly();
        _capturingActionId = null;
        if (_winArrow is not null)
        {
            _winArrow.IsSuppressed = false;
        }

        var result = TrySetBindingCore(actionId, modifiers, virtualKey, reRegisterAll: true);
        CaptureStateChanged?.Invoke(new CaptureStateSnapshot(null, [], null));
        CaptureCompleted?.Invoke(result);
    }

    private int ComputeEffectiveCaptureModifiers()
    {
        var mods = _heldCaptureMods;
        if (NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL)
            || NativeMethods.IsKeyDown(NativeMethods.VK_LCONTROL)
            || NativeMethods.IsKeyDown(NativeMethods.VK_RCONTROL))
        {
            mods |= HotkeyCatalog.ModControl;
        }

        if (NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT)
            || NativeMethods.IsKeyDown(NativeMethods.VK_LSHIFT)
            || NativeMethods.IsKeyDown(NativeMethods.VK_RSHIFT))
        {
            mods |= HotkeyCatalog.ModShift;
        }

        if (NativeMethods.IsKeyDown(NativeMethods.VK_MENU)
            || NativeMethods.IsKeyDown(NativeMethods.VK_LMENU)
            || NativeMethods.IsKeyDown(NativeMethods.VK_RMENU))
        {
            mods |= HotkeyCatalog.ModAlt;
        }

        if (NativeMethods.IsKeyDown(NativeMethods.VK_LWIN)
            || NativeMethods.IsKeyDown(NativeMethods.VK_RWIN))
        {
            mods |= HotkeyCatalog.ModWin;
        }

        return mods;
    }

    private static int ModifierBitForVk(uint vk) => vk switch
    {
        NativeMethods.VK_CONTROL or NativeMethods.VK_LCONTROL or NativeMethods.VK_RCONTROL => HotkeyCatalog.ModControl,
        NativeMethods.VK_SHIFT or NativeMethods.VK_LSHIFT or NativeMethods.VK_RSHIFT => HotkeyCatalog.ModShift,
        NativeMethods.VK_MENU or NativeMethods.VK_LMENU or NativeMethods.VK_RMENU => HotkeyCatalog.ModAlt,
        NativeMethods.VK_LWIN or NativeMethods.VK_RWIN => HotkeyCatalog.ModWin,
        _ => 0,
    };

    private static bool IsSupportedTriggerVk(uint vk) => vk switch
    {
        >= 0x30 and <= 0x39 => true, // 0-9
        >= 0x41 and <= 0x5A => true, // A-Z
        >= 0x60 and <= 0x6F => true, // Numpad 0-9 and operators
        >= 0x70 and <= 0x87 => true, // F1-F24
        0x08 or 0x09 or 0x0D or 0x20 => true, // Backspace, Tab, Enter, Space
        >= 0x21 and <= 0x28 => true, // PgUp, PgDn, End, Home, Arrows
        0x2D or 0x2E => true, // Ins, Del
        >= 0xBA and <= 0xC0 => true, // ; = , - . / `
        >= 0xDB and <= 0xDE => true, // [ \ ] '
        _ => false,
    };

    private static void DispatchUi(Action callback)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            callback();
            return;
        }

        _ = dispatcher.BeginInvoke(DispatcherPriority.Input, callback);
    }

    public sealed record SetBindingResult(bool Success, string? Message);

    public SetBindingResult ResetToDefault(string actionId)
    {
        var action = HotkeyCatalog.Find(actionId);
        if (action is null)
        {
            return new SetBindingResult(false, "Unknown shortcut.");
        }

        if (_capturingActionId is not null)
        {
            CancelCapture();
        }

        _config.UpdateShortcut(actionId, null);
        RegisterAllConfigured();

        var defBinding = HotkeyCatalog.DefaultFor(actionId);
        var display = HotkeyCatalog.FormatDisplay(defBinding);
        if (_unavailableActions.Contains(actionId))
        {
            return new SetBindingResult(false, $"Restored default {display}, but another app is currently using it.");
        }

        return new SetBindingResult(true, $"Reset “{action.Label}” to {display}.");
    }

    public SetBindingResult TrySetBinding(string actionId, int modifiers, int virtualKey)
    {
        if (_capturingActionId is not null)
        {
            StopCaptureHookOnly();
            _capturingActionId = null;
            if (_winArrow is not null)
            {
                _winArrow.IsSuppressed = false;
            }
        }

        return TrySetBindingCore(actionId, modifiers, virtualKey, reRegisterAll: true);
    }

    private SetBindingResult TrySetBindingCore(string actionId, int modifiers, int virtualKey, bool reRegisterAll)
    {
        var action = HotkeyCatalog.Find(actionId);
        if (action is null)
        {
            if (reRegisterAll)
            {
                RegisterAllConfigured();
            }

            return new SetBindingResult(false, "Unknown shortcut.");
        }

        // Disable / clear shortcut
        if (virtualKey <= 0)
        {
            UnregisterAction(actionId);
            _config.UpdateShortcut(actionId, new HotkeyBindingDto { Modifiers = 0, VirtualKey = 0 });
            if (reRegisterAll)
            {
                RegisterAllConfigured();
            }

            _unavailableActions.Remove(actionId);
            return new SetBindingResult(true, $"Disabled shortcut for “{action.Label}”.");
        }

        var normalizedMods = HotkeyCatalog.NormalizeModifiers(modifiers);
        if (normalizedMods == 0)
        {
            if (reRegisterAll)
            {
                RegisterAllConfigured();
            }

            return new SetBindingResult(false, "Include at least Ctrl, Shift, Alt, or Win.");
        }

        // Check if another Latch action already uses this exact combination
        var currentShortcuts = _config.Shortcuts;
        var duplicateAction = HotkeyCatalog.Actions.FirstOrDefault(other =>
        {
            if (string.Equals(other.Id, action.Id, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var otherBinding = HotkeyCatalog.Resolve(other.Id, currentShortcuts);
            return otherBinding.VirtualKey == virtualKey
                   && HotkeyCatalog.NormalizeModifiers(otherBinding.Modifiers) == normalizedMods;
        });

        var formatted = HotkeyCatalog.FormatDisplay(normalizedMods, virtualKey);
        if (duplicateAction is not null)
        {
            if (reRegisterAll)
            {
                RegisterAllConfigured();
            }

            return new SetBindingResult(
                false,
                $"{formatted} is already used by “{duplicateAction.Label}”.");
        }

        var binding = new HotkeyBindingDto
        {
            Modifiers = normalizedMods,
            VirtualKey = virtualKey,
        };

        // Test if OS accepts the hotkey before persisting over the user's working shortcut!
        if (!reRegisterAll)
        {
            UnregisterAction(actionId);
        }

        if (_hwnd != IntPtr.Zero && NativeMethods.RegisterHotKey(_hwnd, action.HotkeyId, binding.Modifiers, binding.VirtualKey))
        {
            NativeMethods.UnregisterHotKey(_hwnd, action.HotkeyId);
            _config.UpdateShortcut(actionId, binding);
            RegisterAllConfigured();
            return new SetBindingResult(true, $"Shortcut set to {formatted}.");
        }

        // Reserved by Windows or another running app — restore previous working hotkeys intact!
        RegisterAllConfigured();
        return new SetBindingResult(
            false,
            $"{formatted} is reserved by Windows or another app — kept your previous shortcut.");
    }

    private bool TryRegisterAction(string actionId, int hotkeyId, HotkeyBindingDto binding)
    {
        if (_hwnd == IntPtr.Zero || binding.VirtualKey <= 0)
        {
            return false;
        }

        if (NativeMethods.RegisterHotKey(_hwnd, hotkeyId, binding.Modifiers, binding.VirtualKey))
        {
            _registeredActionByHotkeyId[hotkeyId] = actionId;
            return true;
        }

        return false;
    }

    private void UnregisterAction(string actionId)
    {
        var action = HotkeyCatalog.Find(actionId);
        if (action is null || _hwnd == IntPtr.Zero)
        {
            return;
        }

        if (_registeredActionByHotkeyId.Remove(action.HotkeyId, out _))
        {
            NativeMethods.UnregisterHotKey(_hwnd, action.HotkeyId);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg is NativeMethods.WM_DISPLAYCHANGE or NativeMethods.WM_SETTINGCHANGE)
        {
            LatchLog.Info("Display or system setting change; refreshing monitors.");
            _monitors.Invalidate();
            return IntPtr.Zero;
        }

        if (msg != NativeMethods.WM_HOTKEY || IsCapturing)
        {
            return IntPtr.Zero;
        }

        var id = wParam.ToInt32();
        if (id is > HotkeyZoneBase and <= HotkeyZoneBase + 9)
        {
            var zoneIdx = id - HotkeyZoneBase - 1;
            var foreground = NativeMethods.GetForegroundWindow();
            var target = WindowSnapper.IsLatchMainWindow(foreground)
                ? WindowPlacement.GetRoot(foreground)
                : _snapper.ResolveTargetHwnd(_winEvents.LastExternalForeground);
            if (_snapper.TrySnapOrForceToZoneIndex(target, zoneIdx, _borderless))
            {
                StatusChanged?.Invoke($"Latched window to Zone {zoneIdx + 1}.");
            }

            handled = true;
            return IntPtr.Zero;
        }

        switch (id)
        {
            case HotkeyHighlight:
                _layouts.HighlightActive();
                handled = true;
                break;
            case HotkeyCycle:
                _layouts.CycleAndFlash(direction: 1);
                handled = true;
                break;
            case HotkeyCyclePrevious:
                _layouts.CycleAndFlash(direction: -1);
                handled = true;
                break;
            case HotkeySnap:
            {
                var targetHwnd = _snapper.ResolveTargetHwnd(_winEvents.LastExternalForeground);
                if (targetHwnd != IntPtr.Zero
                    && BorderlessForceService.LooksSoftResistant(targetHwnd)
                    && !WindowSnapper.IsLatchMainWindow(targetHwnd))
                {
                    _borderless.TryForceWindow(targetHwnd, null, zoneIndex: null, monitorOverride: null);
                }
                else
                {
                    _snapper.TrySnapForegroundToCursorRegion(_winEvents.LastExternalForeground);
                }

                handled = true;
                break;
            }
            case HotkeyAspect:
                _layouts.ApplyAspectAwareColumns();
                handled = true;
                break;
            case HotkeyCenter:
                if (_snapper.TryCenterFocused(_winEvents.LastExternalForeground))
                {
                    StatusChanged?.Invoke("Centered window.");
                }

                handled = true;
                break;
            case HotkeyExpand:
                if (_snapper.TryExpandFocused(_borderless, _winEvents.LastExternalForeground))
                {
                    StatusChanged?.Invoke("Expanded into neighboring zone.");
                }

                handled = true;
                break;
            case HotkeyContract:
                if (_snapper.TryContractFocused(_borderless, _winEvents.LastExternalForeground))
                {
                    StatusChanged?.Invoke("Contracted to zone.");
                }

                handled = true;
                break;
            case HotkeySwap:
                if (_snapper.TrySwapWithNeighbor(_borderless, _winEvents.LastExternalForeground))
                {
                    StatusChanged?.Invoke("Swapped with neighbor.");
                }

                handled = true;
                break;
            case HotkeyZoneCycle:
                _snapper.TryCycleFocusInZone(_winEvents.LastExternalForeground);
                handled = true;
                break;
            case HotkeyMonitorNext:
                if (_snapper.TryThrowToMonitor(1, _borderless, _winEvents.LastExternalForeground))
                {
                    StatusChanged?.Invoke("Moved window to next monitor.");
                }

                handled = true;
                break;
            case HotkeyMonitorPrev:
                if (_snapper.TryThrowToMonitor(-1, _borderless, _winEvents.LastExternalForeground))
                {
                    StatusChanged?.Invoke("Moved window to previous monitor.");
                }

                handled = true;
                break;
            case HotkeyShowLatch:
                ShowLatchMainWindow();
                handled = true;
                break;
            case HotkeyTileAll:
            {
                var placed = _snapper.TryTileAllOnMonitor(null, _borderless);
                StatusChanged?.Invoke(placed > 0
                    ? $"Tiled {placed} window(s) into zones."
                    : "No windows to tile on this monitor.");
                handled = true;
                break;
            }
            case HotkeyAlwaysOnTop:
                if (_snapper.TryToggleAlwaysOnTop(_winEvents.LastExternalForeground))
                {
                    StatusChanged?.Invoke("Toggled always-on-top.");
                }

                handled = true;
                break;
            case HotkeyOpacityDown:
                if (_snapper.TryAdjustOpacity(-20, _winEvents.LastExternalForeground))
                {
                    StatusChanged?.Invoke("Decreased window opacity.");
                }

                handled = true;
                break;
            case HotkeyOpacityUp:
                if (_snapper.TryAdjustOpacity(20, _winEvents.LastExternalForeground))
                {
                    StatusChanged?.Invoke("Increased window opacity.");
                }

                handled = true;
                break;
            case HotkeySnapUndo:
                if (_snapper.TryUndoLastPlacement())
                {
                    StatusChanged?.Invoke("Undid last snap.");
                }
                else
                {
                    StatusChanged?.Invoke("Nothing to undo.");
                }

                handled = true;
                break;
            case HotkeyForceBorderless:
                _borderless.TryForceForeground(fallbackExternalHwnd: _winEvents.LastExternalForeground);
                handled = true;
                break;
            case HotkeyUnpin:
                if (_snapper.TryUnlatchActiveOrPinned(_borderless, _winEvents.LastExternalForeground, out var unlatchMsg))
                {
                    StatusChanged?.Invoke(unlatchMsg);
                }

                handled = true;
                break;
            case HotkeyPinToggle:
                _borderless.TogglePinForeground(_winEvents.LastExternalForeground);
                handled = true;
                break;
            case HotkeyEditRegions:
                _layouts.OpenRegionEditor();
                handled = true;
                break;
            default:
                break;
        }

        return IntPtr.Zero;
    }

    private static void ShowLatchMainWindow()
    {
        var main = System.Windows.Application.Current?.Windows.OfType<MainWindow>().FirstOrDefault()
                   ?? System.Windows.Application.Current?.MainWindow as MainWindow;
        main?.RestoreAndActivateFromTray();
    }

    public void Dispose()
    {
        _disposed = true;
        StopCaptureHookOnly();
        _capturingActionId = null;
        if (_winArrow is not null)
        {
            _winArrow.IsSuppressed = false;
        }

        UnregisterAllFromOs();
        _source?.RemoveHook(WndProc);
        _source = null;
    }
}
