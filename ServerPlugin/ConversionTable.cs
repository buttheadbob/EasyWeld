using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Definitions;
using VRage.Game;

namespace EasyWeld;

/// <summary>What each welder can make, with its ore cost. Built once per world and again when a setting changes.</summary>
public sealed class ConversionTable
{
    private readonly Dictionary<string, (int Tier, OreRecipe Recipe)> entries = new(StringComparer.Ordinal);

    /// <summary>
    /// The components a player needs in the suit to place blocks, as far as a welder can make them. The game refuses to place a
    /// block without one of its first component.
    /// </summary>
    public List<string> StarterParts { get; private set; } = [];

    /// <summary>The recipe for a component if a welder of this tier can make it, otherwise null.</summary>
    public OreRecipe Find(string component, int tier) =>
        entries.TryGetValue(component, out (int Tier, OreRecipe Recipe) entry) && entry.Tier <= tier ? entry.Recipe : null;

    public static ConversionTable Create(EasyWeldConfig config, float assemblerEfficiency, Action<string> warn) =>
        Create(config, RefineryBlueprints(), BlueprintOf(ProductionBlocks(), GamesPick), EfficiencyOf(ProductionBlocks(), assemblerEfficiency), FirstComponents(), warn);

    internal static MyBlueprintDefinitionBase[] RefineryBlueprints() =>
        MyDefinitionManager.Static.GetBlueprintClass("Ingots")?.ToArray() ?? [];

    // Without those that players can't build. An assembler that a mod hides says nothing about what a part costs them
    internal static MyProductionBlockDefinition[] ProductionBlocks() =>
        MyDefinitionManager.Static.GetAllDefinitions().OfType<MyProductionBlockDefinition>()
            .Where(block => block.Public && block.AvailableInSurvival).ToArray();

    internal static MyBlueprintDefinitionBase GamesPick(MyDefinitionId component) =>
        MyDefinitionManager.Static.TryGetBlueprintDefinitionByResultId(component);

    // A mod can add another recipe for a component, and the game then picks that one, even when no block can use it. So only recipes
    // that a block can use count here, the primary one first
    internal static Func<string, MyBlueprintDefinitionBase> BlueprintOf(MyProductionBlockDefinition[] blocks,
        Func<MyDefinitionId, MyBlueprintDefinitionBase> gamesPick)
    {
        MyBlueprintDefinitionBase[] usable = blocks.SelectMany(b => b.BlueprintClasses).Distinct().SelectMany(c => c).Distinct()
            .Where(b => b.Results?.Length == 1).ToArray();
        return name =>
        {
            var component = new MyDefinitionId(typeof(MyObjectBuilder_Component), name);
            MyBlueprintDefinitionBase picked = gamesPick(component);
            return usable.Where(b => b.Results[0].Id == component)
                .OrderByDescending(b => b.IsPrimary).ThenByDescending(b => ReferenceEquals(b, picked)).FirstOrDefault();
        };
    }

    // Some blocks use the full recipe on every server, and give it back when they take the part apart. A part that only they
    // make has to cost as much, or players could turn it into more than they paid
    internal static Func<MyBlueprintDefinitionBase, double> EfficiencyOf(MyProductionBlockDefinition[] blocks, double serverEfficiency) =>
        blueprint => blocks.Where(b => b.BlueprintClasses.Exists(c => c.ContainsBlueprint(blueprint))).All(b => UsesFullRecipe(b, blueprint))
            ? 1 : serverEfficiency;

    // The Prototech Assembler for all its parts, the Survival Kit for those made straight from ore, and blocks that are no assemblers
    private static bool UsesFullRecipe(MyProductionBlockDefinition block, MyBlueprintDefinitionBase blueprint) =>
        block is not MyAssemblerDefinition assembler
        || assembler.IgnoreEfficiencyMultiplier
        || (assembler is MySurvivalKitDefinition && Array.Exists(blueprint.Prerequisites, item => item.Id.TypeId == typeof(MyObjectBuilder_Ore)));

    // The config file can hold values outside the editor's range
    internal static float OreCostOf(EasyWeldConfig config) =>
        Math.Min(Math.Max(config.OreCost, EasyWeldConfig.MinOreCost), EasyWeldConfig.MaxOreCost);

    // The first components of all blocks a player can place, also those of mods. The most used come first
    private static IEnumerable<string> FirstComponents() =>
        MyDefinitionManager.Static.GetAllDefinitions().OfType<MyCubeBlockDefinition>()
            .Where(block => block.Public && block.AvailableInSurvival && block.Components?.Length > 0)
            .GroupBy(block => block.Components[0].Definition.Id.SubtypeName, StringComparer.Ordinal)
            .OrderByDescending(blocks => blocks.Count())
            .Select(blocks => blocks.Key);

    public static ConversionTable Create(EasyWeldConfig config, MyBlueprintDefinitionBase[] refinery, Func<string, MyBlueprintDefinitionBase> findBlueprint,
        Func<MyBlueprintDefinitionBase, double> efficiencyOf, IEnumerable<string> firstComponents, Action<string> warn)
    {
        var table = new ConversionTable();
        float oreCost = OreCostOf(config);
        List<string>[] tiers = [config.Welder, config.EnhancedWelder, config.ProficientWelder, config.EliteWelder];
        for (int tier = 0; tier < tiers.Length; tier++)
        {
            foreach (string entry in tiers[tier] ?? [])
            {
                string name = entry?.Trim();
                if (string.IsNullOrEmpty(name) || table.entries.ContainsKey(name))
                    continue;

                try
                {
                    MyBlueprintDefinitionBase blueprint = findBlueprint(name);
                    OreRecipe recipe = blueprint == null ? null : OreRecipe.Create(blueprint, refinery, efficiencyOf(blueprint), oreCost);
                    if (recipe == null)
                        warn($"'{name}' is skipped: {(blueprint == null ? "no block makes a component with that subtype" : "its recipe can't be traced back to ore")}");
                    else
                        table.entries.Add(name, (tier, recipe));
                }
                catch (Exception e)
                {
                    // A broken recipe of a mod takes no other component with it
                    warn($"'{name}' is skipped: its recipe can't be read, {e.GetType().Name}: {e.Message}");
                }
            }
        }
        table.StarterParts = firstComponents.Where(table.entries.ContainsKey).ToList();
        return table;
    }
}
