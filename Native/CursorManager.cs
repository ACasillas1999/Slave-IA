using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using LatigoCursor.Cursors;

namespace LatigoCursor.Native;

/// <summary>
/// Manages replacing and safely restoring the Windows system mouse cursor with the custom whip cursor.
/// </summary>
public sealed class CursorManager : IDisposable
{
    private const uint OCR_NORMAL = 32512;
    private const uint OCR_HAND = 32649;
    private const uint OCR_APPSTARTING = 32650;

    private const uint IMAGE_CURSOR = 2;
    private const uint LR_LOADFROMFILE = 0x00000010;
    private const uint SPI_SETCURSORS = 0x0057;

    private IntPtr _idleCursor;
    private IntPtr _crack1Cursor;
    private IntPtr _crack2Cursor;

    private bool _isWhipCursorActive;
    private readonly DispatcherTimer _animTimer;
    private int _animStage;

    public bool IsActive => _isWhipCursorActive;

    public CursorManager(WhipCursorGenerator.WhipCursorAssets assets)
    {
        _idleCursor = LoadImage(IntPtr.Zero, assets.IdleCursorPath, IMAGE_CURSOR, 0, 0, LR_LOADFROMFILE);
        _crack1Cursor = LoadImage(IntPtr.Zero, assets.Crack1CursorPath, IMAGE_CURSOR, 0, 0, LR_LOADFROMFILE);
        _crack2Cursor = LoadImage(IntPtr.Zero, assets.Crack2CursorPath, IMAGE_CURSOR, 0, 0, LR_LOADFROMFILE);

        _animTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(55)
        };
        _animTimer.Tick += OnAnimTick;
    }

    public void EnableWhipCursor()
    {
        if (_idleCursor == IntPtr.Zero) return;

        ApplyCursorHandle(_idleCursor);
        _isWhipCursorActive = true;
    }

    public void TriggerCrackAnimation()
    {
        if (!_isWhipCursorActive) return;

        _animTimer.Stop();
        _animStage = 1;
        ApplyCursorHandle(_crack1Cursor);
        _animTimer.Start();
    }

    private void OnAnimTick(object? sender, EventArgs e)
    {
        if (!_isWhipCursorActive)
        {
            _animTimer.Stop();
            return;
        }

        if (_animStage == 1)
        {
            _animStage = 2;
            ApplyCursorHandle(_crack2Cursor);
        }
        else
        {
            _animTimer.Stop();
            _animStage = 0;
            ApplyCursorHandle(_idleCursor);
        }
    }

    public void RestoreSystemCursors()
    {
        _animTimer.Stop();
        _isWhipCursorActive = false;
        SystemParametersInfo(SPI_SETCURSORS, 0, IntPtr.Zero, 0);
    }

    private static void ApplyCursorHandle(IntPtr sourceCursor)
    {
        if (sourceCursor == IntPtr.Zero) return;

        // SetSystemCursor destroys the handle passed to it, so always pass a fresh copy.
        uint[] targets = { OCR_NORMAL, OCR_HAND, OCR_APPSTARTING };
        foreach (uint id in targets)
        {
            IntPtr copy = CopyIcon(sourceCursor);
            if (copy != IntPtr.Zero)
            {
                SetSystemCursor(copy, id);
            }
        }
    }

    public void Dispose()
    {
        RestoreSystemCursors();

        if (_idleCursor != IntPtr.Zero) { DestroyCursor(_idleCursor); _idleCursor = IntPtr.Zero; }
        if (_crack1Cursor != IntPtr.Zero) { DestroyCursor(_crack1Cursor); _crack1Cursor = IntPtr.Zero; }
        if (_crack2Cursor != IntPtr.Zero) { DestroyCursor(_crack2Cursor); _crack2Cursor = IntPtr.Zero; }
    }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImage(IntPtr hInst, string lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CopyIcon(IntPtr hIcon);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetSystemCursor(IntPtr hcur, uint id);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyCursor(IntPtr hCursor);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);
}

