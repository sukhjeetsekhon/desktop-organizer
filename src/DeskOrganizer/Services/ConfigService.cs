using System.Text.Json;
using System.Text.Json.Serialization;
using DeskOrganizer.Models;

namespace DeskOrganizer.Services;

/// <summary>
/// Loads and atomically saves <see cref="AppConfig"/> as JSON.
/// Supports portable mode (next to the executable) or %AppData%\DeskOrganizer\config.json.
/// </summary>
public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _configPath;

    public ConfigService()
    {
        var portablePath = Path.Combine(AppContext.BaseDirectory, "config.json");
        if (File.Exists(portablePath))
        {
            _configPath = portablePath;
        }
        else
        {
            var appDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "DeskOrganizer");
            Directory.CreateDirectory(appDataDir);
            _configPath = Path.Combine(appDataDir, "config.json");
        }
    }

    public string ConfigPath => _configPath;

    public AppConfig Load()
    {
        if (!File.Exists(_configPath))
        {
            var defaults = CreateDefaultConfig();
            Save(defaults);
            return defaults;
        }

        try
        {
            var json = File.ReadAllText(_configPath);
            var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
            return config ?? CreateDefaultConfig();
        }
        catch
        {
            return CreateDefaultConfig();
        }
    }

    public void Save(AppConfig config)
    {
        var dir = Path.GetDirectoryName(_configPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tempPath = _configPath + ".tmp";
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _configPath, overwrite: true);
    }

    public static void ExportConfig(AppConfig config, string filePath)
    {
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(filePath, json);
    }

    public static AppConfig? ImportConfig(string filePath)
    {
        var json = File.ReadAllText(filePath);
        return JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
    }

    public static void ExportPanelStyle(PanelStyleConfig style, string filePath)
    {
        var json = JsonSerializer.Serialize(style, JsonOptions);
        File.WriteAllText(filePath, json);
    }

    public static PanelStyleConfig? ImportPanelStyle(string filePath)
    {
        var json = File.ReadAllText(filePath);
        return JsonSerializer.Deserialize<PanelStyleConfig>(json, JsonOptions);
    }

    public static AppConfig CreateDefaultConfig()
    {
        var desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var downloadsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads");

        return new AppConfig
        {
            RunOnStartup = true,
            Panels =
            [
                new PanelConfig
                {
                    Title = "Workspace",
                    X = 60,
                    Y = 60,
                    Width = 440,
                    Height = 380,
                    Tabs =
                    [
                        new TabConfig
                        {
                            Title = "Desktop",
                            TabType = TabType.FolderPortal,
                            FolderPath = desktopPath
                        },
                        new TabConfig
                        {
                            Title = "Downloads",
                            TabType = TabType.FolderPortal,
                            FolderPath = Directory.Exists(downloadsPath) ? downloadsPath : desktopPath
                        },
                        new TabConfig
                        {
                            Title = "Quick Links",
                            TabType = TabType.VirtualGroup
                        }
                    ]
                }
            ],
            Presets =
            [
                new StylePreset { Name = "Dark Acrylic", Style = new PanelStyleConfig() },
                new StylePreset
                {
                    Name = "Midnight Glass",
                    Style = new PanelStyleConfig
                    {
                        InfillColor = "#0F172A",
                        InfillOpacity = 0.72,
                        HeaderColor = "#0B1120",
                        BorderColor = "#6038BDF8",
                        ShadowColor = "#38BDF8",
                        ShadowOpacity = 0.35
                    }
                }
            ]
        };
    }
}
