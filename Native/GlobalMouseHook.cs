using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LatigoCursor.Native;

public readonly record struct WhipTriggerEvent(int ScreenX, int ScreenY, double DirX, double DirY, bool IsFlick);

/// <summary>
/// Installs a non-blocking WH_MOUSE_LL hook to detect left clicks and fast mouse whip-flicks across Windows.
/// </summary>
public sealed class GlobalMouseHook : IDisposable
{
    private const int WH_MOUSE_LL = 14;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONDOWN = 0x0201;

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    private readonly LowLevelMouseProc _proc;
    private IntPtr _hookId = IntPtr.Zero;

    private bool _hasLastPoint;
    private int _lastX;
    private int _lastY;
    private long _lastMoveTicks;

    private double _smoothedDirX = -1.0;
    private double _smoothedDirY = -0.35;
    private double _windowDist;
    private long _windowStartTicks;

    private long _lastClickTriggerTicks;
    private long _lastFlickTriggerTicks;

    public bool IsEnabled { get; set; } = true;
    public bool TriggerOnClick { get; set; } = true;
    public bool TriggerOnFlick { get; set; } = true;

    /// <summary>
    /// 0.0 (requires very fast flick) to 1.0 (very sensitive). Default 0.55.
    /// </summary>
    public double FlickSensitivity { get; set; } = 0.55;

    public event Action<WhipTriggerEvent>? WhipTriggered;

    public GlobalMouseHook()
    {
        _proc = HookCallback;
    }

    public void Start()
    {
        if (_hookId != IntPtr.Zero) return;

        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        IntPtr moduleHandle = curModule != null ? GetModuleHandle(curModule.ModuleName) : IntPtr.Zero;

        _hookId = SetWindowsHookEx(WH_MOUSE_LL, _proc, moduleHandle, 0);
    }

    public void Stop()
    {
        if (_hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && IsEnabled)
        {
            int msg = wParam.ToInt32();
            if (msg == WM_LBUTTONDOWN || msg == WM_MOUSEMOVE)
            {
                var hookStruct = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                long nowTicks = Stopwatch.GetTimestamp();

                if (msg == WM_LBUTTONDOWN && TriggerOnClick)
                {
                    double msSinceLast = (nowTicks - _lastClickTriggerTicks) * 1000.0 / Stopwatch.Frequency;
                    if (msSinceLast >= 110.0)
                    {
                        _lastClickTriggerTicks = nowTicks;
                        WhipTriggered?.Invoke(new WhipTriggerEvent(
                            hookStruct.pt.x,
                            hookStruct.pt.y,
                            _smoothedDirX,
                            _smoothedDirY,
                            IsFlick: false));
                    }
                }
                else if (msg == WM_MOUSEMOVE)
                {
                    HandleMouseMove(hookStruct.pt.x, hookStruct.pt.y, nowTicks);
                }
            }
        }

        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private void HandleMouseMove(int x, int y, long nowTicks)
    {
        if (!_hasLastPoint)
        {
            _hasLastPoint = true;
            _lastX = x;
            _lastY = y;
            _lastMoveTicks = nowTicks;
            _windowStartTicks = nowTicks;
            _windowDist = 0;
            return;
        }

        double dx = x - _lastX;
        double dy = y - _lastY;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        double dtSec = (nowTicks - _lastMoveTicks) / (double)Stopwatch.Frequency;

        _lastX = x;
        _lastY = y;
        _lastMoveTicks = nowTicks;

        if (dist > 1.5)
        {
            double nx = dx / dist;
            double ny = dy / dist;
            _smoothedDirX = _smoothedDirX * 0.65 + nx * 0.35;
            _smoothedDirY = _smoothedDirY * 0.65 + ny * 0.35;
            double len = Math.Sqrt(_smoothedDirX * _smoothedDirX + _smoothedDirY * _smoothedDirY);
            if (len > 0.001)
            {
                _smoothedDirX /= len;
                _smoothedDirY /= len;
            }
        }

        if (!TriggerOnFlick || dtSec <= 0.0001) return;

        // Reset sliding window if mouse paused
        if (dtSec > 0.065)
        {
            _windowStartTicks = nowTicks;
            _windowDist = dist;
            return;
        }

        _windowDist += dist;
        double windowSec = (nowTicks - _windowStartTicks) / (double)Stopwatch.Frequency;

        if (windowSec >= 0.032)
        {
            double speedPxPerSec = _windowDist / windowSec;
            // Map sensitivity [0.0..1.0] -> speed threshold [4600..1500] px/sec
            double threshold = 4600.0 - Math.Clamp(FlickSensitivity, 0.0, 1.0) * 3100.0;

            double msSinceLastFlick = (nowTicks - _lastFlickTriggerTicks) * 1000.0 / Stopwatch.Frequency;
            if (speedPxPerSec >= threshold && _windowDist >= 85.0 && msSinceLastFlick >= 270.0)
            {
                _lastFlickTriggerTicks = nowTicks;
                WhipTriggered?.Invoke(new WhipTriggerEvent(
                    x,
                    y,
                    _smoothedDirX,
                    _smoothedDirY,
                    IsFlick: true));
            }

            // Start fresh window
            _windowStartTicks = nowTicks;
            _windowDist = 0;
        }
    }

    public void Dispose()
    {
        Stop();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}

