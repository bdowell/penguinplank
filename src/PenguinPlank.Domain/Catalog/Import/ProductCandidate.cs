namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>A product built from every record that shares one Handle.</summary>
/// <param name="Handle">The trimmed Handle of the first record.</param>
/// <param name="ExternalKey">The derived product External_Key.</param>
/// <param name="Title">The trimmed Title of the first record, or absent.</param>
/// <param name="Description">
/// The plain-text description converted from Body (HTML), or absent when blank or longer than the maximum.
/// </param>
/// <param name="ShopifyType">The trimmed Type of the first record, or absent.</param>
/// <param name="Status">The trimmed, lowercased Status of the first record, or absent.</param>
/// <param name="IsArchived">Whether the Status of the first record is <c>archived</c>.</param>
/// <param name="FirstRecordNumber">The Record_Number of the first record of the Handle.</param>
/// <param name="OptionNames">The trimmed Option1 to Option3 names of the first record; an absent name is an empty string.</param>
/// <param name="Variants">The variant candidates of the Handle in file order.</param>
/// <param name="Messages">
/// The product-level messages: those about the first record's product values, and the Errors that apply to every
/// record of the Handle. Each also appears in the messages of the records it applies to.
/// </param>
public sealed record ProductCandidate(
    string Handle,
    string ExternalKey,
    string? Title,
    string? Description,
    string? ShopifyType,
    string? Status,
    bool IsArchived,
    int FirstRecordNumber,
    IReadOnlyList<string> OptionNames,
    IReadOnlyList<VariantCandidate> Variants,
    IReadOnlyList<ImportMessage> Messages);
