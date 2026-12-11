using System.Text;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace PenguinPlank.UnitTests.Production;

/// <summary>Where production attachments may go, which files are accepted, and which attachments a batch gets.</summary>
public sealed class ProductionAttachmentPolicyTests
{
    private const long Limit = 25L * 1024 * 1024;
    private static readonly Guid s_board = Guid.NewGuid();
    private static readonly Guid s_tray = Guid.NewGuid();
    private static readonly Guid s_cherry = Guid.NewGuid();
    private static readonly Guid s_walnut = Guid.NewGuid();
    private static readonly Guid s_cnc = Guid.NewGuid();
    private static readonly Guid s_glue = Guid.NewGuid();
    private static readonly Guid s_otherWorkflowStage = Guid.NewGuid();

    [Theory]
    [InlineData(AttachmentKind.Design, true, false, true, AttachmentScope.ProductStage)]
    [InlineData(AttachmentKind.Design, true, true, true, AttachmentScope.VariantStage)]
    [InlineData(AttachmentKind.Design, false, false, true, AttachmentScope.SharedStage)]
    [InlineData(AttachmentKind.Sop, true, false, false, AttachmentScope.Product)]
    [InlineData(AttachmentKind.Sop, true, false, true, AttachmentScope.ProductStage)]
    [InlineData(AttachmentKind.Sop, false, false, true, AttachmentScope.SharedStage)]
    public void Decide_ValidPlacements_GiveTheirScope(AttachmentKind kind, bool product, bool variant, bool stage, AttachmentScope expected)
    {
        Result<AttachmentScope> scope = AttachmentScopePolicy.Decide(new AttachmentPlacement(kind, product ? s_board : null, variant ? s_cherry : null, stage ? s_cnc : null));

        Assert.Equal(expected, scope.Value);
    }

    [Theory]
    [InlineData(AttachmentKind.Design, true, false, false)]
    [InlineData(AttachmentKind.Design, false, true, true)]
    [InlineData(AttachmentKind.Sop, true, true, true)]
    [InlineData(AttachmentKind.Sop, false, false, false)]
    public void Decide_InvalidPlacements_AreRejected(AttachmentKind kind, bool product, bool variant, bool stage) =>
        Assert.Equal(ErrorCode.Validation, AttachmentScopePolicy.Decide(new AttachmentPlacement(kind, product ? s_board : null, variant ? s_cherry : null, stage ? s_cnc : null)).Error.Code);

    [Theory]
    [InlineData(@"C:\fakepath\body cutout.c2d", "body cutout.c2d")]
    [InlineData("../../etc/top.svg", "top.svg")]
    public void NormalizeFileName_KeepsOnlyTheLastSegment(string sent, string expected) =>
        Assert.Equal(expected, AttachmentScopePolicy.NormalizeFileName(sent).Value);

    [Theory]
    [InlineData("")]
    [InlineData(".c2d")]
    [InlineData("folder/")]
    public void NormalizeFileName_NothingUsable_IsRejected(string sent) =>
        Assert.True(AttachmentScopePolicy.NormalizeFileName(sent).IsFailure);

    [Fact]
    public void NormalizeTitle_TrimsAndRejectsBlankOrLong()
    {
        Assert.Equal("Body cutout", AttachmentScopePolicy.NormalizeTitle("  Body cutout ").Value);
        Assert.True(AttachmentScopePolicy.NormalizeTitle(" ").IsFailure);
        Assert.True(AttachmentScopePolicy.NormalizeTitle(new string('x', 121)).IsFailure);
    }

    [Theory]
    [InlineData(AttachmentKind.Design, "body.c2d", "SQLite format 3\0header")]
    [InlineData(AttachmentKind.Design, "body.C2D", "{\"version\": 7}")]
    [InlineData(AttachmentKind.Design, "top.svg", "<?xml version=\"1.0\"?><svg xmlns=\"http://www.w3.org/2000/svg\"/>")]
    [InlineData(AttachmentKind.Design, "part.dxf", "  0\nSECTION\n  2\nHEADER")]
    [InlineData(AttachmentKind.Design, "part.dwg", "AC1032....")]
    [InlineData(AttachmentKind.Design, "art.eps", "%!PS-Adobe-3.0 EPSF-3.0")]
    [InlineData(AttachmentKind.Design, "art.ai", "%PDF-1.6")]
    [InlineData(AttachmentKind.Design, "body.crv3d", "binary-vectric")]
    [InlineData(AttachmentKind.Sop, "steps.md", "# Glue-up\nClamp for an hour.")]
    [InlineData(AttachmentKind.Sop, "steps.txt", "Sand to 220 grit.")]
    [InlineData(AttachmentKind.Sop, "steps.pdf", "%PDF-1.4")]
    public void Validate_SupportedFormats_AreAccepted(AttachmentKind kind, string name, string content)
    {
        Result<AttachmentFileType> result = Validate(kind, name, Encoding.UTF8.GetBytes(content));

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
    }

    [Fact]
    public void Validate_Images_AreCheckedByTheirSignature()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2];
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1];

        Assert.True(Validate(AttachmentKind.Sop, "step.png", png).IsSuccess);
        Assert.True(Validate(AttachmentKind.Sop, "step.jpeg", jpeg).IsSuccess);
        Assert.True(Validate(AttachmentKind.Sop, "step.png", jpeg).IsFailure);
    }

    [Theory]
    [InlineData(AttachmentKind.Design, "body.nc", "G0 X0 Y0")]
    [InlineData(AttachmentKind.Design, "body.gcode", "G0 X0 Y0")]
    [InlineData(AttachmentKind.Design, "steps.docx", "PK\u0003\u0004")]
    [InlineData(AttachmentKind.Sop, "body.c2d", "SQLite format 3\0")]
    [InlineData(AttachmentKind.Sop, "page.html", "<html></html>")]
    public void Validate_ExtensionNotAllowedForTheKind_IsRejectedNamingTheAllowedOnes(AttachmentKind kind, string name, string content)
    {
        Result<AttachmentFileType> result = Validate(kind, name, Encoding.UTF8.GetBytes(content));

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Contains(AttachmentFilePolicy.AllowedExtensions(kind)[0], result.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(AttachmentKind.Design, "body.c2d", "MZ\u0090\0program")]
    [InlineData(AttachmentKind.Sop, "steps.md", "<!DOCTYPE html><script>alert(1)</script>")]
    [InlineData(AttachmentKind.Design, "body.crv", "#!/bin/sh")]
    [InlineData(AttachmentKind.Sop, "steps.pdf", "not a pdf")]
    [InlineData(AttachmentKind.Design, "top.svg", "<html><body/></html>")]
    [InlineData(AttachmentKind.Sop, "steps.txt", "text\0with nul")]
    public void Validate_ContentThatDoesNotMatch_IsRejected(AttachmentKind kind, string name, string content) =>
        Assert.Equal(ErrorCode.Validation, Validate(kind, name, Encoding.UTF8.GetBytes(content)).Error.Code);

    [Fact]
    public void Validate_OverTheLimitOrEmpty_IsRejected()
    {
        byte[] pdf = Encoding.ASCII.GetBytes("%PDF-1.4");

        Result<AttachmentFileType> large = AttachmentFilePolicy.Validate(AttachmentKind.Sop, "big.pdf", Limit + 1, pdf, Limit);
        Result<AttachmentFileType> empty = AttachmentFilePolicy.Validate(AttachmentKind.Sop, "empty.pdf", 0, [], Limit);

        Assert.Equal(ErrorCode.UploadRejected, large.Error.Code);
        Assert.Contains("25 MB", large.Error.Message, StringComparison.Ordinal);
        Assert.Equal(ErrorCode.Validation, empty.Error.Code);
    }

    [Theory]
    [InlineData(AttachmentKind.Sop, "steps.pdf", "%PDF-1.4", true)]
    [InlineData(AttachmentKind.Sop, "steps.md", "# Steps", true)]
    [InlineData(AttachmentKind.Design, "top.svg", "<svg/>", false)]
    [InlineData(AttachmentKind.Design, "body.c2d", "SQLite format 3\0", false)]
    public void Validate_OnlyPdfImagesAndTextCanBeViewedInPlace(AttachmentKind kind, string name, string content, bool inline)
    {
        AttachmentFileType type = Validate(kind, name, Encoding.UTF8.GetBytes(content)).Value;

        Assert.Equal(inline, type.CanViewInline);
        if (name.EndsWith(".md", StringComparison.Ordinal))
        {
            Assert.StartsWith("text/plain", type.ContentType, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Resolve_TwoProductsSharingAWorkflow_EachGetsOnlyItsOwnDesigns()
    {
        AttachmentCandidate boardBody = Design("Body cutout", s_board, null, s_cnc);
        AttachmentCandidate trayBody = Design("Body cutout", s_tray, null, s_cnc);

        Assert.Equal([boardBody.Id], Ids(AttachmentResolver.Resolve(s_board, s_cherry, [s_cnc, s_glue], [boardBody, trayBody])));
        Assert.Equal([trayBody.Id], Ids(AttachmentResolver.Resolve(s_tray, Guid.NewGuid(), [s_cnc, s_glue], [boardBody, trayBody])));
    }

    [Fact]
    public void Resolve_Designs_UseTheMostSpecificSetPerStage()
    {
        AttachmentCandidate sharedBody = Design("Body cutout", null, null, s_cnc);
        AttachmentCandidate sharedTop = Design("Top cutout", null, null, s_cnc);
        AttachmentCandidate sharedGlue = Design("Clamp jig", null, null, s_glue);
        AttachmentCandidate productBody = Design("Body cutout", s_board, null, s_cnc);
        AttachmentCandidate walnutBody = Design("Walnut body", s_board, s_walnut, s_cnc);
        AttachmentCandidate[] all = [sharedBody, sharedTop, sharedGlue, productBody, walnutBody];

        IReadOnlyList<ResolvedAttachment> walnut = AttachmentResolver.Resolve(s_board, s_walnut, [s_cnc, s_glue], all);
        IReadOnlyList<ResolvedAttachment> cherry = AttachmentResolver.Resolve(s_board, s_cherry, [s_cnc, s_glue], all);
        IReadOnlyList<ResolvedAttachment> tray = AttachmentResolver.Resolve(s_tray, Guid.NewGuid(), [s_cnc, s_glue], all);

        // Variant files replace the product's and the shared files at CNC cutout; the glue stage has only shared files.
        Assert.Equal(new[] { walnutBody.Id, sharedGlue.Id }.Order(), Ids(walnut).Order());
        Assert.Equal(AttachmentScope.VariantStage, walnut.Single(item => item.Id == walnutBody.Id).Scope);
        Assert.Equal(AttachmentScope.SharedStage, walnut.Single(item => item.Id == sharedGlue.Id).Scope);

        // The product's own file replaces both shared files at CNC cutout, even the one with another title.
        Assert.Equal(new[] { productBody.Id, sharedGlue.Id }.Order(), Ids(cherry).Order());
        Assert.Equal(AttachmentScope.ProductStage, cherry.Single(item => item.Id == productBody.Id).Scope);

        // A product with no files of its own gets every shared file, labelled as shared.
        Assert.Equal(new[] { sharedBody.Id, sharedTop.Id, sharedGlue.Id }.Order(), Ids(tray).Order());
        Assert.All(tray, item => Assert.Equal(AttachmentScope.SharedStage, item.Scope));
    }

    [Fact]
    public void Resolve_ArchivedOverride_FallsBackToTheNextSet()
    {
        AttachmentCandidate shared = Design("Body cutout", null, null, s_cnc);
        AttachmentCandidate archivedProduct = Design("Body cutout", s_board, null, s_cnc) with { IsArchived = true };

        IReadOnlyList<ResolvedAttachment> resolved = AttachmentResolver.Resolve(s_board, s_cherry, [s_cnc], [shared, archivedProduct]);

        Assert.Equal([shared.Id], Ids(resolved));
    }

    [Fact]
    public void Resolve_NoDesigns_LeavesSopsUnchanged()
    {
        AttachmentCandidate sop = Sop("Clamp safety", null, s_glue);

        Assert.Equal([sop.Id], Ids(AttachmentResolver.Resolve(s_board, s_cherry, [s_cnc, s_glue], [sop])));
    }

    [Fact]
    public void Resolve_SharedDesignOfAnotherWorkflow_NeverApplies()
    {
        AttachmentCandidate other = Design("Body cutout", null, null, s_otherWorkflowStage);

        Assert.Empty(AttachmentResolver.Resolve(s_board, s_cherry, [s_cnc], [other]));
    }

    [Fact]
    public void Resolve_Sops_ProductWideProductStageAndSharedStageAllApplyWithTheirScopes()
    {
        AttachmentCandidate whole = Sop("Procedure", s_board, null);
        AttachmentCandidate stage = Sop("Glue-up", s_board, s_glue);
        AttachmentCandidate shared = Sop("Clamp safety", null, s_glue);
        AttachmentCandidate otherWorkflow = Sop("Other", null, s_otherWorkflowStage);
        AttachmentCandidate otherProduct = Sop("Tray procedure", s_tray, null);

        IReadOnlyList<ResolvedAttachment> resolved = AttachmentResolver.Resolve(s_board, s_cherry, [s_cnc, s_glue], [whole, stage, shared, otherWorkflow, otherProduct]);

        Assert.Equal(AttachmentScope.Product, resolved.Single(item => item.Id == whole.Id).Scope);
        Assert.Equal(AttachmentScope.ProductStage, resolved.Single(item => item.Id == stage.Id).Scope);
        Assert.Equal(AttachmentScope.SharedStage, resolved.Single(item => item.Id == shared.Id).Scope);
        Assert.Equal(3, resolved.Count);
    }

    [Fact]
    public void Resolve_ArchivedAttachments_AreNotGivenToNewBatches()
    {
        AttachmentCandidate archived = Design("Body cutout", s_board, null, s_cnc) with { IsArchived = true };

        Assert.Empty(AttachmentResolver.Resolve(s_board, s_cherry, [s_cnc], [archived]));
    }

    private static Result<AttachmentFileType> Validate(AttachmentKind kind, string name, byte[] content) =>
        AttachmentFilePolicy.Validate(kind, name, content.Length, content, Limit);

    private static AttachmentCandidate Design(string title, Guid? product, Guid? variant, Guid stage) =>
        new(Guid.NewGuid(), AttachmentKind.Design, title, product, variant, stage, false);

    private static AttachmentCandidate Sop(string title, Guid? product, Guid? stage) =>
        new(Guid.NewGuid(), AttachmentKind.Sop, title, product, null, stage, false);

    private static Guid[] Ids(IEnumerable<ResolvedAttachment> resolved) => [.. resolved.Select(item => item.Id)];
}
