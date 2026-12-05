using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Core;
using SpaceAutomationSandbox.Simulation;

namespace SpaceAutomationSandbox.UI;

/// <summary>
/// The nano block builder (#161): pick a tier, add the part chosen in the palette to the block's slots, name it, make it. The block
/// joins the palette and is kept with the game. Above the grid, so the palette stays to hand.
/// </summary>
public partial class BlueprintEditorView
{
    /// <summary>The game's nano blocks, for the palette.</summary>
    public Func<IReadOnlyList<NanoBlockEntry>> NanoBlockList { get; set; } = () => Array.Empty<NanoBlockEntry>();

    /// <summary>The best nano block tier researched (0: none yet).</summary>
    public Func<int> NanoTier { get; set; } = () => 0;

    /// <summary>Why these parts can't be a block of this tier, or null.</summary>
    public Func<int, IReadOnlyList<string>, string?> NanoBlocker { get; set; } = (_, _) => "Nano blocks aren't available here.";

    /// <summary>Makes a block (tier, parts, name): its entry, or why not.</summary>
    public Func<int, IReadOnlyList<string>, string, (NanoBlockEntry? Entry, string? Error)> MakeNano { get; set; } = (_, _, _) => (null, "Nano blocks aren't available here.");

    /// <summary>Takes a block out of the palette.</summary>
    public Func<string, bool> RemoveNano { get; set; } = _ => false;

    private PanelContainer _nanoBox = null!;
    private OptionButton _nanoTier = null!;
    private Label _nanoAbout = null!, _nanoPreview = null!;
    private HFlowContainer _nanoSlots = null!;
    private LineEdit _nanoName = null!;
    private Button _nanoAdd = null!, _nanoMake = null!, _nanoRemove = null!;
    private readonly List<string> _nanoParts = new();
    private string? _nanoSeenPart;

    private void BuildNano(VBoxContainer centre)
    {
        _nanoBox = new PanelContainer { Visible = false };
        centre.AddChild(_nanoBox);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 4);
        _nanoBox.AddChild(box);

        var top = new HBoxContainer();
        box.AddChild(top);
        top.AddChild(UiTheme.Header("Nano block"));
        _nanoTier = new OptionButton { FocusMode = FocusModeEnum.None, TooltipText = "A higher tier holds more parts, each smaller" };
        for (var tier = 1; tier <= NanoBlocks.MaxTier; tier++) _nanoTier.AddItem($"Mk{tier}", tier);
        _nanoTier.ItemSelected += _ => SyncNano();
        top.AddChild(_nanoTier);
        _nanoAbout = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill, ThemeTypeVariation = "HudText", AutowrapMode = TextServer.AutowrapMode.WordSmart };
        top.AddChild(_nanoAbout);
        top.AddChild(ActionButton("Close", ToggleNano));

        _nanoSlots = new HFlowContainer();
        _nanoSlots.AddThemeConstantOverride("h_separation", 3);
        box.AddChild(_nanoSlots);

        var row = new HBoxContainer();
        box.AddChild(row);
        _nanoName = new LineEdit { PlaceholderText = "Block name (optional)", MaxLength = SectorState.MaxNanoNameLength, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _nanoName.TextSubmitted += _ => _nanoName.ReleaseFocus();
        row.AddChild(_nanoName);
        row.AddChild(_nanoMake = ActionButton("Make block", MakeNanoBlock));
        row.AddChild(_nanoRemove = ActionButton("Remove from palette", RemoveNanoBlock));
        _nanoMake.TooltipText = "Puts the block in the palette (Nano blocks), kept with this game";
        _nanoRemove.TooltipText = "Takes the nano block chosen in the palette out of it. Ships built with it keep it.";

        _nanoPreview = new Label { ThemeTypeVariation = "HudText", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(300, 0) };
        box.AddChild(_nanoPreview);
    }

    private void ToggleNano()
    {
        _nanoBox.Visible = !_nanoBox.Visible;
        if (_nanoBox.Visible)
        {
            var best = Math.Max(1, NanoTier());
            if (_nanoParts.Count == 0) _nanoTier.Select(best - 1);
        }
        SyncNano();
    }

    private int ChosenNanoTier => _nanoTier.GetSelectedId();

    /// <summary>Shows the builder's slots, what the block would do, and what stands in its way.</summary>
    private void SyncNano()
    {
        if (_nanoBox is null || !_nanoBox.Visible) return;
        var tier = ChosenNanoTier;
        var researched = NanoTier();
        for (var i = 0; i < NanoBlocks.MaxTier; i++)
            _nanoTier.SetItemText(i, $"Mk{i + 1}{(i + 1 > researched ? " (research)" : "")}");
        _nanoAbout.Text = NanoBlocks.Describe(tier) + ".";

        foreach (var child in _nanoSlots.GetChildren()) { _nanoSlots.RemoveChild(child); child.QueueFree(); }
        for (var slot = 0; slot < NanoBlocks.Slots(tier); slot++)
        {
            if (slot < _nanoParts.Count)
            {
                var index = slot;
                var id = _nanoParts[slot];
                var button = new Button
                {
                    Text = _catalog.TryGet(id, out var part) ? part.Name : id, Icon = PartSprites.Icon(id), FocusMode = FocusModeEnum.None,
                    TooltipText = "Take it out of the block", TextureFilter = TextureFilterEnum.Nearest,
                };
                button.AddThemeConstantOverride("icon_max_width", 24);
                button.Pressed += () => { _nanoParts.RemoveAt(index); SyncNano(); };
                _nanoSlots.AddChild(button);
            }
            else if (slot == _nanoParts.Count)
            {
                var chosen = _selectedPart is { } sel && _catalog.TryGetListed(sel, out var p) ? p : null;
                _nanoAdd = ActionButton(chosen is null ? "+ (choose a part)" : $"+ {chosen.Name}", AddNanoPart);
                _nanoAdd.TooltipText = "Adds the part chosen in the palette";
                _nanoAdd.Disabled = chosen is null;
                _nanoSlots.AddChild(_nanoAdd);
            }
            else _nanoSlots.AddChild(new Label { Text = "  (empty)  ", Modulate = new Color(1, 1, 1, 0.4f) });
        }

        var blocker = NanoBlocker(tier, _nanoParts);
        _nanoMake.Disabled = blocker is not null;
        _nanoRemove.Disabled = _selectedPart is not { } chosenId || NanoBlockList().All(e => e.PartId != chosenId);
        if (blocker is null && _catalog.TryGet(NanoBlocks.IdOf(tier, _nanoParts), out var block))
        {
            var facts = PartFacts.Of(block, _catalog.Materials).Skip(1).Select(f => f.Text);
            _nanoPreview.Text = $"{block.MassKg / 1000:0.##} t, built from {string.Join(", ", block.Bill.Kg.Select(m => $"{m.Value:0} kg {(_catalog.Materials.Contains(m.Key) ? _catalog.Materials.Get(m.Key).Name.ToLowerInvariant() : m.Key)}"))}.\n{string.Join("\n", facts)}";
            _nanoPreview.Modulate = Colors.White;
        }
        else
        {
            _nanoPreview.Text = blocker ?? "";
            _nanoPreview.Modulate = WarningColor;
        }
    }

    private void AddNanoPart()
    {
        if (_selectedPart is not { } id || _nanoParts.Count >= NanoBlocks.Slots(ChosenNanoTier)) return;
        _nanoParts.Add(id);
        SyncNano();
    }

    private void MakeNanoBlock()
    {
        var (entry, error) = MakeNano(ChosenNanoTier, _nanoParts.ToList(), _nanoName.Text);
        if (entry is null) { SetStatus(error ?? "Can't make that block.", ErrorColor); return; }
        _nanoParts.Clear();
        _nanoName.Text = "";
        RebuildPalette();
        Choose(entry.PartId);
        SetStatus($"'{entry.Name}' is in the palette, under Nano blocks.", OkColor);
        UiSounds.Play("place");
        SyncNano();
    }

    private void RemoveNanoBlock()
    {
        if (_selectedPart is not { } id || !RemoveNano(id)) return;
        RebuildPalette();
        _selectedPart = _palette.FirstOrDefault()?.Id;
        SetStatus("Taken out of the palette. Ships built with it keep it.", OkColor);
        SyncNano();
    }

    /// <summary>Dev/test hook: <c>--nano-builder</c> opens the builder with these parts in it.</summary>
    public void DevNano(int tier, IEnumerable<string> partIds)
    {
        _nanoParts.Clear();
        _nanoParts.AddRange(partIds);
        if (!_nanoBox.Visible) ToggleNano();
        _nanoTier.Select(tier - 1);
        _search.Text = "nano"; // the palette shows the nano blocks
        FilterPalette();
        SyncNano();
    }
}
