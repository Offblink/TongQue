using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TongQue.Core;

public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string DataDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TongQue");

    public static string FilePath => Path.Combine(DataDir, "settings.json");
    public static string BackupPath => Path.Combine(DataDir, "settings.bak.json");
    public static string BadPath => Path.Combine(DataDir, "settings.bad.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
                return new AppSettings();

            var json = File.ReadAllText(FilePath, Encoding.UTF8);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (settings is null)
                throw new JsonException("settings.json 反序列化为 null");

            settings.Rules ??= new List<Rule>();
            return settings;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            TryBackupBadFile();
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(DataDir);
        var json = JsonSerializer.Serialize(settings, JsonOptions);

        Exception? last = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var tmp = FilePath + ".tmp";
            try
            {
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(FilePath))
                {
                    File.Replace(tmp, FilePath, BackupPath);
                }
                else
                {
                    File.Move(tmp, FilePath);
                }

                return;
            }
            catch (Exception ex)
            {
                last = ex;
                Thread.Sleep(100);
            }
        }

        if (last is not null)
            Log.Error(last);
    }

    private static void TryBackupBadFile()
    {
        try
        {
            if (File.Exists(FilePath))
                File.Move(FilePath, BadPath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }
}
