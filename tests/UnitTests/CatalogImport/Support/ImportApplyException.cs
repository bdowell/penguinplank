namespace UnitTests.CatalogImport.Support;

/// <summary>Raised when the model refuses an apply; the model is left unchanged, as a rolled-back transaction would.</summary>
public sealed class ImportApplyException : Exception
{
    public ImportApplyException(string message)
        : base(message)
    {
    }
}
