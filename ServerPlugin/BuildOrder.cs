using System;
using System.Collections.Generic;
using System.Linq;

namespace EasyWeld;

/// <summary>Puts the components a block misses in the order it is built, so short ore goes into what is needed next.</summary>
public static class BuildOrder
{
    /// <summary>
    /// The game adds up what a block misses by component, but a block can use the same component in several steps.
    /// What the block already has belongs to its first steps, so the missing ones are split over the later steps.
    /// </summary>
    public static List<(string Component, int Count)> Sort(IEnumerable<(string Component, int Count)> steps,
        Dictionary<string, int> missing)
    {
        (string Component, int Count)[] all = steps.ToArray();
        var present = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach ((string component, int count) in all)
        {
            if (!present.ContainsKey(component))
                present[component] = missing.TryGetValue(component, out int lacking) ? -lacking : 0;
            present[component] += count;
        }

        var sorted = new List<(string Component, int Count)>();
        foreach ((string component, int count) in all)
        {
            int covered = Math.Min(Math.Max(present[component], 0), count);
            present[component] -= covered;
            if (covered < count)
                sorted.Add((component, count - covered));
        }
        return sorted;
    }
}
