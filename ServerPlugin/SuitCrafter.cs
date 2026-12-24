using System;
using System.Collections.Generic;
using Sandbox.Definitions;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.Weapons;
using Sandbox.Game.World;
using VRage;
using VRage.Game;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.ObjectBuilders.Private;

namespace EasyWeld;

/// <summary>Makes components from the ore in a character's suit. Everything here runs on the game thread.</summary>
internal static class SuitCrafter
{
    // The vanilla hand welders, worst to best. The index is the tier.
    private static readonly MyDefinitionId[] Welders =
    [
        new(typeof(MyObjectBuilder_PhysicalGunObject), "WelderItem"),
        new(typeof(MyObjectBuilder_PhysicalGunObject), "Welder2Item"),
        new(typeof(MyObjectBuilder_PhysicalGunObject), "Welder3Item"),
        new(typeof(MyObjectBuilder_PhysicalGunObject), "Welder4Item"),
    ];

    private const int NoWelder = -1;

    // Both are kept, as they are used many times a second
    private static readonly List<MyPlayer> Players = [];
    private static readonly Func<MyInventory, MyDefinitionId, double> AmountInSuit = (suit, ore) => (double)suit.GetItemAmount(ore);

    /// <summary>Null while the plugin is off or no world is loaded.</summary>
    public static ConversionTable Table { get; set; }

    /// <summary>Makes what the block still misses after the game has moved the suit's own components into it.</summary>
    public static void FillStockpile(MySlimBlock block, MyConstructionStockpile stockpile, MyInventoryBase source)
    {
        ConversionTable table = Table;
        if (table == null || stockpile == null)
            return;
        // Ship welders and other blocks use the same method with their own inventory
        if (source is not MyInventory { Owner: MyCharacter character } suit || character.CurrentWeapon is not MyWelder welder)
            return;
        int tier = TierOf(welder, suit);
        if (tier == NoWelder || BuildsForFree(character))
            return;

        var missing = new Dictionary<string, int>(StringComparer.Ordinal);
        block.GetMissingComponents(missing);
        if (missing.Count == 0)
            return;

        stockpile.ClearSyncList();
        try
        {
            foreach ((string component, int wanted) in BuildOrder.Sort(StepsOf(block), missing))
            {
                OreRecipe recipe = table.Find(component, tier);
                if (recipe == null)
                    continue;
                int count = recipe.CountFor(wanted, suit, AmountInSuit);
                // The parts come first, so the player loses nothing when a plugin that watches the suit fails
                if (count > 0 && stockpile.AddItems(count, ComponentId(component)))
                    TakeOre(suit, recipe, count);
                // The later steps can't be built before this one, so the ore they would take is left for it
                if (count < wanted)
                    break;
            }
        }
        finally
        {
            // Also after an error, or the players' games would miss the parts made before it
            block.CubeGrid.SendStockpileChanged(block, stockpile.GetSyncList());
            stockpile.ClearSyncList();
        }
    }

    /// <summary>
    /// Keeps one of each starter part in the suits of players who hold a block or a welder. A client refuses to place a block
    /// without its first component before the server hears of it, and the server isn't told which block the player holds.
    /// </summary>
    public static void MakeStarterParts()
    {
        ConversionTable table = Table;
        if (table == null)
            return;

        try
        {
            Players.AddRange(MySession.Static.Players.GetOnlinePlayers());
            foreach (MyPlayer player in Players)
            {
                MyCharacter character = player.Character;
                if (character == null || character.IsDead || character.MarkedForClose)
                    continue;
                MyInventory suit = character.GetInventory();
                if (suit == null)
                    continue;

                // The game moves these parts into any later step of the block being welded. Made again at once, they would use up
                // the ore that the step being built still lacks, so nothing is made while the welder works
                int tier = character.CurrentWeapon switch
                {
                    MyWelder when character.IsShooting(MyShootActionEnum.PrimaryAction) => NoWelder,
                    MyWelder welder => TierOf(welder, suit),
                    MyBlockPlacerBase => BestWelderIn(suit),
                    _ => NoWelder,
                };
                if (tier == NoWelder || BuildsForFree(character))
                    continue;

                foreach (string part in table.StarterParts)
                {
                    MyDefinitionId id = ComponentId(part);
                    if (suit.GetItemAmount(id) >= 1)
                        continue;
                    OreRecipe recipe = table.Find(part, tier);
                    if (recipe == null || recipe.CountFor(1, suit, AmountInSuit) == 0 || !FitsOnceOreIsGone(suit, recipe, id))
                        continue;
                    List<(MyDefinitionId Ore, MyFixedPoint Amount)> taken = TakeOre(suit, recipe, 1);
                    if (suit.AddItems(1, MyObjectBuilderSerializerKeen.CreateNewObject(id)))
                        continue;
                    foreach ((MyDefinitionId ore, MyFixedPoint amount) in taken)
                        suit.AddItems(amount, MyObjectBuilderSerializerKeen.CreateNewObject(ore));
                }
            }
        }
        finally
        {
            Players.Clear();
        }
    }

    private static IEnumerable<(string Component, int Count)> StepsOf(MySlimBlock block)
    {
        foreach (MyCubeBlockDefinition.Component step in block.BlockDefinition.Components)
            yield return (step.Definition.Id.SubtypeName, step.Count);
    }

    private static MyDefinitionId ComponentId(string subtype) => new(typeof(MyObjectBuilder_Component), subtype);

    // A player's own game puts a welder away when it leaves the suit, but the server doesn't check that. Without this check a
    // changed client could go on using a welder that it gave to someone else
    private static int TierOf(MyWelder welder, MyInventory suit)
    {
        int tier = welder.PhysicalItemDefinition == null ? NoWelder : Array.IndexOf(Welders, welder.PhysicalItemDefinition.Id);
        return tier != NoWelder && suit.GetItemAmount(Welders[tier]) > 0 ? tier : NoWelder;
    }

    private static int BestWelderIn(MyInventory suit)
    {
        for (int tier = Welders.Length - 1; tier >= 0; tier--)
        {
            if (suit.GetItemAmount(Welders[tier]) > 0)
                return tier;
        }
        return NoWelder;
    }

    private static bool BuildsForFree(MyCharacter character) =>
        MySession.Static.CreativeMode || MySession.Static.CreativeToolsEnabled(character.ControlSteamId);

    private static List<(MyDefinitionId Ore, MyFixedPoint Amount)> TakeOre(MyInventory suit, OreRecipe recipe, int count)
    {
        var taken = new List<(MyDefinitionId, MyFixedPoint)>();
        foreach (KeyValuePair<MyDefinitionId, double> ore in recipe.Ores)
            taken.Add((ore.Key, suit.RemoveItemsOfType(AmountOf(suit, ore, count), ore.Key)));
        return taken;
    }

    private static MyFixedPoint AmountOf(MyInventory suit, KeyValuePair<MyDefinitionId, double> ore, int count) =>
        MyFixedPoint.Min((MyFixedPoint)(ore.Value * count), suit.GetItemAmount(ore.Key));

    // A full suit can still take the part when the ore it costs makes enough room
    private static bool FitsOnceOreIsGone(MyInventory suit, OreRecipe recipe, MyDefinitionId part)
    {
        MyPhysicalItemDefinition partDefinition = MyDefinitionManager.Static.TryGetPhysicalItemDefinition(part);
        if (partDefinition == null)
            return false;

        double volume = 0, mass = 0;
        foreach (KeyValuePair<MyDefinitionId, double> ore in recipe.Ores)
        {
            MyPhysicalItemDefinition oreDefinition = MyDefinitionManager.Static.TryGetPhysicalItemDefinition(ore.Key);
            if (oreDefinition == null)
                return false;
            MyFixedPoint amount = AmountOf(suit, ore, 1);
            volume += FreedRoom(amount, oreDefinition.Volume, suit.ItemCount);
            mass += FreedRoom(amount, oreDefinition.Mass, suit.ItemCount);
        }
        // The game takes the freed room as a number of the parts being added
        return suit.ComputeAmountThatFits(part, InParts(volume, partDefinition.Volume), InParts(mass, partDefinition.Mass)) >= 1;
    }

    // The game stores the volume and mass of one ore to the nearest unit of MyFixedPoint and rounds those of a stack down.
    // The freed room is counted the same way, less a unit for every stack, so ore isn't taken for a part that won't fit
    internal static double FreedRoom(MyFixedPoint amount, float perUnit, int stacks) =>
        (double)(amount * perUnit) - (stacks + 2) * (double)MyFixedPoint.SmallestPossibleValue;

    // Parts from mods can have no volume or no mass. A float is off by up to 6 in 100 million, so a little is left out
    private static float InParts(double freed, float perPart) => perPart > 0 ? (float)(freed * (1 - 1e-6) / perPart) : 0;
}
