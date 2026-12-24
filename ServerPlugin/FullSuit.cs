using System;
using HarmonyLib;
using Sandbox.Game;
using VRage;
using VRage.Game;

namespace EasyWeld;

/// <summary>
/// Puts a part into a suit that has no room for it. The game refuses to place a block without its first component in the suit.
/// The game itself has no public way to do this.
/// </summary>
internal static class FullSuit
{
    private delegate MyFixedPoint AddItemsInternal(MyInventory suit, MyFixedPoint amount, MyObjectBuilder_PhysicalObject item,
        uint? itemId, int index, bool simplifiedMassAndVolumeCalculation, int maxPositionIndex, int minPositionIndex);

    private static readonly AddItemsInternal AddItems = Find();

    /// <summary>False after a game update that changed the method. A full suit then gets no parts.</summary>
    public static bool IsSupported => AddItems != null;

    public static bool Add(MyInventory suit, MyObjectBuilder_PhysicalObject item) =>
        AddItems(suit, 1, item, null, -1, false, -1, 0) == 0;

    private static AddItemsInternal Find()
    {
        try
        {
            return AccessTools.MethodDelegate<AddItemsInternal>(AccessTools.Method(typeof(MyInventory), "AddItemsInternal"));
        }
        catch (Exception e)
        {
            Errors.Report("Parts can't be put into a full suit, probably after a game update", e);
            return null;
        }
    }
}
