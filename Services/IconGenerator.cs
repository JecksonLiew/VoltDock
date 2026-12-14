using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace VoltDock.Services;

/// <summary>
/// Generates a crisp, dynamic system tray icon showing a glowing battery arc + lowest percentage.
/// </summary>
public static class IconGenerator
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static Icon CreateTrayIcon(int? lowestPercent, bool anyCharging, bool isDarkTaskbar = true)
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        Color ringColor;
        if (!lowestPercent.HasValue)
            ringColor = Color.FromArgb(148, 163, 184);
        else if (anyCharging)
            ringColor = Color.FromArgb(56, 189, 248); // Sky cyan
        else if (lowestPercent <= 15)
            ringColor = Color.FromArgb(248, 113, 113); // Coral red
        else if (lowestPercent <= 30)
            ringColor = Color.FromArgb(251, 191, 36); // Warm amber
        else
            ringColor = Color.FromArgb(52, 211, 153); // Emerald green

        // Subtle dark circular backdrop
        using (var bgBrush = new SolidBrush(isDarkTaskbar ? Color.FromArgb(220, 18, 22, 31) : Color.FromArgb(225, 245, 247, 250)))
        {
            g.FillEllipse(bgBrush, 2, 2, size - 4, size - 4);
        }

        // Track ring
        using (var trackPen = new Pen(isDarkTaskbar ? Color.FromArgb(65, 255, 255, 255) : Color.FromArgb(60, 0, 0, 0), 3.2f))
        {
            g.DrawEllipse(trackPen, 3.5f, 3.5f, size - 7f, size - 7f);
        }

        // Active battery sweep arc
        float sweep = lowestPercent.HasValue ? Math.Clamp(lowestPercent.Value, 5, 100) * 3.6f : 360f;
        using (var activePen = new Pen(ringColor, 3.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawArc(activePen, 3.5f, 3.5f, size - 7f, size - 7f, -90f, sweep);
        }

        // Center text (number or lightning)
        string label = lowestPercent.HasValue
            ? (lowestPercent.Value >= 100 ? "F" : lowestPercent.Value.ToString())
            : "•";

        float fontSize = label.Length >= 2 ? 9.5f : 11f;
        using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var textBrush = new SolidBrush(isDarkTaskbar ? Color.White : Color.FromArgb(24, 28, 36));
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(label, font, textBrush, new RectangleF(0, 1, size, size), sf);

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(hIcon).Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }
}
