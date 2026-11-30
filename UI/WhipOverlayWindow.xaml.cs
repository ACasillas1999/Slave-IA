using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Point = System.Windows.Point;

namespace LatigoCursor.UI;

public partial class WhipOverlayWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private readonly WhipRenderElement _renderer;

    public WhipOverlayWindow()
    {
        InitializeComponent();
        _renderer = new WhipRenderElement(() =>
        {
            var pos = System.Windows.Forms.Cursor.Position;
            return ScreenPixelsToLocalDip(pos.X, pos.Y);
        });
        RootGrid.Children.Add(_renderer);

        UpdateBoundsToVirtualScreen();
        SourceInitialized += OnSourceInitialized;
    }

    public void UpdateBoundsToVirtualScreen()
    {
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    /// <summary>Shows or hides the physics thong hanging from the cursor.</summary>
    public bool WhipVisible
    {
        get => _renderer.WhipVisible;
        set => _renderer.WhipVisible = value;
    }

    /// <summary>Snaps the cursor whip so its tip cracks.</summary>
    public void CrackWhip(double dirX, double dirY, bool isFlick) => _renderer.Crack(dirX, dirY, isFlick);

    private Point ScreenPixelsToLocalDip(int pxX, int pxY)
    {
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
        {
            var transform = source.CompositionTarget.TransformFromDevice;
            Point screenDip = transform.Transform(new Point(pxX, pxY));
            return new Point(screenDip.X - Left, screenDip.Y - Top);
        }

        return new Point(pxX - Left, pxY - Top);
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);
}
