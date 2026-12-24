using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.Weapons;
using VRage.Game;
using VRage.Game.Entity;
using VRage.Game.ModAPI;

namespace EasyWeld.Patches;

/// <summary>Runs when a player presses the button with a tool or a block in hand.</summary>
[HarmonyPatch(typeof(MyEngineerToolBase), nameof(MyEngineerToolBase.BeginShoot))]
internal static class PlacingStartPatch
{
    // ReSharper disable InconsistentNaming
    [HarmonyPostfix]
    private static void Postfix(MyEngineerToolBase __instance, MyShootActionEnum action, MyCharacter ___Owner)
    {
        if (action != MyShootActionEnum.PrimaryAction || ___Owner == null)
            return;
        if (__instance is MyBlockPlacerBase)
            SuitCrafter.PlacingStarted(___Owner);
        else
            SuitCrafter.PlacingDone(___Owner); // the button can have been released with another tool in hand
    }
}

/// <summary>Runs when the button is released. The player's game has asked for the block before that, unless it refused it.</summary>
[HarmonyPatch(typeof(MyBlockPlacerBase), nameof(MyBlockPlacerBase.EndShoot))]
internal static class PlacingEndPatch
{
    [HarmonyPostfix]
    private static void Postfix(MyShootActionEnum action, MyCharacter ___Owner)
    {
        try
        {
            if (action == MyShootActionEnum.PrimaryAction && ___Owner != null)
                SuitCrafter.PlacingEnded(___Owner);
        }
        catch (Exception e)
        {
            Errors.Report("Making components for placing a block failed", e);
        }
    }
}

/// <summary>Runs when a player places the first block of a new grid. The game makes the grid in the background, often after the button is released.</summary>
[HarmonyPatch]
internal static class NewGridPatch
{
    internal static IEnumerable<MethodBase> TargetMethods() =>
        [AccessTools.Method(typeof(MyCubeBuilder), nameof(MyCubeBuilder.SpawnStaticGrid)), AccessTools.Method(typeof(MyCubeBuilder), nameof(MyCubeBuilder.SpawnDynamicGrid))];

    [HarmonyPostfix]
    private static void Postfix(MyEntity builder)
    {
        if (builder is MyCharacter character)
            SuitCrafter.PlacingDone(character);
    }
}

/// <summary>Runs when the game has placed a block, around the method that takes its first component.</summary>
[HarmonyPatch]
internal static class BlockPlacedPatch
{
    // The class is not public
    internal static MethodInfo TargetMethod() =>
        AccessTools.Method(Type.GetType("SpaceEngineers.Game.Entities.MySpaceBuildComponent, SpaceEngineers.Game", true), "AfterSuccessfulBuild");

    // The component can come from the ship that the player sits in, and then nothing is made for it
    [HarmonyPrefix]
    private static void Prefix(MyEntity builder, bool instantBuild, MyComponentList ___m_materialList, out string[] __state)
    {
        __state = null;
        try
        {
            if (!instantBuild && builder is MyCharacter character && character.GetInventory() is { } suit)
                __state = ___m_materialList.RequiredMaterials.Keys.Where(id => suit.GetItemAmount(id) > 0).Select(id => id.SubtypeName).ToArray();
        }
        catch (Exception e)
        {
            Errors.Report("Making the component of a placed block again failed", e);
        }
    }

    [HarmonyPostfix]
    private static void Postfix(MyEntity builder, string[] __state)
    {
        try
        {
            if (builder is not MyCharacter character)
                return;
            SuitCrafter.PlacingDone(character);
            if (__state != null)
                SuitCrafter.BlockPlaced(character, __state);
        }
        catch (Exception e)
        {
            Errors.Report("Making the component of a placed block again failed", e);
        }
    }
}
