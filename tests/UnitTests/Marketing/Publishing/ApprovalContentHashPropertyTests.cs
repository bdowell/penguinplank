using CsCheck;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 17: Approval content hash is canonical**
/// <para>
/// For any two approval contents, their hashes are equal if and only if every content field (platform, caption, prepared
/// image reference and checksum, planned time, source, post intent, confirmed remediation and acknowledged warning codes)
/// is equal. Each content is described by small field indexes so that generated pairs often agree on most fields. The
/// second content of a pair is built from a different representation of the same values (warning codes reversed and
/// duplicated, checksum in upper case, instants in another offset), which must not change the hash.
/// </para>
/// Validates: Requirements 12.1, 12.2, 12.14, 14.7
/// </summary>
public sealed class ApprovalContentHashPropertyTests
{
    private const int Iterations = 300;
    private const int FieldCount = 12;
    private const int WarningCodeCount = 9;

    private static readonly string[] s_captions = { string.Empty, "Hello", "hello", "caf\u00e9", "cafe\u0301" };
    private static readonly Guid[] s_imageIds =
    {
        Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Guid.Parse("11111111-1111-1111-1111-111111111112"),
    };

    private static readonly string[] s_checksums = { new('a', 64), new string('a', 63) + "b" };
    private static readonly Guid[] s_sourceIds =
    {
        Guid.Parse("22222222-2222-2222-2222-222222222222"),
        Guid.Parse("22222222-2222-2222-2222-222222222223"),
    };

    private static readonly string[] s_parameters = { string.Empty, "10,10,100,100", "#FFFFFF" };
    private static readonly DateTimeOffset s_plannedBase = new(2027, 6, 1, 17, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_confirmedBase = new(2027, 5, 30, 12, 0, 0, TimeSpan.Zero);

    // Number of distinct values of each field, in the order read by BuildContent.
    private static readonly int[] s_fieldSizes =
    {
        2, // platform
        5, // caption
        2, // image id
        2, // checksum
        3, // planned instant
        4, // source type
        2, // source id
        4, // post intent (0 = none)
        1 << WarningCodeCount, // warning code set as a bit mask
        4, // remediation kind (0 = none)
        3, // remediation parameters
        3, // remediation confirmation instant
    };

    private static readonly Gen<int[]> s_genFields = Gen.Int[0, int.MaxValue].Array[FieldCount]
        .Select(raw => raw.Select((value, index) => value % s_fieldSizes[index]).ToArray());

    [Fact]
    public void Hash_AnyTwoContents_AreEqualExactlyWhenEveryFieldIsEqual()
    {
        Gen.Select(s_genFields, s_genFields, Gen.Int[0, 9].Array[FieldCount], Gen.Int[-720, 720]).Sample(
            sample =>
            {
                (int[] first, int[] drawn, int[] keepDraws, int offsetMinutes) = sample;

                // Each field of the second content is copied from the first about nine times in ten.
                int[] second = [.. first.Select((value, index) => keepDraws[index] != 0 ? value : drawn[index])];
                bool fieldsEqual = first.SequenceEqual(second);

                string firstHash = ApprovalContentHasher.Hash(BuildContent(first, alternateRepresentation: false, offsetMinutes: 0));
                string secondHash = ApprovalContentHasher.Hash(BuildContent(second, alternateRepresentation: true, offsetMinutes));

                Assert.Equal(fieldsEqual, firstHash == secondHash);
            },
            iter: Iterations);
    }

    private static ApprovalContent BuildContent(int[] fields, bool alternateRepresentation, int offsetMinutes)
    {
        var offset = TimeSpan.FromMinutes(offsetMinutes);
        string checksum = alternateRepresentation ? s_checksums[fields[3]].ToUpperInvariant() : s_checksums[fields[3]];

        List<SocialWarningCode> codes = [];
        for (int bit = 0; bit < WarningCodeCount; bit++)
        {
            if ((fields[8] & (1 << bit)) != 0)
            {
                codes.Add((SocialWarningCode)bit);
            }
        }

        if (alternateRepresentation && codes.Count > 0)
        {
            codes.Reverse();
            codes.Add(codes[0]);
        }

        DateTimeOffset planned = s_plannedBase.AddTicks(fields[4]);
        DateTimeOffset confirmed = s_confirmedBase.AddTicks(fields[11]);
        if (alternateRepresentation)
        {
            planned = planned.ToOffset(offset);
            confirmed = confirmed.ToOffset(offset);
        }

        return new ApprovalContent(
            (PublishingPlatform)fields[0],
            s_captions[fields[1]],
            new PreparedImageRef(s_imageIds[fields[2]], checksum),
            planned,
            (SocialSourceType)fields[5],
            s_sourceIds[fields[6]],
            fields[7] == 0 ? null : (PostIntent)(fields[7] - 1),
            codes,
            new ImageRemediation(fields[9] == 0 ? null : (ImageRemediationKind)(fields[9] - 1), s_parameters[fields[10]], confirmed));
    }
}
