using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Definitions;
using VRage.Game;

namespace EasyWeld;

/// <summary>The ore one component costs when it is made in the suit.</summary>
public sealed class OreRecipe
{
    // The game stores amounts in millionths, so the ore for some parts can be a millionth short of their exact cost
    private const double Tolerance = 2e-6;

    // Far below any normal recipe. A cost that is rounded to nothing would make the part free
    private const double LeastOre = 1e-4;

    private readonly Dictionary<MyDefinitionId, double> ores = new();

    /// <summary>Ore amount per component, by ore.</summary>
    public IReadOnlyDictionary<MyDefinitionId, double> Ores => ores;

    /// <summary>
    /// Follows the component's recipe back to ore through the refinery recipes.
    /// Null when part of it can't be made from ore, or when a mod's odd amounts would make it free.
    /// </summary>
    public static OreRecipe Create(MyBlueprintDefinitionBase component, IEnumerable<MyBlueprintDefinitionBase> refineryBlueprints,
        double assemblerEfficiency, double oreCost)
    {
        if (component.Prerequisites == null || component.Prerequisites.Length == 0 || component.Results.Length != 1)
            return null;

        double made = (double)component.Results[0].Amount;
        double efficiency = component.IgnoreEfficiencyMultiplier ? 1.0 : assemblerEfficiency;
        double scale = oreCost / (made * efficiency);
        if (!(scale > 0) || double.IsInfinity(scale))
            return null;

        var recipe = new OreRecipe();
        foreach (MyBlueprintDefinitionBase.Item item in component.Prerequisites)
        {
            if (item.Amount < 0)
                return null;
            if (item.Amount == 0)
                continue;
            MyDefinitionId ore = item.Id;
            double orePerItem = 1.0;
            if (item.Id.TypeId != typeof(MyObjectBuilder_Ore) && !TryFindOre(item.Id, refineryBlueprints, out ore, out orePerItem))
                return null;

            recipe.ores.TryGetValue(ore, out double amount);
            recipe.ores[ore] = amount + (double)item.Amount * orePerItem * scale;
        }
        return recipe.ores.Count == 0 || recipe.ores.Values.Min() < LeastOre ? null : recipe;
    }

    /// <summary>How many components the available ore is enough for, up to the number wanted.</summary>
    public int CountFor<T>(int wanted, T source, Func<T, MyDefinitionId, double> amountIn)
    {
        double count = wanted;
        foreach (KeyValuePair<MyDefinitionId, double> ore in ores)
        {
            double amount = amountIn(source, ore.Key);
            count = amount > 0 ? Math.Min(count, Math.Floor((amount + Tolerance) / ore.Value)) : 0;
            if (count <= 0)
                return 0;
        }
        return (int)count;
    }

    // The recipe of the ore with the ingot's own name: stone also gives iron, but iron ingots are priced in iron ore
    private static bool TryFindOre(MyDefinitionId ingot, IEnumerable<MyBlueprintDefinitionBase> refineryBlueprints,
        out MyDefinitionId ore, out double orePerIngot)
    {
        ore = new MyDefinitionId(typeof(MyObjectBuilder_Ore), ingot.SubtypeId);
        orePerIngot = 0;
        if (ingot.TypeId != typeof(MyObjectBuilder_Ingot))
            return false;

        foreach (MyBlueprintDefinitionBase blueprint in refineryBlueprints)
        {
            if (blueprint.Prerequisites?.Length != 1 || blueprint.Prerequisites[0].Id != ore)
                continue;
            foreach (MyBlueprintDefinitionBase.Item result in blueprint.Results)
            {
                if (result.Id != ingot || result.Amount <= 0)
                    continue;
                orePerIngot = (double)blueprint.Prerequisites[0].Amount / (double)result.Amount;
                return orePerIngot > 0;
            }
        }
        return false;
    }
}
