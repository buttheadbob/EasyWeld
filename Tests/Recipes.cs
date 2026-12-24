using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Sandbox.Definitions;
using VRage;
using VRage.Game;

namespace EasyWeld.Tests;

/// <summary>The vanilla recipes the default settings need, with the amounts from the game's Blueprints.sbc.</summary>
internal static class Recipes
{
    public static readonly MyBlueprintDefinitionBase[] Refinery =
    [
        Make("1000 Ore/Stone", "14 Ingot/Stone", "30 Ingot/Iron", "2.4 Ingot/Nickel", "4 Ingot/Silicon"),
        Make("1 Ore/Iron", "0.7 Ingot/Iron"),
        Make("1 Ore/Nickel", "0.4 Ingot/Nickel"),
        Make("1 Ore/Silicon", "0.7 Ingot/Silicon"),
    ];

    private static readonly Dictionary<string, MyBlueprintDefinitionBase> Components = new(StringComparer.Ordinal)
    {
        ["SteelPlate"] = Component("SteelPlate", "21 Ingot/Iron"),
        ["InteriorPlate"] = Component("InteriorPlate", "3 Ingot/Iron"),
        ["Construction"] = Component("Construction", "8 Ingot/Iron"),
        ["Girder"] = Component("Girder", "6 Ingot/Iron"),
        ["SmallTube"] = Component("SmallTube", "5 Ingot/Iron"),
        ["LargeTube"] = Component("LargeTube", "30 Ingot/Iron"),
        ["Motor"] = Component("Motor", "20 Ingot/Iron", "5 Ingot/Nickel"),
        ["Computer"] = Component("Computer", "0.5 Ingot/Iron", "0.2 Ingot/Silicon"),
        ["Display"] = Component("Display", "1 Ingot/Iron", "5 Ingot/Silicon"),
        ["BulletproofGlass"] = Component("BulletproofGlass", "15 Ingot/Silicon"),
        ["SolarCell"] = Component("SolarCell", "3 Ingot/Nickel", "6 Ingot/Silicon"),
        ["PowerCell"] = Component("PowerCell", "10 Ingot/Iron", "1 Ingot/Silicon", "2 Ingot/Nickel"),
        ["RadioCommunication"] = Component("RadioCommunication", "8 Ingot/Iron", "1 Ingot/Silicon"),
        ["Detector"] = Component("Detector", "5 Ingot/Iron", "15 Ingot/Nickel"),
        ["MetalGrid"] = Component("MetalGrid", "12 Ingot/Iron", "5 Ingot/Nickel", "3 Ingot/Cobalt"),
    };

    public static MyBlueprintDefinitionBase Find(string component) => Components.GetValueOrDefault(component);

    public static OreRecipe Price(string component) =>
        Find(component) is { } blueprint ? OreRecipe.Create(blueprint, Refinery, 3, 1.5) : null;

    public static MyBlueprintDefinition Component(string name, params string[] ingots) =>
        new() { Prerequisites = ingots.Select(Item).ToArray(), Results = [Item("1 Component/" + name)] };

    public static MyDefinitionId Ore(string name) => new(typeof(MyObjectBuilder_Ore), name);

    private static MyBlueprintDefinition Make(string from, params string[] to) =>
        new() { Prerequisites = [Item(from)], Results = to.Select(Item).ToArray() };

    // "0.7 Ingot/Iron"
    public static MyBlueprintDefinitionBase.Item Item(string text)
    {
        string[] parts = text.Split(' ', '/');
        Type type = parts[1] switch
        {
            "Ore" => typeof(MyObjectBuilder_Ore),
            "Ingot" => typeof(MyObjectBuilder_Ingot),
            _ => typeof(MyObjectBuilder_Component),
        };
        return new MyBlueprintDefinitionBase.Item
        {
            Id = new MyDefinitionId(type, parts[2]),
            Amount = (MyFixedPoint)double.Parse(parts[0], CultureInfo.InvariantCulture),
        };
    }
}
