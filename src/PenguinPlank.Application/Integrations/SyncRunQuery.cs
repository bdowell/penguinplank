using PenguinPlank.Application.Common;

namespace PenguinPlank.Application.Integrations;

/// <summary>
/// The filter and paging intent for listing sync runs, newest first (requirement R11 / 3.12).
/// </summary>
/// <param name="Page">The requested page; the reader normalizes it (default 50, maximum 200).</param>
/// <param name="ConnectionId">An optional connection to restrict the list to; <see langword="null"/> lists every connection.</param>
public sealed record SyncRunQuery(PageRequest Page, Guid? ConnectionId = null);
