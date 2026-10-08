using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace ConsoleApp3.Tray;

/// <summary>A small always-on-top notification in the bottom-right corner that closes itself.</summary>
public partial class ToastWindow : Window
{
    public ToastWindow() => InitializeComponent();

    internal ToastWindow(string title, string body) : this()
    {
        TitleText.Text = title;
        BodyText.Text = body;

        Opened += (_, _) =>
        {
            PositionBottomRight();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                Close();
            };
            timer.Start();
        };
    }

    private void PositionBottomRight()
    {
        var screen = Screens.Primary;
        if (screen is null) return;

        var area = screen.WorkingArea;
        var scale = screen.Scaling;
        Position = new PixelPoint(
            area.Right - (int)(Bounds.Width * scale) - 8,
            area.Bottom - (int)(Bounds.Height * scale) - 8);
    }
}
