// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Text.Json;

namespace Noxel.Core.Infrastructure;

/// <summary>What a history entry records.</summary>
public enum HistoryKind
{
    DisplayKept, DisplayReverted, DisplayRecovered, PresetApplied, ColorOn, ColorOff, MonitorControl,
    EmergencyReset, SettingsUpgraded, SettingsRestored, SafeMode,
}

/// <summary>One recorded change. Display entries carry the modes so they can be reverted.</summary>
public sealed record HistoryEntry
{
    public DateTimeOffset Time { get; init; } = DateTimeOffset.Now;
    public HistoryKind Kind { get; init; }
    public string Summary { get; init; } = "";
    public string? MonitorId { get; init; }
    public string? Monitor { get; init; }
    /// <summary>Display mode before / after, "WxH@Hz".</summary>
    public string? Before { get; init; }
    public string? After { get; init; }
}

/// <summary>
/// Configuration history: an append-only JSON-lines file (one entry per line), so a crash can lose at most the line
/// being written and never corrupts earlier entries. Bounded: past 1000 lines it is trimmed to the newest 500.
/// Writing is cheap (one small append per change); nothing runs in the background.
/// </summary>
public sealed class ConfigHistory
{
    private const int MaxLines = 1000, KeepLines = 500;
    private readonly string _path;
    private readonly object _gate = new();
    /// <summary>One entry per line: the shared options without indentation (JSON escapes newlines inside strings).</summary>
    private static readonly JsonSerializerOptions LineOptions = new(NoxelJson.Options) { WriteIndented = false };
    public event Action? Changed;

    public ConfigHistory(string path) { _path = path; }

    private static ConfigHistory? _shared;
    /// <summary>The history in the current data folder (created on first use, after portable mode is decided).</summary>
    public static ConfigHistory Shared => _shared ??= new ConfigHistory(AppPaths.History);

    public void Add(HistoryEntry e)
    {
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.AppendAllText(_path, JsonSerializer.Serialize(e, LineOptions) + "\n");
                TrimIfNeeded();
            }
            Changed?.Invoke();
        }
        catch (Exception ex) { Log.Error("History write", ex); }
    }

    /// <summary>Newest first. Unreadable lines are skipped.</summary>
    public IReadOnlyList<HistoryEntry> Recent(int count)
    {
        var list = new List<HistoryEntry>();
        try
        {
            string[] lines;
            lock (_gate) { if (!File.Exists(_path)) return list; lines = File.ReadAllLines(_path); }
            for (int i = lines.Length - 1; i >= 0 && list.Count < count; i--)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                try { if (JsonSerializer.Deserialize<HistoryEntry>(lines[i], NoxelJson.Options) is { } e) list.Add(e); }
                catch (JsonException) { }
            }
        }
        catch (Exception ex) { Log.Error("History read", ex); }
        return list;
    }

    private void TrimIfNeeded()
    {
        var info = new FileInfo(_path);
        if (info.Length < 64 * 1024) return;   // cheap check before counting lines
        var lines = File.ReadAllLines(_path);
        if (lines.Length <= MaxLines) return;
        var tmp = _path + ".tmp";
        File.WriteAllLines(tmp, lines[^KeepLines..]);
        File.Move(tmp, _path, overwrite: true);
    }
}
