using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SpaceAutomationSandbox.Simulation;

/// <summary>One line of a material's card: an icon name, the text, the body or craft it points at, and the material to look at next
/// (what it's made from), if any.</summary>
public sealed record MaterialLine(string Icon, string Text, TargetRef Target = default, string? Material = null);

/// <summary>
/// Where a material comes from and what it's for (asked for by the creator before release): click a material in a cargo or build list
/// and get a few lines. From this game: surveyed bodies holding it, nearest first; what makes it (refinery recipes, converters,
/// generators, farms, harvesters, ranches), saying when research is still needed; civilizations that sell it; and what it's used for.
/// When nothing known holds it, the material's own hint (materials.json "found") says where to look.
/// </summary>
public sealed partial class SectorState
{
    /// <summary>The card for <paramref name="materialId"/>; <paramref name="near"/> orders the bodies (the ship you fly, say).</summary>
    public IReadOnlyList<MaterialLine> MaterialSources(string materialId, Vector2D? near = null, int maxBodies = 3)
    {
        var lines = new List<MaterialLine>();
        if (Parts is not { } parts || !parts.Materials.Contains(materialId)) return lines;
        var materials = parts.Materials;
        string Name(string id) => materials.Contains(id) ? materials.Get(id).Name.ToLowerInvariant() : id;
        string Kg(double kg) => kg >= 1000 ? $"{(kg / 1000).ToString("0.##", CultureInfo.InvariantCulture)} t" : $"{kg.ToString("0.##", CultureInfo.InvariantCulture)} kg";
        string List(IReadOnlyDictionary<string, double> kg) => string.Join(" + ", kg.Select(kv => $"{Kg(kv.Value)} {Name(kv.Key)}"));
        string Locked(string partId) => Tech.TechFor(partId) is { } tech && !IsTechUnlocked(tech.Id) ? $" (research {tech.Name})" : "";

        // Mined: surveyed bodies that hold it, nearest first.
        var from = near ?? Vector2D.Zero;
        var holding = _bodies.Where(b => b.Kind != BodyKind.Star && b.IsMineable && b.SurveyedDeposit(materialId, allowBulk: false) > 0)
            .OrderBy(b => GetPosition(b.Id).DistanceTo(from)).ThenBy(b => b.Id.Value).ToList();
        foreach (var body in holding.Take(maxBodies))
            lines.Add(new("mining", $"Mine it on {body.Name}: {Kg(body.SurveyedDeposit(materialId, allowBulk: false))} surveyed", TargetRef.Of(body)));
        if (holding.Count > maxBodies) lines.Add(new("mining", $"…and on {holding.Count - maxBodies} more surveyed bodies."));
        if (holding.Count == 0 && materials.Get(materialId).Found is { Length: > 0 } hint) lines.Add(new("survey", hint));

        // Made: refinery recipes, converters, generators that leave it, and growing or gathering parts.
        var recipes = parts.Recipes.Recipes.Where(r => r.OutputsKg?.ContainsKey(materialId) == true).ToList();
        foreach (var recipe in recipes.Take(3))
        {
            var byproducts = recipe.OutputsKg!.Where(kv => kv.Key != materialId).ToDictionary(kv => kv.Key, kv => (double)kv.Value);
            lines.Add(new("mat_" + materialId, $"A refinery makes it: {List(recipe.InputsKg!.ToDictionary(kv => kv.Key, kv => (double)kv.Value))} → {Kg(recipe.OutputsKg![materialId])}"
                + (byproducts.Count > 0 ? $" (and {List(byproducts)})" : "") + (recipe.OnRequest ? ", when a station asks for it" : ""), Material: recipe.InputsKg!.Keys.First()));
        }
        if (recipes.Count > 3) lines.Add(new("mat_" + materialId, $"…and {recipes.Count - 3} more refinery recipes leave it."));
        foreach (var part in parts.Parts)
        {
            if (part.ConverterOutputsKg?.ContainsKey(materialId) == true && part.ConverterInputsKg is { } inputs && !inputs.ContainsKey(materialId))
                lines.Add(new("power", $"{part.Name}{Locked(part.Id)}: {List(inputs)} → {Kg(part.ConverterOutputsKg[materialId])}, on spare power", Material: inputs.Keys.First()));
            else if (part.GeneratorMakesKg?.ContainsKey(materialId) == true && part.GeneratorBurnsKg is { } burns)
                lines.Add(new("power", $"{part.Name}{Locked(part.Id)} leaves it, burning {List(burns)}"));
        }
        void Grown(Func<Construction.PartDefinition, bool> makes, string how)
        {
            var maker = parts.Parts.Where(makes).OrderBy(p => p.MassKg).FirstOrDefault();
            if (maker is not null) lines.Add(new("life", string.Format(CultureInfo.InvariantCulture, how, maker.Name.ToLowerInvariant() + "s" + Locked(maker.Id))));
        }
        if (materialId == FoodMaterial)
        {
            Grown(p => p.FoodRateKgPerS > 0, "Grown by {0}");
            Grown(p => p.RanchRateKgPerS > 0, "Raised by {0} from tamed animals");
        }
        if (materialId == BiomassMaterial) Grown(p => p.HarvestRateKgPerS > 0, "Gathered by {0} from native plants");

        // Bought.
        var sellers = _factions.Where(f => f.Disposition != Disposition.Hostile && SellsOf(f).Contains(materialId)).Select(f => f.Name).ToList();
        if (sellers.Count > 0) lines.Add(new("trade", $"{string.Join(", ", sellers.Take(3))} sell{(sellers.Count == 1 ? "s" : "")} it"));

        // Used for.
        var into = parts.Recipes.Recipes.Where(r => r.InputsKg?.ContainsKey(materialId) == true).SelectMany(r => r.OutputsKg!.Keys).Where(m => m != materialId && m != ScrapMaterial).Distinct().Select(Name).ToList();
        if (into.Count > 0) lines.Add(new("work", $"Refined into {string.Join(", ", into)}"));
        var builds = parts.Parts.Count(p => p.MaterialsKg?.ContainsKey(materialId) == true);
        if (builds > 0) lines.Add(new("shipyard", $"Used to build {builds} part{(builds == 1 ? "" : "s")}"));
        var burnt = parts.Parts.Where(p => p.GeneratorBurnsKg?.ContainsKey(materialId) == true || p.PropellantKgPerS?.ContainsKey(materialId) == true || p.ConverterInputsKg?.ContainsKey(materialId) == true)
            .Select(p => p.Name).Take(3).ToList();
        if (burnt.Count > 0) lines.Add(new("power", $"Used by {string.Join(", ", burnt)}"));
        if (lines.Count == 0) lines.Add(new("idle", "Nothing makes or uses it yet."));
        return lines;
    }
}
