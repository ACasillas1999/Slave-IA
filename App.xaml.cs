using System;
using System.IO;
using System.Windows;
using LatigoCursor.Audio;
using LatigoCursor.Cursors;
using LatigoCursor.Native;
using LatigoCursor.UI;
using Forms = System.Windows.Forms;

namespace LatigoCursor;

public partial class App : System.Windows.Application
{
    private CursorManager? _cursorManager;
    private SoundEngine? _soundEngine;
    private GlobalMouseHook? _mouseHook;
    private WhipOverlayWindow? _overlayWindow;
    private MainWindow? _mainWindow;
    private Forms.NotifyIcon? _trayIcon;
    private System.Drawing.Icon? _trayIconGraphic;
    private Forms.ToolStripMenuItem? _toggleMenuItem;

    private bool _replaceCursor = true;
    private bool _showVisualAnim = true;
    private bool _isShuttingDown;
    private int _whipCount;

    public bool IsMasterEnabled { get; private set; } = true;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Always restore the user's Windows cursor on unexpected exit or logoff
        AppDomain.CurrentDomain.UnhandledException += (_, _) => _cursorManager?.RestoreSystemCursors();
        DispatcherUnhandledException += (_, _) => _cursorManager?.RestoreSystemCursors();
        SessionEnding += (_, _) => ExitCleanly();

        string assetsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LatigoCursor",
            "Assets");

        // 1. Generate audio WAVs & cursor .cur files
        string[] soundFiles = WhipSoundGenerator.EnsureSoundFiles(assetsDir);
        var cursorAssets = WhipCursorGenerator.EnsureCursorFiles(assetsDir);

        _soundEngine = new SoundEngine(soundFiles);
        _cursorManager = new CursorManager(cursorAssets);

        // 2. Create transparent click-through overlay
        _overlayWindow = new WhipOverlayWindow();
        _overlayWindow.Show();

        // 3. Start global mouse hook
        _mouseHook = new GlobalMouseHook();
        _mouseHook.WhipTriggered += OnWhipTriggered;
        _mouseHook.Start();

        // 4. Enable whip cursor immediately
        _cursorManager.EnableWhipCursor();

        // 5. Setup system tray icon & main control window
        SetupTrayIcon();

        _mainWindow = new MainWindow(this);
        _mainWindow.Show();
    }

    private void SetupTrayIcon()
    {
        _trayIconGraphic = WhipCursorGenerator.CreateTrayIcon();
        _trayIcon = new Forms.NotifyIcon
        {
            Icon = _trayIconGraphic,
            Text = "Látigo Cursor (Activo)",
            Visible = true
        };

        var menu = new Forms.ContextMenuStrip();
        var showItem = new Forms.ToolStripMenuItem("Abrir panel de control");
        showItem.Click += (_, _) => ShowMainWindow();

        _toggleMenuItem = new Forms.ToolStripMenuItem("Desactivar Látigo");
        _toggleMenuItem.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            SetMasterEnabled(!IsMasterEnabled);
            _mainWindow?.RefreshStatusUi();
        });

        var exitItem = new Forms.ToolStripMenuItem("Salir y restaurar cursor");
        exitItem.Click += (_, _) => Dispatcher.Invoke(ExitCleanly);

        menu.Items.Add(showItem);
        menu.Items.Add(_toggleMenuItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowMainWindow);
    }

    private void ShowMainWindow()
    {
        if (_mainWindow == null) return;
        _mainWindow.Show();
        _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    public void ShowTrayBalloon(string title, string message)
    {
        _trayIcon?.ShowBalloonTip(2200, title, message, Forms.ToolTipIcon.Info);
    }

    public void SetMasterEnabled(bool enabled)
    {
        IsMasterEnabled = enabled;

        if (_mouseHook != null)
            _mouseHook.IsEnabled = enabled;

        if (enabled && _replaceCursor)
            _cursorManager?.EnableWhipCursor();
        else
            _cursorManager?.RestoreSystemCursors();

        if (_trayIcon != null)
            _trayIcon.Text = enabled ? "Látigo Cursor (Activo)" : "Látigo Cursor (Pausado)";

        if (_toggleMenuItem != null)
            _toggleMenuItem.Text = enabled ? "Desactivar Látigo" : "Activar Látigo";

        UpdateWhipVisibility();
    }

    public void SetTriggerOptions(bool onClick, bool onFlick, bool showVisual)
    {
        _showVisualAnim = showVisual;
        UpdateWhipVisibility();
        if (_mouseHook != null)
        {
            _mouseHook.TriggerOnClick = onClick;
            _mouseHook.TriggerOnFlick = onFlick;
        }
    }

    public void SetReplaceCursor(bool replace)
    {
        _replaceCursor = replace;
        if (IsMasterEnabled && _replaceCursor)
            _cursorManager?.EnableWhipCursor();
        else
            _cursorManager?.RestoreSystemCursors();
        UpdateWhipVisibility();
    }

    public void SetVolume(double volume)
    {
        if (_soundEngine != null)
            _soundEngine.Volume = volume;
    }

    public void SetFlickSensitivity(double sensitivity)
    {
        if (_mouseHook != null)
            _mouseHook.FlickSensitivity = sensitivity;
    }

    public void TriggerTestWhip()
    {
        var pos = Forms.Cursor.Position;
        ExecuteWhipCrack(new WhipTriggerEvent(pos.X, pos.Y, -0.88, -0.45, IsFlick: true));
    }

    private void OnWhipTriggered(WhipTriggerEvent ev)
    {
        // Marshal quickly onto the WPF UI thread so the low-level mouse hook never blocks
        Dispatcher.BeginInvoke(() => ExecuteWhipCrack(ev));
    }

    private void ExecuteWhipCrack(WhipTriggerEvent ev)
    {
        _whipCount++;
        _mainWindow?.UpdateCounter(_whipCount);

        _soundEngine?.PlayWhipCrack();

        if (_replaceCursor && IsMasterEnabled)
            _cursorManager?.TriggerCrackAnimation();

        if (_overlayWindow?.WhipVisible == true)
            _overlayWindow.CrackWhip(ev.DirX, ev.DirY, ev.IsFlick);
    }

    // The physics thong hangs from the grip cursor, so it only makes sense while that cursor is shown
    private void UpdateWhipVisibility()
    {
        if (_overlayWindow != null)
            _overlayWindow.WhipVisible = IsMasterEnabled && _replaceCursor && _showVisualAnim;
    }

    public void ExitCleanly()
    {
        if (_isShuttingDown) return;
        _isShuttingDown = true;

        _mouseHook?.Dispose();
        _cursorManager?.Dispose();
        _soundEngine?.Dispose();

        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _trayIconGraphic?.Dispose();
        _trayIconGraphic = null;

        _overlayWindow?.Close();
        Shutdown();
    }
}

