using System.Text;

namespace TongQue.Core;

/// <summary>按天滚动的简单日志；单文件超过 1MB 时轮转为 .1/.2。</summary>
public static class Log
{
    private static readonly object Gate = new();
    public static string LogDir => Path.Combine(SettingsStore.DataDir, "logs");

    public static void Info(string message) => Write("INFO", message);

    public static void Error(Exception exception) => Write("ERROR", exception.ToString());

    public static void Error(string message) => Write("ERROR", message);

    private static void Write(string level, string message)
    {
        try
        {
            Directory.CreateDirectory(LogDir);
            var path = Path.Combine(LogDir, $"app-{DateTime.Now:yyyyMMdd}.log");
            lock (Gate)
            {
                Roll(path);
                File.AppendAllText(
                    path,
                    $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}",
                    new UTF8Encoding(false));
            }
        }
        catch
        {
            // 日志失败不影响主流程。
        }
    }

    private static void Roll(string path)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length < 1024 * 1024)
                return;

            var second = path + ".2";
            var first = path + ".1";
            if (File.Exists(second))
                File.Delete(second);
            if (File.Exists(first))
                File.Move(first, second, overwrite: true);
            File.Move(path, first, overwrite: true);
        }
        catch
        {
            // 忽略轮转失败。
        }
    }
}
