using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Simulation;

namespace SpaceAutomationSandbox.UI;

/// <summary>
/// Picks for a program's choices (#154), asked when a ship is given it: one row a choice. Each starts as what the ship already had
/// picked for it, else the ship's target if it fits, else nothing.
/// </summary>
public partial class ProgramPicks : GridContainer
{
    private readonly List<(ProgramChoice Choice, OptionButton Option, List<string> Values)> _rows = new();

    public ProgramPicks()
    {
        Columns = 2;
        AddThemeConstantOverride("h_separation", 12);
        Visible = false;
    }

    /// <summary>What's picked now, choice by choice ("" for nothing).</summary>
    public SortedDictionary<int, string> Picks => new(_rows.ToDictionary(r => r.Choice.Id, r => r.Option.Selected >= 0 && r.Option.Selected < r.Values.Count ? r.Values[r.Option.Selected] : ""));

    /// <summary>The rows for a program's choices; none (and hidden) for a program without any.</summary>
    public void Show(SectorState sector, JobProgram? program, CraftState? craft, MaterialCatalog materials)
    {
        foreach (var child in GetChildren()) { RemoveChild(child); child.QueueFree(); }
        _rows.Clear();
        Visible = program is { Choices.Count: > 0 };
        if (!Visible) return;
        var start = Defaults(sector, program!, craft);
        foreach (var choice in program!.Choices)
        {
            AddChild(new Label { Text = choice.Name });
            var option = new OptionButton { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(220, 0), ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            var values = new List<string> { "" };
            option.AddItem("(pick)");
            foreach (var (value, text, icon) in Options(sector, choice.Kind, craft, materials))
            {
                option.AddIconItem(icon, text);
                values.Add(value);
            }
            option.Select(Math.Max(0, values.IndexOf(start.GetValueOrDefault(choice.Id, ""))));
            AddChild(option);
            _rows.Add((choice, option, values));
        }
    }

    /// <summary>What a choice of a kind can be.</summary>
    private static IEnumerable<(string Value, string Text, Texture2D? Icon)> Options(SectorState sector, ChoiceKind kind, CraftState? craft, MaterialCatalog materials) => kind switch
    {
        ChoiceKind.Station => sector.Crafts.Where(c => Station(c, craft)).OrderBy(c => c.Stats.TotalThrustN > 0).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => (c.Id.Value.ToString(), c.Name, UiIcons.Get(c.IsShipyard ? "shipyard" : c.Stats.TotalThrustN > 0 ? "fleet" : "orbit"))),
        ChoiceKind.Body => sector.Bodies.Where(b => b.Kind != BodyKind.Star).Select(b => (b.Id.Value.ToString(), b.Name, UiIcons.Get(UiIcons.BodyIcon(b)))),
        _ => materials.Materials.Select(m => (m.Id, m.Name, UiIcons.Material(m.Id))),
    };

    private static bool Station(CraftState c, CraftState? craft) => c.Stats.DockingPorts.Count > 0 && !c.IsWreck && SectorState.IsPlayers(c) && c.Id != craft?.Id;

    /// <summary>Where each choice starts (#154, the creator's choice): the ship's own earlier pick, else its target if that fits.</summary>
    public static SortedDictionary<int, string> Defaults(SectorState sector, JobProgram program, CraftState? craft)
    {
        var picks = new SortedDictionary<int, string>();
        var before = craft?.Job is ProgramJob job && job.ProgramId == program.Id ? job.Picks : null;
        foreach (var choice in program.Choices)
        {
            if (before is not null && before.TryGetValue(choice.Id, out var had) && had.Length > 0) { picks[choice.Id] = had; continue; }
            if (craft is null) continue;
            if (choice.Kind == ChoiceKind.Station && sector.Crafts.FirstOrDefault(c => c.Id == craft.TargetCraftId) is { } target && Station(target, craft))
                picks[choice.Id] = target.Id.Value.ToString();
            else if (choice.Kind == ChoiceKind.Body && !craft.TargetBodyId.IsNone && sector.Bodies.Any(b => b.Id == craft.TargetBodyId && b.Kind != BodyKind.Star))
                picks[choice.Id] = craft.TargetBodyId.Value.ToString();
        }
        return picks;
    }
}
