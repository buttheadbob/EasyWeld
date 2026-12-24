using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Entities.Cube;
using VRage.Game;
using VRage.Game.Entity;

namespace EasyWeld.Patches;

/// <summary>Runs when the game has placed a block, around the method that takes its first component.</summary>
[HarmonyPatch]
internal static class BlockPlacedPatch
{
    // The class is not public
    internal static MethodInfo TargetMethod() =>
        AccessTools.Method(Type.GetType("SpaceEngineers.Game.Entities.MySpaceBuildComponent, SpaceEngineers.Game", true), "AfterSuccessfulBuild");

    // ReSharper disable InconsistentNaming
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
            if (__state != null && builder is MyCharacter character)
                SuitCrafter.BlockPlaced(character, __state);
        }
        catch (Exception e)
        {
            Errors.Report("Making the component of a placed block again failed", e);
        }
    }
}
