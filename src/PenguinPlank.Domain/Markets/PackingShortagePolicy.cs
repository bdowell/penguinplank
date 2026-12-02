namespace PenguinPlank.Domain.Markets;

/// <summary>Calculates the unpacked shortage of a packing item (requirements 7.10, 8.11, 13.4).</summary>
public static class PackingShortagePolicy
{
    /// <summary>Returns <c>max(0, planned - packed - eligibleAvailableStock)</c>.</summary>
    /// <param name="planned">The planned quantity.</param>
    /// <param name="packed">The quantity already packed.</param>
    /// <param name="eligibleAvailableStock">The eligible Workshop stock still available to pack.</param>
    /// <returns>The shortage, never negative.</returns>
    public static int CalculateShortage(int planned, int packed, int eligibleAvailableStock)
    {
        long shortage = (long)planned - packed - eligibleAvailableStock;
        return (int)Math.Max(0, shortage);
    }
}
