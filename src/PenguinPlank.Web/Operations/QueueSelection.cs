using System.Collections.Immutable;

namespace PenguinPlank.Web.Operations;

/// <summary>An immutable set of selected production line ids. Every operation returns a new selection.</summary>
public sealed class QueueSelection
{
    private readonly ImmutableHashSet<Guid> _ids;

    /// <summary>Initializes a new instance of the <see cref="QueueSelection"/> class with nothing selected.</summary>
    public QueueSelection()
        : this(ImmutableHashSet<Guid>.Empty)
    {
    }

    private QueueSelection(ImmutableHashSet<Guid> ids)
    {
        _ids = ids;
    }

    /// <summary>Gets the number of selected lines.</summary>
    public int Count => _ids.Count;

    /// <summary>Gets the selected line ids.</summary>
    public IReadOnlyCollection<Guid> Ids => _ids;

    /// <summary>Gets whether a line is selected.</summary>
    /// <param name="lineId">The line id.</param>
    /// <returns><see langword="true"/> when selected.</returns>
    public bool Contains(Guid lineId) => _ids.Contains(lineId);

    /// <summary>Selects the line when it is not selected, and deselects it otherwise.</summary>
    /// <param name="lineId">The line id.</param>
    /// <returns>The new selection.</returns>
    public QueueSelection Toggle(Guid lineId)
    {
        ImmutableHashSet<Guid> added = _ids.Add(lineId);
        return new QueueSelection(ReferenceEquals(added, _ids) ? _ids.Remove(lineId) : added);
    }

    /// <summary>Selects exactly the shown lines.</summary>
    /// <param name="shown">The ids of the lines currently shown.</param>
    /// <returns>The new selection.</returns>
    public QueueSelection SelectAll(IEnumerable<Guid> shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return new QueueSelection(_ids.Clear().Union(shown));
    }

    /// <summary>Applies the header checkbox: selects every shown line, or clears when every shown line is already selected.</summary>
    /// <param name="shown">The ids of the lines currently shown.</param>
    /// <returns>The new selection. An empty <paramref name="shown"/> gives an empty selection.</returns>
    public QueueSelection ToggleAll(IEnumerable<Guid> shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ImmutableHashSet<Guid> target = [.. shown];
        return target.Count > 0 && target.IsSubsetOf(_ids) ? Clear() : new QueueSelection(target);
    }

    /// <summary>Keeps only the selected lines that are still shown.</summary>
    /// <param name="shown">The ids of the lines currently shown.</param>
    /// <returns>The new selection.</returns>
    public QueueSelection Prune(IEnumerable<Guid> shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return new QueueSelection(_ids.Intersect(shown));
    }

    /// <summary>Deselects the given lines.</summary>
    /// <param name="lineIds">The line ids.</param>
    /// <returns>The new selection.</returns>
    public QueueSelection Remove(IEnumerable<Guid> lineIds)
    {
        ArgumentNullException.ThrowIfNull(lineIds);
        return new QueueSelection(_ids.Except(lineIds));
    }

    /// <summary>Deselects every line.</summary>
    /// <returns>An empty selection.</returns>
    public QueueSelection Clear() => new(_ids.Clear());
}
