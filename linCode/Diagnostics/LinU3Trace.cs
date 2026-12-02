using System.Diagnostics;
using Godot;
using Environment = System.Environment;

namespace lin.Diagnostics;

internal sealed class LinU3Trace
{
    internal static bool Enabled => LinTrace.IsVfxDiagnosticsEnabled;

    private static readonly long Epoch = Stopwatch.GetTimestamp();
    private static readonly string LogPath = ProjectSettings.GlobalizePath("user://logs/lin-u3-debug.log");
    private static int _sequence;
    private static int _nextCommand;
    private static bool _initialized;
    private static bool _failed;
    private readonly int _command = ++_nextCommand;
    private readonly string _card;

    internal LinU3Trace(string card) => _card = card;

    internal void Write(string kind, string details = "")
    {
        if (_failed)
            return;

        try
        {
            LinTrace.Info(kind, $"cmd={_command} card={_card} {details}");
            if (!_initialized)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                File.WriteAllText(LogPath, $"[lin-u3] session={DateTimeOffset.Now:O}{Environment.NewLine}");
                _initialized = true;
            }

            File.AppendAllText(LogPath, FormattableString.Invariant(
                $"seq={++_sequence:D5} t_ms={Stopwatch.GetElapsedTime(Epoch).TotalMilliseconds:F1} cmd={_command} card={_card} event={kind} {details}{Environment.NewLine}"));
        }
        catch (IOException error)
        {
            Disable(error);
        }
        catch (UnauthorizedAccessException error)
        {
            Disable(error);
        }
    }

    private static void Disable(Exception error)
    {
        _failed = true;
        Entry.Logger.Warn($"Lin U3 debug file unavailable: {error.Message}");
    }
}
