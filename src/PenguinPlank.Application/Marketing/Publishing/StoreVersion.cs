namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// An opaque optimistic-concurrency version of a stored row. A persistence adapter maps it to its own mechanism
/// (for example a SQL Server <c>rowversion</c>); callers only carry it back unchanged and never interpret it.
/// </summary>
/// <param name="Value">The opaque version value. Two reads of an unchanged row return equal versions.</param>
public readonly record struct StoreVersion(ulong Value);
