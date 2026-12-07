using System.Collections.Generic;
using System.Linq;
using Godot;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;

namespace SpaceAutomationSandbox.UI;

/// <summary>One design file the editor can open: a built-in one, or the player's, from this game or another (#206).</summary>
public sealed record BlueprintEntry(string Id, string Label, string Path, bool IsBuiltIn, string GameKey = "")
{
    /// <summary>The player's design from another game, or from before designs had games (#206).</summary>
    public bool FromElsewhere => !IsBuiltIn && GameKey != (BlueprintLibrary.GameKey ?? "");
}

/// <summary>
/// Finds and stores design files. Built-in designs ship read-only in res://data/blueprints.
/// Player designs live in user://blueprints (writable in exported games too), each game's in its own folder (#206, see
/// <see cref="DesignFolders"/>). The file name is the design id. Saving can't use a built-in id, so the shipped files are never shadowed.
/// </summary>
public static class BlueprintLibrary
{
    public const string BuiltInDir = "res://data/blueprints";
    public const string UserDir = "user://blueprints";

    /// <summary>The game being played (#206): its key and name; null on the title screen, where every design shows.</summary>
    public static string? GameKey { get; set; }
    public static string GameName { get; set; } = "";

    /// <summary>Show designs from every game, not only this one's (#206): the editor's switch, kept in settings; the shipyard follows it.</summary>
    public static bool ShowAllGames { get; set; }

    private static string UserRoot => ProjectSettings.GlobalizePath(UserDir);

    /// <summary>Built-in designs and the player's: this game's, or every game's with <see cref="ShowAllGames"/> (or <paramref name="all"/>).</summary>
    public static List<BlueprintEntry> List(bool? all = null)
    {
        var entries = new List<BlueprintEntry>();
        if (DirAccess.DirExistsAbsolute(BuiltInDir))
            foreach (var file in DirAccess.GetFilesAt(BuiltInDir).Where(f => f.EndsWith(".json")).OrderBy(f => f))
            {
                var path = $"{BuiltInDir}/{file}";
                entries.Add(new BlueprintEntry(file[..^5], $"{NameIn(path, file[..^5])} (built-in)", path, true));
            }
        foreach (var file in DesignFolders.List(UserRoot, GameKey, all ?? ShowAllGames))
        {
            var entry = new BlueprintEntry(file.Id, NameIn(file.Path, file.Id), file.Path, false, file.GameKey);
            entries.Add(entry.FromElsewhere && GameKey is not null ? entry with { Label = $"{entry.Label} ({(file.GameName.Length > 0 ? file.GameName : file.GameKey.Length > 0 ? "another game" : "from before")})" } : entry);
        }
        return entries;
    }

    private static string NameIn(string path, string id)
    {
        try { return ShipDesign.FromJson(Godot.FileAccess.GetFileAsString(path)).Name; }
        catch (System.FormatException) { return $"{id} (unreadable)"; }
        catch (System.Text.Json.JsonException) { return $"{id} (unreadable)"; }
    }

    public static ShipDesign Load(BlueprintEntry entry) => ShipDesign.FromJson(Godot.FileAccess.GetFileAsString(entry.Path));

    public static bool IsBuiltInId(string id) => Godot.FileAccess.FileExists($"{BuiltInDir}/{id}.json");

    /// <summary>This game already has a design with this id.</summary>
    public static bool UserDesignExists(string id) => DesignFolders.Exists(UserRoot, GameKey, id);

    /// <summary>Writes the design into this game's folder via a temp file (a design from another game becomes this game's copy). Returns the path.</summary>
    public static string Save(ShipDesign design) => DesignFolders.Save(UserRoot, GameKey, GameName, design.Id, design.ToJson());
}
