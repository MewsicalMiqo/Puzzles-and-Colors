using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Puzzles___Colors
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private WriteableBitmap? _bitmap;
        private int[]? _pixels;
        private int _bmpWidth = 360;
        private int _bmpHeight = 360;
        private double _radius;

        private const int MaxHistory = 20; // 2 x 10
        private readonly List<string> _historyHex = new();

        private readonly string _historyFilePath;

        // Stores the most recent color picked from the wheel (hex like #RRGGBB).
        private string? _lastWheelHex;

        // 24-color rainbow palette (hex)
        private static readonly string[] RainbowPalette = new[]
        {
            "#FF0000","#FF7F00","#FFFF00","#7FFF00","#00FF00","#00FF7F",
            "#00FFFF","#007FFF","#0000FF","#3F00FF","#7F00FF","#BF00FF",
            "#FF00FF","#FF007F","#FF0040","#FF0010","#FFD700","#ADFF2F",
            "#00FA9A","#00CED1","#4682B4","#1E90FF","#4169E1","#8A2BE2"
        };

        public MainWindow()
        {
            InitializeComponent();

            string folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PuzzlesAndColors");
            Directory.CreateDirectory(folder);
            _historyFilePath = System.IO.Path.Combine(folder, "ColorHistory.json");
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            _bmpWidth = (int)ColorWheelImage.Width;
            _bmpHeight = (int)ColorWheelImage.Height;
            _radius = Math.Min(_bmpWidth, _bmpHeight) / 2.0;
            CreateColorWheelBitmap(_bmpWidth, _bmpHeight);
            ColorWheelImage.Source = _bitmap;

            LoadHistory();
            PopulateSwatches();

            // keep output synced to stored text edits
            if (InputTextBox != null)
                InputTextBox.TextChanged += InputTextBox_TextChanged;
        }

        // New: allow dragging window by blank areas. Avoid starting drag when user clicked interactive controls.
        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;

            var source = e.OriginalSource as DependencyObject;
            while (source != null)
            {
                if (source is Button || source is TextBox || source is Image || source is Rectangle || source is Ellipse)
                    return; // clicked on an interactive element; do not begin window drag
                source = VisualTreeHelper.GetParent(source);
            }

            try
            {
                DragMove();
            }
            catch
            {
                // ignore drag exceptions (e.g., if called during mouse capture)
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void CreateColorWheelBitmap(int width, int height)
        {
            _pixels = new int[width * height];
            int cx = width / 2;
            int cy = height / 2;
            double radius = _radius;

            for (int y = 0; y < height; y++)
            {
                int dy = y - cy;
                for (int x = 0; x < width; x++)
                {
                    int dx = x - cx;
                    double dist = Math.Sqrt(dx * dx + dy * dy);
                    int idx = y * width + x;

                    if (dist > radius)
                    {
                        // outside wheel -> transparent
                        _pixels[idx] = 0x00000000;
                    }
                    else
                    {
                        // compute hue from angle and saturation from radius
                        double angle = Math.Atan2(-dy, dx); // Y inverted so top is 90deg
                        double hue = (angle * 180.0 / Math.PI);
                        if (hue < 0) hue += 360.0;
                        double saturation = dist / radius;
                        double value = 1.0;

                        var (r, g, b) = HsvToRgb(hue, saturation, value);

                        byte A = 255;
                        byte R = (byte)(r * 255.0);
                        byte G = (byte)(g * 255.0);
                        byte B = (byte)(b * 255.0);

                        // Pack as BGRA in memory order (little-endian int): B,G,R,A
                        _pixels[idx] = (A << 24) | (R << 16) | (G << 8) | B;
                    }
                }
            }

            _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
            int stride = width * 4;
            _bitmap.WritePixels(new Int32Rect(0, 0, width, height), _pixels, stride, 0);
        }

        private static (double r, double g, double b) HsvToRgb(double h, double s, double v)
        {
            // h in [0,360), s,v in [0,1]
            if (s <= 0.0)
            {
                return (v, v, v);
            }

            double hh = h;
            if (hh >= 360.0) hh = 0.0;
            hh /= 60.0;
            int i = (int)hh;
            double ff = hh - i;
            double p = v * (1.0 - s);
            double q = v * (1.0 - (s * ff));
            double t = v * (1.0 - (s * (1.0 - ff)));

            return i switch
            {
                0 => (v, t, p),
                1 => (q, v, p),
                2 => (p, v, t),
                3 => (p, q, v),
                4 => (t, p, v),
                _ => (v, p, q),
            };
        }

        private void ColorWheelImage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            Point p = e.GetPosition(ColorWheelImage);
            TryPickAtPoint(p);

            // NOTE: do not call AddToHistory here so history swatches remain unchanged
            // History will be updated only when the user clicks the explicit Add button.
        }

        private void ColorWheelImage_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                Point p = e.GetPosition(ColorWheelImage);
                TryPickAtPoint(p);
            }
        }

        private void TryPickAtPoint(Point p)
        {
            if (_bitmap == null || _pixels == null) return;

            int x = (int)Math.Floor(p.X);
            int y = (int)Math.Floor(p.Y);

            if (x < 0 || x >= _bmpWidth || y < 0 || y >= _bmpHeight)
            {
                HideSelection();
                return;
            }

            int idx = y * _bmpWidth + x;
            int packed = _pixels[idx];

            // Extract BGRA from packed int (memory was B,G,R,A)
            byte B = (byte)(packed & 0xFF);
            byte G = (byte)((packed >> 8) & 0xFF);
            byte R = (byte)((packed >> 16) & 0xFF);
            byte A = (byte)((packed >> 24) & 0xFF);

            if (A == 0)
            {
                // clicked transparent area (outside wheel) -> hide selection
                HideSelection();
                return;
            }

            var color = Color.FromArgb(A, R, G, B);

            // Write hex as #RRGGBB
            string hex = $"#{R:X2}{G:X2}{B:X2}";

            // Store the wheel-selected hex for later use when updating history slots.
            _lastWheelHex = hex;

            // Keep existing behavior: update HexTextBox and preview on wheel pick.
            HexTextBox.Text = hex;

            // Use an opaque brush for preview
            var brush = new SolidColorBrush(Color.FromRgb(R, G, B));
            brush.Freeze();
            SelectedPreview.Fill = brush;

            // Append formatted hex to output textbox
            AppendHexToOutput(hex);

            // Show selection ellipse centered at the clicked point
            ShowSelectionAt(p);
        }

        private void ShowSelectionAt(Point p)
        {
            if (SelectionEllipse == null || ColorWheelCanvas == null) return;

            double half = SelectionEllipse.Width / 2.0;
            Canvas.SetLeft(SelectionEllipse, p.X - half);
            Canvas.SetTop(SelectionEllipse, p.Y - half);
            SelectionEllipse.Visibility = Visibility.Visible;
        }

        private void HideSelection()
        {
            if (SelectionEllipse == null) return;
            SelectionEllipse.Visibility = Visibility.Collapsed;
        }

        // HISTORY MANAGEMENT

        private void AddToHistory(string hex)
        {
            // move existing entry to front, or insert
            int existing = _historyHex.IndexOf(hex);
            if (existing >= 0)
            {
                _historyHex.RemoveAt(existing);
            }

            _historyHex.Insert(0, hex);

            if (_historyHex.Count > MaxHistory)
            {
                _historyHex.RemoveRange(MaxHistory, _historyHex.Count - MaxHistory);
            }

            // reflect in Application resources
            Application.Current.Resources["ColorHistory"] = _historyHex.ToArray();

            PopulateSwatches();
            SaveHistory();
        }

        private void PopulateSwatches()
        {
            if (SwatchGrid == null) return;

            SwatchGrid.Children.Clear();

            for (int i = 0; i < MaxHistory; i++)
            {
                var rect = new Rectangle
                {
                    Width = 28,
                    Height = 28,
                    Margin = new Thickness(2),
                    Stroke = Brushes.Black,
                    StrokeThickness = 1
                };

                if (i < _historyHex.Count)
                {
                    string hex = _historyHex[i];
                    rect.Fill = CreateBrushFromHex(hex);
                    rect.Tag = hex;
                }
                else
                {
                    rect.Fill = Brushes.Transparent;
                    rect.Opacity = 0.9;
                    rect.Tag = null;
                }

                // clicking a swatch triggers the new append behavior
                rect.MouseLeftButtonDown += Swatch_MouseLeftButtonDown;
                SwatchGrid.Children.Add(rect);
            }
        }

        private void Swatch_MouseLeftButtonDown(object? sender, MouseButtonEventArgs e)
        {
            // When a history swatch is clicked, make that swatch the current/active color.
            if (sender is not Rectangle rect) return;

            string? swatchHex = rect.Tag as string;
            if (string.IsNullOrWhiteSpace(swatchHex)) return;

            // Validate format: accept #RRGGBB or #AARRGGBB
            if (!(swatchHex.StartsWith("#") && (swatchHex.Length == 7 || swatchHex.Length == 9))) return;

            // Set UI to the selected history color (replace current color)
            if (HexTextBox != null)
                HexTextBox.Text = swatchHex;

            if (SelectedPreview != null)
                SelectedPreview.Fill = CreateBrushFromHex(swatchHex);

            // Remember as last-picked color so Add/other logic can reuse it
            _lastWheelHex = swatchHex;

            // Append formatted hex to output textbox
            AppendHexToOutput(swatchHex);

            // Prevent further handling (e.g., parent controls)
            e.Handled = true;
        }

        // Append the provided hex color to the HexSequenceTextBox in the custom pattern.
        private void AppendHexToOutput(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return;
            if (HexSequenceTextBox == null) return;

            try
            {
                string formatted = FormatHexCustomPattern(hex);
                HexSequenceTextBox.Text = formatted + InputTextBox.Text;
            }
            catch
            {
                // ignore any unexpected failures
            }
        }

        // Copy Hex Sequence (Output) to clipboard
        private void CopyOutputButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(HexSequenceTextBox.Text.ToString());
            }
            catch
            {
                // ignore clipboard failures
            }
        }

        // Rainbow button: assign a color from the palette to each character and output formatted hex sequence
        private void RainbowButton_Click(object sender, RoutedEventArgs e)
        {
            if (InputTextBox == null || HexSequenceTextBox == null) return;

            string input = InputTextBox.Text ?? string.Empty;
            if (string.IsNullOrEmpty(input))
            {
                HexSequenceTextBox.Text = string.Empty;
                return;
            }

            var parts = new List<string>(input.Length);
            for (int i = 0; i < input.Length; i++)
            {
                if (input[i] == ' ')
                {
                    parts.Add(" ");
                }
                else
                {
                    string color = RainbowPalette[i % RainbowPalette.Length];
                    parts.Add(FormatHexCustomPattern(color) + input[i]);
                }
            }

            HexSequenceTextBox.Text = string.Join("", parts);
        }

        // Synchronize stored input -> output
        private void InputTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (HexSequenceTextBox == null || InputTextBox == null) return;
            HexSequenceTextBox.Text = InputTextBox.Text ?? string.Empty;
        }

        private static Brush CreateBrushFromHex(string hex)
        {
            // expects #RRGGBB or #AARRGGBB
            try
            {
                if (!string.IsNullOrEmpty(hex))
                {
                    if (hex.Length == 7)
                    {
                        byte r = byte.Parse(hex.Substring(1, 2), NumberStyles.HexNumber);
                        byte g = byte.Parse(hex.Substring(3, 2), NumberStyles.HexNumber);
                        byte b = byte.Parse(hex.Substring(5, 2), NumberStyles.HexNumber);
                        var sb = new SolidColorBrush(Color.FromRgb(r, g, b));
                        sb.Freeze();
                        return sb;
                    }
                    else if (hex.Length == 9)
                    {
                        byte a = byte.Parse(hex.Substring(1, 2), NumberStyles.HexNumber);
                        byte r = byte.Parse(hex.Substring(3, 2), NumberStyles.HexNumber);
                        byte g = byte.Parse(hex.Substring(5, 2), NumberStyles.HexNumber);
                        byte b = byte.Parse(hex.Substring(7, 2), NumberStyles.HexNumber);
                        var sb = new SolidColorBrush(Color.FromArgb(a, r, g, b));
                        sb.Freeze();
                        return sb;
                    }
                }
            }
            catch
            {
                // ignore parse errors, fall through to transparent
            }

            return Brushes.Transparent;
        }

        private void SaveHistory()
        {
            try
            {
                var options = new JsonSerializerOptions { WriteIndented = true };
                File.WriteAllText(_historyFilePath, JsonSerializer.Serialize(_historyHex, options));
            }
            catch
            {
                // silent fail for now — could log
            }
        }

        private void LoadHistory()
        {
            try
            {
                if (File.Exists(_historyFilePath))
                {
                    string json = File.ReadAllText(_historyFilePath);
                    var list = JsonSerializer.Deserialize<List<string>>(json);
                    if (list != null)
                    {
                        _historyHex.Clear();
                        foreach (var s in list)
                        {
                            if (!string.IsNullOrWhiteSpace(s))
                            {
                                _historyHex.Add(s);
                                if (_historyHex.Count >= MaxHistory) break;
                            }
                        }

                        // put into Application resources for other parts of the app
                        Application.Current.Resources["ColorHistory"] = _historyHex.ToArray();
                        return;
                    }
                }
            }
            catch
            {
                // ignore, proceed with empty history
            }

            // default: empty history resource
            Application.Current.Resources["ColorHistory"] = Array.Empty<string>();
        }

        // Formats a given hex color string into the custom pattern used in the stored text.
        private static string FormatHexCustomPattern(string? hexToUse)
        {
            if (string.IsNullOrWhiteSpace(hexToUse))
                return string.Empty;

            string s = hexToUse.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal))
                s = s.Substring(1);
            s = s.ToUpperInvariant();

            if (s.Length < 6)
                s = s.PadRight(6, '0');

            string first4 = s.Length >= 4 ? s.Substring(0, 4) : s.PadRight(4, '0').Substring(0, 4);
            string last2 = s.Length >= 2 ? s.Substring(s.Length - 2, 2) : s.PadLeft(2, '0');

            return $"[#C9][{first4}[#C9]{last2}ff]";
        }
    }
}