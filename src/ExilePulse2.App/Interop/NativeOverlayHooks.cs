using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using ExilePulse2.Core.Services;

namespace ExilePulse2.App.Interop;

public sealed class NativeOverlayHooks : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;
    private const int WM_QUIT = 0x0012;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_MOUSEWHEEL = 0x020A;
    private const uint PM_NOREMOVE = 0x0000;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    private const uint LLKHF_INJECTED = 0x00000010;
    private static readonly UIntPtr InjectedTag = new(0x45503250); // "EP2P"

    private const int VK_SHIFT = 0x10;
    private const int VK_LSHIFT = 0xA0;
    private const int VK_RSHIFT = 0xA1;
    private const int VK_CONTROL = 0x11;
    private const int VK_LCONTROL = 0xA2;
    private const int VK_RCONTROL = 0xA3;
    private const int VK_MENU = 0x12; // Alt
    private const int VK_LMENU = 0xA4;
    private const int VK_RMENU = 0xA5;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_RETURN = 0x0D;
    private const int VK_SPACE = 0x20;
    private const int VK_LEFT = 0x25;
    private const int VK_RIGHT = 0x27;
    private const int VK_C = 0x43;
    private const int VK_D = 0x44;
    private const int VK_T = 0x54;
    private const int VK_W = 0x57;
    private const int VK_F5 = 0x74;
    private const int VK_F6 = 0x75;

    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;
    private const uint MAPVK_VK_TO_VSC = 0;

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
    private const uint SWP_NOACTIVATE = 0x0010;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    private const int VK_LBUTTON = 0x01;
    private const int VK_RBUTTON = 0x02;
    private const int VK_MBUTTON = 0x04;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    // 40-byte x64 Win32 INPUT struct (MUST match sizeof(INPUT) == 40 on x64 or SendInput returns ERROR_INVALID_PARAMETER!)
    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion u;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref MSG lpMsg);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostThreadMessageW(uint idThread, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, System.Text.StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    private readonly LowLevelKeyboardProc _hookDelegate;
    private readonly LowLevelMouseProc _mouseHookDelegate;
    private readonly HotkeyRepeatGuard _repeatGuard = new();
    private IntPtr _hookHandle = IntPtr.Zero;
    private IntPtr _mouseHookHandle = IntPtr.Zero;
    private IntPtr _lastForegroundHwnd = IntPtr.Zero;
    private Thread? _hookThread;
    private volatile uint _hookThreadId;
    private System.Windows.Threading.Dispatcher? _uiDispatcher;
    private volatile bool _disposed;

    // Zero-allocation foreground HWND cache so 1000–8000Hz hooks never call Process.GetProcessById (NtQuerySystemInformation)
    private static IntPtr s_cachedFgHwnd;
    private static volatile bool s_cachedFgIsPoe2;

    private volatile bool _physicalLCtrlDown;
    private volatile bool _physicalRCtrlDown;
    private volatile bool _physicalLAltDown;
    private volatile bool _physicalRAltDown;
    private volatile bool _physicalLShiftDown;
    private volatile bool _physicalRShiftDown;
    private volatile int _injectedCtrlDepth;

    public Func<bool> AllowCtrlDOutsideGame { get; set; } = () => false;
    public Func<bool> IsOverlayOpen { get; set; } = () => false;
    public Func<bool> IsOverlayPinned { get; set; } = () => false;
    public Func<bool> IsRitualOverlayOpen { get; set; } = () => false;
    public Func<bool> EnableCtrlWheelStashScroll { get; set; } = () => true;
    public Func<bool> EnableHideoutCommand { get; set; } = () => true;

    public event Action<bool>? PriceCheckTriggered; // bool = forcePinned
    public event Action? RitualScanTriggered;
    public event Action<POINT>? LeftMouseClickedInGame;
    public event Action? ToggleDashboardRequested;
    public event Action? OpenWikiRequested;
    public event Action? OpenTradeBrowserRequested;
    public event Action? EscapeRequested;
    public event Action? HideoutRequested;

    public NativeOverlayHooks()
    {
        _hookDelegate = HookCallback;
        _mouseHookDelegate = MouseHookCallback;
    }

    public void Install()
    {
        if (_hookThread != null || _disposed)
            return;

        _uiDispatcher = System.Windows.Application.Current?.Dispatcher;

        // CRITICAL FOR 1000Hz–8000Hz GAMING MICE (e.g. Razer Basilisk V3 Pro 35K):
        // Never host WH_MOUSE_LL / WH_KEYBOARD_LL on the WPF UI thread! Windows synchronously waits for the
        // hook-owning thread on every mouse packet before moving the cursor. Running hooks on an isolated
        // Highest-priority Win32 GetMessageW pump guarantees zero cursor stalls even during heavy WPF UI work.
        using var ready = new ManualResetEventSlim(false);
        _hookThread = new Thread(() => RunDedicatedHookPump(ready))
        {
            Name = "ExilePulse2-LowLevelInputHooks",
            IsBackground = true,
            Priority = ThreadPriority.Highest
        };
        _hookThread.SetApartmentState(ApartmentState.MTA);
        _hookThread.Start();
        ready.Wait(TimeSpan.FromSeconds(2));
    }

    private void RunDedicatedHookPump(ManualResetEventSlim ready)
    {
        // Force Win32 thread message queue creation before recording thread ID
        _ = PeekMessageW(out _, IntPtr.Zero, 0, 0, PM_NOREMOVE);
        _hookThreadId = GetCurrentThreadId();

        IntPtr modHandle;
        using (var curProcess = Process.GetCurrentProcess())
        using (var curModule = curProcess.MainModule)
        {
            modHandle = GetModuleHandle(curModule?.ModuleName);
        }

        _hookHandle = SetWindowsHookEx(WH_KEYBOARD_LL, _hookDelegate, modHandle, 0);
        _mouseHookHandle = SetWindowsHookExMouse(WH_MOUSE_LL, _mouseHookDelegate, modHandle, 0);
        ready.Set();

        try
        {
            while (!_disposed && GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
        finally
        {
            if (_hookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookHandle);
                _hookHandle = IntPtr.Zero;
            }
            if (_mouseHookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_mouseHookHandle);
                _mouseHookHandle = IntPtr.Zero;
            }
        }
    }

    private void DispatchToUi(Action action)
    {
        var disp = _uiDispatcher ?? System.Windows.Application.Current?.Dispatcher;
        disp?.BeginInvoke(action);
    }

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookEx", SetLastError = true)]
    private static extern IntPtr SetWindowsHookExMouse(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var msg = (int)wParam;
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            var vk = (int)info.vkCode;
            var isKeyDown = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
            var isKeyUp = msg == WM_KEYUP || msg == WM_SYSKEYUP;
            var isInjected = (info.flags & LLKHF_INJECTED) != 0 || info.dwExtraInfo == InjectedTag;

            var fg = GetForegroundWindow();
            if (fg != _lastForegroundHwnd)
            {
                _lastForegroundHwnd = fg;
                _repeatGuard.Reset();
                ReconcileModifierStatesFromOs();
            }

            if (!isInjected && (isKeyDown || isKeyUp))
            {
                switch (vk)
                {
                    case VK_LCONTROL:
                        _physicalLCtrlDown = isKeyDown;
                        break;
                    case VK_RCONTROL:
                        _physicalRCtrlDown = isKeyDown;
                        break;
                    case VK_CONTROL:
                        if (!isKeyDown)
                        {
                            _physicalLCtrlDown = false;
                            _physicalRCtrlDown = false;
                        }
                        else
                        {
                            _physicalLCtrlDown = true;
                        }
                        break;
                    case VK_LMENU:
                        _physicalLAltDown = isKeyDown;
                        break;
                    case VK_RMENU:
                        _physicalRAltDown = isKeyDown;
                        break;
                    case VK_MENU:
                        if (!isKeyDown)
                        {
                            _physicalLAltDown = false;
                            _physicalRAltDown = false;
                        }
                        else
                        {
                            _physicalLAltDown = true;
                        }
                        break;
                    case VK_LSHIFT:
                        _physicalLShiftDown = isKeyDown;
                        break;
                    case VK_RSHIFT:
                        _physicalRShiftDown = isKeyDown;
                        break;
                    case VK_SHIFT:
                        if (!isKeyDown)
                        {
                            _physicalLShiftDown = false;
                            _physicalRShiftDown = false;
                        }
                        else
                        {
                            _physicalLShiftDown = true;
                        }
                        break;
                }
            }

            if (!isInjected && vk is VK_D or VK_SPACE or VK_W or VK_T or VK_ESCAPE or VK_F5 or VK_F6)
            {
                if (isKeyUp)
                {
                    _repeatGuard.TryBeginPress(vk, isKeyDown: false);
                }
                else if (isKeyDown)
                {
                    var ctrl = IsCtrlPhysicallyHeld();
                    var alt = IsAltPhysicallyHeld();
                    var shift = IsShiftPhysicallyHeld();

                    if (vk == VK_D && ctrl && shift && !alt)
                    {
                        if (IsPoe2Foreground() || AllowCtrlDOutsideGame())
                        {
                            if (_repeatGuard.TryBeginPress(vk, isKeyDown: true))
                                DispatchToUi(() => RitualScanTriggered?.Invoke());
                            return (IntPtr)1;
                        }
                    }

                    if (vk == VK_F6 && !ctrl && !alt && !shift && IsPoe2Foreground())
                    {
                        if (_repeatGuard.TryBeginPress(vk, isKeyDown: true))
                            DispatchToUi(() => RitualScanTriggered?.Invoke());
                        return (IntPtr)1;
                    }

                    if (vk == VK_D && ctrl && alt && !shift)
                    {
                        if (_repeatGuard.TryBeginPress(vk, isKeyDown: true))
                            DispatchToUi(() => PriceCheckTriggered?.Invoke(true));
                        return (IntPtr)1;
                    }

                    if (vk == VK_D && ctrl && !alt && !shift)
                    {
                        if (IsPoe2Foreground() || AllowCtrlDOutsideGame())
                        {
                            if (_repeatGuard.TryBeginPress(vk, isKeyDown: true))
                                DispatchToUi(() => PriceCheckTriggered?.Invoke(false));
                            return (IntPtr)1;
                        }
                    }

                    if (vk == VK_SPACE && shift && !ctrl && !alt)
                    {
                        if (_repeatGuard.TryBeginPress(vk, isKeyDown: true))
                            DispatchToUi(() => ToggleDashboardRequested?.Invoke());
                        return (IntPtr)1;
                    }

                    if (vk == VK_W && alt && !ctrl && !shift && (IsOverlayOpen() || IsPoe2Foreground()))
                    {
                        if (_repeatGuard.TryBeginPress(vk, isKeyDown: true))
                            DispatchToUi(() => OpenWikiRequested?.Invoke());
                        return (IntPtr)1;
                    }

                    if (vk == VK_T && alt && !ctrl && !shift && IsOverlayOpen())
                    {
                        if (_repeatGuard.TryBeginPress(vk, isKeyDown: true))
                            DispatchToUi(() => OpenTradeBrowserRequested?.Invoke());
                        return (IntPtr)1;
                    }

                    if (vk == VK_ESCAPE && !ctrl && !alt && !shift)
                    {
                        if (IsOverlayOpen() && !IsOverlayPinned())
                        {
                            if (_repeatGuard.TryBeginPress(vk, isKeyDown: true))
                                DispatchToUi(() => EscapeRequested?.Invoke());
                            return (IntPtr)1;
                        }

                        if (IsRitualOverlayOpen())
                        {
                            // Pass Esc through to PoE 2 so both the in-game Ritual window and our HUD close together
                            DispatchToUi(() => EscapeRequested?.Invoke());
                        }
                    }

                    if (vk == VK_F5 && !ctrl && !alt && !shift && EnableHideoutCommand() && IsPoe2Foreground() && !IsOverlayOpen())
                    {
                        if (_repeatGuard.TryBeginPress(vk, isKeyDown: true))
                            DispatchToUi(() => HideoutRequested?.Invoke());
                        return (IntPtr)1;
                    }
                }
            }
        }

        return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        // Ultra-fast O(1) bypass for 1000Hz–8000Hz WM_MOUSEMOVE packets: 2 integer checks, zero marshaling, zero allocations
        var msg = (int)wParam;
        if (nCode < 0 || (msg != WM_MOUSEWHEEL && msg != WM_LBUTTONDOWN))
            return CallNextHookEx(_mouseHookHandle, nCode, wParam, lParam);

        if (msg == WM_LBUTTONDOWN)
        {
            if (IsRitualOverlayOpen() && IsPoe2Foreground())
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                var pt = info.pt;
                DispatchToUi(() => LeftMouseClickedInGame?.Invoke(pt));
            }
        }
        else // msg == WM_MOUSEWHEEL
        {
            if (IsCtrlPhysicallyHeld() && EnableCtrlWheelStashScroll() && !IsOverlayOpen() && IsPoe2Foreground())
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                var delta = unchecked((short)((info.mouseData >> 16) & 0xFFFF));
                if (delta != 0)
                {
                    var key = (ushort)(delta > 0 ? VK_LEFT : VK_RIGHT);
                    _ = SendInput(2, [MakeKeyInput(key, false, extended: true), MakeKeyInput(key, true, extended: true)], Marshal.SizeOf<INPUT>());
                    return (IntPtr)1;
                }
            }
        }

        return CallNextHookEx(_mouseHookHandle, nCode, wParam, lParam);
    }

    public static bool IsPoe2Foreground()
    {
        var hWnd = GetForegroundWindow();
        if (hWnd == IntPtr.Zero)
            return false;

        // Fast lock-free HWND cache hit (99.999% of checks while in-game: 0 syscalls, 0 allocations)
        if (hWnd == Volatile.Read(ref s_cachedFgHwnd))
            return s_cachedFgIsPoe2;

        try
        {
            _ = GetWindowThreadProcessId(hWnd, out var pid);
            if (pid == 0)
                return false;

            var isPoe = false;
            var hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc != IntPtr.Zero)
            {
                try
                {
                    var sb = new System.Text.StringBuilder(260);
                    var len = sb.Capacity;
                    if (QueryFullProcessImageNameW(hProc, 0, sb, ref len) && len > 0)
                    {
                        var path = sb.ToString(0, len);
                        var slash = Math.Max(path.LastIndexOf('\\'), path.LastIndexOf('/'));
                        var exe = slash >= 0 ? path.AsSpan(slash + 1) : path.AsSpan();
                        isPoe = exe.StartsWith("PathOfExile", StringComparison.OrdinalIgnoreCase);
                    }
                }
                finally
                {
                    _ = CloseHandle(hProc);
                }
            }

            s_cachedFgIsPoe2 = isPoe;
            Volatile.Write(ref s_cachedFgHwnd, hWnd);
            return isPoe;
        }
        catch
        {
            return false;
        }
    }

    public static POINT GetCursorScreenPosition()
    {
        GetCursorPos(out var pt);
        return pt;
    }

    public sealed record CopyAttemptResult(bool InGame, bool CopiedFresh, string? Text);

    public async Task<CopyAttemptResult> CopyItemFromGameOrClipboardAsync(bool fromGameOnly)
    {
        var inGame = IsPoe2Foreground();
        if (!inGame)
        {
            if (fromGameOnly)
                return new CopyAttemptResult(false, false, null);
            return new CopyAttemptResult(false, true, ReadClipboardTextSafe());
        }

        // Re-evaluate live physical Ctrl/Alt/Shift right before SendInput (after any overlay hide delay)
        ReconcileModifierStatesFromOs();
        var plan = ClipboardCopyPlan.Create(
            physicalCtrlHeld: IsCtrlPhysicallyHeld(),
            physicalAltHeld: IsAltPhysicallyHeld(),
            physicalShiftHeld: IsShiftPhysicallyHeld());

        // Release Alt / Shift cleanly BEFORE copying so PoE 2 never receives Alt+Ctrl+C or Shift+Ctrl+C
        var modReleases = new List<INPUT>(4);
        if (plan.ReleaseAlt)
        {
            modReleases.Add(MakeKeyInput(VK_LMENU, keyUp: true));
            modReleases.Add(MakeKeyInput(VK_RMENU, keyUp: true, extended: true));
        }
        if (plan.ReleaseShift)
        {
            modReleases.Add(MakeKeyInput(VK_LSHIFT, keyUp: true));
            modReleases.Add(MakeKeyInput(VK_RSHIFT, keyUp: true));
        }
        if (modReleases.Count > 0)
        {
            _ = SendInput((uint)modReleases.Count, modReleases.ToArray(), Marshal.SizeOf<INPUT>());
            await Task.Delay(12);
        }

        // Re-check live physical Ctrl state immediately before injecting Ctrl+C
        ReconcileModifierStatesFromOs();
        plan = ClipboardCopyPlan.Create(
            physicalCtrlHeld: IsCtrlPhysicallyHeld(),
            physicalAltHeld: false,
            physicalShiftHeld: false);

        var seqBefore = GetClipboardSequenceNumber();
        var injectedCtrlDown = false;

        try
        {
            if (plan.InjectCtrlDown)
            {
                Interlocked.Increment(ref _injectedCtrlDepth);
                _ = SendInput(1, [MakeKeyInput(VK_LCONTROL, keyUp: false)], Marshal.SizeOf<INPUT>());
                injectedCtrlDown = true;
                await Task.Delay(10);
            }

            _ = SendInput(1, [MakeKeyInput(VK_C, keyUp: false)], Marshal.SizeOf<INPUT>());
            await Task.Delay(26);

            _ = SendInput(1, [MakeKeyInput(VK_C, keyUp: true)], Marshal.SizeOf<INPUT>());
            await Task.Delay(6);
        }
        finally
        {
            if (injectedCtrlDown)
            {
                _ = SendInput(1, [MakeKeyInput(VK_LCONTROL, keyUp: true)], Marshal.SizeOf<INPUT>());
                Interlocked.Decrement(ref _injectedCtrlDepth);
            }
        }

        var sw = Stopwatch.StartNew();
        var copiedFresh = false;
        while (sw.ElapsedMilliseconds < 320)
        {
            if (GetClipboardSequenceNumber() != seqBefore)
            {
                copiedFresh = true;
                break;
            }
            await Task.Delay(4);
        }

        if (!copiedFresh)
        {
            // Never return a stale previous clipboard item when PoE 2 did not copy anything under cursor!
            return new CopyAttemptResult(true, false, null);
        }

        await Task.Delay(6);
        return new CopyAttemptResult(true, true, ReadClipboardTextSafe());
    }

    public static bool TryGetForegroundWindowBounds(out System.Drawing.Rectangle bounds)
    {
        bounds = System.Drawing.Rectangle.Empty;
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
            return false;

        var hasDwm = DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var dwm, Marshal.SizeOf<RECT>()) == 0 &&
                     dwm.Right - dwm.Left > 0 && dwm.Bottom - dwm.Top > 0;

        if (GetClientRect(hwnd, out var client))
        {
            var cw = client.Right - client.Left;
            var ch = client.Bottom - client.Top;
            var pt = new POINT { X = client.Left, Y = client.Top };
            if (ClientToScreen(hwnd, ref pt) && cw > 0 && ch > 0)
            {
                // If DXGI Fullscreen Swapchain scaling stretches a smaller render buffer (e.g. 2560x1440 2K) across a larger
                // physical display (e.g. 3840x2160 4K), DWM extended frame bounds reflects the real desktop pixels seen by CopyFromScreen & SetCursorPos.
                if (hasDwm &&
                    (dwm.Right - dwm.Left) > cw + 120 &&
                    (dwm.Bottom - dwm.Top) > ch + 120)
                {
                    bounds = new System.Drawing.Rectangle(dwm.Left, dwm.Top, dwm.Right - dwm.Left, dwm.Bottom - dwm.Top);
                    return true;
                }

                bounds = new System.Drawing.Rectangle(pt.X, pt.Y, cw, ch);
                return true;
            }
        }

        if (hasDwm)
        {
            bounds = new System.Drawing.Rectangle(dwm.Left, dwm.Top, dwm.Right - dwm.Left, dwm.Bottom - dwm.Top);
            return true;
        }

        if (GetWindowRect(hwnd, out var win) && win.Right - win.Left > 0 && win.Bottom - win.Top > 0)
        {
            bounds = new System.Drawing.Rectangle(win.Left, win.Top, win.Right - win.Left, win.Bottom - win.Top);
            return true;
        }

        return false;
    }

    public static string? ReadClipboardTextSafe()
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                if (System.Windows.Clipboard.ContainsText())
                    return System.Windows.Clipboard.GetText();
                return null;
            }
            catch
            {
                Thread.Sleep(5);
            }
        }
        return null;
    }

    public static void SetCursorScreenPosition(int x, int y)
    {
        _ = SetCursorPos(x, y);
        // Nudge Win32/DX12/Vulkan mouse input stream with a 0-delta hardware move packet so PoE 2 updates UI hover immediately!
        var nudge = new INPUT
        {
            type = INPUT_MOUSE,
            u = new InputUnion
            {
                mi = new MOUSEINPUT
                {
                    dx = 0,
                    dy = 0,
                    mouseData = 0,
                    dwFlags = MOUSEEVENTF_MOVE,
                    time = 0,
                    dwExtraInfo = InjectedTag
                }
            }
        };
        _ = SendInput(1, [nudge], Marshal.SizeOf<INPUT>());
    }

    public async Task<string?> MoveAndCopyItemFastAsync(int screenX, int screenY, CancellationToken ct)
    {
        if (ct.IsCancellationRequested ||
            !IsPoe2Foreground() ||
            IsAnyMouseButtonDown() ||
            (GetAsyncKeyState(VK_ESCAPE) & 0x8000) != 0)
        {
            throw new OperationCanceledException();
        }

        SetCursorScreenPosition(screenX, screenY);
        await Task.Delay(26, ct);

        var cur = GetCursorScreenPosition();
        if (Math.Abs(cur.X - screenX) > 75 || Math.Abs(cur.Y - screenY) > 75)
            throw new OperationCanceledException();

        ReconcileModifierStatesFromOs();
        var prePlan = ClipboardCopyPlan.Create(
            physicalCtrlHeld: IsCtrlPhysicallyHeld(),
            physicalAltHeld: IsAltPhysicallyHeld(),
            physicalShiftHeld: IsShiftPhysicallyHeld());

        var modReleases = new List<INPUT>(4);
        if (prePlan.ReleaseAlt)
        {
            modReleases.Add(MakeKeyInput(VK_LMENU, keyUp: true));
            modReleases.Add(MakeKeyInput(VK_RMENU, keyUp: true, extended: true));
        }
        if (prePlan.ReleaseShift)
        {
            modReleases.Add(MakeKeyInput(VK_LSHIFT, keyUp: true));
            modReleases.Add(MakeKeyInput(VK_RSHIFT, keyUp: true));
        }
        if (modReleases.Count > 0)
        {
            _ = SendInput((uint)modReleases.Count, modReleases.ToArray(), Marshal.SizeOf<INPUT>());
            await Task.Delay(8, ct);
        }

        for (var copyTry = 0; copyTry < 2; copyTry++)
        {
            if (copyTry > 0)
            {
                SetCursorScreenPosition(screenX, screenY);
                await Task.Delay(22, ct);
            }

            ReconcileModifierStatesFromOs();
            var plan = ClipboardCopyPlan.Create(
                physicalCtrlHeld: IsCtrlPhysicallyHeld(),
                physicalAltHeld: false,
                physicalShiftHeld: false);

            var seqBefore = GetClipboardSequenceNumber();
            var injectedCtrlDown = false;
            try
            {
                if (plan.InjectCtrlDown)
                {
                    Interlocked.Increment(ref _injectedCtrlDepth);
                    _ = SendInput(1, [MakeKeyInput(VK_LCONTROL, keyUp: false)], Marshal.SizeOf<INPUT>());
                    injectedCtrlDown = true;
                    await Task.Delay(6, ct);
                }

                _ = SendInput(1, [MakeKeyInput(VK_C, keyUp: false)], Marshal.SizeOf<INPUT>());
                await Task.Delay(12, ct);
                _ = SendInput(1, [MakeKeyInput(VK_C, keyUp: true)], Marshal.SizeOf<INPUT>());
            }
            finally
            {
                // Always pair injected VK_LCONTROL keyDown 1:1 with keyUp — NEVER gate on GetAsyncKeyState,
                // because our own injected keyDown sets GetAsyncKeyState(VK_LCONTROL) = 0x8000!
                if (injectedCtrlDown)
                {
                    _ = SendInput(1, [MakeKeyInput(VK_LCONTROL, keyUp: true)], Marshal.SizeOf<INPUT>());
                    Interlocked.Decrement(ref _injectedCtrlDepth);
                }
            }

            var sw = Stopwatch.StartNew();
            var copiedFresh = false;
            while (sw.ElapsedMilliseconds < 70)
            {
                if (GetClipboardSequenceNumber() != seqBefore)
                {
                    copiedFresh = true;
                    break;
                }
                await Task.Delay(3, ct);
            }

            if (copiedFresh)
            {
                await Task.Delay(4, ct);
                return ReadClipboardTextSafe();
            }
        }

        return null;
    }

    public static void ApplyClickThroughCaptureExcludedStyle(Window window)
    {
        ApplyToolWindowStyle(window, noActivate: true, clickThrough: true);
        var helper = new WindowInteropHelper(window);
        if (helper.Handle != IntPtr.Zero)
            _ = SetWindowDisplayAffinity(helper.Handle, WDA_EXCLUDEFROMCAPTURE);
    }

    public static void MoveWindowPhysicalPixels(Window window, int x, int y, int width, int height)
    {
        var helper = new WindowInteropHelper(window);
        if (helper.Handle != IntPtr.Zero && width > 0 && height > 0)
            _ = SetWindowPos(helper.Handle, HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE);
    }

    public static void ApplyToolWindowStyle(Window window, bool noActivate, bool clickThrough = false)
    {
        var helper = new WindowInteropHelper(window);
        if (helper.Handle == IntPtr.Zero)
            return;

        var exStyle = GetWindowLong(helper.Handle, GWL_EXSTYLE);
        exStyle |= WS_EX_TOOLWINDOW;
        if (noActivate)
            exStyle |= WS_EX_NOACTIVATE;
        else
            exStyle &= ~WS_EX_NOACTIVATE;

        if (clickThrough)
            exStyle |= WS_EX_TRANSPARENT;
        else
            exStyle &= ~WS_EX_TRANSPARENT;

        _ = SetWindowLong(helper.Handle, GWL_EXSTYLE, exStyle);
    }

    public static bool IsAnyMouseButtonDown() =>
        (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0 ||
        (GetAsyncKeyState(VK_RBUTTON) & 0x8000) != 0 ||
        (GetAsyncKeyState(VK_MBUTTON) & 0x8000) != 0;

    public void ReleaseStuckInjectedModifiersAndResetGuard()
    {
        _repeatGuard.Reset();
        ReconcileModifierStatesFromOs();

        // If physical Ctrl is NOT held according to WH_KEYBOARD_LL, ensure no orphaned injected VK_LCONTROL remains down in Windows
        if (!_physicalLCtrlDown && !_physicalRCtrlDown &&
            ((GetAsyncKeyState(VK_LCONTROL) & 0x8000) != 0 || (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0))
        {
            _ = SendInput(1, [MakeKeyInput(VK_LCONTROL, keyUp: true)], Marshal.SizeOf<INPUT>());
        }
    }

    private void ReconcileModifierStatesFromOs()
    {
        // Only ever clear stale true -> false flags when the OS reports the key is up.
        // NEVER promote false -> true from GetAsyncKeyState, because GetAsyncKeyState also reports SendInput-injected keys!
        if (_injectedCtrlDepth <= 0)
        {
            if ((GetAsyncKeyState(VK_CONTROL) & 0x8000) == 0)
            {
                _physicalLCtrlDown = false;
                _physicalRCtrlDown = false;
            }
            else
            {
                if ((GetAsyncKeyState(VK_LCONTROL) & 0x8000) == 0) _physicalLCtrlDown = false;
                if ((GetAsyncKeyState(VK_RCONTROL) & 0x8000) == 0) _physicalRCtrlDown = false;
            }
        }

        if ((GetAsyncKeyState(VK_MENU) & 0x8000) == 0)
        {
            _physicalLAltDown = false;
            _physicalRAltDown = false;
        }
        else
        {
            if ((GetAsyncKeyState(VK_LMENU) & 0x8000) == 0) _physicalLAltDown = false;
            if ((GetAsyncKeyState(VK_RMENU) & 0x8000) == 0) _physicalRAltDown = false;
        }

        if ((GetAsyncKeyState(VK_SHIFT) & 0x8000) == 0)
        {
            _physicalLShiftDown = false;
            _physicalRShiftDown = false;
        }
        else
        {
            if ((GetAsyncKeyState(VK_LSHIFT) & 0x8000) == 0) _physicalLShiftDown = false;
            if ((GetAsyncKeyState(VK_RSHIFT) & 0x8000) == 0) _physicalRShiftDown = false;
        }
    }

    public bool IsAnyModifierDown()
    {
        ReconcileModifierStatesFromOs();
        return IsCtrlPhysicallyHeld() || IsAltPhysicallyHeld() || IsShiftPhysicallyHeld();
    }

    public static bool IsAnyGameplayKeyDown()
    {
        if ((GetAsyncKeyState(VK_SPACE) & 0x8000) != 0 ||
            (GetAsyncKeyState(VK_ESCAPE) & 0x8000) != 0)
        {
            return true;
        }

        // Check alphanumeric skill/flask/WASD keys (0-9, A-Z)
        for (var vk = 0x30; vk <= 0x5A; vk++)
        {
            if (vk is >= 0x3A and <= 0x40)
                continue;
            if ((GetAsyncKeyState(vk) & 0x8000) != 0)
                return true;
        }

        return false;
    }

    public bool IsCtrlPhysicallyHeld() =>
        (_physicalLCtrlDown || _physicalRCtrlDown) &&
        (_injectedCtrlDepth > 0 ||
         (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0 ||
         (GetAsyncKeyState(VK_LCONTROL) & 0x8000) != 0 ||
         (GetAsyncKeyState(VK_RCONTROL) & 0x8000) != 0);

    public bool IsAltPhysicallyHeld() =>
        (_physicalLAltDown || _physicalRAltDown) &&
        ((GetAsyncKeyState(VK_MENU) & 0x8000) != 0 ||
         (GetAsyncKeyState(VK_LMENU) & 0x8000) != 0 ||
         (GetAsyncKeyState(VK_RMENU) & 0x8000) != 0);

    public bool IsShiftPhysicallyHeld() =>
        (_physicalLShiftDown || _physicalRShiftDown) &&
        ((GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0 ||
         (GetAsyncKeyState(VK_LSHIFT) & 0x8000) != 0 ||
         (GetAsyncKeyState(VK_RSHIFT) & 0x8000) != 0);

    public async Task SendChatCommandToGameAsync(string command)
    {
        if (!IsPoe2Foreground() || string.IsNullOrWhiteSpace(command))
            return;

        _ = SendInput(2, [MakeKeyInput(VK_RETURN, false), MakeKeyInput(VK_RETURN, true)], Marshal.SizeOf<INPUT>());
        await Task.Delay(25);

        var inputs = new List<INPUT>(command.Length * 2 + 2);
        foreach (var ch in command)
        {
            inputs.Add(MakeUnicodeInput(ch, false));
            inputs.Add(MakeUnicodeInput(ch, true));
        }
        inputs.Add(MakeKeyInput(VK_RETURN, false));
        inputs.Add(MakeKeyInput(VK_RETURN, true));

        _ = SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
    }

    private static INPUT MakeUnicodeInput(char ch, bool keyUp) => new()
    {
        type = INPUT_KEYBOARD,
        u = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = 0,
                wScan = ch,
                dwFlags = KEYEVENTF_UNICODE | (keyUp ? KEYEVENTF_KEYUP : 0u),
                time = 0,
                dwExtraInfo = InjectedTag
            }
        }
    };

    private static INPUT MakeKeyInput(ushort vk, bool keyUp, bool extended = false)
    {
        var flags = keyUp ? KEYEVENTF_KEYUP : 0u;
        if (extended)
            flags |= KEYEVENTF_EXTENDEDKEY;
        var scan = (ushort)MapVirtualKey(vk, MAPVK_VK_TO_VSC);

        return new INPUT
        {
            type = INPUT_KEYBOARD,
            u = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = vk,
                    wScan = scan,
                    dwFlags = flags,
                    time = 0,
                    dwExtraInfo = InjectedTag
                }
            }
        };
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        var tid = _hookThreadId;
        if (tid != 0)
        {
            _ = PostThreadMessageW(tid, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            _hookThread?.Join(TimeSpan.FromMilliseconds(500));
            _hookThread = null;
            _hookThreadId = 0;
        }
        else
        {
            if (_hookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookHandle);
                _hookHandle = IntPtr.Zero;
            }
            if (_mouseHookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_mouseHookHandle);
                _mouseHookHandle = IntPtr.Zero;
            }
        }
    }
}
