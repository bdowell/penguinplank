namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The state of the Data Protection certificate with respect to its expiry.</summary>
public enum CertificateExpiryState
{
    /// <summary>The expiry is not known.</summary>
    Unknown = 0,

    /// <summary>The certificate is outside every warning threshold.</summary>
    Valid = 1,

    /// <summary>The certificate has crossed at least one warning threshold and has not expired.</summary>
    Warning = 2,

    /// <summary>The certificate expiry has been reached or passed.</summary>
    Expired = 3,
}
