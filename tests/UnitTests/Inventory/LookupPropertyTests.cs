using CsCheck;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Common;

namespace UnitTests.Inventory;

/// <summary>
/// Property 47 (requirements 11.1, 11.2, 11.3, 11.4, 11.6, 11.7): a lookup for a code with any surrounding
/// whitespace, any letter case and a trailing CR, LF or CRLF returns the same match (on-hand quantities by Location and
/// archived flag included) as the canonical code. A code that matches nothing returns a not-found result with no
/// error. <see cref="ILookupStore"/> has a single read method, so a lookup has no way to create or change a record;
/// the property checks that the stored items are untouched and that each lookup makes exactly one query.
/// </summary>
public class LookupPropertyTests
{
    private const int Iterations = 1000;

    private static readonly Gen<string> s_genCode = Gen.String[Gen.Char.AlphaNumeric, 1, 30];

    private static readonly Gen<string> s_genTerminator = Gen.OneOfConst(string.Empty, "\r", "\n", "\r\n");

    private static readonly Gen<string> s_genPadding = Gen.OneOfConst(string.Empty, " ", "  ", "\t", " \t ");

    private static readonly Gen<bool> s_genArchived = Gen.Bool;

    [Fact]
    public async Task LookupAsync_AnyDecoratedCode_ReturnsTheSameMatchAsTheCanonicalCodeAsync()
    {
        await Gen.Select(s_genCode, Gen.Bool.Array[30], s_genPadding, s_genPadding, s_genTerminator, s_genArchived, Gen.Int[0, 50]).SampleAsync(
            async sample =>
            {
                (string code, bool[] flips, string leading, string trailing, string terminator, bool archived, int quantity) = sample;
                string canonical = LookupCodeNormalizer.Normalize(code)!;
                LookupResult match = Match(canonical, archived, quantity);
                var store = new RecordingLookupStore(match);
                var useCase = new LookupItemUseCase(store);
                string decorated = leading + FlipCase(code, flips) + trailing + terminator;

                Result<LookupResult?> viaDecorated = await useCase.LookupAsync(decorated, CancellationToken.None);
                Result<LookupResult?> viaCanonical = await useCase.LookupAsync(code, CancellationToken.None);

                Assert.True(viaDecorated.IsSuccess);
                Assert.Same(match, viaDecorated.Value);
                Assert.Same(viaCanonical.Value, viaDecorated.Value);
                Assert.Equal(archived, viaDecorated.Value!.IsArchived);
                Assert.Equal(quantity, Assert.Single(viaDecorated.Value.OnHand).Quantity);
                Assert.Equal([canonical, canonical], store.Queries);
                Assert.Equal(1, store.ItemCount);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task LookupAsync_AnyCodeThatMatchesNothing_ReturnsNotFoundWithoutAnErrorOrASideEffectAsync()
    {
        await Gen.Select(s_genCode, s_genCode, s_genPadding, s_genTerminator).SampleAsync(
            async sample =>
            {
                (string stored, string asked, string padding, string terminator) = sample;
                var store = new RecordingLookupStore(Match(LookupCodeNormalizer.Normalize(stored)!, false, 1));
                var useCase = new LookupItemUseCase(store);

                Result<LookupResult?> result = await useCase.LookupAsync(padding + asked + terminator, CancellationToken.None);

                Assert.True(result.IsSuccess);
                bool sameCode = LookupCodeNormalizer.Normalize(stored) == LookupCodeNormalizer.Normalize(asked);
                Assert.Equal(sameCode, result.Value is not null);
                Assert.Equal(1, store.ItemCount);
                Assert.Single(store.Queries);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task LookupAsync_AnyBlankInput_IsRefusedWithoutQueryingTheStoreAsync()
    {
        await Gen.Select(s_genPadding, s_genPadding, s_genTerminator).SampleAsync(
            async sample =>
            {
                (string leading, string trailing, string terminator) = sample;
                var store = new RecordingLookupStore(Match("ABC", false, 1));

                Result<LookupResult?> result = await new LookupItemUseCase(store).LookupAsync(
                    leading + trailing + terminator,
                    CancellationToken.None);

                Assert.Equal(ErrorCode.Validation, result.Error.Code);
                Assert.Empty(store.Queries);
            },
            iter: Iterations);
    }

    [Fact]
    public void Normalize_AnyDecoratedCode_EqualsTheNormalizedCanonicalCodeAndIsIdempotent()
    {
        Gen.Select(s_genCode, Gen.Bool.Array[30], s_genPadding, s_genPadding, s_genTerminator).Sample(
            sample =>
            {
                (string code, bool[] flips, string leading, string trailing, string terminator) = sample;

                string? normalized = LookupCodeNormalizer.Normalize(leading + FlipCase(code, flips) + trailing + terminator);

                return normalized == LookupCodeNormalizer.Normalize(code)
                    && string.Equals(normalized, code, StringComparison.OrdinalIgnoreCase)
                    && normalized!.All(letter => !char.IsLower(letter))
                    && LookupCodeNormalizer.Normalize(normalized) == normalized;
            },
            iter: Iterations);
    }

    private static string FlipCase(string code, bool[] flips) =>
        new([.. code.Select((letter, index) => flips[index % flips.Length] ? char.ToUpperInvariant(letter) : char.ToLowerInvariant(letter))]);

    private static LookupResult Match(string sku, bool archived, int quantity) =>
        new()
        {
            MatchKind = LookupMatchKind.Sku,
            VariantId = Guid.NewGuid(),
            Sku = sku,
            IsArchived = archived,
            OnHand = [new LookupLocationQuantity(Guid.NewGuid(), "Workshop", quantity)],
        };

    private sealed class RecordingLookupStore : ILookupStore
    {
        private readonly Dictionary<string, LookupResult> _items;

        public RecordingLookupStore(LookupResult item)
        {
            _items = new Dictionary<string, LookupResult>(StringComparer.Ordinal) { [item.Sku] = item };
        }

        public List<string> Queries { get; } = [];

        public int ItemCount => _items.Count;

        public Task<LookupResult?> FindAsync(string normalizedCode, CancellationToken cancellationToken)
        {
            Queries.Add(normalizedCode);
            return Task.FromResult(_items.GetValueOrDefault(normalizedCode));
        }
    }
}
