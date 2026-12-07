using System.Diagnostics;
using System.Runtime.CompilerServices;
using Godot;
using lin.Characters;
using lin.Settings;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using LinDebugSettings = lin.Settings.Debug;
using Environment = System.Environment;

namespace lin.Diagnostics;

/// <summary>
/// Low-overhead, channelized diagnostics for the Lin skin. Diagnostics never
/// participate in combat timing or animation decisions.
/// </summary>
internal static class LinTrace
{
    private static readonly long Epoch = Stopwatch.GetTimestamp();
    private static int _sequence;

    internal static double SecondsAt(long timestamp) =>
        (timestamp - Epoch) / (double)Stopwatch.Frequency;

    internal static bool IsVfxDiagnosticsEnabled =>
        ReadDebug().VfxDiagnosticsEnabled || LegacyU3Switch;

    internal static bool IsPerformanceDiagnosticsEnabled
    {
        get
        {
            var debug = ReadDebug();
            return debug.PerformanceDiagnosticsEnabled ||
                debug.VfxDiagnosticsEnabled;
        }
    }

    internal static bool IsCardPlayDiagnosticsEnabled =>
        ReadDebug().CardPlayDiagnosticsEnabled;

    internal static bool IsSpineDiagnosticsEnabled =>
        ReadDebug().SpineDiagnosticsEnabled;

    internal static bool IsAudioDiagnosticsEnabled =>
        ReadDebug().AudioDiagnosticsEnabled;

    internal static void Info(string eventName, string details = "")
    {
        if (IsVfxDiagnosticsEnabled)
            Write(eventName, details);
    }

    internal static void CardPlayInfo(string eventName, string details = "")
    {
        if (IsCardPlayDiagnosticsEnabled)
            Write(eventName, details);
    }

    internal static void SpineInfo(string eventName, string details = "")
    {
        if (IsSpineDiagnosticsEnabled)
            Write(eventName, details);
    }

    internal static void AudioInfo(string eventName, string details = "")
    {
        if (IsAudioDiagnosticsEnabled)
            Write(eventName, details);
    }

    internal static void VfxRaw(string message)
    {
        if (!IsVfxDiagnosticsEnabled)
            return;

        try
        {
            Entry.Logger.Info($"{message}");
        }
        catch
        {
            // Diagnostics must not affect gameplay.
        }
    }

    internal static string Card(CardModel? card)
    {
        if (card == null)
            return "card=null";

        try
        {
            string title;
            try { title = card.Title.Replace("\"", "'"); }
            catch { title = "?"; }
            return $"card={card.Id} runtime={card.GetType().Name} title=\"{title}\" " +
                $"type={card.Type} playIndex={card.CurrentPlayIndex} " +
                $"owner={card.Owner?.Character?.Id?.ToString() ?? "none"}";
        }
        catch
        {
            return "card=unavailable";
        }
    }

    internal static string Creature(Creature? creature)
    {
        if (creature == null)
            return "creature=null";

        try
        {
            var node = NCombatRoom.Instance?.GetCreatureNode(creature);
            var visuals = node?.Visuals as Node2D;
            string position = visuals == null
                ? "pos=none"
                : $"pos=({visuals.GlobalPosition.X:F1},{visuals.GlobalPosition.Y:F1})";
            return $"creature={creature.Name} alive={creature.IsAlive} {position}";
        }
        catch
        {
            return $"creature={creature.Name} pos=unavailable";
        }
    }

    internal static string Timeline(Creature? creature)
    {
        try
        {
            return NCombatRoom.Instance?.GetCreatureNode(creature)?.Visuals is LinCreatureVisuals visuals
                ? $"single={visuals.SingleAttack != null} u1={visuals.U1Attack != null} " +
                $"random={visuals.RandomAttack != null} skill={visuals.SkillVisual != null} " +
                $"u4={visuals.U4Buff != null}"
                : "visuals=none";
        }
        catch
        {
            return "timeline=unavailable";
        }
    }

    internal static string CommandId(object command) =>
        $"cmd={command.GetType().Name}#{RuntimeHelpers.GetHashCode(command):x8}";

    private static void Write(string eventName, string details)
    {
        try
        {
            int sequence = Interlocked.Increment(ref _sequence);
            Entry.Logger.Info(
                $"[lin-trace] seq={sequence:D5} t={SecondsAt(Stopwatch.GetTimestamp()):F3} " +
                $"event={eventName}{(string.IsNullOrEmpty(details) ? string.Empty : " " + details)}");
        }
        catch
        {
            // Diagnostics must not affect gameplay.
        }
    }

    private static LinDebugSettings ReadDebug()
    {
        try
        {
            return LinVisualSettings.Read().Debug ?? new LinDebugSettings();
        }
        catch
        {
            return new LinDebugSettings();
        }
    }

    private static bool LegacyU3Switch =>
        OS.GetCmdlineUserArgs().Contains("--lin-u3-debug") ||
        Environment.GetEnvironmentVariable("LIN_U3_DEBUG") == "1";
}
