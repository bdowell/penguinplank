namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>The output of <see cref="ImportCandidateMapper"/>.</summary>
/// <param name="Products">The product candidates in order of the first record of each Handle.</param>
/// <param name="Records">One disposition per file record, in file order.</param>
/// <param name="NotImportedColumns">The header names that were discarded, in header order.</param>
/// <param name="ImageOnlyRecordCount">The number of image-only records.</param>
public sealed record ImportCandidates(
    IReadOnlyList<ProductCandidate> Products,
    IReadOnlyList<RecordDisposition> Records,
    IReadOnlyList<string> NotImportedColumns,
    int ImageOnlyRecordCount);
