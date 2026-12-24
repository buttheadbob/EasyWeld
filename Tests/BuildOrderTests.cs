using System;
using System.Collections.Generic;
using Xunit;

namespace EasyWeld.Tests;

public class BuildOrderTests
{
    // The vanilla Basic Assembler, which needs steel plates in its first and its last step
    private static readonly (string, int)[] Assembler =
        [("SteelPlate", 60), ("Construction", 40), ("Motor", 10), ("Display", 4), ("Computer", 80), ("SteelPlate", 20)];

    [Fact]
    public void AnEmptyBlockMissesItsStepsInOrder()
    {
        var missing = new Dictionary<string, int>(StringComparer.Ordinal) { ["SteelPlate"] = 80, ["Construction"] = 40, ["Motor"] = 10, ["Display"] = 4, ["Computer"] = 80 };
        Assert.Equal(Assembler, BuildOrder.Sort(Assembler, missing));
    }

    [Fact]
    public void WhatTheBlockHasBelongsToItsFirstSteps()
    {
        var missing = new Dictionary<string, int>(StringComparer.Ordinal) { ["SteelPlate"] = 78, ["Construction"] = 39 };
        Assert.Equal([("SteelPlate", 58), ("Construction", 39), ("SteelPlate", 20)], BuildOrder.Sort(Assembler, missing));
    }

    [Fact]
    public void AFinishedFirstStepLeavesOnlyTheLaterOne()
    {
        var missing = new Dictionary<string, int>(StringComparer.Ordinal) { ["SteelPlate"] = 5, ["Computer"] = 80 };
        Assert.Equal([("Computer", 80), ("SteelPlate", 5)], BuildOrder.Sort(Assembler, missing));
    }

    [Fact]
    public void ACompleteBlockMissesNothing() => Assert.Empty(BuildOrder.Sort(Assembler, new Dictionary<string, int>(StringComparer.Ordinal)));
}
