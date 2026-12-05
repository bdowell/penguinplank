using System.Text.Json;
using Microsoft.AspNetCore.Components;
using PenguinPlank.Contracts.Costing;

namespace PenguinPlank.Web.Costing;

/// <summary>The editable form of a lumber recipe: one or more parts, each with wood groups.</summary>
public sealed class RecipeEdit
{
    /// <summary>Gets or sets the parts, in the order they are saved.</summary>
    public List<PartEdit> Parts { get; set; } = [new()];

    /// <summary>Builds the editable form from a saved recipe. Stored scale (for example 9.7500) is trimmed for display only.</summary>
    /// <param name="recipe">The saved recipe.</param>
    public static RecipeEdit FromContract(LumberRecipeContract recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        return new RecipeEdit
        {
            Parts = [.. recipe.Parts.Select((part, index) => new PartEdit
            {
                IsOpen = index == 0,
                Name = part.Name,
                Quantity = part.Quantity,
                Grain = part.Grain,
                LengthInches = DecimalText.Trim(part.LengthInches),
                WidthInches = DecimalText.Trim(part.WidthInches),
                ThicknessInches = DecimalText.Trim(part.ThicknessInches),
                WastePercent = DecimalText.Trim(part.WastePercent),
                Strips = [.. part.Strips.Select(strip => new StripEdit
                {
                    Wood = strip.Wood,
                    Count = strip.Count,
                    WidthInches = DecimalText.Trim(strip.WidthInches),
                    PricePerBoardFoot = strip.PricePerBoardFoot is decimal price ? DecimalText.Trim(price) : null,
                })],
            })],
        };
    }

    /// <summary>Builds the contract sent to the server. Missing numbers become zero and are rejected by the server rules.</summary>
    public LumberRecipeContract ToContract() => new()
    {
        Parts = [.. Parts.Select(part => new LumberPartContract
        {
            Name = part.Name.Trim(),
            Quantity = part.Quantity,
            Grain = part.Grain,
            LengthInches = part.LengthInches ?? 0,
            WidthInches = part.WidthInches ?? 0,
            ThicknessInches = part.ThicknessInches ?? 0,
            WastePercent = part.WastePercent ?? 0,
            Strips = [.. part.Strips.Select(strip => new LumberStripContract
            {
                Wood = strip.Wood,
                Count = strip.Count,
                WidthInches = strip.WidthInches ?? 0,
                PricePerBoardFoot = strip.PricePerBoardFoot,
            })],
        })],
    };

    /// <summary>Finds the field a problem belongs to, so a blocked save can move focus there.</summary>
    /// <param name="issue">The problem.</param>
    /// <returns>The field, or null when the problem is about the recipe as a whole.</returns>
    public ElementReference? FocusTarget(RecipeIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        if (issue.PartIndex < 0 || issue.PartIndex >= Parts.Count)
        {
            return null;
        }

        PartEdit part = Parts[issue.PartIndex];
        StripEdit? strip = issue.StripIndex is int index && index < part.Strips.Count ? part.Strips[index] : null;
        return issue.Field switch
        {
            RecipeField.PartName => part.NameRef,
            RecipeField.Pieces => part.QuantityRef,
            RecipeField.Construction => part.GrainRef,
            RecipeField.Waste => part.WasteRef,
            RecipeField.Length => part.LengthRef,
            RecipeField.Width => part.WidthRef,
            RecipeField.Thickness => part.ThicknessRef,
            RecipeField.WoodGroups => part.AddStripRef,
            RecipeField.StripWood => strip?.WoodRef,
            RecipeField.StripCount => strip?.CountRef,
            RecipeField.StripWidth => strip?.WidthRef,
            RecipeField.StripPrice => strip?.PriceRef,
            RecipeField.WidthTotal => part.Strips.FirstOrDefault()?.CountRef,
            _ => null,
        };
    }

    /// <summary>Gets a text form of the recipe used to tell whether it has unsaved edits.</summary>
    public string Signature() => JsonSerializer.Serialize(ToContract());
}

/// <summary>The editable form of one separately milled part of a recipe.</summary>
public sealed class PartEdit
{
    /// <summary>Gets or sets whether the part editor is expanded. This never changes the recipe.</summary>
    public bool IsOpen { get; set; }

    /// <summary>Gets or sets the part name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the number of identical pieces per finished product.</summary>
    public int Quantity { get; set; } = 1;

    /// <summary>Gets or sets the construction: Face, Edge or End.</summary>
    public string Grain { get; set; } = "Edge";

    /// <summary>Gets or sets the finished length in inches.</summary>
    public decimal? LengthInches { get; set; }

    /// <summary>Gets or sets the finished width in inches.</summary>
    public decimal? WidthInches { get; set; }

    /// <summary>Gets or sets the finished thickness in inches.</summary>
    public decimal? ThicknessInches { get; set; }

    /// <summary>Gets or sets the waste allowance as a percentage of finished volume.</summary>
    public decimal? WastePercent { get; set; }

    /// <summary>Gets or sets the wood groups across the part's width.</summary>
    public List<StripEdit> Strips { get; set; } = [new()];

    /// <summary>Gets or sets the part name field, so a blocked save can focus it.</summary>
    public ElementReference NameRef { get; set; }

    /// <summary>Gets or sets the pieces field.</summary>
    public ElementReference QuantityRef { get; set; }

    /// <summary>Gets or sets the construction field.</summary>
    public ElementReference GrainRef { get; set; }

    /// <summary>Gets or sets the waste field.</summary>
    public ElementReference WasteRef { get; set; }

    /// <summary>Gets or sets the length field.</summary>
    public ElementReference LengthRef { get; set; }

    /// <summary>Gets or sets the width field.</summary>
    public ElementReference WidthRef { get; set; }

    /// <summary>Gets or sets the thickness field.</summary>
    public ElementReference ThicknessRef { get; set; }

    /// <summary>Gets or sets the Add wood group button, the target when a part has no wood groups.</summary>
    public ElementReference AddStripRef { get; set; }

    /// <summary>Gets the board feet of all pieces of this part, including waste, or null while inputs are missing.</summary>
    public decimal? BoardFeet() => LumberBoardFeet.ForPart(
        LengthInches, ThicknessInches, Quantity, WastePercent ?? 0, Strips.Select(strip => (strip.Count, strip.WidthInches)));
}

/// <summary>The editable form of one wood group: strips of one wood and one finished width.</summary>
public sealed class StripEdit
{
    /// <summary>Gets or sets the wood type name.</summary>
    public string Wood { get; set; } = string.Empty;

    /// <summary>Gets or sets the number of strips.</summary>
    public int Count { get; set; } = 1;

    /// <summary>Gets or sets the finished width of each strip, in inches.</summary>
    public decimal? WidthInches { get; set; }

    /// <summary>Gets or sets the price per board foot. Null means no price yet; zero means free.</summary>
    public decimal? PricePerBoardFoot { get; set; }

    /// <summary>Gets or sets the wood type field.</summary>
    public ElementReference WoodRef { get; set; }

    /// <summary>Gets or sets the strip count field.</summary>
    public ElementReference CountRef { get; set; }

    /// <summary>Gets or sets the strip width field.</summary>
    public ElementReference WidthRef { get; set; }

    /// <summary>Gets or sets the price field.</summary>
    public ElementReference PriceRef { get; set; }
}
