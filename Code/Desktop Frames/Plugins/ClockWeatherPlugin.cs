using Desktop_Frames.Localization;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Desktop_Frames.Plugins
{
    /// <summary>
    /// A clean clock with the date and current weather. Weather comes from Open-Meteo
    /// (free, no account or API key). The city is set in the plugin settings.
    /// </summary>
    public class ClockWeatherPlugin : IFramePlugin
    {
        public string PluginId => "ClockWeather";
        public string DisplayName => "Clock and Weather";
        public int DevelopmentState => 1;

        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };

        // Settings
        private string _city = "";
        private bool _fahrenheit = true;
        private bool _use24Hour = false;

        // UI
        private Grid _root;
        private TextBlock _time, _ampm, _date, _weatherIcon, _temp, _condition, _place;
        private StackPanel _weatherRow;
        private DispatcherTimer _clockTimer, _weatherTimer;

        // Cached location
        private double? _lat, _lon;
        private string _resolvedPlace = "";
        private string _geocodedFor = "";

        public FrameworkElement CreateVisualElement()
        {
            var shadow = new DropShadowEffect { Color = Colors.Black, ShadowDepth = 1, BlurRadius = 6, Opacity = 0.55 };
            var font = new FontFamily("Segoe UI Variable Display, Segoe UI");

            _time = new TextBlock { FontFamily = font, FontSize = 52, FontWeight = FontWeights.Light, Foreground = Brushes.White, Effect = shadow, VerticalAlignment = VerticalAlignment.Bottom };
            _ampm = new TextBlock { FontFamily = font, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)), Margin = new Thickness(6, 0, 0, 12), VerticalAlignment = VerticalAlignment.Bottom, Effect = shadow };
            var timeRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            timeRow.Children.Add(_time);
            timeRow.Children.Add(_ampm);

            _date = new TextBlock { FontFamily = font, FontSize = 14, Foreground = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -4, 0, 10), Effect = shadow };

            var divider = new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), Margin = new Thickness(18, 0, 18, 10) };

            _weatherIcon = new TextBlock { FontFamily = new FontFamily("Segoe UI Emoji"), FontSize = 28, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            _temp = new TextBlock { FontFamily = font, FontSize = 30, FontWeight = FontWeights.SemiLight, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Effect = shadow };
            var condStack = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            _condition = new TextBlock { FontFamily = font, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Effect = shadow };
            _place = new TextBlock { FontFamily = font, FontSize = 11, Foreground = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 160 };
            condStack.Children.Add(_condition);
            condStack.Children.Add(_place);

            _weatherRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            _weatherRow.Children.Add(_weatherIcon);
            _weatherRow.Children.Add(_temp);
            _weatherRow.Children.Add(condStack);

            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8) };
            stack.Children.Add(timeRow);
            stack.Children.Add(_date);
            stack.Children.Add(divider);
            stack.Children.Add(_weatherRow);

            _root = new Grid { Background = Brushes.Transparent };
            _root.Children.Add(new Viewbox { Child = stack, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly });
            return _root;
        }

        public void Initialize(FrameworkElement visual, Dictionary<string, object> settings)
        {
            ApplySettings(settings);

            _clockTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            _clockTimer.Tick += (s, e) => UpdateClock();
            _clockTimer.Start();
            UpdateClock();

            _weatherTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(20) };
            _weatherTimer.Tick += (s, e) => _ = RefreshWeatherAsync();
            _weatherTimer.Start();

            ShowWeatherMessage("⏳", "Loading weather…", "");
            _ = RefreshWeatherAsync();
        }

        private void ApplySettings(Dictionary<string, object> settings)
        {
            if (settings == null) return;
            if (settings.TryGetValue("City", out var c)) _city = c?.ToString() ?? "";
            if (settings.TryGetValue("Fahrenheit", out var f) && bool.TryParse(f?.ToString(), out bool fb)) _fahrenheit = fb;
            if (settings.TryGetValue("Use24Hour", out var h) && bool.TryParse(h?.ToString(), out bool hb)) _use24Hour = hb;
        }

        private void UpdateClock()
        {
            var now = DateTime.Now;
            if (_use24Hour)
            {
                _time.Text = now.ToString("HH:mm", CultureInfo.CurrentCulture);
                _ampm.Text = "";
            }
            else
            {
                _time.Text = now.ToString("h:mm", CultureInfo.InvariantCulture);
                _ampm.Text = now.ToString("tt", CultureInfo.InvariantCulture);
            }
            _date.Text = now.ToString("dddd, MMMM d", CultureInfo.CurrentCulture);
        }

        private void ShowWeatherMessage(string icon, string line1, string line2, string temp = "")
        {
            Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                _weatherIcon.Text = icon;
                _temp.Text = temp;
                _temp.Visibility = string.IsNullOrEmpty(temp) ? Visibility.Collapsed : Visibility.Visible;
                _condition.Text = line1;
                _place.Text = line2;
            });
        }

        private async Task RefreshWeatherAsync()
        {
            if (string.IsNullOrWhiteSpace(_city))
            {
                ShowWeatherMessage("📍", "Set your city", "Right-click the frame → plugin settings");
                return;
            }

            try
            {
                if (_lat == null || _geocodedFor != _city)
                {
                    if (!await GeocodeAsync(_city))
                    {
                        ShowWeatherMessage("❔", "City not found", _city);
                        return;
                    }
                }

                string unit = _fahrenheit ? "fahrenheit" : "celsius";
                string url = string.Format(CultureInfo.InvariantCulture,
                    "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}" +
                    "&current=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min" +
                    "&temperature_unit={2}&timezone=auto&forecast_days=1",
                    _lat, _lon, unit);

                var json = JObject.Parse(await Http.GetStringAsync(url));
                double temp = json["current"]?["temperature_2m"]?.Value<double>() ?? double.NaN;
                int code = json["current"]?["weather_code"]?.Value<int>() ?? -1;
                bool isDay = (json["current"]?["is_day"]?.Value<int>() ?? 1) == 1;
                double hi = json["daily"]?["temperature_2m_max"]?.First?.Value<double>() ?? double.NaN;
                double lo = json["daily"]?["temperature_2m_min"]?.First?.Value<double>() ?? double.NaN;

                var (icon, text) = DescribeWeather(code, isDay);
                string hiLo = double.IsNaN(hi) ? "" : $"H {Math.Round(hi)}°  L {Math.Round(lo)}°  ·  ";
                ShowWeatherMessage(icon, text, hiLo + _resolvedPlace, double.IsNaN(temp) ? "" : $"{Math.Round(temp)}°");
            }
            catch
            {
                ShowWeatherMessage("📡", "Weather unavailable", "Will retry shortly");
            }
        }

        private async Task<bool> GeocodeAsync(string query)
        {
            string[] parts = query.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0) return false;
            string name = parts[0];
            string qualifier = parts.Length > 1 ? parts[1] : "";
            if (UsStates.TryGetValue(qualifier.ToUpperInvariant(), out var stateName)) qualifier = stateName;

            string url = "https://geocoding-api.open-meteo.com/v1/search?count=10&language=en&format=json&name=" + Uri.EscapeDataString(name);
            var results = JObject.Parse(await Http.GetStringAsync(url))["results"] as JArray;
            if (results == null || results.Count == 0) return false;

            JToken pick = results[0];
            if (!string.IsNullOrEmpty(qualifier))
            {
                pick = results.FirstOrDefault(r =>
                           string.Equals(r["admin1"]?.ToString(), qualifier, StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(r["country"]?.ToString(), qualifier, StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(r["country_code"]?.ToString(), qualifier, StringComparison.OrdinalIgnoreCase))
                       ?? results[0];
            }

            _lat = pick["latitude"]?.Value<double>();
            _lon = pick["longitude"]?.Value<double>();
            if (_lat == null || _lon == null) return false;

            string admin = pick["admin1"]?.ToString();
            _resolvedPlace = string.IsNullOrEmpty(admin) ? pick["name"]?.ToString() : $"{pick["name"]}, {admin}";
            _geocodedFor = query;
            return true;
        }

        private static (string icon, string text) DescribeWeather(int code, bool day) => code switch
        {
            0 => (day ? "☀️" : "🌙", "Clear"),
            1 => (day ? "🌤️" : "🌙", "Mostly clear"),
            2 => (day ? "⛅" : "☁️", "Partly cloudy"),
            3 => ("☁️", "Cloudy"),
            45 or 48 => ("🌫️", "Fog"),
            51 or 53 or 55 => ("🌦️", "Drizzle"),
            56 or 57 => ("🌧️", "Freezing drizzle"),
            61 or 63 => ("🌧️", "Rain"),
            65 => ("🌧️", "Heavy rain"),
            66 or 67 => ("🌧️", "Freezing rain"),
            71 or 73 => ("🌨️", "Snow"),
            75 => ("❄️", "Heavy snow"),
            77 => ("🌨️", "Snow grains"),
            80 or 81 => ("🌦️", "Showers"),
            82 => ("⛈️", "Heavy showers"),
            85 or 86 => ("🌨️", "Snow showers"),
            95 => ("⛈️", "Thunderstorm"),
            96 or 99 => ("⛈️", "Thunderstorm, hail"),
            _ => ("🌡️", "Weather")
        };

        private static readonly Dictionary<string, string> UsStates = new Dictionary<string, string>
        {
            ["AL"] = "Alabama", ["AK"] = "Alaska", ["AZ"] = "Arizona", ["AR"] = "Arkansas", ["CA"] = "California",
            ["CO"] = "Colorado", ["CT"] = "Connecticut", ["DE"] = "Delaware", ["FL"] = "Florida", ["GA"] = "Georgia",
            ["HI"] = "Hawaii", ["ID"] = "Idaho", ["IL"] = "Illinois", ["IN"] = "Indiana", ["IA"] = "Iowa",
            ["KS"] = "Kansas", ["KY"] = "Kentucky", ["LA"] = "Louisiana", ["ME"] = "Maine", ["MD"] = "Maryland",
            ["MA"] = "Massachusetts", ["MI"] = "Michigan", ["MN"] = "Minnesota", ["MS"] = "Mississippi", ["MO"] = "Missouri",
            ["MT"] = "Montana", ["NE"] = "Nebraska", ["NV"] = "Nevada", ["NH"] = "New Hampshire", ["NJ"] = "New Jersey",
            ["NM"] = "New Mexico", ["NY"] = "New York", ["NC"] = "North Carolina", ["ND"] = "North Dakota", ["OH"] = "Ohio",
            ["OK"] = "Oklahoma", ["OR"] = "Oregon", ["PA"] = "Pennsylvania", ["RI"] = "Rhode Island", ["SC"] = "South Carolina",
            ["SD"] = "South Dakota", ["TN"] = "Tennessee", ["TX"] = "Texas", ["UT"] = "Utah", ["VT"] = "Vermont",
            ["VA"] = "Virginia", ["WA"] = "Washington", ["WV"] = "West Virginia", ["WI"] = "Wisconsin", ["WY"] = "Wyoming",
            ["DC"] = "District of Columbia"
        };

        public void Pause() { _clockTimer?.Stop(); _weatherTimer?.Stop(); }

        public void Resume()
        {
            UpdateClock();
            _clockTimer?.Start();
            _weatherTimer?.Start();
            _ = RefreshWeatherAsync();
        }

        public void Cleanup() { _clockTimer?.Stop(); _weatherTimer?.Stop(); }

        // ==========================================
        // SETTINGS WINDOW
        // ==========================================
        public void ShowSettingsWindow(Window ownerWindow, dynamic frameData)
        {
            var accent = new SolidColorBrush(Color.FromRgb(59, 130, 246));

            var win = new Window
            {
                Owner = ownerWindow,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = false,
                Background = Brushes.White,
                SizeToContent = SizeToContent.Height,
                Width = 380
            };

            var header = new Border { Height = 48, Background = accent };
            header.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) win.DragMove(); };
            var headerGrid = new Grid();
            headerGrid.Children.Add(new TextBlock { Text = "Clock and Weather", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) });
            var close = new Button { Content = "✕", Foreground = Brushes.White, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Width = 44, HorizontalAlignment = HorizontalAlignment.Right, Cursor = Cursors.Hand };
            close.Click += (s, e) => win.Close();
            headerGrid.Children.Add(close);
            header.Child = headerGrid;

            var body = new StackPanel { Margin = new Thickness(20, 16, 20, 8) };
            body.Children.Add(new TextBlock { Text = "City", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var txtCity = new TextBox { Text = _city, Padding = new Thickness(6, 5, 6, 5), FontSize = 13 };
            body.Children.Add(txtCity);
            body.Children.Add(new TextBlock { Text = "For example: Chicago, IL  or  London, United Kingdom", Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 4, 0, 14) });

            var chkF = new CheckBox { Content = "Show temperature in °F", IsChecked = _fahrenheit, Margin = new Thickness(0, 0, 0, 8) };
            var chk24 = new CheckBox { Content = "Use 24-hour time", IsChecked = _use24Hour, Margin = new Thickness(0, 0, 0, 8) };
            body.Children.Add(chkF);
            body.Children.Add(chk24);
            body.Children.Add(new TextBlock { Text = "Weather data: Open-Meteo.com", Foreground = Brushes.Gray, FontSize = 10, Margin = new Thickness(0, 8, 0, 0) });

            var footer = new Border { Background = new SolidColorBrush(Color.FromRgb(248, 249, 250)), BorderBrush = Brushes.Gainsboro, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(14) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = Strings.BtnCancel, Width = 80, Height = 30, Margin = new Thickness(0, 0, 10, 0), Background = Brushes.White };
            cancel.Click += (s, e) => win.Close();
            var save = new Button { Content = Strings.BtnSave, Width = 80, Height = 30, Background = accent, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, BorderThickness = new Thickness(0), IsDefault = true };
            save.Click += (s, e) =>
            {
                var newSettings = new Dictionary<string, object>
                {
                    { "City", txtCity.Text.Trim() },
                    { "Fahrenheit", chkF.IsChecked == true },
                    { "Use24Hour", chk24.IsChecked == true }
                };

                if (frameData is JObject jFrame)
                    jFrame["PluginSettings"] = JObject.FromObject(newSettings);
                else
                    ((IDictionary<string, object>)frameData)["PluginSettings"] = newSettings;

                try { FrameDataManager.SaveFrameData(); } catch { }

                ApplySettings(newSettings);
                UpdateClock();
                ShowWeatherMessage("⏳", "Loading weather…", "");
                _ = RefreshWeatherAsync();
                win.Close();
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(save);
            footer.Child = buttons;

            var root = new DockPanel();
            DockPanel.SetDock(header, Dock.Top);
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(header);
            root.Children.Add(footer);
            root.Children.Add(body);
            win.Content = root;
            win.ShowDialog();
        }
    }
}
