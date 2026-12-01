using PenguinPlank.Application.Common;

namespace PenguinPlank.Application.Integrations;

/// <summary>
/// The filter and paging intent for listing external-to-internal mappings (requirement R11 / 3.4).
/// Every filter is optional and exact; supplying platform, account, and external id together
/// is the exact lookup. Null or whitespace filters are ignored.
/// </summary>
/// <param name="Page">The requested page; the reader normalizes it (default 50, maximum 200).</param>
/// <param name="ConnectionId">Restrict to one connection.</param>
/// <param name="Platform">Restrict to one external platform.</param>
/// <param name="Account">Restrict to one external account or shop.</param>
/// <param name="OwnerType">Restrict to one kind of internal entity.</param>
/// <param name="ExternalId">Restrict to one external resource identifier.</param>
public sealed record EntityMappingQuery(
    PageRequest Page,
    Guid? ConnectionId = null,
    string? Platform = null,
    string? Account = null,
    string? OwnerType = null,
    string? ExternalId = null);
