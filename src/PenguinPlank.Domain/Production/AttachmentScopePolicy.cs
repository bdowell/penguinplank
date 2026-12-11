using PenguinPlank.Domain.Common;
namespace PenguinPlank.Domain.Production;

/// <summary>Where an attachment applies, as shown beside it.</summary>
public enum AttachmentScope
{
    /// <summary>A design file for one variant of a product, at one stage. The variant's files replace the product's and the workflow's files at that stage.</summary>
    VariantStage = 0,

    /// <summary>A design file or SOP for a product at one stage. The product's design files replace the workflow's shared ones at that stage.</summary>
    ProductStage = 1,

    /// <summary>An SOP for the whole product.</summary>
    Product = 2,

    /// <summary>A design file or SOP for a workflow stage, shared by every product that uses the workflow.</summary>
    SharedStage = 3,
}

/// <summary>The requested place of a new attachment.</summary>
/// <param name="Kind">Design file or SOP.</param>
/// <param name="ProductId">The product, or <see langword="null"/> for a shared workflow stage file.</param>
/// <param name="VariantId">The variant of a design override, or <see langword="null"/>.</param>
/// <param name="WorkflowStageId">The workflow stage, or <see langword="null"/> for a whole-product SOP.</param>
public sealed record AttachmentPlacement(AttachmentKind Kind, Guid? ProductId, Guid? VariantId, Guid? WorkflowStageId);

/// <summary>Validates where an attachment can go and what it is called.</summary>
public static class AttachmentScopePolicy
{
    /// <summary>The longest title stored.</summary>
    public const int MaximumTitleLength = 120;

    /// <summary>The longest file name stored.</summary>
    public const int MaximumFileNameLength = 255;

    /// <summary>
    /// Decides the scope. A design needs a stage; with a product it is the product's file, with a variant as well it is the
    /// variant's file, and without a product it is shared by the stage's workflow. An SOP needs a product, a stage, or both,
    /// and never a variant.
    /// </summary>
    /// <param name="placement">The requested place.</param>
    /// <returns>The scope, or a validation failure.</returns>
    public static Result<AttachmentScope> Decide(AttachmentPlacement placement)
    {
        ArgumentNullException.ThrowIfNull(placement);
        bool hasProduct = placement.ProductId is Guid product && product != Guid.Empty;
        bool hasVariant = placement.VariantId is Guid variant && variant != Guid.Empty;
        bool hasStage = placement.WorkflowStageId is Guid stage && stage != Guid.Empty;
        if (placement.Kind == AttachmentKind.Design)
        {
            if (!hasStage)
            {
                return Result.Failure<AttachmentScope>(ErrorCode.Validation, "A CNC design file needs the workflow stage it is used at.");
            }

            if (hasVariant && !hasProduct)
            {
                return Result.Failure<AttachmentScope>(ErrorCode.Validation, "A variant's CNC design file needs its product.");
            }

            return Result.Success(hasVariant ? AttachmentScope.VariantStage : hasProduct ? AttachmentScope.ProductStage : AttachmentScope.SharedStage);
        }

        if (placement.Kind != AttachmentKind.Sop)
        {
            return Result.Failure<AttachmentScope>(ErrorCode.Validation, "Choose a design file or an SOP.");
        }

        if (hasVariant)
        {
            return Result.Failure<AttachmentScope>(ErrorCode.Validation, "SOPs are attached to a product or a stage, not to one variant.");
        }

        return (hasProduct, hasStage) switch
        {
            (true, true) => Result.Success(AttachmentScope.ProductStage),
            (true, false) => Result.Success(AttachmentScope.Product),
            (false, true) => Result.Success(AttachmentScope.SharedStage),
            _ => Result.Failure<AttachmentScope>(ErrorCode.Validation, "An SOP needs a product, a workflow stage, or both."),
        };
    }

    /// <summary>Trims a title and checks it is 1 to <see cref="MaximumTitleLength"/> characters without control characters.</summary>
    /// <param name="title">The title as entered.</param>
    /// <returns>The trimmed title, or a validation failure.</returns>
    public static Result<string> NormalizeTitle(string? title)
    {
        string trimmed = title?.Trim() ?? string.Empty;
        return trimmed.Length is 0 or > MaximumTitleLength || trimmed.Any(char.IsControl)
            ? Result.Failure<string>(ErrorCode.Validation, $"Enter a title of 1 to {MaximumTitleLength} characters, such as \"Body cutout\".")
            : Result.Success(trimmed);
    }

    /// <summary>Reduces an uploaded file name to its last segment, without control characters.</summary>
    /// <param name="fileName">The name the browser sent.</param>
    /// <returns>The file name, or a validation failure when nothing usable is left.</returns>
    public static Result<string> NormalizeFileName(string? fileName)
    {
        string name = (fileName ?? string.Empty).Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        name = new string([.. name.Where(character => !char.IsControl(character) && character is not '"')]).Trim();
        return name.Length is 0 or > MaximumFileNameLength || name.StartsWith('.')
            ? Result.Failure<string>(ErrorCode.Validation, "The file needs a name with an extension, such as body.c2d.")
            : Result.Success(name);
    }
}
