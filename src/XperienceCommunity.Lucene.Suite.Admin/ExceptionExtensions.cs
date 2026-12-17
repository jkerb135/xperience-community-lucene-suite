using Microsoft.Data.SqlClient;

namespace XperienceCommunity.Lucene.Suite.Admin;

/// <summary>Classifies exceptions thrown by admin saves.</summary>
internal static class ExceptionExtensions
{
    /// <summary>True when an exception (or one it wraps) is SQL Server's duplicate key error (2601 unique index, 2627 unique constraint).</summary>
    /// <param name="exception">The exception thrown by the save.</param>
    /// <returns>Whether the insert or update hit a unique key.</returns>
    public static bool IsDuplicateKey(this Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            if (exception is SqlException { Number: 2601 or 2627 })
            {
                return true;
            }
        }

        return false;
    }
}
