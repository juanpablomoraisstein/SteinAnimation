using System.Drawing;
using System.Windows.Forms;

namespace SteinAnimation.TestTarget;

/// <summary>
/// Usage: SteinAnimation.TestTarget [x y width height]. Shows a window with a recognizable pattern:
/// solid green with a magenta band across the top half.
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        var bounds = args.Length == 4
            ? new Rectangle(int.Parse(args[0]), int.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]))
            : new Rectangle(200, 150, 640, 420);

        using var form = new Form
        {
            Text = "SteinAnimation Test Target",
            StartPosition = FormStartPosition.Manual,
            Bounds = bounds,
            BackColor = Color.FromArgb(0, 200, 0),
        };
        form.Paint += (_, e) =>
        {
            var c = form.ClientRectangle;
            using var brush = new SolidBrush(Color.FromArgb(220, 0, 220));
            e.Graphics.FillRectangle(brush, 0, c.Height / 4, c.Width, c.Height / 4);
        };
        Application.Run(form);
    }
}
