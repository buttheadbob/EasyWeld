using System.Collections.Generic;
using PluginSdk.Config;

namespace EasyWeld;

/// <summary>Plugin settings. Each welder also makes everything the welders before it can.</summary>
public class EasyWeldConfig : PluginConfig
{
    /// <summary>
    /// Taking a part apart gives its ingots back. The Basic Refinery makes 0.7 ingots from an ore, so below 1 / 0.7 = 1.43 a player
    /// would get more ingots by making parts and taking them apart than by refining the ore.
    /// </summary>
    public const float MinOreCost = 1.5f;
    public const float MaxOreCost = 100f;
    public const float DefaultOreCost = 1.5f;

    /// <summary>The source of the search box that Quasar shows for the component lists.</summary>
    public const string ComponentLookup = "components";

    [BoolOption("Let hand welders make missing components from ore in the suit")]
    public bool Enabled { get; set => SetField(ref field, value); } = true;

    [FloatOption(MinOreCost, MaxOreCost, "Ore cost compared with a refinery and an assembler. 1.5 needs half as much ore again, 2 needs twice as much")]
    public float OreCost { get; set => SetField(ref field, value); } = DefaultOreCost;

    [ListOption(description: "Component subtypes the Welder can make from ore")]
#if PLUGIN_SDK_1_3
    [Lookup(ComponentLookup)]
#endif
    public List<string> Welder { get; set => SetField(ref field, value); } =
        ["SteelPlate", "InteriorPlate", "Construction", "Girder", "SmallTube", "LargeTube"];

    [ListOption(description: "Component subtypes the Enhanced Welder adds")]
#if PLUGIN_SDK_1_3
    [Lookup(ComponentLookup)]
#endif
    public List<string> EnhancedWelder { get; set => SetField(ref field, value); } =
        ["Motor", "Computer", "Display"];

    [ListOption(description: "Component subtypes the Proficient Welder adds")]
#if PLUGIN_SDK_1_3
    [Lookup(ComponentLookup)]
#endif
    public List<string> ProficientWelder { get; set => SetField(ref field, value); } =
        ["BulletproofGlass", "SolarCell", "PowerCell"];

    [ListOption(description: "Component subtypes the Elite Welder adds")]
#if PLUGIN_SDK_1_3
    [Lookup(ComponentLookup)]
#endif
    public List<string> EliteWelder { get; set => SetField(ref field, value); } =
        ["RadioCommunication", "Detector"];
}
