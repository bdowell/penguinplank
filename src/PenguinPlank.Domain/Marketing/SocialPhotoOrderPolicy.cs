using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Marketing;

/// <summary>The direction to move a photo in the order.</summary>
public enum MoveDirection
{
    /// <summary>Toward the first position.</summary>
    Earlier = 0,

    /// <summary>Toward the last position.</summary>
    Later = 1,
}

/// <summary>Rules for the ordered photo set of a draft.</summary>
public static class SocialPhotoOrderPolicy
{
    /// <summary>The most photos a draft can hold.</summary>
    public const int MaxPhotos = 10;

    /// <summary>Whether one more photo fits.</summary>
    /// <param name="count">The number of photos already on the draft.</param>
    /// <returns><see langword="true"/> when <paramref name="count"/> is below <see cref="MaxPhotos"/>.</returns>
    public static bool CanAdd(int count) => CanAdd(count, 1);

    /// <summary>Whether several more photos fit.</summary>
    /// <param name="count">The number of photos already on the draft.</param>
    /// <param name="additionalCount">The number of photos to add.</param>
    /// <returns><see langword="true"/> when the total stays within <see cref="MaxPhotos"/>.</returns>
    public static bool CanAdd(int count, int additionalCount)
    {
        return count >= 0 && additionalCount >= 0 && (long)count + additionalCount <= MaxPhotos;
    }

    /// <summary>Moves one photo a single position. Moving the first photo earlier or the last later changes nothing.</summary>
    /// <param name="orderedIds">The photo ids in their current order.</param>
    /// <param name="id">The photo to move.</param>
    /// <param name="direction">The direction to move it.</param>
    /// <returns>The new order, or NotFound when <paramref name="id"/> is not in the list.</returns>
    public static Result<IReadOnlyList<Guid>> Move(IReadOnlyList<Guid> orderedIds, Guid id, MoveDirection direction)
    {
        ArgumentNullException.ThrowIfNull(orderedIds);

        var order = new List<Guid>(orderedIds);
        int index = order.IndexOf(id);
        if (index < 0)
        {
            return Result.Failure<IReadOnlyList<Guid>>(ErrorCode.NotFound, "The photo is not on this draft.");
        }

        int target = direction == MoveDirection.Earlier ? index - 1 : index + 1;
        if (target >= 0 && target < order.Count)
        {
            (order[index], order[target]) = (order[target], order[index]);
        }

        return Result.Success<IReadOnlyList<Guid>>(order);
    }

    /// <summary>Applies a requested order, which must contain exactly the current photos.</summary>
    /// <param name="currentIds">The photo ids now on the draft.</param>
    /// <param name="requestedIds">The requested order.</param>
    /// <returns>The requested order, or a Validation failure when it is not a permutation of the current ids.</returns>
    public static Result<IReadOnlyList<Guid>> Reorder(IReadOnlyList<Guid> currentIds, IReadOnlyList<Guid> requestedIds)
    {
        ArgumentNullException.ThrowIfNull(currentIds);
        ArgumentNullException.ThrowIfNull(requestedIds);

        var current = new HashSet<Guid>(currentIds);
        var requested = new HashSet<Guid>(requestedIds);
        bool isPermutation = requestedIds.Count == currentIds.Count
            && requested.Count == requestedIds.Count
            && current.SetEquals(requested);

        return isPermutation
            ? Result.Success<IReadOnlyList<Guid>>(new List<Guid>(requestedIds))
            : Result.Failure<IReadOnlyList<Guid>>(
                ErrorCode.Validation,
                "The requested order must list each photo on the draft exactly once.");
    }

    /// <summary>Returns the sort orders 0 to count - 1.</summary>
    /// <param name="count">The number of photos.</param>
    /// <returns>The sequence of sort orders.</returns>
    public static IReadOnlyList<int> Resequence(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return Enumerable.Range(0, count).ToList();
    }
}
