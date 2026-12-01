using CsCheck;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Domain.Auditing;

namespace UnitTests.Auditing;

/// <summary>
/// Property 25 (requirements 12.2, 12.5, 20.6): <em>Audit summaries carry permitted detail
/// only.</em> For any import change or variant-name change, the summary built by
/// <see cref="AuditEntryFactory"/> contains the supplied allowlisted details (for example the
/// Import_Run identifier, or the old and new Variant_Name) in sorted key order and nothing else;
/// an <see cref="AuditChange"/> built with a key outside <see cref="AuditPermittedDetailKeys"/>
/// throws, so no other source-file text (Title, description, price, barcode, cost) can reach a
/// summary. Pure test over the factory: no storage, clock, or application startup.
/// </summary>
/// <remarks><b>Validates: Requirements 12.2, 12.5, 20.6.</b></remarks>
public sealed class AuditSummaryPermittedDetailPropertyTests
{
    private const int Iterations = 1000;

    private const string ValueAlphabet = "abcXYZ019-";

    private const string UnknownKeyAlphabet = "abcXYZ.-_ ";

    private const string DetailSeparator = "; ";

    private static readonly DateTimeOffset s_timestamp = new(2025, 1, 2, 3, 4, 5, TimeSpan.Zero);

    private static readonly string[] s_allowedKeys =
        [.. AuditPermittedDetailKeys.All.OrderBy(key => key, StringComparer.Ordinal)];

    private static readonly string[] s_changedPropertyNames = ["Barcode", "SalePrice", "Title"];

    private static readonly string[] s_nameChangedProperty = ["Name"];

    private static readonly string[] s_entityTypes = ["Product", "ProductVariant", "ProductPiece"];

    private static readonly Gen<AuditOperation> s_genOperation =
        Gen.Int[0, 4].Select(index => (AuditOperation)index);

    private static readonly Gen<string> s_genEntityType =
        Gen.Int[0, s_entityTypes.Length - 1].Select(index => s_entityTypes[index]);

    private static readonly Gen<string> s_genValue =
        Gen.String[Gen.Char[ValueAlphabet], 0, 12];

    /// <summary>A random subset of the allowlisted keys, each with a generated value.</summary>
    private static readonly Gen<Dictionary<string, string>> s_genDetails =
        Gen.Int[0, (1 << s_allowedKeys.Length) - 1].SelectMany(mask =>
        {
            string[] keys = [.. s_allowedKeys.Where((_, index) => (mask & (1 << index)) != 0)];
            return s_genValue.Array[keys.Length].Select(values =>
                keys.Zip(values, (key, value) => (key, value)).ToDictionary(pair => pair.key, pair => pair.value));
        });

    private static readonly Gen<string[]> s_genChangedNames =
        Gen.Int[0, s_changedPropertyNames.Length].Select(count => s_changedPropertyNames.Take(count).ToArray());

    /// <summary>A key that is not on the allowlist (any case variation of an allowed key is unknown).</summary>
    private static readonly Gen<string> s_genUnknownKey =
        Gen.String[Gen.Char[UnknownKeyAlphabet], 0, 10].Where(key => !AuditPermittedDetailKeys.IsAllowed(key));

    [Fact]
    public void CreateEntry_AnyAllowlistedDetails_SummaryIsBaseFollowedBySortedKeyValuePairsOnly()
    {
        Gen.Select(s_genEntityType, s_genOperation, s_genChangedNames, s_genDetails).Sample(
            input =>
            {
                (string entityType, AuditOperation operation, string[] changedNames, Dictionary<string, string> details) = input;
                AuditChange withDetails = new(entityType, Guid.NewGuid(), operation, changedNames, details);
                AuditChange withoutDetails = new(entityType, Guid.NewGuid(), operation, changedNames);

                string summary = Summarize(withDetails);
                string baseSummary = Summarize(withoutDetails);

                string expected = baseSummary + string.Concat(
                    details.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                        .Select(pair => $"{DetailSeparator}{pair.Key}={pair.Value}"));
                Assert.Equal(expected, summary);
            },
            iter: Iterations);
    }

    [Fact]
    public void CreateEntry_AnyAllowlistedDetails_SegmentsAreExactlyTheSuppliedAllowlistedKeysInSortedOrder()
    {
        s_genDetails.Sample(
            details =>
            {
                AuditChange change = new("ProductVariant", Guid.NewGuid(), AuditOperation.ImportCreated, null, details);

                string[] segments = Summarize(change).Split(DetailSeparator);

                Assert.Equal("ImportCreated", segments[0]);
                string[] keys = [.. segments.Skip(1).Select(segment => segment[..segment.IndexOf('=', StringComparison.Ordinal)])];
                Assert.Equal(details.Keys.OrderBy(key => key, StringComparer.Ordinal), keys);
                Assert.All(keys, key => Assert.True(AuditPermittedDetailKeys.IsAllowed(key)));
            },
            iter: Iterations);
    }

    [Fact]
    public void CreateEntry_VariantNameChange_RecordsOldAndNewNameAndNothingElse()
    {
        Gen.Select(s_genValue, s_genValue, s_genOperation).Sample(
            input =>
            {
                (string oldName, string newName, AuditOperation operation) = input;
                Dictionary<string, string> details = new()
                {
                    [AuditPermittedDetailKeys.VariantNameOld] = oldName,
                    [AuditPermittedDetailKeys.VariantNameNew] = newName,
                };
                AuditChange change = new("ProductVariant", Guid.NewGuid(), operation, s_nameChangedProperty, details);

                string summary = Summarize(change);

                Assert.EndsWith($"; VariantName.New={newName}; VariantName.Old={oldName}", summary, StringComparison.Ordinal);
                Assert.Equal(2, summary.Split(DetailSeparator).Length - 1);
            },
            iter: Iterations);
    }

    [Fact]
    public void Constructor_AnyKeyOutsideAllowlist_ThrowsAndNoSummaryIsBuilt()
    {
        Gen.Select(s_genUnknownKey, s_genValue, s_genDetails, s_genOperation).Sample(
            input =>
            {
                (string unknownKey, string value, Dictionary<string, string> allowed, AuditOperation operation) = input;
                Dictionary<string, string> details = new(allowed) { [unknownKey] = value };

                Assert.Throws<ArgumentException>(
                    () => new AuditChange("ProductVariant", Guid.NewGuid(), operation, null, details));
            },
            iter: Iterations);
    }

    [Fact]
    public void Constructor_UpperCasedAllowedKey_Throws()
    {
        Gen.Int[0, s_allowedKeys.Length - 1].Sample(
            index =>
            {
                Dictionary<string, string> details = new() { [s_allowedKeys[index].ToUpperInvariant()] = "x" };

                Assert.Throws<ArgumentException>(
                    () => new AuditChange("ProductVariant", Guid.NewGuid(), AuditOperation.ImportUpdated, null, details));
            },
            iter: 100);
    }

    [Fact]
    public void CreateEntry_NoDetails_SummaryHasNoSeparatorAndCarriesOnlyOperationAndNames()
    {
        Gen.Select(s_genEntityType, s_genOperation, s_genChangedNames).Sample(
            input =>
            {
                (string entityType, AuditOperation operation, string[] changedNames) = input;
                AuditChange change = new(entityType, Guid.NewGuid(), operation, changedNames);

                string summary = Summarize(change);

                Assert.DoesNotContain(DetailSeparator, summary, StringComparison.Ordinal);
                Assert.DoesNotContain("=", summary, StringComparison.Ordinal);
            },
            iter: Iterations);
    }

    private static string Summarize(AuditChange change)
    {
        AuditEntry entry = AuditEntryFactory.CreateEntry(change, ActorContext.SystemWorker(), s_timestamp);
        return entry.PermittedChangeSummary;
    }
}
