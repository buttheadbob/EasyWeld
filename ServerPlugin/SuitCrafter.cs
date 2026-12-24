using System;
using System.Collections.Generic;
using Sandbox.Definitions;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.EntityComponents;
using Sandbox.Game.Weapons;
using Sandbox.Game.World;
using Sandbox.ModAPI;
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

    // A suit split into more stacks than this is left alone, as the game goes through all of them for every count
    internal const int MaxStacks = 30;

    private static readonly Func<MyInventory, MyDefinitionId, double> AmountInSuit = (suit, ore) => (double)suit.GetItemAmount(ore);

    private const int TicksBetweenRefills = 60;

    // The Steam IDs of the players who switched it on. Not saved, so it is off again after a restart
    internal static readonly HashSet<ulong> KeepingParts = [];

    private static int ticksToRefill;

    /// <summary>Null while the plugin is off or no world is loaded.</summary>
    public static ConversionTable Table { get; set; }

    public static void ForgetWorld()
    {
        Table = null;
        KeepingParts.Clear();
    }

    /// <summary>Makes what the block still misses after the game has moved the suit's own components into it.</summary>
    public static void FillStockpile(MySlimBlock block, MyConstructionStockpile stockpile, MyInventoryBase source)
    {
        ConversionTable table = Table;
        if (table == null || stockpile == null || !IsWelding(source, out MyInventory suit, out int tier))
            return;
        Dictionary<string, int> missing = MissingFrom(block);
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

    /// <summary>Makes the first component of the projected block that the welder points at. The player's own game needs it in the suit.</summary>
    public static void WeldProjection(MyWelder welder, MyCharacter character, MyCasterComponent aim, float reach)
    {
        // A block that is there already gets its parts straight from ore
        if (welder.GetTargetBlock() is { } target && (!target.IsFullIntegrity || target.HasDeformation))
            return;
        int tier = TierOf(welder);
        if (Table == null || tier == NoWelder || character == null || !CanUse(character, character.GetInventory()))
            return;
        MyWelder.ProjectionRaycastData found = MyWelder.FindProjectedBlock(aim, reach);
        if (found.raycastResult == BuildCheckResult.OK && found.hitCube.BlockDefinition.Components is { Length: > 0 } steps)
            MakeForSuit(character, tier, [steps[0].Definition.Id.SubtypeName]);
    }

    /// <summary>Switches a player's supply of starter parts on or off, and tells whether it is on now.</summary>
    public static bool ToggleParts(ulong steamId)
    {
        if (KeepingParts.Remove(steamId))
            return false;
        KeepingParts.Add(steamId);
        return true;
    }

    /// <summary>Keeps one of each component that blocks start with in the suits of the players who want that.</summary>
    public static void KeepParts()
    {
        if (KeepingParts.Count == 0 || Table is not { } table || ticksToRefill-- > 0)
            return;
        ticksToRefill = TicksBetweenRefills;
        foreach (ulong steamId in KeepingParts)
        {
            // Not there while the player is offline
            if (!MySession.Static.Players.TryGetPlayerById(new MyPlayer.PlayerId(steamId), out MyPlayer player) || player.Character is not { } character)
                continue;
            // The game moves them from the suit into the block, also for steps that can't be built yet
            if (character.CurrentWeapon is MyWelder && character.IsShooting(MyShootActionEnum.PrimaryAction))
                continue;
            try
            {
                MakeForSuit(character, BestWelderIn(character.GetInventory()), table.StarterParts);
            }
            catch (Exception e)
            {
                Errors.Report("Making components for placing blocks failed", e);
            }
        }
    }

    /// <summary>Makes the component that the block was placed with again at once, so a player who keeps parts can place blocks quickly.</summary>
    public static void BlockPlaced(MyCharacter character, IEnumerable<string> used)
    {
        if (KeepingParts.Contains(character.ControlSteamId) && character.CurrentWeapon is MyBlockPlacerBase)
            MakeForSuit(character, BestWelderIn(character.GetInventory()), used);
    }

    private static void MakeForSuit(MyCharacter character, int tier, IEnumerable<string> parts)
    {
        ConversionTable table = Table;
        MyInventory suit = character.GetInventory();
        if (table == null || tier == NoWelder || character.IsDead || !CanUse(character, suit))
            return;
        foreach (string part in parts)
            MakeOne(table, suit, part, tier);
    }

    /// <summary>Makes a part that the suit has none of.</summary>
    internal static bool MakeOne(ConversionTable table, MyInventory suit, string part, int tier)
    {
        MyDefinitionId id = ComponentId(part);
        // The part must not be what takes the suit over the limit of stacks
        if (suit.GetItemAmount(id) >= 1 || suit.ItemCount >= MaxStacks)
            return false;
        // A mod can make the game turn a component into a block item as soon as it is in an inventory
        if (MyDefinitionManager.Static.TryGetComponentBlockDefinition(id) != null)
            return false;
        OreRecipe recipe = table.Find(part, tier);
        if (recipe == null || recipe.CountFor(1, suit, AmountInSuit) == 0)
            return false;

        // The part comes first, so no ore is gone when it can't be added. It may go over the limit of the suit
        var item = (MyObjectBuilder_PhysicalObject)MyObjectBuilderSerializerKeen.CreateNewObject(id);
        if (!(FullSuit.IsSupported ? FullSuit.Add(suit, item) : suit.AddItems(1, item)))
            return false;
        TakeOre(suit, recipe, 1);
        return true;
    }

    // Ship welders and other blocks use the same method of the game with their own inventory
    private static bool IsWelding(MyInventoryBase source, out MyInventory suit, out int tier)
    {
        suit = source as MyInventory;
        tier = NoWelder;
        if (suit?.Owner is MyCharacter { CurrentWeapon: MyWelder welder } character && CanUse(character, suit))
            tier = TierOf(welder);
        return tier != NoWelder;
    }

    private static bool CanUse(MyCharacter character, MyInventory suit) => suit?.ItemCount <= MaxStacks && !BuildsForFree(character);

    private static Dictionary<string, int> MissingFrom(MySlimBlock block)
    {
        var missing = new Dictionary<string, int>(StringComparer.Ordinal);
        block.GetMissingComponents(missing);
        return missing;
    }

    private static IEnumerable<(string Component, int Count)> StepsOf(MySlimBlock block)
    {
        foreach (MyCubeBlockDefinition.Component step in block.BlockDefinition.Components)
            yield return (step.Definition.Id.SubtypeName, step.Count);
    }

    private static MyDefinitionId ComponentId(string subtype) => new(typeof(MyObjectBuilder_Component), subtype);

    private static int TierOf(MyWelder welder) =>
        welder.PhysicalItemDefinition == null ? NoWelder : Array.IndexOf(Welders, welder.PhysicalItemDefinition.Id);

    private static int BestWelderIn(MyInventory suit)
    {
        if (suit == null)
            return NoWelder;
        for (int tier = Welders.Length - 1; tier >= 0; tier--)
        {
            if (suit.GetItemAmount(Welders[tier]) >= 1)
                return tier;
        }
        return NoWelder;
    }

    private static bool BuildsForFree(MyCharacter character) =>
        MySession.Static.CreativeMode || MySession.Static.CreativeToolsEnabled(character.ControlSteamId);

    private static void TakeOre(MyInventory suit, OreRecipe recipe, int count)
    {
        foreach (KeyValuePair<MyDefinitionId, double> ore in recipe.Ores)
            suit.RemoveItemsOfType(MyFixedPoint.Min((MyFixedPoint)(ore.Value * count), suit.GetItemAmount(ore.Key)), ore.Key);
    }
}
