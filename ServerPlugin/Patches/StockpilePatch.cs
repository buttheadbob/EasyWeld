using System;
using HarmonyLib;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Cube;
using VRage.Game.Entity;

namespace EasyWeld.Patches;

/// <summary>Runs after the game has moved the components it needs from an inventory into a block under construction.</summary>
[HarmonyPatch(typeof(MySlimBlock), nameof(MySlimBlock.MoveItemsToConstructionStockpile), typeof(MyInventoryBase))]
internal static class StockpilePatch
{
    // ReSharper disable once InconsistentNaming
    [HarmonyPostfix]
    private static void Postfix(MySlimBlock __instance, MyInventoryBase fromInventory, MyConstructionStockpile ___m_stockpile, bool __runOriginal)
    {
        // Another plugin refused this, for example to protect a grid
        if (!__runOriginal)
            return;
        try
        {
            SuitCrafter.FillStockpile(__instance, ___m_stockpile, fromInventory);
        }
        catch (Exception e)
        {
            Errors.Report("Making components for a block failed", e);
        }
    }
}
