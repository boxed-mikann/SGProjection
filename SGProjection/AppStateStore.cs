using System.Diagnostics;
using System.IO;
using SGProjection.Core.Persistence;
using SGProjection.Core.State;

namespace SGProjection;

internal static class AppStateStore
{
    private static readonly object SaveGate = new();
    private static readonly string AppDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SGProjection");

    public static string StatePath => Path.Combine(AppDirectory, "state.json");

    public static (ProjectState State, bool LoadFailed) Load()
    {
        if (!File.Exists(StatePath))
        {
            return (ProjectState.CreateDefault(), false);
        }

        try
        {
            var json = File.ReadAllText(StatePath);
            if (StateSerializer.TryDeserialize(json, out var state))
            {
                return (state, false);
            }

            var corruptPath = Path.Combine(
                AppDirectory,
                $"state.corrupt-{DateTime.Now:yyyyMMdd-HHmmssfff}.json");
            File.Move(StatePath, corruptPath, overwrite: false);
            AppLog.Write($"State file was invalid and moved to '{corruptPath}'.");
            return (ProjectState.CreateDefault(), true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Failed to read the state file.", exception);
            return (ProjectState.CreateDefault(), true);
        }
    }

    public static void Save(ProjectState state)
    {
        lock (SaveGate)
        {
            Directory.CreateDirectory(AppDirectory);
            var temporaryPath = StatePath + ".tmp";
            File.WriteAllText(temporaryPath, StateSerializer.Serialize(state));
            if (File.Exists(StatePath))
            {
                File.Replace(temporaryPath, StatePath, null);
            }
            else
            {
                File.Move(temporaryPath, StatePath);
            }
        }
    }
}

internal static class AppLog
{
    private static readonly object Gate = new();
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SGProjection",
        "logs",
        "app.log");

    public static void Write(string message, Exception? exception = null)
    {
        var entry = $"{DateTimeOffset.Now:O} {message}{(exception is null ? string.Empty : Environment.NewLine + exception)}{Environment.NewLine}";
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                File.AppendAllText(LogPath, entry);
            }
        }
        catch (Exception logException) when (logException is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Unable to write SGProjection log: {logException}\n{entry}");
        }
    }
}
