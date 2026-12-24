using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using PluginSdk.Config;
using Sandbox.Definitions;
using VRage;
using Xunit;

namespace EasyWeld.Tests;

public class ConversionTests
{
    private const int Welder = 0, Enhanced = 1, Proficient = 2, Elite = 3;

    private readonly List<string> warnings = [];

    private ConversionTable Table(EasyWeldConfig config = null, float efficiency = 3f) =>
        ConversionTable.Create(config ?? new EasyWeldConfig(), Recipes.Refinery, Recipes.Find, _ => efficiency,
            ["SteelPlate", "MetalGrid", "Motor", "Girder"], warnings.Add);

    [Fact]
    public void StarterPartsAreTheFirstComponentsAWelderCanMake()
    {
        Assert.Equal(["SteelPlate", "Motor", "Girder"], Table().StarterParts);
        Assert.Equal(["Girder"], Table(new EasyWeldConfig { Welder = ["Girder"], EnhancedWelder = [] }).StarterParts);
    }

    [Fact]
    public void SteelPlateCosts15IronOreByDefault()
    {
        OreRecipe recipe = Table().Find("SteelPlate", Welder);
        Assert.Equal(15.0, Assert.Single(recipe.Ores).Value, 3);
        Assert.Equal(Recipes.Ore("Iron"), recipe.Ores.Single().Key);
    }

    [Fact]
    public void MotorCostsIronAndNickelOre()
    {
        OreRecipe recipe = Table().Find("Motor", Enhanced);
        Assert.Equal(2, recipe.Ores.Count);
        Assert.Equal(14.286, recipe.Ores[Recipes.Ore("Iron")], 3);
        Assert.Equal(6.25, recipe.Ores[Recipes.Ore("Nickel")], 3);
    }

    [Theory]
    [InlineData(1.5f, 3f, 15.0)]
    [InlineData(2f, 3f, 20.0)]
    [InlineData(2f, 1f, 60.0)]
    [InlineData(1.5f, 10f, 4.5)]
    [InlineData(1f, 3f, 15.0)] // below the allowed range, so 1.5 counts
    [InlineData(1000f, 3f, 1000.0)] // above it, so 100 counts
    public void CostFollowsTheSettingAndTheServersEfficiency(float oreCost, float efficiency, double ore)
    {
        OreRecipe recipe = Table(new EasyWeldConfig { OreCost = oreCost }, efficiency).Find("SteelPlate", Welder);
        Assert.Equal(ore, recipe.Ores.Single().Value, 3);
    }

    [Fact]
    public void EachWelderAddsToTheOnesBeforeIt()
    {
        ConversionTable table = Table();
        Assert.Empty(warnings);

        var config = new EasyWeldConfig();
        List<string>[] lists = [config.Welder, config.EnhancedWelder, config.ProficientWelder, config.EliteWelder];
        for (int tier = Welder; tier <= Elite; tier++)
            for (int list = Welder; list <= Elite; list++)
                foreach (string component in lists[list])
                    Assert.Equal(list <= tier, table.Find(component, tier) != null);
    }

    [Theory]
    [InlineData(14.9, 0)]
    [InlineData(15.0, 1)]
    [InlineData(30.0, 2)]
    [InlineData(1000.0, 5)]
    public void CountIsLimitedByTheOreAndByWhatIsWanted(double ironOre, int expected)
    {
        OreRecipe recipe = Table().Find("SteelPlate", Welder);
        Assert.Equal(expected, recipe.CountFor(5, ironOre, (amount, _) => amount));
    }

    [Theory]
    [InlineData("InteriorPlate", Welder)]
    [InlineData("Computer", Enhanced)]
    [InlineData("SolarCell", Proficient)]
    public void TheExactOreIsEnoughAsTheGameStoresIt(string component, int tier)
    {
        OreRecipe recipe = Table().Find(component, tier);
        for (int parts = 1; parts <= 100; parts++)
            Assert.Equal(parts, recipe.CountFor(1000, parts, (times, ore) => (double)(VRage.MyFixedPoint)(recipe.Ores[ore] * times)));
        Assert.Equal(0, recipe.CountFor(5, 0, (amount, _) => amount));
    }

    [Fact]
    public void EveryOreOfTheRecipeIsNeeded()
    {
        OreRecipe recipe = Table().Find("Motor", Enhanced);
        Assert.Equal(0, recipe.CountFor(5, 0, (nickel, ore) => ore == Recipes.Ore("Iron") ? 1000 : nickel));
        Assert.Equal(2, recipe.CountFor(5, 12.5, (nickel, ore) => ore == Recipes.Ore("Iron") ? 1000 : nickel));
    }

    [Fact]
    public void ComponentsThatCantComeFromOreAreSkippedWithAWarning()
    {
        // The test refinery has no cobalt recipe
        var config = new EasyWeldConfig { Welder = ["MetalGrid", "Nonsense", " Girder ", "", null, "Girder"], EnhancedWelder = null };
        ConversionTable table = Table(config);

        Assert.Equal(
        [
            "'MetalGrid' is skipped: its recipe can't be traced back to ore",
            "'Nonsense' is skipped: no block makes a component with that subtype",
        ], warnings);
        Assert.Null(table.Find("MetalGrid", Elite));
        Assert.Null(table.Find("Nonsense", Elite));
        Assert.NotNull(table.Find("Girder", Welder));
    }

    [Fact]
    public void ABrokenRecipeOnlySkipsItsOwnComponent()
    {
        ConversionTable table = ConversionTable.Create(new EasyWeldConfig { Welder = ["Motor", "Girder"], EnhancedWelder = [], ProficientWelder = [], EliteWelder = [] },
            Recipes.Refinery, name => name == "Motor" ? throw new InvalidOperationException("Broken") : Recipes.Find(name), _ => 3, [], warnings.Add);
        Assert.Equal("'Motor' is skipped: its recipe can't be read, InvalidOperationException: Broken", Assert.Single(warnings));
        Assert.NotNull(table.Find("Girder", Welder));
    }

    // The worst refinery of the game makes 0.7 ingots from an ore. Taking the part apart gives back the ingots of its recipe
    [Fact]
    public void NoOreCostLetsPlayersGainIngots()
    {
        double ore = Table(new EasyWeldConfig { OreCost = 0 }).Find("SteelPlate", Welder).Ores.Single().Value;
        Assert.True(ore * 0.7 * 0.7 >= 21 / 3.0, ore.ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void AComponentBelongsToTheFirstWelderThatListsIt()
    {
        ConversionTable table = Table(new EasyWeldConfig { Welder = ["Girder"], EnhancedWelder = ["SteelPlate"], EliteWelder = ["SteelPlate", "Girder"] });
        Assert.NotNull(table.Find("Girder", Welder));
        Assert.Null(table.Find("SteelPlate", Welder));
        Assert.NotNull(table.Find("SteelPlate", Enhanced));
    }

    [Fact]
    public void IngredientsWithoutAnAmountDontCount()
    {
        OreRecipe recipe = OreRecipe.Create(Recipes.Component("X", "21 Ingot/Iron", "0 Ingot/Nickel", "0 Component/X"), Recipes.Refinery, 3, 1);
        Assert.Equal(Recipes.Ore("Iron"), Assert.Single(recipe.Ores).Key);
        Assert.Null(OreRecipe.Create(Recipes.Component("X", "0 Component/X"), Recipes.Refinery, 3, 1)); // like the plushies
    }

    [Theory]
    [InlineData("5 Ingot/Iron", "-5 Ingot/Iron")]
    [InlineData("5 Ingot/Iron", "-1 Ingot/Iron")]
    [InlineData("5 Ingot/Iron", "0.000001 Ingot/Nickel")]
    public void AmountsThatWouldMakeAPartFreeAreRefused(params string[] ingots) =>
        Assert.Null(OreRecipe.Create(Recipes.Component("X", ingots), Recipes.Refinery, 3, 1));

    [Fact]
    public void AnIngotThatNeedsSeveralOresCantBePriced()
    {
        MyBlueprintDefinitionBase plate = Recipes.Component("X", "1 Ingot/Cobalt");
        var alloy = new MyBlueprintDefinition { Prerequisites = [Recipes.Item("1 Ore/Cobalt")], Results = [Recipes.Item("1 Ingot/Cobalt")] };
        Assert.NotNull(OreRecipe.Create(plate, [alloy], 3, 1));
        alloy.Prerequisites = [Recipes.Item("1 Ore/Cobalt"), Recipes.Item("1 Ore/Iron")];
        Assert.Null(OreRecipe.Create(plate, [alloy], 3, 1));
    }

    [Fact]
    public void APartThatOnlyAssemblersWithoutEfficiencyMakeCostsItsFullRecipe()
    {
        MyBlueprintDefinitionBase panel = Recipes.Find("SteelPlate"), other = Recipes.Find("Girder");
        MyAssemblerDefinition full = Assembler(true, panel), normal = Assembler(false, other);
        Assert.Equal(1, ConversionTable.EfficiencyOf([normal, full], 3)(panel));
        Assert.Equal(3, ConversionTable.EfficiencyOf([normal, full], 3)(other));
        Assert.Equal(1, ConversionTable.EfficiencyOf([normal], 3)(panel)); // no assembler makes it
        Assert.Equal(3, ConversionTable.EfficiencyOf([full, Assembler(false, panel, other)], 3)(panel)); // the cheaper one counts

        ConversionTable table = ConversionTable.Create(new EasyWeldConfig(), Recipes.Refinery, Recipes.Find,
            ConversionTable.EfficiencyOf([normal, full], 3), [], warnings.Add);
        Assert.Equal(45, table.Find("SteelPlate", Welder).Ores.Single().Value, 3);
    }

    [Fact]
    public void ARecipeOfAModOnlyCountsWhenABlockCanUseItAndItIsPrimary()
    {
        MyBlueprintDefinition vanilla = Recipes.Component("X", "21 Ingot/Iron"), added = Recipes.Component("X", "1 Ingot/Iron");
        vanilla.IsPrimary = true;
        Assert.Same(vanilla, ConversionTable.BlueprintOf([Assembler(false, vanilla, added)], _ => added)("X"));
        added.IsPrimary = true;
        Assert.Same(added, ConversionTable.BlueprintOf([Assembler(false, vanilla, added)], _ => added)("X"));
        Assert.Same(vanilla, ConversionTable.BlueprintOf([Assembler(false, vanilla)], _ => added)("X"));
        Assert.Null(ConversionTable.BlueprintOf([Assembler(false, vanilla)], _ => added)("Y"));

        // One that makes several things can't be priced, and must not take the place of one that can
        MyBlueprintDefinition several = Recipes.Component("X", "1 Ingot/Iron");
        several.IsPrimary = true;
        several.Results = [Recipes.Item("1 Component/X"), Recipes.Item("1 Component/Z")];
        added.IsPrimary = false;
        Assert.Same(vanilla, ConversionTable.BlueprintOf([Assembler(false, several, vanilla)], _ => several)("X"));
    }

    [Fact]
    public void ASurvivalKitUsesAllTheOreOfARecipe()
    {
        MyBlueprintDefinitionBase fromOre = Recipes.Component("X", "30 Ore/Iron"), fromIngots = Recipes.Component("Y", "30 Ingot/Iron");
        var kit = new MySurvivalKitDefinition { BlueprintClasses = Assembler(false, fromOre, fromIngots).BlueprintClasses };
        Assert.Equal(1, ConversionTable.EfficiencyOf([kit], 3)(fromOre));
        Assert.Equal(3, ConversionTable.EfficiencyOf([kit], 3)(fromIngots));
        Assert.Equal(3, ConversionTable.EfficiencyOf([kit, Assembler(false, fromOre)], 3)(fromOre));
    }

    private static MyAssemblerDefinition Assembler(bool ignoresEfficiency, params MyBlueprintDefinitionBase[] makes)
    {
        var blueprints = new MyBlueprintClassDefinition();
        // The game fills it when it loads its files
        AccessTools.Field(typeof(MyBlueprintClassDefinition), "m_blueprints").SetValue(blueprints,
            new SortedSet<MyBlueprintDefinitionBase>(makes, Comparer<MyBlueprintDefinitionBase>.Create((a, b) =>
                Array.IndexOf(makes, a).CompareTo(Array.IndexOf(makes, b)))));
        return new MyAssemblerDefinition { IgnoreEfficiencyMultiplier = ignoresEfficiency, BlueprintClasses = [blueprints] };
    }

    [Fact]
    public void RecipesWithSeveralResultsAreRefused()
    {
        MyBlueprintDefinitionBase plate = Recipes.Component("X", "21 Ingot/Iron");
        plate.Results = [Recipes.Item("1 Component/X"), Recipes.Item("1 Component/Y")];
        Assert.Null(OreRecipe.Create(plate, Recipes.Refinery, 3, 1));
    }

    [Fact]
    public void RecipeFlagsAndOreIngredientsAreRespected()
    {
        MyBlueprintDefinitionBase plate = Recipes.Component("X", "21 Ingot/Iron", "2 Ore/Iron");
        Assert.Equal(32.0 / 3, OreRecipe.Create(plate, Recipes.Refinery, 3, 1).Ores.Single().Value, 3);
        plate.IgnoreEfficiencyMultiplier = true;
        Assert.Equal(32.0, OreRecipe.Create(plate, Recipes.Refinery, 3, 1).Ores.Single().Value, 3);
        plate.Results[0].Amount = 2;
        Assert.Equal(16.0, OreRecipe.Create(plate, Recipes.Refinery, 3, 1).Ores.Single().Value, 3);
    }

    [Fact]
    public void SettingsSurviveASaveAndLoad()
    {
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            ConfigStorage.SaveXml(new EasyWeldConfig { OreCost = 2, EliteWelder = ["Detector"], ProficientWelder = [] }, path);
            EasyWeldConfig loaded = ConfigStorage.LoadXml<EasyWeldConfig>(path);
            Assert.Equal(2, loaded.OreCost);
            Assert.Equal(["Detector"], loaded.EliteWelder);
            Assert.Empty(loaded.ProficientWelder);
            Assert.Equal(new EasyWeldConfig().Welder, loaded.Welder);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
