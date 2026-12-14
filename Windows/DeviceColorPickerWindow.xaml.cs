using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VoltDock.Controls;
using VoltDock.Models;
using VoltDock.Native;
using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;
using WinForms = System.Windows.Forms;

namespace VoltDock.Windows;

public partial class DeviceColorPickerWindow : Window
{
    private static readonly (string Name, string Hex)[] Presets =
    {
        ("极简纯白", "#F8FAFC"),
        ("暗夜曜黑", "#64748B"),
        ("雷蛇毒蝰绿", "#22C55E"),
        ("罗技冰川蓝", "#38BDF8"),
        ("樱花猛男粉", "#FB7185"),
        ("赛博电光紫", "#A855F7"),
        ("烈焰竞技红", "#EF4444"),
        ("落日活力橙", "#F97316"),
        ("流光琥珀金", "#FACC15"),
        ("极光青绿", "#14B8A6"),
        ("霓虹洋红", "#EC4899"),
        ("星空靛蓝", "#6366F1"),
    };

    private readonly bool _isDarkTheme;
    private bool _suppressTextEvent;

    public bool Confirmed { get; private set; }
    public string? SelectedColorHex { get; private set; }

    public DeviceColorPickerWindow(DeviceBatteryInfo device, bool isDarkTheme)
    {
        InitializeComponent();
        _isDarkTheme = isDarkTheme;

        PreviewIcon.Category = device.Category;
        PreviewIcon.IsCharging = device.IsCharging;
        PreviewNameText.Text = device.DisplayName;
        PreviewPctText.Text = device.BatteryText;

        SelectedColorHex = device.CustomColorHex;
        BuildPresetSwatches();
        UpdatePreview(SelectedColorHex, updateTextBox: true);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DwmHelper.ApplyGlassBackdrop(this, _isDarkTheme, useWin11Acrylic: false);
    }

    private void BuildPresetSwatches()
    {
        SwatchGrid.Children.Clear();
        foreach (var (name, hex) in Presets)
        {
            var color = (MediaColor)MediaColorConverter.ConvertFromString(hex);
            var btn = new System.Windows.Controls.Button
            {
                Width = 42,
                Height = 32,
                Margin = new Thickness(4),
                ToolTip = $"{name} ({hex})",
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = hex
            };

            var border = new Border
            {
                Width = 34,
                Height = 24,
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(color),
                BorderBrush = new SolidColorBrush(MediaColor.FromArgb(90, 255, 255, 255)),
                BorderThickness = new Thickness(1)
            };

            btn.Content = border;
            btn.Background = System.Windows.Media.Brushes.Transparent;
            btn.BorderThickness = new Thickness(0);
            btn.Click += (_, _) => UpdatePreview(hex, updateTextBox: true);
            SwatchGrid.Children.Add(btn);
        }
    }

    private void UpdatePreview(string? hex, bool updateTextBox)
    {
        SelectedColorHex = string.IsNullOrWhiteSpace(hex) ? null : hex.Trim().ToUpperInvariant();

        if (updateTextBox)
        {
            _suppressTextEvent = true;
            HexInputBox.Text = SelectedColorHex ?? "";
            _suppressTextEvent = false;
        }

        if (SelectedColorHex != null && DeviceIconBrushConverter.TryParseColor(SelectedColorHex, out var color))
        {
            var solid = new SolidColorBrush(color);
            PreviewIcon.IconBrush = solid;
            PreviewIconTile.Background = new SolidColorBrush(MediaColor.FromArgb(46, color.R, color.G, color.B));
            PreviewAccentStrip.Background = solid;
            HexPreviewDot.Background = solid;
        }
        else
        {
            var defaultGreen = new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#34D399"));
            PreviewIcon.IconBrush = defaultGreen;
            PreviewIconTile.Background = (System.Windows.Media.Brush)FindResource("IconBadgeBgBrush");
            PreviewAccentStrip.Background = System.Windows.Media.Brushes.Transparent;
            HexPreviewDot.Background = System.Windows.Media.Brushes.Transparent;
        }
    }

    private void HexInputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressTextEvent) return;
        string text = HexInputBox.Text.Trim();
        if (string.IsNullOrEmpty(text))
        {
            UpdatePreview(null, updateTextBox: false);
            return;
        }

        if (!text.StartsWith('#')) text = "#" + text;
        if (text.Length == 7 && DeviceIconBrushConverter.TryParseColor(text, out _))
        {
            UpdatePreview(text, updateTextBox: false);
        }
    }

    private void PaletteBtn_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new WinForms.ColorDialog
        {
            FullOpen = true,
            AnyColor = true
        };

        if (SelectedColorHex != null && DeviceIconBrushConverter.TryParseColor(SelectedColorHex, out var cur))
        {
            dlg.Color = System.Drawing.Color.FromArgb(cur.R, cur.G, cur.B);
        }

        if (dlg.ShowDialog() == WinForms.DialogResult.OK)
        {
            string hex = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
            UpdatePreview(hex, updateTextBox: true);
        }
    }

    private void ResetDefaultBtn_Click(object sender, RoutedEventArgs e)
    {
        UpdatePreview(null, updateTextBox: true);
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        Confirmed = false;
        Close();
    }

    private void ApplyBtn_Click(object sender, RoutedEventArgs e)
    {
        Confirmed = true;
        Close();
    }
}
