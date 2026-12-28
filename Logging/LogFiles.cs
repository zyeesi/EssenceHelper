using System;
using System.IO;
using System.Linq;

namespace EssenceHelper;

/// <summary>The plugin's log folder: daily logs and corruptions.csv. Can be used from any thread.</summary>
internal sealed class LogFiles(string directory, Action<string> logError)
{
    public string Directory { get; } = directory;

    private readonly object _writeLock = new();
    private string _csvPath;

    /// <summary>
    /// corruptions.csv, or when that one has other columns, the first corruptions-N.csv that is new or has the current ones.
    /// </summary>
    public string CsvPath => _csvPath ??= FindCsvPath();

    private string FindCsvPath()
    {
        for (var n = 1; ; n++)
        {
            var path = Path.Combine(Directory, n == 1 ? "corruptions.csv" : $"corruptions-{n}.csv");
            if (!File.Exists(path) || File.ReadLines(path).FirstOrDefault() == CorruptionLog.CsvHeader)
                return path;
        }
    }

    /// <summary>Appends to "&lt;kind&gt;-&lt;date&gt;.log".</summary>
    public void Append(string kind, string text)
        => Try($"the {kind} log", () => File.AppendAllText(Path.Combine(Directory, $"{kind}-{DateTime.Now:yyyy-MM-dd}.log"), text));

    /// <summary>Appends a row to corruptions.csv, writing the header first if the file is new.</summary>
    public void AppendCsvRow(string row)
    {
        row += Environment.NewLine;
        Try("corruptions.csv", () =>
        {
            if (_csvPath != null && !File.Exists(_csvPath))
                _csvPath = null;
            File.AppendAllText(CsvPath, File.Exists(CsvPath) ? row : CorruptionLog.CsvHeader + Environment.NewLine + row);
        });
    }

    private bool Try(string what, Action write)
    {
        try
        {
            lock (_writeLock)
            {
                System.IO.Directory.CreateDirectory(Directory);
                write();
            }

            return true;
        }
        catch (Exception ex)
        {
            logError($"could not write {what}: {ex.Message}");
            return false;
        }
    }
}
