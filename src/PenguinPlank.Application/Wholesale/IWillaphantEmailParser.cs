using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Wholesale;

/// <summary>
/// Parses Willaphant order notification emails to extract structured order details.
/// </summary>
/// <remarks>
/// Requirement 2.1: Parse HTML email body to extract order details including order number,
/// dates, retailer name, and line items (SKU, description, quantity, unit price).
/// </remarks>
public interface IWillaphantEmailParser
{
    /// <summary>
    /// Parses a Willaphant order notification email body and extracts structured order details.
    /// </summary>
    /// <param name="emailBody">The HTML email body content to parse.</param>
    /// <param name="cancellationToken">Cancellation token to cancel the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="Result{T}"/> containing the parsed <see cref="ParsedWillaphantOrder"/> on success,
    /// or a <see cref="BusinessError"/> describing the parse failure (for example missing required fields,
    /// malformed structure, or unparseable data).
    /// </returns>
    Task<Result<ParsedWillaphantOrder>> ParseEmailAsync(
        string emailBody,
        CancellationToken cancellationToken);
}
