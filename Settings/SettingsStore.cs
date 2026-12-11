using System.IO;
using System.Text.Json;

namespace MagicSection.Settings;

public sealed class SettingsStore
{
    private readonly string _directory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "JSE", "MagicSection");
    private string FilePath => Path.Combine(_directory, "settings.json");

    public SectionSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new SectionSettings();
            var loaded = JsonSerializer.Deserialize<SectionSettings>(File.ReadAllText(FilePath));
            return loaded ?? new SectionSettings();
        }
        catch
        {
            // A corrupt or old settings file must not prevent the add-in from opening.
            return new SectionSettings();
        }
    }

    public void Save(SectionSettings settings)
    {
        Directory.CreateDirectory(_directory);
        var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
        var temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, json);
        if (File.Exists(FilePath))
        {
            File.Delete(FilePath);
        }
        File.Move(temporary, FilePath);
    }
}
