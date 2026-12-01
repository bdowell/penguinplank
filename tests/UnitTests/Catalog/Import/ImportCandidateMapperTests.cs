using System.Globalization;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

public sealed class ImportCandidateMapperTests
{
    private const string Header =
        "Handle,Title,Body (HTML),Type,Status,Option1 Name,Option1 Value,Option2 Name,Option2 Value,Variant SKU,Variant Price,Variant Barcodes,Image Src,Cost per item\r\n";

    private static readonly ImportOptions s_options = new("Shopify", "test-shop", "each");
    private static readonly string[] s_boardOptionNames = ["Wood", "Size", string.Empty];
    private static readonly int[] s_boardRecordNumbers = [1, 3];
    private static readonly string[] s_ignoredColumns = ["Title", "Option1 Name"];
    private static readonly int[] s_allRecordNumbers = [1, 2, 3];
    private static readonly string[] s_fixtureBarcodes = ["00123456", "00456789", "01234567"];

    [Fact]
    public void Map_NonAdjacentRecordsOfOneHandle_GroupsIntoOneProductWithFirstRecordValues()
    {
        string text = Header
            + "board,Walnut Board,<p>Nice</p>,Cutting Board,active,Wood,Walnut,Size,Small,B-1,10.50,,,1.00\r\n"
            + "mug,Mug,,Cups,draft,Title,Default Title,,,M-1,5,,,1.00\r\n"
            + " BOARD ,,,,,,Maple,,Large,B-2,12,,,1.00\r\n";

        ImportCandidates candidates = Map(text);

        Assert.Equal(2, candidates.Products.Count);
        ProductCandidate board = candidates.Products[0];
        Assert.Equal("board", board.Handle);
        Assert.Equal("p:board", board.ExternalKey);
        Assert.Equal("Walnut Board", board.Title);
        Assert.Equal("Nice", board.Description);
        Assert.Equal("Cutting Board", board.ShopifyType);
        Assert.Equal(1, board.FirstRecordNumber);
        Assert.Equal(s_boardOptionNames, board.OptionNames);
        Assert.Equal(s_boardRecordNumbers, board.Variants.Select(variant => variant.RecordNumber));
        Assert.Equal("Walnut / Small", board.Variants[0].VariantName);
        Assert.Equal("Maple / Large", board.Variants[1].VariantName);
        Assert.Equal("v:board|maple|large|", board.Variants[1].ExternalKey);
        Assert.All(board.Variants, variant => Assert.False(variant.HasError));
        Assert.Null(candidates.Products[1].Variants[0].VariantName);
    }

    [Fact]
    public void Map_LaterRecordWithDifferentProductValue_WarnsAndKeepsFirstValue()
    {
        string text = Header
            + "board,Walnut Board,,Boards,active,Wood,Walnut,,,B-1,,,,\r\n"
            + "board,Other Title,,Boards,active,Color,Maple,,,B-2,,,,\r\n";

        ImportCandidates candidates = Map(text);

        ProductCandidate board = Assert.Single(candidates.Products);
        Assert.Equal("Walnut Board", board.Title);
        Assert.Equal("Wood", board.OptionNames[0]);
        VariantCandidate later = board.Variants[1];
        Assert.Equal(
            s_ignoredColumns,
            later.Messages.Where(message => message.Code == ImportMessageCodes.ProductValueIgnored).Select(message => message.Column));
        Assert.All(later.Messages, message => Assert.Equal(ImportSeverity.Warning, message.Severity));
    }

    [Fact]
    public void Map_ImageOnlyRecord_SkippedWithInfoAndCounted()
    {
        string text = Header
            + "board,Walnut Board,,,active,Title,Default Title,,,B-1,,,,\r\n"
            + "board,,,,,,,,,,,,https://example.test/a.png,\r\n";

        ImportCandidates candidates = Map(text);

        Assert.Equal(1, candidates.ImageOnlyRecordCount);
        RecordDisposition image = candidates.Records[1];
        Assert.Equal(RecordDispositionKind.ImageOnly, image.Kind);
        ImportMessage message = Assert.Single(image.Messages);
        Assert.Equal(ImportMessageCodes.ImageOnlyRecord, message.Code);
        Assert.Equal(ImportSeverity.Info, message.Severity);
        Assert.Single(Assert.Single(candidates.Products).Variants);
    }

    [Fact]
    public void Map_BlankSkuWithSkuLikeBarcode_ErrorsWithHintThatOmitsCellValue()
    {
        string text = Header
            + "keychain,Cherry Keychain,,,active,Wood,Cherry,,,,,KEY-CHERRY-7,,\r\n"
            + "keychain,,,,,,Walnut,,,K-2,,,,\r\n";

        ImportCandidates candidates = Map(text);

        RecordDisposition blank = candidates.Records[0];
        Assert.Equal(RecordDispositionKind.HandleError, blank.Kind);
        Assert.Contains(blank.Messages, message => message.Code == ImportMessageCodes.SkuRequired);
        Assert.Contains(blank.Messages, message => message.Code == ImportMessageCodes.SkuRequiredHint);
        Assert.All(blank.Messages, message => Assert.DoesNotContain("KEY-CHERRY-7", message.Description, StringComparison.Ordinal));
        VariantCandidate other = Assert.Single(Assert.Single(candidates.Products).Variants);
        Assert.Equal("K-2", other.Sku);
        Assert.False(other.HasError);
    }

    [Fact]
    public void Map_BlankSkuWithNumericBarcode_ErrorsWithoutHint()
    {
        string text = Header + "keychain,Keychain,,,active,Title,Default Title,,,,,0123,,\r\n";

        RecordDisposition blank = Assert.Single(Map(text).Records);

        Assert.Contains(blank.Messages, message => message.Code == ImportMessageCodes.SkuRequired);
        Assert.DoesNotContain(blank.Messages, message => message.Code == ImportMessageCodes.SkuRequiredHint);
    }

    [Fact]
    public void Map_BlankTitleOnFirstRecord_MarksEveryRecordOfHandle()
    {
        string text = Header
            + "board,,,,active,Wood,Walnut,,,B-1,,,,\r\n"
            + "board,,,,,,Maple,,,B-2,,,,\r\n"
            + "mug,Mug,,,active,Title,Default Title,,,M-1,,,,\r\n";

        ImportCandidates candidates = Map(text);

        Assert.All(
            candidates.Products[0].Variants,
            variant => Assert.Contains(variant.Messages, message => message.Code == ImportMessageCodes.TitleRequired));
        Assert.False(candidates.Products[1].Variants[0].HasError);
    }

    [Fact]
    public void Map_DuplicateSkusIgnoringCase_FlagsEachRecordNamingTheOthers()
    {
        string text = Header
            + "a,A,,,active,Title,Default Title,,,dup-1,,,,\r\n"
            + "b,B,,,active,Title,Default Title,,,DUP-1 ,,,,\r\n"
            + "c,C,,,active,Title,Default Title,,,other,,,,\r\n";

        ImportCandidates candidates = Map(text);

        ImportMessage first = Assert.Single(candidates.Products[0].Variants[0].Messages);
        Assert.Equal(ImportMessageCodes.SkuDuplicateInFile, first.Code);
        Assert.Contains("2", first.Description, StringComparison.Ordinal);
        Assert.Contains(candidates.Products[1].Variants[0].Messages, message => message.Code == ImportMessageCodes.SkuDuplicateInFile);
        Assert.False(candidates.Products[2].Variants[0].HasError);
    }

    [Fact]
    public void Map_DuplicateSkuInSkippedArchivedHandle_IsNotCompared()
    {
        string text = Header
            + "a,A,,,active,Title,Default Title,,,dup-1,,,,\r\n"
            + "old,Old,,,archived,Title,Default Title,,,dup-1,,,,\r\n";

        ImportCandidates excluded = Map(text, includeArchived: false);
        ImportCandidates included = Map(text, includeArchived: true);

        Assert.False(excluded.Products[0].Variants[0].HasError);
        Assert.True(excluded.Products[1].IsArchived);
        Assert.True(included.Products[0].Variants[0].HasError);
    }

    [Fact]
    public void Map_DuplicateOptionSetWithinHandle_FlagsBothRecords()
    {
        string text = Header
            + "board,Board,,,active,Wood,Walnut,,,B-1,,,,\r\n"
            + "board,,,,,,walnut ,,,B-2,,,,\r\n";

        ProductCandidate board = Assert.Single(Map(text).Products);

        Assert.All(
            board.Variants,
            variant => Assert.Contains(variant.Messages, message => message.Code == ImportMessageCodes.OptionSetDuplicate));
    }

    [Fact]
    public void Map_OptionValueWithoutOptionName_ErrorsOnThatRecord()
    {
        string text = Header + "board,Board,,,active,Wood,Walnut,,Small,B-1,,,,\r\n";

        ImportMessage message = Assert.Single(Assert.Single(Assert.Single(Map(text).Products).Variants).Messages);

        Assert.Equal(ImportMessageCodes.OptionNameMissing, message.Code);
        Assert.Equal("Option2 Value", message.Column);
    }

    [Fact]
    public void Map_UnrecognizedStatus_WarnsAndTreatsAsNotArchived()
    {
        string text = Header + "board,Board,,,retired,Title,Default Title,,,B-1,,,,\r\n";

        ProductCandidate board = Assert.Single(Map(text).Products);

        Assert.False(board.IsArchived);
        Assert.Equal(ImportMessageCodes.StatusUnrecognized, Assert.Single(board.Messages).Code);
        Assert.Equal(ImportSeverity.Warning, Assert.Single(board.Variants[0].Messages).Severity);
    }

    [Fact]
    public void Map_ApostrophePrefixedCodes_RemovesOneApostropheAndKeepsLeadingZeros()
    {
        string text = Header + "board,Board,,,active,Title,Default Title,,,'00123,,'04991072,,\r\n";

        VariantCandidate variant = Assert.Single(Assert.Single(Map(text).Products).Variants);

        Assert.Equal("00123", variant.Sku);
        Assert.Equal("04991072", variant.Barcode);
    }

    [Theory]
    [InlineData("12", "12")]
    [InlineData("12.5000", "12.5000")]
    [InlineData("0.0001", "0.0001")]
    public void Map_ValidPrice_CarriedAsRetailPriceExactly(string cell, string expected)
    {
        string text = Header + $"board,Board,,,active,Title,Default Title,,,B-1,{cell},,,\r\n";

        VariantCandidate variant = Assert.Single(Assert.Single(Map(text).Products).Variants);

        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), variant.RetailPrice);
        Assert.Equal(expected, variant.RetailPrice?.ToString(CultureInfo.InvariantCulture));
        Assert.False(variant.HasError);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("$5")]
    [InlineData("1.23456")]
    [InlineData("\"1,000\"")]
    [InlineData("abc")]
    public void Map_InvalidPrice_ErrorsNamingColumnAndValue(string cell)
    {
        string text = Header + $"board,Board,,,active,Title,Default Title,,,B-1,{cell},,,\r\n";

        VariantCandidate variant = Assert.Single(Assert.Single(Map(text).Products).Variants);

        ImportMessage message = Assert.Single(variant.Messages);
        Assert.Equal(ImportMessageCodes.PriceInvalid, message.Code);
        Assert.Equal("Variant Price", message.Column);
        Assert.Contains(cell.Trim('"'), message.Description, StringComparison.Ordinal);
        Assert.Null(variant.RetailPrice);
    }

    [Theory]
    [InlineData(64, false)]
    [InlineData(65, true)]
    public void Map_SkuAndBarcodeLength_ErrorOnlyAboveSixtyFour(int length, bool isError)
    {
        string code = new('A', length);
        string text = Header + $"board,Board,,,active,Title,Default Title,,,{code},,{code},,\r\n";

        VariantCandidate variant = Assert.Single(Assert.Single(Map(text).Products).Variants);

        Assert.Equal(isError ? 2 : 0, variant.Messages.Count(message => message.Code == ImportMessageCodes.ValueTooLong));
    }

    [Theory]
    [InlineData(200, false)]
    [InlineData(201, true)]
    public void Map_TitleLength_ErrorOnlyAboveTwoHundred(int length, bool isError)
    {
        string text = Header + $"board,{new string('T', length)},,,active,Title,Default Title,,,B-1,,,,\r\n";

        VariantCandidate variant = Assert.Single(Assert.Single(Map(text).Products).Variants);

        Assert.Equal(isError, variant.Messages.Any(message => message.Code == ImportMessageCodes.ValueTooLong && message.Column == "Title"));
    }

    [Fact]
    public void Map_DescriptionOverLimit_ErrorsEveryRecordAndStoresNoDescription()
    {
        string body = "<p>" + new string('x', ImportCandidateMapper.MaxDescriptionLength + 1) + "</p>";
        string text = Header
            + $"board,Board,{body},,active,Wood,Walnut,,,B-1,,,,\r\n"
            + "board,,,,,,Maple,,,B-2,,,,\r\n";

        ProductCandidate board = Assert.Single(Map(text).Products);

        Assert.Null(board.Description);
        Assert.All(
            board.Variants,
            variant => Assert.Contains(variant.Messages, message => message.Code == ImportMessageCodes.DescriptionTooLong));
    }

    [Fact]
    public void Map_DescriptionAtLimit_StoredVerbatim()
    {
        string description = new('x', ImportCandidateMapper.MaxDescriptionLength);
        string text = Header + $"board,Board,{description},,active,Title,Default Title,,,B-1,,,,\r\n";

        ProductCandidate board = Assert.Single(Map(text).Products);

        Assert.Equal(description, board.Description);
        Assert.False(board.Variants[0].HasError);
    }

    [Fact]
    public void Map_VariantNameOverLimit_Errors()
    {
        string value = new('v', 110);
        string text = Header + $"board,Board,,,active,Wood,{value},Size,{value},B-1,,,,\r\n";

        VariantCandidate variant = Assert.Single(Assert.Single(Map(text).Products).Variants);

        Assert.Equal(ImportMessageCodes.VariantNameTooLong, Assert.Single(variant.Messages).Code);
    }

    [Fact]
    public void Map_EqualTitlesDifferentHandles_KeptSeparateWithInfoNamingOtherHandle()
    {
        string text = Header
            + "chaos-1,Chaos Cutting Board,,,active,Title,Default Title,,,C-1,,,,\r\n"
            + "chaos-2,Chaos Cutting Board,,,active,Title,Default Title,,,C-2,,,,\r\n";

        ImportCandidates candidates = Map(text);

        Assert.Equal(2, candidates.Products.Count);
        ImportMessage info = Assert.Single(candidates.Products[0].Messages);
        Assert.Equal(ImportMessageCodes.TitleDuplicateHandleInfo, info.Code);
        Assert.Equal(ImportSeverity.Info, info.Severity);
        Assert.Contains("chaos-2", info.Description, StringComparison.Ordinal);
        Assert.Contains("chaos-1", Assert.Single(candidates.Products[1].Messages).Description, StringComparison.Ordinal);
    }

    [Fact]
    public void Map_ParseErrorsAndEmptyRecords_ReportedInFileOrderWithStableCodes()
    {
        string text = Header
            + "board,Board,,,active,Title,Default Title,,,B-1,,,,\r\n"
            + ",,,,,,,,,,,,,\r\n"
            + "short,row\r\n";

        ImportCandidates candidates = Map(text);

        Assert.Equal(s_allRecordNumbers, candidates.Records.Select(record => record.RecordNumber));
        Assert.Equal(RecordDispositionKind.Empty, candidates.Records[1].Kind);
        Assert.Equal(ImportMessageCodes.CsvRecordEmpty, Assert.Single(candidates.Records[1].Messages).Code);
        Assert.Equal(RecordDispositionKind.ParseError, candidates.Records[2].Kind);
        Assert.Equal(ImportMessageCodes.CsvRecordInvalid, Assert.Single(candidates.Records[2].Messages).Code);
    }

    [Fact]
    public void Map_CostPerItemColumn_ListedAsNotImportedAndNeverCarried()
    {
        string text = Header + "board,Board,,,active,Title,Default Title,,,B-1,9,,,COST-SENTINEL-7731.19\r\n";

        ImportCandidates candidates = Map(text);

        Assert.Contains("Cost per item", candidates.NotImportedColumns);
        Assert.DoesNotContain("COST-SENTINEL", candidates.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(
            candidates.Records.SelectMany(record => record.Messages),
            message => message.Description.Contains("COST-SENTINEL", StringComparison.Ordinal));
    }

    [Fact]
    public void Map_BlankHandle_ErrorsWithoutGrouping()
    {
        string text = Header + ",Board,,,active,Title,Default Title,,,B-1,,,,\r\n";

        ImportCandidates candidates = Map(text);

        Assert.Empty(candidates.Products);
        RecordDisposition record = Assert.Single(candidates.Records);
        Assert.Equal(RecordDispositionKind.HandleError, record.Kind);
        Assert.Equal(ImportMessageCodes.HandleRequired, Assert.Single(record.Messages).Code);
    }

    [Fact]
    public void SeverityOf_EveryCatalogCode_HasASeverityAndUnknownCodeThrows()
    {
        Assert.Equal(29, ImportMessageCodes.All.Count);
        Assert.Equal(ImportSeverity.Error, ImportMessageCodes.SeverityOf(ImportMessageCodes.SkuRequiredHint));
        Assert.Equal(ImportSeverity.Warning, ImportMessageCodes.SeverityOf(ImportMessageCodes.ExternalRefMissing));
        Assert.Throws<ArgumentException>(() => ImportMessageCodes.SeverityOf("NOT_A_CODE"));
    }

    [Fact]
    public void Map_FixtureBlankSkuKeychain_ErrorsWithHintAndNeverCopiesBarcodeIntoSku()
    {
        ImportCandidates candidates = MapFixture();

        RecordDisposition keychain = candidates.Records[4];
        Assert.Equal(RecordDispositionKind.HandleError, keychain.Kind);
        Assert.Contains(keychain.Messages, message => message.Code == ImportMessageCodes.SkuRequired);
        Assert.Contains(keychain.Messages, message => message.Code == ImportMessageCodes.SkuRequiredHint);
        Assert.All(keychain.Messages, message => Assert.DoesNotContain("KC-CHERRY-01", message.Description, StringComparison.Ordinal));
        Assert.DoesNotContain(
            candidates.Products.SelectMany(product => product.Variants),
            variant => variant.Sku == "KC-CHERRY-01");
    }

    [Fact]
    public void Map_FixtureWalnutProducts_KeepsEqualTitlesSeparateWithInfoNamingTheOtherHandle()
    {
        ImportCandidates candidates = MapFixture();

        ProductCandidate first = Assert.Single(candidates.Products, product => product.Handle == "walnut-board");
        ProductCandidate second = Assert.Single(candidates.Products, product => product.Handle == "walnut-board-2");
        Assert.Equal(first.Title, second.Title);
        Assert.NotEqual(first.ExternalKey, second.ExternalKey);
        Assert.Contains(first.Messages, message => message.Code == ImportMessageCodes.TitleDuplicateHandleInfo
            && message.Severity == ImportSeverity.Info
            && message.Description.Contains("walnut-board-2", StringComparison.Ordinal));
        Assert.Contains(second.Messages, message => message.Code == ImportMessageCodes.TitleDuplicateHandleInfo);
    }

    [Fact]
    public void Map_FixtureHandleThatDisagreesWithTitle_KeysOnHandleAndKeepsTitle()
    {
        ImportCandidates candidates = MapFixture();

        ProductCandidate hickory = Assert.Single(candidates.Products, product => product.Handle == "hickory-wood-cheese-board");
        Assert.Equal("Hickory Charcuterie Board", hickory.Title);
        Assert.Equal("p:hickory-wood-cheese-board", hickory.ExternalKey);
        Assert.DoesNotContain(hickory.Messages, message => message.Severity != ImportSeverity.Info);
    }

    [Fact]
    public void Map_FixtureBarcodes_PreserveLeadingZeros()
    {
        ImportCandidates candidates = MapFixture();

        string?[] barcodes = candidates.Products
            .SelectMany(product => product.Variants)
            .Where(variant => variant.Sku is "CB-CHR-S" or "CB-MAP-1" or "CB-HIC-1")
            .Select(variant => variant.Barcode)
            .Where(barcode => barcode is not null)
            .ToArray();

        Assert.Equal(s_fixtureBarcodes, barcodes);
    }

    private static ImportCandidates MapFixture()
    {
        string text = CsvDecoder.Decode(SyntheticShopifyFixture.ReadBytes()).Value;
        return Map(text);
    }

    private static ImportCandidates Map(string text, bool includeArchived = false)
    {
        ImportFileResult<CsvParseResult> parsed = CsvParser.Parse(text, CsvLimits.Default, ShopifyColumns.IsRetained);
        Assert.True(parsed.IsSuccess, parsed.IsSuccess ? null : parsed.Error.Message);
        return ImportCandidateMapper.Map(ShopifyRecordReader.Read(parsed.Value), parsed.Value, s_options, includeArchived);
    }
}
