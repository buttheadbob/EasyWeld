using System.Linq;
using Xunit;

namespace EasyWeld.Tests;

public class ComponentCatalogTests
{
    private static readonly ComponentCatalog Catalog = new(
    [
        ("RadioCommunication", "Radio-comm Component", null),
        ("SteelPlate", "Steel Plate", null),
        ("LargeTube", "Large Steel Tube", null),
        ("InteriorPlate", " ", "Some Mod"),
        ("MetalGrid", "Metal Grid", null), // the test refinery has no cobalt recipe
        ("Unknown", "Unknown", null),
    ], Recipes.Price);

    private static string[] Search(string text, int limit = 200) => Catalog.Search(text, limit).Select(c => c.Subtype).ToArray();

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void NoTextGivesEveryComponentThatOreCanMakeByName(string text) =>
        Assert.Equal(["InteriorPlate", "LargeTube", "RadioCommunication", "SteelPlate"], Search(text));

    [Fact]
    public void NamesThatStartWithTheTextComeFirst() => Assert.Equal(["SteelPlate", "LargeTube"], Search("steel"));

    [Fact]
    public void TheSubtypeIsSearchedToo() => Assert.Equal(["RadioCommunication"], Search("communication"));

    [Fact]
    public void TheLimitCounts() => Assert.Equal(["InteriorPlate", "LargeTube"], Search("", 2));

    [Fact]
    public void NothingFoundIsEmpty() => Assert.Empty(Search("grid"));

    [Fact]
    public void AComponentWithoutANameShowsItsSubtype() =>
        Assert.Equal(("InteriorPlate", "InteriorPlate", "Some Mod"), Assert.Single(Catalog.Search("interior", 10)));
}
