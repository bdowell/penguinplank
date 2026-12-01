using System.Collections.Frozen;

namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// The stable Row_Message code catalog of the catalog CSV import, with the severity of each code. Codes appear in
/// the plan, the error report, tests, and the OpenAPI description, so they are never renamed.
/// </summary>
public static class ImportMessageCodes
{
    /// <summary>The parser rejected the record (quote or field-count error). Requirements 2.4, 2.5.</summary>
    public const string CsvRecordInvalid = "CSV_RECORD_INVALID";

    /// <summary>The record has only empty fields. Requirement 2.6.</summary>
    public const string CsvRecordEmpty = "CSV_RECORD_EMPTY";

    /// <summary>The record carries only image columns. Requirement 3.5.</summary>
    public const string ImageOnlyRecord = "IMAGE_ONLY_RECORD";

    /// <summary>The Handle is archived and archived products are not included. Requirement 3.10.</summary>
    public const string ArchivedHandleSkipped = "ARCHIVED_HANDLE_SKIPPED";

    /// <summary>The Status of the first record is blank or not recognized. Requirement 3.12.</summary>
    public const string StatusUnrecognized = "STATUS_UNRECOGNIZED";

    /// <summary>A later record of a Handle carries a different product-level value, which was ignored. Requirement 3.3.</summary>
    public const string ProductValueIgnored = "PRODUCT_VALUE_IGNORED";

    /// <summary>The Handle cell of the record is blank, so the record cannot be grouped.</summary>
    public const string HandleRequired = "HANDLE_REQUIRED";

    /// <summary>The Variant SKU cell is blank. Requirement 3.6.</summary>
    public const string SkuRequired = "SKU_REQUIRED";

    /// <summary>Accompanies <see cref="SkuRequired"/> when the Variant Barcodes cell appears to hold a SKU. Requirement 3.14.</summary>
    public const string SkuRequiredHint = "SKU_REQUIRED_HINT";

    /// <summary>The first record of the Handle has a blank Title. Requirement 3.7.</summary>
    public const string TitleRequired = "TITLE_REQUIRED";

    /// <summary>Two or more imported records share a SKU. Requirement 3.8.</summary>
    public const string SkuDuplicateInFile = "SKU_DUPLICATE_IN_FILE";

    /// <summary>Two or more records of one Handle share an option value set. Requirement 3.9.</summary>
    public const string OptionSetDuplicate = "OPTION_SET_DUPLICATE";

    /// <summary>An option value sits in a position whose option name is blank. Requirement 3.16.</summary>
    public const string OptionNameMissing = "OPTION_NAME_MISSING";

    /// <summary>Another Handle has an equal Title. Requirement 3.15.</summary>
    public const string TitleDuplicateHandleInfo = "TITLE_DUPLICATE_HANDLE_INFO";

    /// <summary>The Variant Price value cannot be parsed. Requirements 4.5, 4.6.</summary>
    public const string PriceInvalid = "PRICE_INVALID";

    /// <summary>A Title, Type, Variant SKU, or Variant Barcodes value exceeds its maximum length. Requirement 4.7.</summary>
    public const string ValueTooLong = "VALUE_TOO_LONG";

    /// <summary>The converted description exceeds 4,000 characters. Requirement 4.8.</summary>
    public const string DescriptionTooLong = "DESCRIPTION_TOO_LONG";

    /// <summary>The derived Variant_Name exceeds 200 characters. Requirement 4.13.</summary>
    public const string VariantNameTooLong = "VARIANT_NAME_TOO_LONG";

    /// <summary>The barcode equals another variant's barcode. Requirement 4.9.</summary>
    public const string BarcodeDuplicate = "BARCODE_DUPLICATE";

    /// <summary>The External_Key exceeds 200 characters. Requirement 6.16.</summary>
    public const string ExternalKeyTooLong = "EXTERNAL_KEY_TOO_LONG";

    /// <summary>The SKU belongs to a variant already mapped to another key. Requirement 6.5.</summary>
    public const string SkuMappedToOtherKey = "SKU_MAPPED_TO_OTHER_KEY";

    /// <summary>A SKU suggestion waits for the Owner's decision. Requirement 6.3.</summary>
    public const string SkuSuggestionPending = "SKU_SUGGESTION_PENDING";

    /// <summary>The Owner declined a SKU suggestion. Requirement 6.3.</summary>
    public const string SkuSuggestionDeclined = "SKU_SUGGESTION_DECLINED";

    /// <summary>The variants of one Handle match more than one Product. Requirement 6.8.</summary>
    public const string HandleSpansProducts = "HANDLE_SPANS_PRODUCTS";

    /// <summary>The matched variant or its Product is archived. Requirement 6.11.</summary>
    public const string MatchedRecordArchived = "MATCHED_RECORD_ARCHIVED";

    /// <summary>A mapped record has no external reference. Requirement 21.4.</summary>
    public const string ExternalRefMissing = "EXTERNAL_REF_MISSING";

    /// <summary>A mapped record's external reference carries a different key. Requirement 21.6.</summary>
    public const string ExternalRefKeyDiffers = "EXTERNAL_REF_KEY_DIFFERS";

    /// <summary>An external reference belongs to a different record than the mapping. Requirement 21.5.</summary>
    public const string ExternalRefDiverges = "EXTERNAL_REF_DIVERGES";

    /// <summary>The same file was applied before. Requirement 7.15.</summary>
    public const string AlreadyAppliedFile = "ALREADY_APPLIED_FILE";

    private static readonly FrozenDictionary<string, ImportSeverity> s_severityByCode =
        new Dictionary<string, ImportSeverity>(StringComparer.Ordinal)
        {
            [CsvRecordInvalid] = ImportSeverity.Error,
            [CsvRecordEmpty] = ImportSeverity.Info,
            [ImageOnlyRecord] = ImportSeverity.Info,
            [ArchivedHandleSkipped] = ImportSeverity.Info,
            [StatusUnrecognized] = ImportSeverity.Warning,
            [ProductValueIgnored] = ImportSeverity.Warning,
            [HandleRequired] = ImportSeverity.Error,
            [SkuRequired] = ImportSeverity.Error,
            [SkuRequiredHint] = ImportSeverity.Error,
            [TitleRequired] = ImportSeverity.Error,
            [SkuDuplicateInFile] = ImportSeverity.Error,
            [OptionSetDuplicate] = ImportSeverity.Error,
            [OptionNameMissing] = ImportSeverity.Error,
            [TitleDuplicateHandleInfo] = ImportSeverity.Info,
            [PriceInvalid] = ImportSeverity.Error,
            [ValueTooLong] = ImportSeverity.Error,
            [DescriptionTooLong] = ImportSeverity.Error,
            [VariantNameTooLong] = ImportSeverity.Error,
            [BarcodeDuplicate] = ImportSeverity.Error,
            [ExternalKeyTooLong] = ImportSeverity.Error,
            [SkuMappedToOtherKey] = ImportSeverity.Error,
            [SkuSuggestionPending] = ImportSeverity.Warning,
            [SkuSuggestionDeclined] = ImportSeverity.Info,
            [HandleSpansProducts] = ImportSeverity.Error,
            [MatchedRecordArchived] = ImportSeverity.Warning,
            [ExternalRefMissing] = ImportSeverity.Warning,
            [ExternalRefKeyDiffers] = ImportSeverity.Warning,
            [ExternalRefDiverges] = ImportSeverity.Error,
            [AlreadyAppliedFile] = ImportSeverity.Info,
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Gets every code in the catalog.</summary>
    public static IReadOnlyCollection<string> All => s_severityByCode.Keys;

    /// <summary>Returns the severity the catalog assigns to a code.</summary>
    /// <param name="code">A code defined in this catalog.</param>
    /// <returns>The severity.</returns>
    /// <exception cref="ArgumentException">Thrown when the code is not in the catalog.</exception>
    public static ImportSeverity SeverityOf(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (!s_severityByCode.TryGetValue(code, out ImportSeverity severity))
        {
            throw new ArgumentException($"Unknown import message code '{code}'.", nameof(code));
        }

        return severity;
    }
}
