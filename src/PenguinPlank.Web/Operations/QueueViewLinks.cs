namespace PenguinPlank.Web.Operations;

/// <summary>Reads and writes the <c>view</c> query parameter of the Workshop queue address.</summary>
public static class QueueViewLinks
{
    /// <summary>The name of the query parameter.</summary>
    public const string ParameterName = "view";

    private const string BoardValue = "board";

    /// <summary>Reads the view from a query value.</summary>
    /// <param name="value">The <c>view</c> query value.</param>
    /// <returns><see cref="QueueView.Board"/> for "board" in any case; otherwise <see cref="QueueView.Table"/>.</returns>
    public static QueueView Parse(string? value) =>
        string.Equals(value?.Trim(), BoardValue, StringComparison.OrdinalIgnoreCase)
            ? QueueView.Board
            : QueueView.Table;

    /// <summary>Formats a view as a query value.</summary>
    /// <param name="view">The view.</param>
    /// <returns>"board" for the board; <see langword="null"/> for the table so default addresses stay clean.</returns>
    public static string? Format(QueueView view) => view == QueueView.Board ? BoardValue : null;

    /// <summary>Sets or removes the <c>view</c> parameter of an address, keeping all other parameters and their order.</summary>
    /// <param name="uri">The page address, relative or absolute.</param>
    /// <param name="view">The view to represent.</param>
    /// <returns>The address with <c>view</c> replaced in place, appended, or removed.</returns>
    public static string WithView(string uri, QueueView view)
    {
        ArgumentNullException.ThrowIfNull(uri);

        string fragment = string.Empty;
        int hashIndex = uri.IndexOf('#', StringComparison.Ordinal);
        if (hashIndex >= 0)
        {
            fragment = uri[hashIndex..];
            uri = uri[..hashIndex];
        }

        string query = string.Empty;
        int queryIndex = uri.IndexOf('?', StringComparison.Ordinal);
        if (queryIndex >= 0)
        {
            query = uri[(queryIndex + 1)..];
            uri = uri[..queryIndex];
        }

        string? formatted = Format(view);
        string prefix = ParameterName + "=";
        List<string> parts = [];
        bool written = false;
        foreach (string part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            bool isView = part.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || string.Equals(part, ParameterName, StringComparison.OrdinalIgnoreCase);
            if (!isView)
            {
                parts.Add(part);
            }
            else if (formatted is not null && !written)
            {
                parts.Add(prefix + formatted);
                written = true;
            }
        }

        if (formatted is not null && !written)
        {
            parts.Add(prefix + formatted);
        }

        return (parts.Count == 0 ? uri : uri + "?" + string.Join("&", parts)) + fragment;
    }
}
