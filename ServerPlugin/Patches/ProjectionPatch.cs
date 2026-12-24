using System;
using HarmonyLib;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.EntityComponents;
using Sandbox.Game.Weapons;
using VRage.Game.ModAPI;

namespace EasyWeld.Patches;

/// <summary>Runs again and again while a player holds the trigger of a welder.</summary>
[HarmonyPatch(typeof(MyWelder), nameof(MyWelder.Shoot))]
internal static class ProjectionPatch
{
    // ReSharper disable InconsistentNaming
    [HarmonyPostfix]
    private static void Postfix(MyWelder __instance, MyShootActionEnum action, MyCharacter ___Owner, MyCasterComponent ___m_raycastComponent, float ___m_distanceMultiplier)
    {
        if (action != MyShootActionEnum.PrimaryAction)
            return;
        try
        {
            SuitCrafter.WeldProjection(__instance, ___Owner, ___m_raycastComponent, ___m_distanceMultiplier);
        }
        catch (Exception e)
        {
            Errors.Report("Making a component for a projected block failed", e);
        }
    }
}
