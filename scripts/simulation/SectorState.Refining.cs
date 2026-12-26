using System;
using System.Collections.Generic;
using System.Linq;
using SpaceAutomationSandbox.Construction;

namespace SpaceAutomationSandbox.Simulation;

public enum RefineryMode { Automatic, Reserve, OnDemand, Disabled, StationRequests }

/// <summary>Reserve protects each input in kg. OnDemand targets the recipe's first output.</summary>
public sealed record RefineryRule(RefineryMode Mode, long Kg = 0)
{
    public static readonly RefineryRule Automatic = new(RefineryMode.Automatic);
    public static readonly RefineryRule Requested = new(RefineryMode.StationRequests);

    public static RefineryRule Default(RecipeDefinition recipe) => recipe.OnRequest ? Requested : Automatic;

    public bool Allows(CraftState craft, RecipeDefinition recipe)
    {
        switch (Mode)
        {
            case RefineryMode.Automatic: return true;
            case RefineryMode.Reserve:
                foreach (var (id, cost) in recipe.InputsKg!)
                    if (craft.Inventory[id] - cost < Kg) return false;
                return true;
            case RefineryMode.OnDemand: return craft.Inventory[recipe.OutputsKg!.First().Key] < Kg;
            case RefineryMode.StationRequests:
                foreach (var id in recipe.OutputsKg!.Keys)
                    if (craft.Requests.TryGetValue(id, out var target) && craft.Inventory[id] < target) return true;
                return false;
            default: return false;
        }
    }
}

/// <summary>A refining batch in progress: its inputs are held here (out of the inventory) until outputs appear.</summary>
public sealed class RefiningBatch
{
    public RefiningBatch(string recipeId, IReadOnlyDictionary<string, long> inputsKg, double progressKg = 0)
    {
        RecipeId = recipeId;
        InputsKg = new SortedDictionary<string, long>(new Dictionary<string, long>(inputsKg), StringComparer.Ordinal);
        ProgressKg = progressKg;
    }

    public string RecipeId { get; }
    public IReadOnlyDictionary<string, long> InputsKg { get; }
    public double ProgressKg { get; internal set; }
}

/// <summary>
/// Refineries: a craft with refinery parts runs one batch at a time. A batch starts with the first
/// recipe (file order) whose inputs are all in stock; the inputs leave the inventory then. It
/// progresses at the refinery rate (kg of input per second), and on completion its outputs, of
/// exactly the same total mass, enter the inventory. If they don't fit, the batch waits.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>Recipes for refineries (game definitions, not saved). Set when a game is created or loaded.</summary>
    public RecipeCatalog Recipes { get; set; } = RecipeCatalog.Empty;

    /// <summary>Part definitions (game definitions, not saved), for per-part rules such as anchoring. Set with <see cref="Recipes"/>.</summary>
    public PartCatalog? Parts { get; set; }

    private PartDefinition? Catalog(string partId) => Parts is { } parts && parts.TryGet(partId, out var part) ? part : null;

    public ActionResult SetRefineryRule(CraftId id, string recipeId, RefineryMode mode, long kg = 0)
    {
        var craft = GetCraft(id);
        if (!IsPlayers(craft) || craft.IsWreck || craft.Stats.RefiningRateKgPerS <= 0)
            return new(false, "No working refinery here.");
        if (!Recipes.TryGet(recipeId, out var recipe) || !Enum.IsDefined(mode) ||
            (mode == RefineryMode.StationRequests && !recipe.OnRequest)) return new(false, "Invalid recipe or mode.");
        if (mode is RefineryMode.Reserve or RefineryMode.OnDemand)
        {
            if (kg <= 0) return new(false, "Choose a positive amount.");
        }
        else kg = 0;
        var rule = new RefineryRule(mode, kg);
        if (rule == RefineryRule.Default(recipe)) craft.RefineryRules.Remove(recipeId);
        else craft.RefineryRules[recipeId] = rule;
        return new(true, "Refinery updated.");
    }

    private void StepRefining()
    {
        foreach (var craft in _crafts)
        {
            if (craft.Stats.RefiningRateKgPerS <= 0) continue;

            if (craft.RefiningBatch is null)
            {
                foreach (var recipe in Recipes.Recipes)
                {
                    if (!craft.RefineryRules.GetValueOrDefault(recipe.Id, RefineryRule.Default(recipe)).Allows(craft, recipe)) continue;
                    if (craft.Inventory.Shortfall(recipe.InputsKg!).Count > 0) continue;
                    craft.Inventory.TryRemove(recipe.InputsKg!);
                    craft.RefiningBatch = new RefiningBatch(recipe.Id, recipe.InputsKg!);
                    break;
                }
                if (craft.RefiningBatch is null) continue;
            }

            var batch = craft.RefiningBatch;
            if (!Recipes.TryGet(batch.RecipeId, out var running)) continue; // unknown after a data change: hold it untouched
            if (batch.ProgressKg < running.BatchKg && !Operational(craft)) continue;
            if (batch.ProgressKg < running.BatchKg && !UseMachinePower(craft, craft.Stats.RefineryPowerKW * FixedStepClock.TickSeconds)) continue;
            batch.ProgressKg = Math.Min(running.BatchKg,
                batch.ProgressKg + craft.Stats.RefiningRateKgPerS * Tuning.RefiningRateMultiplier * Trait(craft, _refining, CrewSkill.Refining) * FixedStepClock.TickSeconds);
            if (batch.ProgressKg < running.BatchKg) continue;

            long outputKg = 0;
            foreach (var kg in running.OutputsKg!.Values) outputKg += kg;
            if (craft.FreeCargoKg < outputKg) continue; // finished but no room: wait until stock is taken away
            craft.Inventory.Add(running.OutputsKg!);
            craft.RefiningBatch = null;
        }
    }

    /// <summary>Human-readable refinery state, for HUD and panels.</summary>
    public string RefiningStatus(CraftState craft)
    {
        if (craft.Stats.RefiningRateKgPerS <= 0) return "";
        if (craft.RefiningBatch is not { } batch) return "refinery idle (no eligible batch)";
        var name = Recipes.TryGet(batch.RecipeId, out var r) ? r.Name : batch.RecipeId;
        var total = r?.BatchKg ?? 1;
        if (batch.ProgressKg >= total) return $"{name}: done, waiting for storage room";
        return $"{name} {batch.ProgressKg / total * 100:0}%" + (craft.PowerShort && !craft.LegacyFreePower ? " (no power)" : "");
    }
}
