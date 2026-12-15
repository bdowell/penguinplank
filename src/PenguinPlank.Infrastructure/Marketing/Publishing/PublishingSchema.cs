using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>
/// Shared schema rules for the social publishing tables (migration <c>AddSocialPublishing</c>): the ordinal
/// collation, the check-constraint text builders and the names and error numbers of the database triggers.
/// </summary>
internal static class PublishingSchema
{
    /// <summary>
    /// Case-sensitive binary collation used for every column the Domain compares ordinally (destinations, remote ids,
    /// storage keys, hashes and enum names). The database default collation is case-insensitive and is never relied on.
    /// </summary>
    public const string OrdinalCollation = "Latin1_General_100_BIN2";
    /// <summary>The empty-guid literal used by the fencing check.</summary>
    public const string EmptyGuidLiteral = "'00000000-0000-0000-0000-000000000000'";
    /// <summary>Applies <see cref="OrdinalCollation"/> to a string column.</summary>
    /// <typeparam name="TProperty">The property type.</typeparam>
    /// <param name="builder">The property builder.</param>
    /// <returns>The same builder.</returns>
    public static PropertyBuilder<TProperty> UseOrdinalCollation<TProperty>(this PropertyBuilder<TProperty> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UseCollation(OrdinalCollation);
    }
    /// <summary>Builds <c>[Column] IN ('A', 'B', ...)</c> from the exact member names of an enum.</summary>
    /// <typeparam name="TEnum">The enum type.</typeparam>
    /// <param name="column">The column name.</param>
    /// <returns>The check expression.</returns>
    public static string EnumCheck<TEnum>(string column)
        where TEnum : struct, Enum =>
        $"[{column}] IN ({string.Join(", ", Enum.GetNames<TEnum>().Select(name => $"'{name}'"))})";
    /// <summary>Builds the check for 64 lower-case hexadecimal characters.</summary>
    /// <param name="column">The column name.</param>
    /// <returns>The check expression.</returns>
    public static string Hex64Check(string column) =>
        $"LEN([{column}]) = 64 AND [{column}] COLLATE {OrdinalCollation} NOT LIKE '%[^0-9a-f]%'";
}
