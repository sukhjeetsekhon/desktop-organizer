using DeskOrganizer.Models;

namespace DeskOrganizer.Services;

/// <summary>
/// Manages named reusable <see cref="StylePreset"/> definitions across panels.
/// </summary>
public sealed class PresetService
{
    private readonly AppConfig _config;
    private readonly Action _saveConfig;

    public PresetService(AppConfig config, Action saveConfig)
    {
        _config = config;
        _saveConfig = saveConfig;
    }

    public IReadOnlyList<StylePreset> Presets => _config.Presets;

    public void SavePreset(string name, PanelStyleConfig sourceStyle)
    {
        var trimmed = name.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return;

        var existing = _config.Presets.FirstOrDefault(p =>
            string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            existing.Style = sourceStyle.Clone();
        }
        else
        {
            _config.Presets.Add(new StylePreset
            {
                Name = trimmed,
                Style = sourceStyle.Clone()
            });
        }

        _saveConfig();
    }

    public void DeletePreset(string name)
    {
        var removed = _config.Presets.RemoveAll(p =>
            string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            _saveConfig();
        }
    }
}
