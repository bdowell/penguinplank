using System.Diagnostics;
using System.Text.Json.Serialization;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// A secret value (a Meta token or the app secret) wrapped so it cannot leak by accident. <see cref="ToString()"/>,
/// formatting and the debugger display show <c>[redacted]</c>, and JSON serialization throws. The only way to read the
/// value is <see cref="Reveal"/>, which only a vault or a gateway adapter may call.
/// </summary>
[DebuggerDisplay("[redacted]")]
[JsonConverter(typeof(SecretTokenJsonConverter))]
public sealed class SecretToken : IFormattable
{
    /// <summary>The text shown in place of the value.</summary>
    public const string RedactedText = "[redacted]";

    /// <summary>The shortest token for which <see cref="LastFour"/> returns a value.</summary>
    public const int MinimumLengthForLastFour = 16;

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private readonly string _value;

    /// <summary>Creates a secret token.</summary>
    /// <param name="value">The secret value; not null, empty or blank.</param>
    /// <exception cref="ArgumentException">The value is null, empty or blank.</exception>
    public SecretToken(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        _value = value;
    }

    /// <summary>
    /// Gets the last four characters, which the Owner may see to tell two tokens apart (Requirement 4.8), or
    /// <see langword="null"/> when the token is too short to show any part of it safely.
    /// </summary>
    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    public string? LastFour => _value.Length >= MinimumLengthForLastFour ? _value[^4..] : null;

    /// <summary>Returns the secret value. Call only from a vault or a gateway adapter that must send the token.</summary>
    /// <returns>The secret value.</returns>
    public string Reveal() => _value;

    /// <summary>Returns <c>[redacted]</c>.</summary>
    /// <returns>The redacted text.</returns>
    public override string ToString() => RedactedText;

    /// <inheritdoc />
    public string ToString(string? format, IFormatProvider? formatProvider) => RedactedText;
}
