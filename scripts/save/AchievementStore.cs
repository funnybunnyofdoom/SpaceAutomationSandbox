using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SpaceAutomationSandbox.Save;

/// <summary>
/// Achievements (#189; the creator's choices: every milestone is one, kept across all your games, ready for Steam (#169), a banner when one is
/// earned). Once a milestone is reached in any game its achievement stays earned, kept in its own small file next to the settings
/// (<c>user://achievements.json</c>), never in a save. A store with no file (dev runs) keeps them for the run only.
/// <para>Steam's names for them are <see cref="SteamName"/>: the milestone id in capitals after <c>ACH_</c>; docs/13_ACHIEVEMENTS.md lists them
/// with their icons for the Steamworks page.</para>
/// </summary>
public sealed class AchievementStore
{
    public const int Version = 1;

    private readonly string? _path;
    private readonly SortedDictionary<string, long> _earned = new(StringComparer.Ordinal);

    private AchievementStore(string? path) => _path = path;

    /// <summary>When each was earned, Unix seconds (by the clock of the computer it was earned on: it's never part of a game).</summary>
    public IReadOnlyDictionary<string, long> Earned => _earned;

    public bool Has(string id) => _earned.ContainsKey(id);

    /// <summary>Steam's API name for an achievement.</summary>
    public static string SteamName(string id) => "ACH_" + id.ToUpperInvariant();

    /// <summary>A store kept for this run only.</summary>
    public static AchievementStore InMemory() => new(null);

    /// <summary>Reads the file, if there is one. One that can't be read is kept aside as <c>.broken</c> and the store starts empty.</summary>
    public static AchievementStore Load(string path)
    {
        var store = new AchievementStore(path);
        if (!File.Exists(path)) return store;
        try
        {
            var dto = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(path), Options) ?? throw new FormatException("Empty.");
            foreach (var (id, when) in dto.Earned ?? new SortedDictionary<string, long>())
                if (id.Length > 0) store._earned[id] = when;
        }
        catch (Exception e) when (e is JsonException or FormatException or IOException or NotSupportedException)
        {
            File.Copy(path, path + ".broken", overwrite: true);
            store._earned.Clear();
        }
        return store;
    }

    /// <summary>Earns any of these not earned yet (milestones reached in the game being played) and saves; returns those new, in the order given.</summary>
    public IReadOnlyList<string> Earn(IEnumerable<string> ids, long unixNow)
    {
        var fresh = ids.Where(id => id.Length > 0 && !_earned.ContainsKey(id)).Distinct().ToList();
        if (fresh.Count == 0) return fresh;
        foreach (var id in fresh) _earned[id] = unixNow;
        Save();
        return fresh;
    }

    private void Save()
    {
        if (_path is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new FileDto { Version = Version, Earned = new SortedDictionary<string, long>(_earned, StringComparer.Ordinal) }, Options));
        File.Move(temp, _path, overwrite: true);
    }

    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    private sealed class FileDto
    {
        public int Version { get; set; }
        public SortedDictionary<string, long>? Earned { get; set; }
    }
}

/// <summary>Where achievements go besides the store: Steam, once it's hooked up (#169). Unlocking one already unlocked does nothing.</summary>
public interface IAchievementPlatform
{
    void Unlock(string steamName);
}
