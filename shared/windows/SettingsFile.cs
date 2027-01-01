using System.Text.Json;

namespace WorshipStudio.Remote;

internal sealed class SettingsFile<T>(string name) where T : new()
{
    private readonly string path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WorshipStudioRemote", name);

    public T Load()
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? new T(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new T(); }
    }

    public void Save(T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(value));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"설정을 저장하지 못했습니다.\n{e.Message}", "Worship Studio Remote");
        }
    }
}
