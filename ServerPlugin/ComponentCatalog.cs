using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Definitions;

namespace EasyWeld;

/// <summary>
/// The components of the running game that can be made from ore, for the search box of the welder lists.
/// It never changes once built, so Quasar can search it from its own thread.
/// </summary>
public sealed class ComponentCatalog
{
    private readonly (string Subtype, string Name, string Mod)[] components;

    /// <summary>Keeps the components with a recipe that leads back to ore, by name.</summary>
    public ComponentCatalog(IEnumerable<(string Subtype, string Name, string Mod)> all, Func<string, OreRecipe> findRecipe)
    {
        components = all
            .Where(c => findRecipe(c.Subtype) != null)
            .Select(c => (c.Subtype, string.IsNullOrWhiteSpace(c.Name) ? c.Subtype : c.Name, c.Mod))
            .OrderBy(c => c.Item2, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>Uses the same costs as the welders, so it offers nothing that they would skip.</summary>
    public static ComponentCatalog FromGame(EasyWeldConfig config, float assemblerEfficiency)
    {
        MyBlueprintDefinitionBase[] refinery = ConversionTable.RefineryBlueprints();
        MyProductionBlockDefinition[] blocks = ConversionTable.ProductionBlocks();
        Func<string, MyBlueprintDefinitionBase> blueprintOf = ConversionTable.BlueprintOf(blocks, ConversionTable.GamesPick);
        Func<MyBlueprintDefinitionBase, double> efficiencyOf = ConversionTable.EfficiencyOf(blocks, assemblerEfficiency);
        float oreCost = ConversionTable.OreCostOf(config);
        return new ComponentCatalog(
            MyDefinitionManager.Static.GetPhysicalItemDefinitions().OfType<MyComponentDefinition>()
                .Select(c => (c.Id.SubtypeName, c.DisplayNameText, c.Context == null || c.Context.IsBaseGame ? null : c.Context.ModName)),
            name => blueprintOf(name) is { } blueprint ? OreRecipe.Create(blueprint, refinery, efficiencyOf(blueprint), oreCost) : null);
    }

    /// <summary>The components whose name or subtype holds the text, those that start with it first. No text gives all.</summary>
    public IEnumerable<(string Subtype, string Name, string Mod)> Search(string text, int limit) =>
        components
            .Select(c => (Component: c, Position: Position(c, text ?? "")))
            .Where(c => c.Position >= 0)
            .OrderBy(c => c.Position == 0 ? 0 : 1)
            .Take(limit)
            .Select(c => c.Component);

    // Where the text starts in the name or the subtype, whichever is first. -1 when neither holds it
    private static int Position((string Subtype, string Name, string Mod) component, string text)
    {
        int name = component.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase);
        int subtype = component.Subtype.IndexOf(text, StringComparison.OrdinalIgnoreCase);
        return name < 0 || subtype < 0 ? Math.Max(name, subtype) : Math.Min(name, subtype);
    }
}
