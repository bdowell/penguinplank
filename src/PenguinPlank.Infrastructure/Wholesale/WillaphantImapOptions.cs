namespace PenguinPlank.Infrastructure.Wholesale;

/// <summary>Configuration options for Willaphant IMAP mailbox polling.</summary>
public sealed class WillaphantImapOptions
{
    /// <summary>The configuration section the options bind from.</summary>
    public const string SectionName = "Willaphant";

    /// <summary>Gets or sets the IMAP server hostname.</summary>
    public string? ImapServer { get; set; }

    /// <summary>Gets or sets the IMAP server port (typically 993 for SSL).</summary>
    public int ImapPort { get; set; } = 993;

    /// <summary>Gets or sets the IMAP username.</summary>
    public string? ImapUsername { get; set; }

    /// <summary>Gets or sets the IMAP password.</summary>
    public string? ImapPassword { get; set; }

    /// <summary>Gets or sets the IMAP folder to poll (default: INBOX).</summary>
    public string ImapFolder { get; set; } = "INBOX";

    /// <summary>Gets or sets the sender email filter (e.g., "notifications@willaphant.com").</summary>
    public string? SenderFilter { get; set; }

    /// <summary>Gets or sets the subject pattern regex (e.g., "New.*Order").</summary>
    public string? SubjectPattern { get; set; }

    /// <summary>Gets or sets how often Willaphant orders are synchronized automatically, in minutes. Zero turns automatic sync off.</summary>
    public int OrderSyncIntervalMinutes { get; set; } = 15;

    /// <summary>Gets or sets how long after startup the first automatic order sync waits, in seconds.</summary>
    public int OrderSyncStartDelaySeconds { get; set; } = 30;

    /// <summary>Gets or sets the maximum number of messages to fetch per poll.</summary>
    public int MaxMessagesPerPoll { get; set; } = 50;

    /// <summary>Gets or sets the IMAP connection timeout in seconds.</summary>
    public int ConnectionTimeoutSeconds { get; set; } = 30;

    /// <summary>Gets whether IMAP credentials are configured.</summary>
    /// <returns><see langword="true"/> when server, username, and password are set.</returns>
    public bool HasCredentials()
    {
        return !string.IsNullOrWhiteSpace(ImapServer)
            && !string.IsNullOrWhiteSpace(ImapUsername)
            && !string.IsNullOrWhiteSpace(ImapPassword);
    }

    /// <summary>Gets whether the values are usable.</summary>
    /// <returns><see langword="true"/> when every value is valid.</returns>
    public bool IsValid()
    {
        return ImapPort > 0
            && ImapPort <= 65535
            && OrderSyncIntervalMinutes >= 0
            && OrderSyncStartDelaySeconds >= 0
            && MaxMessagesPerPoll > 0
            && ConnectionTimeoutSeconds > 0
            && !string.IsNullOrWhiteSpace(ImapFolder);
    }
}
