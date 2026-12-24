using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Sandbox.Definitions;
using Sandbox.Game;
using VRage;
using VRage.Game;
using VRage.Game.Entity;
using VRage.ObjectBuilders;
using VRage.ObjectBuilders.Private;
using VRageMath;
using Xunit;

namespace EasyWeld.Tests;

/// <summary>A real inventory of the game with made-up items, without a world.</summary>
[Collection("Game")]
public sealed class SuitTests : IDisposable
{
    private static readonly string[] Starters = ["SteelPlate", "InteriorPlate", "Construction", "Girder", "SmallTube"];
    private static readonly MyDefinitionId Iron = Recipes.Ore("Iron"), Nickel = Recipes.Ore("Nickel");

    private readonly MyDefinitionManagerBase oldDefinitions = MyDefinitionManagerBase.Static;
    private readonly Func<bool> oldConstrain = MyPerGameSettings.ConstrainInventory;
    private readonly MyDefinitionManager definitions = (MyDefinitionManager)Activator.CreateInstance(typeof(MyDefinitionManager), true);
    private readonly ConversionTable table = ConversionTable.Create(new EasyWeldConfig(), Recipes.Refinery, Recipes.Find, _ => 3, Starters, _ => { });

    static SuitTests()
    {
        MyObjectBuilderType.RegisterFromAssembly(typeof(MyObjectBuilder_Component).Assembly, true);
        MyObjectBuilderSerializerKeen.RegisterFromAssembly(typeof(MyObjectBuilder_Component).Assembly);
        // The game copies these two when it splits a stack
        MyXmlSerializerManager.RegisterSerializer(typeof(MyObjectBuilder_Ore));
        MyXmlSerializerManager.RegisterSerializer(typeof(MyObjectBuilder_PhysicalGunObject));
    }

    public SuitTests()
    {
        Errors.Clear();
        MyDefinitionManagerBase.Static = definitions;
        MyPerGameSettings.ConstrainInventory = () => true;
        foreach (string part in Starters)
            Define(new MyComponentDefinition(), Component(part), 0.003f, 5);
        Define(new MyComponentDefinition(), Component("Motor"), 0.008f, 24);
        Define(new MyPhysicalItemDefinition(), Iron, 0.00037f, 1);
        Define(new MyPhysicalItemDefinition(), Nickel, 0.00037f, 1);
        for (int i = 0; i < 40; i++)
            Define(new MyPhysicalItemDefinition(), Other(i), 0.0001f, 1);
    }

    public void Dispose()
    {
        MyDefinitionManagerBase.Static = oldDefinitions;
        MyPerGameSettings.ConstrainInventory = oldConstrain;
        Errors.Clear();
    }

    [Fact]
    public void PartsNeverTakeASuitOverTheLimitOfStacks()
    {
        MyInventory suit = Suit(room: 10);
        Give(suit, Iron, 1000);
        for (int i = 0; i < SuitCrafter.MaxStacks - 3; i++)
            Give(suit, Other(i), 1);
        foreach (string part in Starters)
            SuitCrafter.MakeOne(table, suit, part, tier: 0);
        Assert.Equal(SuitCrafter.MaxStacks, suit.ItemCount);
        Assert.Equal(1, suit.GetItemAmount(Component(Starters[1])));
        Assert.Equal(0, suit.GetItemAmount(Component(Starters[2])));
    }

    [Fact]
    public void AFullSuitGetsOneOfAPart()
    {
        MyInventory suit = Suit(room: 0.37f);
        Give(suit, Iron, 1000);
        Assert.True(SuitCrafter.MakeOne(table, suit, "InteriorPlate", tier: 0)); // needs more room than its ore
        Assert.False(SuitCrafter.MakeOne(table, suit, "InteriorPlate", tier: 0));
        Assert.Equal(1, suit.GetItemAmount(Component("InteriorPlate")));
        Assert.True(suit.CurrentVolume > suit.MaxVolume);
    }

    [Fact]
    public void APartCostsItsOre()
    {
        MyInventory suit = Suit(room: 10);
        MyDefinitionManager.Static.GetPhysicalItemDefinition(Iron).MaxStackAmount = 10; // the price comes from several stacks
        Give(suit, Iron, 100);
        Give(suit, Nickel, 100);
        Assert.False(SuitCrafter.MakeOne(table, suit, "Motor", tier: 0)); // the first welder can't make it
        Assert.True(SuitCrafter.MakeOne(table, suit, "Motor", tier: 1));
        Assert.False(SuitCrafter.MakeOne(table, suit, "Motor", tier: 1)); // it's there already
        Assert.Equal(1, suit.GetItemAmount(Component("Motor")));
        foreach (KeyValuePair<MyDefinitionId, double> ore in table.Find("Motor", 1).Ores)
            Assert.Equal(100 - ore.Value, (double)suit.GetItemAmount(ore.Key), 3);
    }

    [Fact]
    public void APartThatDoesNotFitCostsNoOre()
    {
        MyInventory suit = Suit(room: 10);
        Give(suit, Iron, 1000);
        Give(suit, Nickel, 1000);
        AccessTools.Field(typeof(MyInventory), "m_maxItemCount").SetValue(suit, 2);
        Assert.False(SuitCrafter.MakeOne(table, suit, "SteelPlate", tier: 0));
        Assert.Equal(1000, suit.GetItemAmount(Iron));
    }

    [Fact]
    public void BlocksThatPlayersCannotBuildSetNoPrices()
    {
        MyAssemblerDefinition normal = Assembler("Normal"), hidden = Assembler("Hidden"), creative = Assembler("Creative");
        hidden.Public = false;
        creative.AvailableInSurvival = false;
        Assert.Equal([normal], ConversionTable.ProductionBlocks());

        MyAssemblerDefinition Assembler(string name)
        {
            var assembler = new MyAssemblerDefinition { Public = true, AvailableInSurvival = true };
            Define(assembler, new MyDefinitionId(typeof(MyObjectBuilder_CubeBlock), name));
            return assembler;
        }
    }

    private static MyDefinitionId Component(string name) => new(typeof(MyObjectBuilder_Component), name);
    private static MyDefinitionId Other(int number) => new(typeof(MyObjectBuilder_Ingot), "Test" + number.ToString(CultureInfo.InvariantCulture));

    private static MyInventory Suit(float room)
    {
        var suit = new MyInventory(room, 100000, Vector3.One, MyInventoryFlags.CanReceive | MyInventoryFlags.CanSend);
        AccessTools.Field(typeof(MyInventory), "m_multiplierEnabled").SetValue(suit, false); // it comes from the world's settings
        return suit;
    }

    private static void Give(MyInventory suit, MyDefinitionId id, int amount) =>
        Assert.True(suit.AddItems(amount, MyObjectBuilderSerializerKeen.CreateNewObject(id)));

    private void Define(MyPhysicalItemDefinition item, MyDefinitionId id, float volume, float mass)
    {
        item.Volume = volume;
        item.Mass = mass;
        item.MaxStackAmount = MyFixedPoint.MaxValue;
        Define(item, id);
    }

    private void Define(MyDefinitionBase item, MyDefinitionId id)
    {
        item.Id = id;
        object set = AccessTools.Property(typeof(MyDefinitionManager), "m_definitions").GetValue(definitions);
        object byId = AccessTools.Field(set.GetType(), "m_definitionsById").GetValue(set);
        PropertyInfo entry = AccessTools.Property(byId.GetType(), "Item");
        entry.SetValue(byId, item, [id]);
    }
}
