using System.Collections.Frozen;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// Turns typed Shopify records into product and variant candidates (catalog-csv-import requirements 3 and 4).
/// </summary>
/// <remarks>
/// <para>
/// Records are grouped by Handle (trimmed, case ignored) even when they are not adjacent. The first record of a
/// Handle that is not an image-only record supplies the product-level values and option names; differing non-empty
/// values on later records are ignored with a Warning. Every record that carries a Variant SKU becomes one variant
/// candidate.
/// </para>
/// <para>
/// Errors that make the product unusable (blank or over-long Title, over-long Type, description over 4,000
/// characters) are added to every record of the Handle. Records of archived Handles that are not included take no
/// part in the duplicate SKU, duplicate option set, and equal Title comparisons; the planner skips them.
/// </para>
/// <para>
/// The mapper is pure. It reads only the retained columns exposed by <see cref="ShopifyRecord"/>, so it never sees
/// Cost per item or any other discarded column. Message descriptions name columns and limits and contain no source
/// value other than the Handle, the SKU, and the offending Variant Price value.
/// </para>
/// </remarks>
public static partial class ImportCandidateMapper
{
    /// <summary>The maximum length of a Title.</summary>
    public const int MaxTitleLength = 200;

    /// <summary>The maximum length of a Type.</summary>
    public const int MaxTypeLength = 200;

    /// <summary>The maximum length of a Variant SKU.</summary>
    public const int MaxSkuLength = 64;

    /// <summary>The maximum length of a Variant Barcodes value.</summary>
    public const int MaxBarcodeLength = 64;

    /// <summary>The maximum length of a description after conversion to plain text.</summary>
    public const int MaxDescriptionLength = 4000;

    private const string ArchivedStatus = "archived";
    private const string BodyColumn = "Body (HTML)";
    private const string TypeColumn = "Type";
    private const string StatusColumn = "Status";
    private const string PriceColumn = "Variant Price";
    private const string BarcodeColumn = "Variant Barcodes";
    private const char ShopifyTextPrefix = '\'';
    private const char OptionKeySeparator = '\u001F';
    private const int OptionCount = 3;

    private static readonly FrozenSet<string> s_recognizedStatuses =
        new[] { "active", ArchivedStatus, "draft", "unlisted" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly string[] s_optionNameColumns = ["Option1 Name", "Option2 Name", "Option3 Name"];
    private static readonly string[] s_optionValueColumns = ["Option1 Value", "Option2 Value", "Option3 Value"];

    /// <summary>Maps the records of one parsed file to candidates.</summary>
    /// <param name="records">The typed records, in file order.</param>
    /// <param name="parsed">The parse result the records were read from; supplies record errors, empty records, and the header.</param>
    /// <param name="options">The preview settings.</param>
    /// <param name="includeArchived">
    /// Whether the Owner chose to include archived products. When <see langword="false"/>, archived Handles are left
    /// out of the duplicate comparisons because they will not be imported.
    /// </param>
    /// <returns>The candidates and one disposition per file record.</returns>
    public static ImportCandidates Map(
        IReadOnlyList<ShopifyRecord> records,
        CsvParseResult parsed,
        ImportOptions options,
        bool includeArchived)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(options);

        var states = new List<RecordState>(records.Count);
        List<HandleGroup> groups = Classify(records, states);

        foreach (HandleGroup group in groups)
        {
            ReadProductValues(group);
            foreach (RecordState state in group.Records)
            {
                ReadVariantValues(group, state);
            }
        }

        List<HandleGroup> comparedGroups = groups.Where(group => !group.IsArchived || includeArchived).ToList();
        FlagDuplicateSkus(comparedGroups);
        FlagDuplicateOptionSets(comparedGroups);
        AddEqualTitleInfo(comparedGroups);

        int imageOnlyCount = states.Count(state => state.Kind == RecordDispositionKind.ImageOnly);
        return new ImportCandidates(
            groups.Select(BuildProduct).ToArray(),
            BuildDispositions(states, parsed),
            parsed.Header.NotImportedColumns,
            imageOnlyCount);
    }

    /// <summary>Parses a Variant Price value (requirement 4.5).</summary>
    /// <param name="value">The cell text.</param>
    /// <param name="price">The parsed price when the value is valid.</param>
    /// <returns>
    /// <see langword="true"/> when the trimmed value is a non-negative decimal with at most four decimal places,
    /// written with invariant-culture digits and a period, with no sign, currency symbol, or thousands separator.
    /// </returns>
    public static bool TryParsePrice(string value, out decimal price)
    {
        ArgumentNullException.ThrowIfNull(value);
        string trimmed = value.Trim();
        price = 0m;
        return PricePattern().IsMatch(trimmed)
            && decimal.TryParse(trimmed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out price);
    }

    /// <summary>
    /// Trims a SKU or barcode value, removes one leading apostrophe that Shopify adds to numeric-looking values,
    /// and trims again (requirement 3.13). Leading zeros are kept.
    /// </summary>
    /// <param name="value">The cell text.</param>
    /// <returns>The cleaned value, or absent when nothing remains.</returns>
    public static string? CleanCode(string? value)
    {
        string? trimmed = Clean(value);
        if (trimmed is null || trimmed[0] != ShopifyTextPrefix)
        {
            return trimmed;
        }

        return Clean(trimmed[1..]);
    }

    private static List<HandleGroup> Classify(IReadOnlyList<ShopifyRecord> records, List<RecordState> states)
    {
        var groups = new List<HandleGroup>();
        var groupByKey = new Dictionary<string, HandleGroup>(StringComparer.Ordinal);

        foreach (ShopifyRecord record in records)
        {
            string? handle = Clean(record.Handle);
            if (handle is null)
            {
                RecordState orphan = new(record, RecordDispositionKind.HandleError, null);
                orphan.Add(ImportMessageCodes.HandleRequired, ShopifyColumns.Handle, "A Handle is required; the record cannot be grouped and is not imported.");
                states.Add(orphan);
                continue;
            }

            if (IsImageOnly(record))
            {
                RecordState image = new(record, RecordDispositionKind.ImageOnly, handle);
                image.Add(ImportMessageCodes.ImageOnlyRecord, null, "The record is an image-only record and is skipped.");
                states.Add(image);
                continue;
            }

            string? sku = CleanCode(record.VariantSku);
            RecordDispositionKind kind = sku is null ? RecordDispositionKind.HandleError : RecordDispositionKind.Variant;
            RecordState state = new(record, kind, handle) { Sku = sku };
            states.Add(state);

            string key = ImportKeyBuilder.Normalize(handle);
            if (!groupByKey.TryGetValue(key, out HandleGroup? group))
            {
                group = new HandleGroup(handle, state);
                groupByKey.Add(key, group);
                groups.Add(group);
            }

            group.Records.Add(state);
        }

        return groups;
    }

    private static bool IsImageOnly(ShopifyRecord record)
    {
        return Clean(record.Title) is null
            && Clean(record.VariantSku) is null
            && record.OptionValues.All(value => Clean(value) is null)
            && Clean(record.VariantPrice) is null
            && CleanCode(record.VariantBarcodes) is null
            && Clean(record.ImageSrc) is not null;
    }

    private static void ReadProductValues(HandleGroup group)
    {
        ShopifyRecord first = group.First.Source;

        group.Title = Clean(first.Title);
        if (group.Title is null)
        {
            group.AddToEveryRecord(ImportMessageCodes.TitleRequired, ShopifyColumns.Title, "A Title is required on the first record of the Handle; no record of the Handle is imported.");
        }
        else if (group.Title.Length > MaxTitleLength)
        {
            group.AddToEveryRecord(ImportMessageCodes.ValueTooLong, ShopifyColumns.Title, TooLongDescription(ShopifyColumns.Title, MaxTitleLength));
        }

        group.ShopifyType = Clean(first.Type);
        if (group.ShopifyType is not null && group.ShopifyType.Length > MaxTypeLength)
        {
            group.AddToEveryRecord(ImportMessageCodes.ValueTooLong, TypeColumn, TooLongDescription(TypeColumn, MaxTypeLength));
        }

        string converted = HtmlToPlainText.Convert(first.BodyHtml);
        if (converted.Length > MaxDescriptionLength)
        {
            group.AddToEveryRecord(
                ImportMessageCodes.DescriptionTooLong,
                BodyColumn,
                string.Create(CultureInfo.InvariantCulture, $"The converted {BodyColumn} value has {converted.Length} characters; the maximum is {MaxDescriptionLength}. It is not truncated."));
        }
        else
        {
            group.Description = converted.Length == 0 ? null : converted;
        }

        group.Status = Clean(first.Status)?.ToLowerInvariant();
        if (group.Status is null || !s_recognizedStatuses.Contains(group.Status))
        {
            group.AddToFirstRecord(ImportMessageCodes.StatusUnrecognized, StatusColumn, "The Status is blank or not one of active, archived, draft, or unlisted; the product is treated as not archived.");
        }

        group.IsArchived = string.Equals(group.Status, ArchivedStatus, StringComparison.Ordinal);

        for (int position = 0; position < OptionCount; position++)
        {
            group.OptionNames[position] = Clean(ElementAt(first.OptionNames, position)) ?? string.Empty;
        }

        foreach (RecordState later in group.Records.Skip(1))
        {
            WarnIfIgnored(later, ShopifyColumns.Title, later.Source.Title, group.Title, StringComparison.Ordinal);
            WarnIfIgnored(later, TypeColumn, later.Source.Type, group.ShopifyType, StringComparison.Ordinal);
            WarnIfIgnored(later, BodyColumn, later.Source.BodyHtml, Clean(first.BodyHtml), StringComparison.Ordinal);
            WarnIfIgnored(later, StatusColumn, later.Source.Status, group.Status, StringComparison.OrdinalIgnoreCase);
            for (int position = 0; position < OptionCount; position++)
            {
                WarnIfIgnored(
                    later,
                    s_optionNameColumns[position],
                    ElementAt(later.Source.OptionNames, position),
                    group.OptionNames[position],
                    StringComparison.Ordinal);
            }
        }
    }

    private static void WarnIfIgnored(RecordState later, string column, string? laterValue, string? valueInUse, StringComparison comparison)
    {
        string? cleaned = Clean(laterValue);
        if (cleaned is not null && !string.Equals(cleaned, valueInUse, comparison))
        {
            later.Add(
                ImportMessageCodes.ProductValueIgnored,
                column,
                $"The {column} value differs from the first record of the Handle and was ignored.");
        }
    }

    private static void ReadVariantValues(HandleGroup group, RecordState state)
    {
        ShopifyRecord record = state.Source;
        string? barcode = CleanCode(record.VariantBarcodes);

        string? sku = state.Sku;
        if (sku is null)
        {
            state.Add(ImportMessageCodes.SkuRequired, ShopifyColumns.VariantSku, $"A SKU is required in column {ShopifyColumns.VariantSku}; the variant is not imported.");
            if (barcode is not null && LooksLikeSku(barcode))
            {
                state.Add(ImportMessageCodes.SkuRequiredHint, BarcodeColumn, $"The {BarcodeColumn} column appears to hold a SKU. Move it to {ShopifyColumns.VariantSku} if it is the SKU.");
            }

            return;
        }

        if (sku.Length > MaxSkuLength)
        {
            state.Add(ImportMessageCodes.ValueTooLong, ShopifyColumns.VariantSku, TooLongDescription(ShopifyColumns.VariantSku, MaxSkuLength));
        }

        state.Barcode = barcode;
        if (barcode is not null && barcode.Length > MaxBarcodeLength)
        {
            state.Add(ImportMessageCodes.ValueTooLong, BarcodeColumn, TooLongDescription(BarcodeColumn, MaxBarcodeLength));
        }

        string? price = Clean(record.VariantPrice);
        if (price is not null)
        {
            if (TryParsePrice(price, out decimal parsed))
            {
                state.RetailPrice = parsed;
            }
            else
            {
                state.Add(
                    ImportMessageCodes.PriceInvalid,
                    PriceColumn,
                    $"The value '{price}' in column {PriceColumn} is not a non-negative decimal with at most four decimal places and no currency symbol or thousands separator.");
            }
        }

        for (int position = 0; position < OptionCount; position++)
        {
            string value = Clean(ElementAt(record.OptionValues, position)) ?? string.Empty;
            state.OptionValues[position] = value;
            if (value.Length > 0 && group.OptionNames[position].Length == 0)
            {
                state.Add(
                    ImportMessageCodes.OptionNameMissing,
                    s_optionValueColumns[position],
                    $"The {s_optionValueColumns[position]} value has no option name in {s_optionNameColumns[position]} on the first record of the Handle.");
            }
        }

        state.VariantName = VariantNameBuilder.Build(state.OptionValues);
        if (state.VariantName is not null && state.VariantName.Length > VariantNameBuilder.MaxLength)
        {
            state.Add(
                ImportMessageCodes.VariantNameTooLong,
                null,
                string.Create(CultureInfo.InvariantCulture, $"The Variant_Name joined from the option values exceeds {VariantNameBuilder.MaxLength} characters."));
        }
    }

    private static bool LooksLikeSku(string value)
    {
        return value.Length <= MaxSkuLength && value.Any(char.IsLetter);
    }

    private static void FlagDuplicateSkus(List<HandleGroup> groups)
    {
        IEnumerable<IGrouping<string, VariantRecord>> duplicates = groups
            .SelectMany(group => VariantRecords(group.Records))
            .GroupBy(variant => variant.Sku, StringComparer.OrdinalIgnoreCase)
            .Where(sharing => sharing.Count() > 1);

        foreach (IGrouping<string, VariantRecord> sharing in duplicates)
        {
            RecordState[] sharingStates = sharing.Select(variant => variant.State).ToArray();
            foreach (VariantRecord variant in sharing)
            {
                variant.State.Add(
                    ImportMessageCodes.SkuDuplicateInFile,
                    ShopifyColumns.VariantSku,
                    $"The SKU '{variant.Sku}' is also used by record {JoinOtherRecordNumbers(sharingStates, variant.State)}.");
            }
        }
    }

    private static IEnumerable<VariantRecord> VariantRecords(IEnumerable<RecordState> states)
    {
        foreach (RecordState state in states)
        {
            if (state.Kind == RecordDispositionKind.Variant && state.Sku is string sku)
            {
                yield return new VariantRecord(state, sku);
            }
        }
    }

    private static void FlagDuplicateOptionSets(List<HandleGroup> groups)
    {
        foreach (HandleGroup group in groups)
        {
            IEnumerable<IGrouping<string, RecordState>> duplicates = VariantRecords(group.Records)
                .Select(variant => variant.State)
                .GroupBy(state => string.Join(OptionKeySeparator, state.OptionValues.Select(ImportKeyBuilder.Normalize)), StringComparer.Ordinal)
                .Where(sharing => sharing.Count() > 1);

            foreach (IGrouping<string, RecordState> sharing in duplicates)
            {
                foreach (RecordState state in sharing)
                {
                    state.Add(
                        ImportMessageCodes.OptionSetDuplicate,
                        null,
                        $"The variants cannot be told apart: record {JoinOtherRecordNumbers(sharing, state)} of the Handle has the same option values.");
                }
            }
        }
    }

    private static void AddEqualTitleInfo(List<HandleGroup> groups)
    {
        IEnumerable<IGrouping<string, HandleGroup>> equalTitles = groups
            .Where(group => group.Title is not null)
            .GroupBy(group => group.Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Where(sharing => sharing.Count() > 1);

        foreach (IGrouping<string, HandleGroup> sharing in equalTitles)
        {
            foreach (HandleGroup group in sharing)
            {
                string otherHandles = string.Join(", ", sharing.Where(other => other != group).Select(other => other.Handle));
                group.AddToFirstRecord(
                    ImportMessageCodes.TitleDuplicateHandleInfo,
                    ShopifyColumns.Title,
                    $"Another product with the same Title has the Handle {otherHandles}; the products are kept separate.");
            }
        }
    }

    private static string JoinOtherRecordNumbers(IEnumerable<RecordState> sharing, RecordState current)
    {
        return string.Join(
            ", ",
            sharing
                .Where(other => other != current)
                .Select(other => other.Source.RecordNumber.ToString(CultureInfo.InvariantCulture)));
    }

    private static ProductCandidate BuildProduct(HandleGroup group)
    {
        VariantCandidate[] variants = VariantRecords(group.Records)
            .Select(variant => new VariantCandidate(
                variant.State.Source.RecordNumber,
                variant.State.Source.LineNumber,
                variant.Sku,
                variant.State.Barcode,
                variant.State.RetailPrice,
                variant.State.OptionValues.ToArray(),
                variant.State.VariantName,
                ImportKeyBuilder.VariantKey(group.Handle, variant.State.OptionValues),
                variant.State.Messages.ToArray()))
            .ToArray();

        return new ProductCandidate(
            group.Handle,
            ImportKeyBuilder.ProductKey(group.Handle),
            group.Title,
            group.Description,
            group.ShopifyType,
            group.Status,
            group.IsArchived,
            group.First.Source.RecordNumber,
            group.OptionNames.ToArray(),
            variants,
            group.ProductMessages.ToArray());
    }

    private static RecordDisposition[] BuildDispositions(List<RecordState> states, CsvParseResult parsed)
    {
        IEnumerable<RecordDisposition> mapped = states.Select(state => new RecordDisposition(
            state.Source.RecordNumber,
            state.Source.LineNumber,
            state.Kind,
            state.Handle,
            state.Sku,
            state.Messages.ToArray()));

        IEnumerable<RecordDisposition> invalid = parsed.RecordErrors.Select(error => new RecordDisposition(
            error.RecordNumber,
            error.LineNumber,
            RecordDispositionKind.ParseError,
            null,
            null,
            [ImportMessage.Create(ImportMessageCodes.CsvRecordInvalid, error.RecordNumber, error.LineNumber, null, error.Description)]));

        IEnumerable<RecordDisposition> empty = parsed.EmptyRecords.Select(record => new RecordDisposition(
            record.RecordNumber,
            record.LineNumber,
            RecordDispositionKind.Empty,
            null,
            null,
            [ImportMessage.Create(ImportMessageCodes.CsvRecordEmpty, record.RecordNumber, record.LineNumber, null, "The record has only empty fields and is skipped.")]));

        return mapped.Concat(invalid).Concat(empty).OrderBy(disposition => disposition.RecordNumber).ToArray();
    }

    private static string TooLongDescription(string column, int maximum)
    {
        return string.Create(CultureInfo.InvariantCulture, $"The {column} value exceeds the maximum length of {maximum} characters.");
    }

    private static string? Clean(string? value)
    {
        if (value is null)
        {
            return null;
        }

        string trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static string? ElementAt(IReadOnlyList<string?> values, int position)
    {
        return position < values.Count ? values[position] : null;
    }

    [GeneratedRegex(@"^[0-9]+(?:\.[0-9]{1,4})?$", RegexOptions.CultureInvariant)]
    private static partial Regex PricePattern();

    /// <summary>A record that produced a variant candidate, with its SKU.</summary>
    private readonly record struct VariantRecord(RecordState State, string Sku);

    /// <summary>The working state of one grouped or classified record while the mapper runs.</summary>
    private sealed class RecordState
    {
        public RecordState(ShopifyRecord source, RecordDispositionKind kind, string? handle)
        {
            Source = source;
            Kind = kind;
            Handle = handle;
        }

        public ShopifyRecord Source { get; }

        public RecordDispositionKind Kind { get; }

        public string? Handle { get; }

        public string? Sku { get; set; }

        public string? Barcode { get; set; }

        public decimal? RetailPrice { get; set; }

        public string[] OptionValues { get; } = [string.Empty, string.Empty, string.Empty];

        public string? VariantName { get; set; }

        public List<ImportMessage> Messages { get; } = [];

        public void Add(string code, string? column, string description)
        {
            Messages.Add(ImportMessage.Create(code, Source.RecordNumber, Source.LineNumber, column, description));
        }

        public void Add(ImportMessage message)
        {
            Messages.Add(message);
        }
    }

    /// <summary>The working state of one Handle while the mapper runs.</summary>
    private sealed class HandleGroup
    {
        public HandleGroup(string handle, RecordState first)
        {
            Handle = handle;
            First = first;
        }

        public string Handle { get; }

        public RecordState First { get; }

        public List<RecordState> Records { get; } = [];

        public string? Title { get; set; }

        public string? Description { get; set; }

        public string? ShopifyType { get; set; }

        public string? Status { get; set; }

        public bool IsArchived { get; set; }

        public string[] OptionNames { get; } = [string.Empty, string.Empty, string.Empty];

        public List<ImportMessage> ProductMessages { get; } = [];

        public void AddToFirstRecord(string code, string? column, string description)
        {
            ImportMessage message = ImportMessage.Create(code, First.Source.RecordNumber, First.Source.LineNumber, column, description);
            ProductMessages.Add(message);
            First.Add(message);
        }

        public void AddToEveryRecord(string code, string? column, string description)
        {
            ProductMessages.Add(ImportMessage.Create(code, First.Source.RecordNumber, First.Source.LineNumber, column, description));
            foreach (RecordState state in Records)
            {
                state.Add(code, column, description);
            }
        }
    }
}
