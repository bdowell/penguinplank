namespace PenguinPlank.Domain.Inventory;

/// <summary>
/// The pure ledger-replay function (requirement 1.9): the balance equals the signed sum of ledger lines.
/// </summary>
public static class BalanceProjectionPolicy
{
    /// <summary>Replays <paramref name="lines"/> and returns the resulting balance.</summary>
    /// <param name="lines">The signed ledger lines for one variant at one location.</param>
    /// <returns>The signed sum of the line quantities; zero for no lines.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="lines"/> or one of its items is null.</exception>
    /// <exception cref="OverflowException">The sum exceeds the <see cref="int"/> range.</exception>
    public static int Replay(IEnumerable<SignedMovementLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        int balance = 0;
        foreach (SignedMovementLine line in lines)
        {
            ArgumentNullException.ThrowIfNull(line);
            balance = checked(balance + line.SignedQuantity);
        }

        return balance;
    }
}
