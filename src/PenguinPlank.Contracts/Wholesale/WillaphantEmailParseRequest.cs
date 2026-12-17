namespace PenguinPlank.Contracts.Wholesale;

/// <summary>
/// Request to parse a Willaphant order notification email.
/// </summary>
/// <param name="EmailBody">The HTML or plain text email body to parse.</param>
public sealed record WillaphantEmailParseRequest(string EmailBody);
