using System.Globalization;
using CsCheck;
using PenguinPlank.Contracts.Costing;
using PenguinPlank.Domain.Costing;
using PenguinPlank.Web.Costing;

namespace PenguinPlank.UnitTests.Web;

public sealed class RecipeChecksTests
{
    [Fact]
    public void CheckWidth_ThirteenStripsOfThreeQuartersInAnInchesWideNinePointSevenFive_Matches()
    {
        PartEdit part = Part(width: 9.75m, Strip("Maple", 13, 0.75m, 10));

        WidthCheck check = RecipeChecks.CheckWidth(part);

        Assert.Equal(WidthState.Match, check.State);
        Assert.Equal(9.75m, check.Total);
        Assert.Contains("9.75 in, matching the 9.75 in finished width", check.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckWidth_CountChangedToTwelve_ShowsNineInchesAndThreeQuartersShort()
    {
        PartEdit part = Part(width: 9.75m, Strip("Maple", 12, 0.75m, 10));

        WidthCheck check = RecipeChecks.CheckWidth(part);

        Assert.Equal(WidthState.Under, check.State);
        Assert.Equal(0.75m, check.Difference);
        Assert.Contains("9.00 in", check.Message, StringComparison.Ordinal);
        Assert.Contains("0.75 in short", check.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckWidth_StripsWiderThanThePart_ShowsHowFarOver()
    {
        PartEdit part = Part(width: 9.75m, Strip("Maple", 14, 0.75m, 10));

        WidthCheck check = RecipeChecks.CheckWidth(part);

        Assert.Equal(WidthState.Over, check.State);
        Assert.Equal(0.75m, check.Difference);
        Assert.Contains("0.75 in over", check.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckWidth_MultipleGroups_SumsEachCountTimesWidth()
    {
        PartEdit part = Part(width: 12m, Strip("Maple", 4, 2m, 10), Strip("Walnut", 2, 2m, 20));

        Assert.Equal(WidthState.Match, RecipeChecks.CheckWidth(part).State);
    }

    [Fact]
    public void CheckWidth_MissingValues_IsIncompleteAndNamesWhatIsNeeded()
    {
        PartEdit part = Part(width: null, Strip("Maple", 3, null, 10), Strip("Walnut", 0, 2m, 20));

        WidthCheck check = RecipeChecks.CheckWidth(part);

        Assert.Equal(WidthState.Incomplete, check.State);
        Assert.Contains("the part's finished width", check.Needs);
        Assert.Contains("the strip width of wood group 1", check.Needs);
        Assert.Contains("the strip count of wood group 2", check.Needs);
        Assert.StartsWith("Enter the part's finished width", check.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckWidth_NoWoodGroups_IsIncomplete()
    {
        PartEdit part = Part(width: 9.75m);

        Assert.Equal(WidthState.Incomplete, RecipeChecks.CheckWidth(part).State);
    }

    [Fact]
    public void Validate_CompleteRecipe_HasNoIssues()
    {
        Assert.Empty(RecipeChecks.Validate(Recipe(Part(width: 12m, Strip("Maple", 6, 2m, 10)))));
    }

    [Fact]
    public void Validate_EachRuleBroken_ReportsTheFieldInTheOrderItAppearsOnScreen()
    {
        PartEdit part = Part(width: 9.75m, Strip("", 0, 0.00001m, -1m));
        part.Name = "  ";
        part.Quantity = 101;
        part.Grain = "Diagonal";
        part.WastePercent = null;
        part.LengthInches = 0;
        part.ThicknessInches = 12.00001m;

        RecipeField[] fields = [.. RecipeChecks.Validate(Recipe(part)).Select(issue => issue.Field)];

        Assert.Equal(
            [
                RecipeField.PartName, RecipeField.Pieces, RecipeField.Construction, RecipeField.Waste, RecipeField.Length,
                RecipeField.Thickness, RecipeField.StripWood, RecipeField.StripCount, RecipeField.StripWidth, RecipeField.StripPrice,
            ],
            fields);
    }

    [Fact]
    public void Validate_StripWidthsDoNotAddUp_ReportsAWidthTotalIssueOnThatPart()
    {
        var recipe = Recipe(Part(width: 12m, Strip("Maple", 6, 2m, 10)), Part(width: 9.75m, Strip("Maple", 12, 0.75m, 10)));
        recipe.Parts[1].Name = "Top";

        RecipeIssue issue = Assert.Single(RecipeChecks.Validate(recipe));

        Assert.Equal(1, issue.PartIndex);
        Assert.Equal(RecipeField.WidthTotal, issue.Field);
    }

    [Fact]
    public void Validate_DuplicatePartNames_FlagsTheSecondOne()
    {
        var recipe = Recipe(Part(width: 12m, Strip("Maple", 6, 2m, 10)), Part(width: 12m, Strip("Maple", 6, 2m, 10)));
        recipe.Parts[0].Name = "Top";
        recipe.Parts[1].Name = " top ";

        RecipeIssue issue = Assert.Single(RecipeChecks.Validate(recipe));

        Assert.Equal((1, RecipeField.PartName), (issue.PartIndex, issue.Field));
    }

    [Fact]
    public void Validate_NoPartsOrTooMany_IsRejected()
    {
        Assert.NotEmpty(RecipeChecks.Validate(new RecipeEdit { Parts = [] }));
        Assert.NotEmpty(RecipeChecks.Validate(new RecipeEdit { Parts = [.. Enumerable.Range(0, RecipeChecks.MaximumParts + 1).Select(_ => new PartEdit())] }));
    }

    [Fact]
    public void Totals_AllGroupsPriced_ReportsBoardFeetAndCostWithoutAnIncompleteFlag()
    {
        // 18 x 1 x 12 in, one piece, 10% waste = 1.65 board feet at $10.
        RecipeTotals totals = RecipeChecks.Totals(Recipe(Part(width: 12m, length: 18m, thickness: 1m, waste: 10m, Strip("Maple", 2, 6m, 10m))));

        Assert.Equal(1.65m, totals.BoardFeet);
        Assert.Equal(16.5m, totals.Cost);
        Assert.False(totals.CostIsIncomplete);
        Assert.Equal(0, totals.UnpricedGroups);
    }

    [Fact]
    public void Totals_ABlankPrice_MakesTheCostIncompleteButAnExplicitZeroDoesNot()
    {
        PartEdit blank = Part(width: 12m, length: 12m, thickness: 1m, waste: 0m, Strip("Maple", 1, 6m, 10m), Strip("Walnut", 1, 6m, null));
        PartEdit zero = Part(width: 12m, length: 12m, thickness: 1m, waste: 0m, Strip("Maple", 1, 6m, 10m), Strip("Walnut", 1, 6m, 0m));

        RecipeTotals withBlank = RecipeChecks.Totals(Recipe(blank));
        RecipeTotals withZero = RecipeChecks.Totals(Recipe(zero));

        Assert.True(withBlank.CostIsIncomplete);
        Assert.Equal(1, withBlank.UnpricedGroups);
        Assert.Equal(5m, withBlank.Cost);
        Assert.False(withZero.CostIsIncomplete);
        Assert.Equal(0, withZero.UnpricedGroups);
        Assert.Equal(5m, withZero.Cost);
    }

    [Fact]
    public void Totals_NothingPriced_HasNoCostAndIsIncomplete()
    {
        RecipeTotals totals = RecipeChecks.Totals(Recipe(Part(width: 12m, Strip("Maple", 6, 2m, null))));

        Assert.NotNull(totals.BoardFeet);
        Assert.Null(totals.Cost);
        Assert.True(totals.CostIsIncomplete);
    }

    [Fact]
    public void Totals_AnIncompletePart_HasNoBoardFeet()
    {
        PartEdit part = Part(width: 12m, Strip("Maple", 6, 2m, 10m));
        part.LengthInches = null;

        Assert.Null(RecipeChecks.Totals(Recipe(part)).BoardFeet);
    }

    [Fact]
    public void Totals_MatchTheServerEstimateForAnyValidRecipe()
    {
        Gen.Select(
            Gen.Int[1, 400].Select(value => value / 4m),
            Gen.Int[1, 40].Select(value => value / 8m),
            Gen.Int[1, 12],
            Gen.Int[0, 300].Select(value => value / 10m),
            Gen.Int[1, 6],
            Gen.Int[1, 60].Select(value => value / 8m),
            Gen.Int[0, 4000].Select(value => value / 100m)).Sample(
            input =>
            {
                (decimal length, decimal thickness, int pieces, decimal waste, int count, decimal stripWidth, decimal price) = input;
                PartEdit part = Part(count * stripWidth, length, thickness, waste, Strip("Maple", count, stripWidth, price));
                part.Quantity = pieces;
                RecipeTotals totals = RecipeChecks.Totals(Recipe(part));
                IReadOnlyList<LumberRequirement> server = LumberEstimator.Estimate(
                [
                    new LumberProduct(length, count * stripWidth, thickness, pieces, waste, [new LumberStrip("Maple", count, stripWidth, price)]),
                ]);
                return totals.BoardFeet == server.Sum(item => item.BoardFeet) && totals.Cost == server.Sum(item => item.Cost);
            },
            iter: 1000);
    }

    [Fact]
    public void Validate_AgreesWithTheServerPolicyForAnyRecipe()
    {
        Gen.Int[0, int.MaxValue].Select(seed => BuildRecipe(new Random(seed))).Sample(
            recipe => (RecipeChecks.Validate(recipe).Count == 0) == ServerAccepts(recipe),
            iter: 3000);
    }

    private static RecipeEdit BuildRecipe(Random random)
    {
        string[] names = ["Top", "top ", "Base", " ", "x"];
        string[] grains = ["Face", "Edge", "End", "Diagonal"];
        decimal[] sizes = [-1m, 0m, 0.00001m, 6m, 9.75m, 12m, 100000000m];
        decimal[] thicknesses = [-1m, 0m, 1.00001m, 1m, 1.25m];
        decimal[] wastes = [-1m, 0m, 20m, 0.00001m, 100000000m];
        decimal[] stripWidths = [-1m, 0m, 0.00001m, 0.75m, 1.5m, 3m];
        decimal?[] prices = [null, -1m, 0m, 1.0000001m, 10m];
        string[] woods = ["Maple", string.Empty, "Walnut"];
        T Pick<T>(T[] values) => values[random.Next(values.Length)];

        PartEdit BuildPart()
        {
            var part = new PartEdit
            {
                Name = Pick(names),
                Quantity = random.Next(-1, 103),
                Grain = Pick(grains),
                LengthInches = Pick(sizes),
                WidthInches = Pick(sizes),
                ThicknessInches = Pick(thicknesses),
                WastePercent = random.Next(8) == 0 ? null : Pick(wastes),
                Strips = [],
            };
            int groups = random.Next(0, 4);
            for (int index = 0; index < groups; index++)
            {
                part.Strips.Add(Strip(Pick(woods), random.Next(-1, 5), Pick(stripWidths), Pick(prices)));
            }

            // Half of the time, make the strips fill the part so the width rule is exercised, not only the other rules.
            if (random.Next(2) == 0 && part.Strips.Count > 0)
            {
                part.WidthInches = part.Strips.Where(strip => strip.Count > 0 && strip.WidthInches > 0).Sum(strip => strip.Count * strip.WidthInches!.Value);
            }

            return part;
        }

        return new RecipeEdit { Parts = [.. Enumerable.Range(0, random.Next(0, 4)).Select(_ => BuildPart())] };
    }

    private static bool ServerAccepts(RecipeEdit recipe)
    {
        if (recipe.Parts.Count is 0 or > LumberRecipePolicy.MaximumParts)
        {
            return false;
        }

        if (recipe.Parts.Any(part => part.Strips.Any(strip => string.IsNullOrWhiteSpace(strip.Wood))))
        {
            return false;
        }

        var details = recipe.Parts.Select(part => new LumberPartDetail(
            new LumberRecipePart
            {
                Name = part.Name.Trim(),
                Quantity = part.Quantity,
                Grain = Enum.TryParse(part.Grain, ignoreCase: true, out LumberGrain grain) && Enum.IsDefined(grain) ? grain : (LumberGrain)99,
                LengthInches = part.LengthInches ?? 0,
                WidthInches = part.WidthInches ?? 0,
                ThicknessInches = part.ThicknessInches ?? 0,
                WastePercent = part.WastePercent ?? -1,
            },
            [.. part.Strips.Select(strip => new LumberRecipeStrip
            {
                WoodSpeciesId = new Guid("00000000-0000-0000-0000-000000000001"),
                Count = strip.Count,
                WidthInches = strip.WidthInches ?? 0,
                PricePerBoardFoot = strip.PricePerBoardFoot,
            })])).ToArray();
        return LumberRecipePolicy.Validate(new LumberRecipe { VariantId = Guid.NewGuid() }, details).IsSuccess;
    }

    private static RecipeEdit Recipe(params PartEdit[] parts) => new() { Parts = [.. parts] };

    private static PartEdit Part(decimal? width, params StripEdit[] strips) => Part(width, 18m, 1m, 10m, strips);

    private static PartEdit Part(decimal? width, decimal length, decimal thickness, decimal waste, params StripEdit[] strips) => new()
    {
        Name = "Main",
        Quantity = 1,
        Grain = "Edge",
        LengthInches = length,
        WidthInches = width,
        ThicknessInches = thickness,
        WastePercent = waste,
        Strips = [.. strips],
    };

    private static StripEdit Strip(string wood, int count, decimal? width, decimal? price) =>
        new() { Wood = wood, Count = count, WidthInches = width, PricePerBoardFoot = price };
}

public sealed class DecimalTextTests
{
    [Theory]
    [InlineData("9.7500", "9.75")]
    [InlineData("12.0000", "12")]
    [InlineData("0.7500", "0.75")]
    [InlineData("1.2345", "1.2345")]
    [InlineData("0.000100", "0.0001")]
    public void Format_StoredScale_ShowsNoTrailingZeros(string stored, string expected)
    {
        decimal value = decimal.Parse(stored, CultureInfo.InvariantCulture);

        Assert.Equal(expected, DecimalText.Format(DecimalText.Trim(value)));
        Assert.Equal(expected, DecimalText.Format(value));
    }

    [Fact]
    public void Trim_AnyValue_KeepsTheExactValue()
    {
        Gen.Long[-99_999_999_9999L, 99_999_999_9999L].Select(units => units / 10_000m).Sample(
            value => DecimalText.Trim(value) == value,
            iter: 1000);
    }

    [Theory]
    [InlineData("9", "9.00")]
    [InlineData("9.75", "9.75")]
    [InlineData("0.75", "0.75")]
    [InlineData("9.1234", "9.1234")]
    public void FormatInches_AlwaysShowsAtLeastTwoDecimals(string value, string expected)
    {
        Assert.Equal(expected, DecimalText.FormatInches(decimal.Parse(value, CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Format_Missing_ShowsADash()
    {
        Assert.Equal("\u2014", DecimalText.Format((decimal?)null));
    }
}

public sealed class RecipeEditModelTests
{
    [Fact]
    public void FromContract_StoredPrecision_IsTrimmedForDisplayButKeepsTheValues()
    {
        var contract = new LumberRecipeContract
        {
            Parts =
            [
                new LumberPartContract
                {
                    Name = "Top", Quantity = 2, Grain = "End", LengthInches = 18.0000m, WidthInches = 9.7500m, ThicknessInches = 1.2500m, WastePercent = 15.0000m,
                    Strips = [new() { Wood = "Maple", Count = 13, WidthInches = 0.7500m, PricePerBoardFoot = 10.500000m }],
                },
            ],
        };

        RecipeEdit edit = RecipeEdit.FromContract(contract);

        Assert.Equal("9.75", edit.Parts[0].WidthInches!.Value.ToString(CultureInfo.InvariantCulture));
        Assert.Equal("10.5", edit.Parts[0].Strips[0].PricePerBoardFoot!.Value.ToString(CultureInfo.InvariantCulture));
        LumberRecipeContract back = edit.ToContract();
        Assert.Equal(contract.Parts[0].WidthInches, back.Parts[0].WidthInches);
        Assert.Equal(contract.Parts[0].Strips[0].PricePerBoardFoot, back.Parts[0].Strips[0].PricePerBoardFoot);
    }

    [Fact]
    public void FromContract_OpensOnlyTheFirstPart()
    {
        var part = new LumberPartContract { Name = "A", Quantity = 1, Grain = "Edge", LengthInches = 1, WidthInches = 1, ThicknessInches = 1, Strips = [new() { Wood = "Maple", Count = 1, WidthInches = 1 }] };

        RecipeEdit edit = RecipeEdit.FromContract(new LumberRecipeContract { Parts = [part, part with { Name = "B" }, part with { Name = "C" }] });

        Assert.Equal([true, false, false], edit.Parts.Select(item => item.IsOpen));
    }

    [Fact]
    public void FromContract_BlankPriceAndExplicitZero_StayDifferent()
    {
        var contract = new LumberRecipeContract
        {
            Parts = [new LumberPartContract { Name = "A", Quantity = 1, Grain = "Edge", LengthInches = 1, WidthInches = 2, ThicknessInches = 1, Strips = [new() { Wood = "A", Count = 1, WidthInches = 1, PricePerBoardFoot = null }, new() { Wood = "B", Count = 1, WidthInches = 1, PricePerBoardFoot = 0m }] }],
        };

        RecipeEdit edit = RecipeEdit.FromContract(contract);

        Assert.Null(edit.Parts[0].Strips[0].PricePerBoardFoot);
        Assert.Equal(0m, edit.Parts[0].Strips[1].PricePerBoardFoot);
        Assert.Null(edit.ToContract().Parts[0].Strips[0].PricePerBoardFoot);
        Assert.Equal(0m, edit.ToContract().Parts[0].Strips[1].PricePerBoardFoot);
    }

    [Fact]
    public void Signature_ChangesOnlyWhenTheRecipeChanges_NotWhenAPartIsCollapsed()
    {
        var contract = new LumberRecipeContract
        {
            Parts = [new LumberPartContract { Name = "A", Quantity = 1, Grain = "Edge", LengthInches = 1, WidthInches = 1, ThicknessInches = 1, Strips = [new() { Wood = "A", Count = 1, WidthInches = 1 }] }],
        };
        RecipeEdit edit = RecipeEdit.FromContract(contract);
        string baseline = edit.Signature();

        edit.Parts[0].IsOpen = false;
        Assert.Equal(baseline, edit.Signature());

        edit.Parts[0].Strips[0].Count = 2;
        Assert.NotEqual(baseline, edit.Signature());
    }
}
