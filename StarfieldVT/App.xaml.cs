using System.IO;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

using Serilog;

using StarfieldVT.Core;
using StarfieldVT.Core.Export;
using StarfieldVT.Core.Filesystem;
using StarfieldVT.UI.Audio;

namespace StarfieldVT
{
    public partial class App : Application
    {
        private static readonly IStyle[] ModernStyles = BuildModernStyles();

        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
        }

        public static void ApplyTheme(string? theme)
        {
            if (Current is not App app) return;

            var fluentTheme = app.Styles.OfType<FluentTheme>().FirstOrDefault();
            if (fluentTheme == null) return;

            var isModern = theme is "ModernDark" or "ModernLight";
            app.RequestedThemeVariant = theme switch
            {
                "ModernDark" => ThemeVariant.Dark,
                "ModernLight" => ThemeVariant.Light,
                _ => ThemeVariant.Default,
            };

            if (isModern)
            {
                fluentTheme.Palettes.Clear();
                fluentTheme.Palettes[ThemeVariant.Dark] = BuildDarkPalette();
                fluentTheme.Palettes[ThemeVariant.Light] = BuildLightPalette();
                EnsureModernStyles(app);
            }
            else
            {
                fluentTheme.Palettes.Clear();
                RemoveModernStyles(app);
            }
        }

        private static ColorPaletteResources BuildDarkPalette() => new()
        {
            Accent = Color.Parse("#FF38BDF8"),
            RegionColor = Color.Parse("#FF141922"),
            AltHigh = Color.Parse("#FF1E2532"),
            AltLow = Color.Parse("#FF10141C"),
            AltMedium = Color.Parse("#FF1A202C"),
            AltMediumHigh = Color.Parse("#FF232B3A"),
            AltMediumLow = Color.Parse("#FF161B25"),
            BaseHigh = Color.Parse("#FFF1F5F9"),
            BaseLow = Color.Parse("#FF2D3748"),
            BaseMedium = Color.Parse("#FF94A3B8"),
            BaseMediumHigh = Color.Parse("#FFCBD5E1"),
            BaseMediumLow = Color.Parse("#FF64748B"),
            ChromeAltLow = Color.Parse("#FFCBD5E1"),
            ChromeBlackHigh = Color.Parse("#FF000000"),
            ChromeBlackLow = Color.Parse("#FF1E2532"),
            ChromeBlackMedium = Color.Parse("#FF141922"),
            ChromeBlackMediumLow = Color.Parse("#FF1A202C"),
            ChromeDisabledHigh = Color.Parse("#FF334155"),
            ChromeDisabledLow = Color.Parse("#FF64748B"),
            ChromeGray = Color.Parse("#FF475569"),
            ChromeHigh = Color.Parse("#FF334155"),
            ChromeLow = Color.Parse("#FF181E29"),
            ChromeMedium = Color.Parse("#FF1E2532"),
            ChromeMediumLow = Color.Parse("#FF252E3E"),
            ChromeWhite = Color.Parse("#FFFFFFFF"),
            ListLow = Color.Parse("#FF1E293B"),
            ListMedium = Color.Parse("#FF283548"),
        };

        private static ColorPaletteResources BuildLightPalette() => new()
        {
            Accent = Color.Parse("#FF0284C7"),
            RegionColor = Color.Parse("#FFF8FAFC"),
            AltHigh = Color.Parse("#FFFFFFFF"),
            AltLow = Color.Parse("#FFF1F5F9"),
            AltMedium = Color.Parse("#FFF8FAFC"),
            AltMediumHigh = Color.Parse("#FFE2E8F0"),
            AltMediumLow = Color.Parse("#FFF1F5F9"),
            BaseHigh = Color.Parse("#FF0F172A"),
            BaseLow = Color.Parse("#FFCBD5E1"),
            BaseMedium = Color.Parse("#FF475569"),
            BaseMediumHigh = Color.Parse("#FF334155"),
            BaseMediumLow = Color.Parse("#FF64748B"),
            ListLow = Color.Parse("#FFE0F2FE"),
            ListMedium = Color.Parse("#FFBAE6FD"),
        };

        private static IStyle[] BuildModernStyles()
        {
            var button = new Style(x => x.OfType<Button>());
            button.Setters.Add(new Setter(Button.CornerRadiusProperty, new CornerRadius(6)));
            button.Setters.Add(new Setter(Button.PaddingProperty, new Thickness(12, 6)));

            var textBox = new Style(x => x.OfType<TextBox>());
            textBox.Setters.Add(new Setter(TextBox.CornerRadiusProperty, new CornerRadius(6)));

            var tabItem = new Style(x => x.OfType<TabItem>());
            tabItem.Setters.Add(new Setter(TabItem.FontSizeProperty, 15d));
            tabItem.Setters.Add(new Setter(TabItem.FontWeightProperty, FontWeight.SemiBold));
            tabItem.Setters.Add(new Setter(TabItem.PaddingProperty, new Thickness(14, 8)));

            return [button, textBox, tabItem];
        }

        private static void EnsureModernStyles(App app)
        {
            foreach (var style in ModernStyles)
            {
                if (!app.Styles.Contains(style))
                    app.Styles.Add(style);
            }
        }

        private static void RemoveModernStyles(App app)
        {
            foreach (var style in ModernStyles)
                app.Styles.Remove(style);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            ApplyTheme(SettingsManager.Instance.UiTheme);
            var args = (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Args ?? Array.Empty<string>();
            var options = StartupOptions.Parse(args);

            var config = new LoggerConfiguration()
                .Enrich.FromLogContext()
                .WriteTo.Console();
            config = options.Verbose ? config.MinimumLevel.Debug() : config.MinimumLevel.Information();
            if (options.LogFile != null)
            {
                var dir = Path.GetDirectoryName(options.LogFile);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                config = config.WriteTo.File(options.LogFile);
            }
            else
            {
                config = config.WriteTo.File(
                    Path.Combine(AppDataFolder.GetLogDir(), "starfieldvt.log"),
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: 5,
                    rollOnFileSizeLimit: true,
                    fileSizeLimitBytes: 524288000);
            }
            Log.Logger = config.CreateLogger();

            Log.Information("Starfield Voice Tool {Version} starting on {OS} ({Arch})",
                StarfieldVT.Core.AboutInfo.Version(typeof(App).Assembly),
                System.Runtime.InteropServices.RuntimeInformation.OSDescription,
                System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture);
            Log.Information("Log level {Level}, log file {LogFile}",
                options.Verbose ? "Debug (--verbose)" : "Information",
                options.LogFile ?? Path.Combine(AppDataFolder.GetLogDir(), "starfieldvt<date>.log"));
            foreach (var error in options.Errors) Log.Warning("Command line: {Problem}", error);
            if (options.Unknown.Count > 0)
            {
                Log.Warning("Ignoring unknown command-line options {Options}; the known ones are --verbose and --log <file>",
                    options.Unknown);
            }

            // ww2ogg (BnkExtractor) reports conversion problems through its own events, which by
            // default only reach a console the Windows build doesn't have
            // (its trace, about 100 lines per sound, goes below --verbose; see ConverterLog)
            AudioConverter.RouteConverterLog();

            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                Log.Fatal(e.ExceptionObject as Exception, "Unhandled error, the tool will close");
                Log.CloseAndFlush();
            };
            TaskScheduler.UnobservedTaskException += (_, e) =>
                Log.Error(e.Exception, "Unobserved background task error");
            AudioConverter.CleanTempDir();

            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                try
                {
                    desktop.MainWindow = new MainWindow();
                }
                catch (Exception e) when (VoiceIndexPlan.IsIndexLocked(e))
                {
                    // another window or a starfieldvt-export run holds the search index; the window opens normally once it ends
                    Log.Error(e, "The voice line search index is locked by another program");
                    desktop.MainWindow = BuildMessageWindow(VoiceIndexPlan.IndexLockedWindowMessage);
                }
            }

            base.OnFrameworkInitializationCompleted();
        }

        private static Window BuildMessageWindow(string message)
        {
            var close = new Button { Content = "Close", HorizontalAlignment = HorizontalAlignment.Right };
            var panel = new StackPanel { Margin = new Thickness(16), Spacing = 16 };
            panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(close);
            var window = new Window
            {
                Title = "Starfield Voice Tool",
                Width = 460,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Content = panel
            };
            close.Click += (_, _) => window.Close();
            return window;
        }
    }
}
