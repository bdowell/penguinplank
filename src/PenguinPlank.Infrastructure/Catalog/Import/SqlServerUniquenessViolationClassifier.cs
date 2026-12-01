using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.CatalogImport;

namespace PenguinPlank.Infrastructure.Catalog.Import;

/// <summary>
/// The SQL Server implementation of <see cref="IUniquenessViolationClassifier"/>: an EF Core update failure whose
/// inner SQL error is a duplicate key.
/// </summary>
public sealed class SqlServerUniquenessViolationClassifier : IUniquenessViolationClassifier
{
    // SQL Server duplicate-key error numbers: 2627 (unique constraint) and 2601 (unique index).
    private const int UniqueConstraintViolation = 2627;
    private const int UniqueIndexViolation = 2601;

    /// <inheritdoc />
    public bool IsUniquenessViolation(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is DbUpdateException { InnerException: SqlException sqlException }
            && (sqlException.Number == UniqueConstraintViolation || sqlException.Number == UniqueIndexViolation);
    }
}
