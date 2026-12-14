namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Decides whether the Owner may set publishing enabled. The gate only permits; publishing stays off until the Owner turns it on.
/// The Meta app Live mode decision is not part of this gate.
/// </summary>
public static class PublishingEnableGate
{
    /// <summary>Checks the three Owner confirmations and the connection state.</summary>
    /// <param name="confirmations">The Owner confirmations.</param>
    /// <param name="connectionState">The current connection state.</param>
    /// <returns>A decision that names every unmet condition. It can enable only when all three confirmations exist and the connection is Active.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="confirmations"/> is null.</exception>
    public static PublishingEnableDecision Evaluate(OwnerConfirmations confirmations, ConnectionState connectionState)
    {
        ArgumentNullException.ThrowIfNull(confirmations);

        var unmet = new List<PublishingEnableCondition>();
        if (confirmations.InstagramAccountTypeConfirmedAtUtc is null)
        {
            unmet.Add(PublishingEnableCondition.InstagramAccountTypeConfirmation);
        }

        if (confirmations.PageAuthorizationConfirmedAtUtc is null)
        {
            unmet.Add(PublishingEnableCondition.PageAuthorizationConfirmation);
        }

        if (confirmations.TwoFactorConfirmedAtUtc is null)
        {
            unmet.Add(PublishingEnableCondition.TwoFactorConfirmation);
        }

        if (connectionState != ConnectionState.Active)
        {
            unmet.Add(PublishingEnableCondition.ActiveConnection);
        }

        return new PublishingEnableDecision(unmet);
    }
}
