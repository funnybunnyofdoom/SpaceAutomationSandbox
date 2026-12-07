using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SpaceAutomationSandbox.Save;

/// <summary>A player design file: its id, where it is, and the game it belongs to ("" for one from before designs had games).</summary>
public sealed record DesignFile(string Id, string Path, string GameKey, string GameName);

/// <summary>
/// Where the player's designs are kept (#206): each game's in its own folder, <c>games/&lt;key&gt;/</c> under the designs folder, with
/// <c>game.txt</c> holding the game's name; designs from before games had their own stay at the top, belonging to none. A game sees its
/// own designs, or every game's when the player asks. Plain files, no Godot, so it can be tested.
/// </summary>
public static class DesignFolders
{
    public const string GamesDir = "games", NameFile = "game.txt";

    /// <summary>A new game's key: random, short, safe as a folder name.</summary>
    public static string NewKey() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>A key for a game saved before games had one: the same each time it's loaded, from its seed and name.</summary>
    public static string KeyFor(ulong seed, string gameName)
    {
        ulong hash = 14695981039346656037UL; // FNV-1a
        foreach (var c in gameName) hash = (hash ^ c) * 1099511628211UL;
        return $"s{seed ^ hash:x16}"[..13];
    }

    /// <summary>A key is letters and digits only (it's a folder name).</summary>
    public static bool ValidKey(string key) => key.Length is > 0 and <= 40 && key.All(char.IsAsciiLetterOrDigit);

    /// <summary>The folder a game's designs go in; the top folder without a game.</summary>
    public static string FolderOf(string root, string? gameKey) =>
        gameKey is { } key && ValidKey(key) ? Path.Combine(root, GamesDir, key) : root;

    /// <summary>The designs a game sees: its own, or every game's (and those from before) when <paramref name="all"/>. No game: all.</summary>
    public static List<DesignFile> List(string root, string? gameKey, bool all)
    {
        var files = new List<DesignFile>();
        if (!Directory.Exists(root)) return files;
        all |= gameKey is null || !ValidKey(gameKey);
        if (all) files.AddRange(In(root, ""));
        var games = Path.Combine(root, GamesDir);
        if (Directory.Exists(games))
            foreach (var folder in Directory.GetDirectories(games).OrderBy(f => f, StringComparer.Ordinal))
            {
                var key = Path.GetFileName(folder);
                if (ValidKey(key) && (all || key == gameKey)) files.AddRange(In(folder, key));
            }
        return files;
    }

    private static IEnumerable<DesignFile> In(string folder, string key)
    {
        var name = key.Length > 0 && File.Exists(Path.Combine(folder, NameFile)) ? File.ReadAllText(Path.Combine(folder, NameFile)).Trim() : "";
        return Directory.GetFiles(folder, "*.json").OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => new DesignFile(Path.GetFileNameWithoutExtension(f), f, key, name));
    }

    /// <summary>Writes a design's JSON into its game's folder (and the game's name beside it) via a temp file. Returns the path.</summary>
    public static string Save(string root, string? gameKey, string gameName, string id, string json)
    {
        var folder = FolderOf(root, gameKey);
        Directory.CreateDirectory(folder);
        if (folder != root && gameName.Length > 0) File.WriteAllText(Path.Combine(folder, NameFile), gameName);
        var path = Path.Combine(folder, id + ".json");
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
        return path;
    }

    public static bool Exists(string root, string? gameKey, string id) => File.Exists(Path.Combine(FolderOf(root, gameKey), id + ".json"));
}
