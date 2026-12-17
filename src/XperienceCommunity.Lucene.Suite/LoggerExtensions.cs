using Microsoft.Extensions.Logging;

namespace XperienceCommunity.Lucene.Suite;

/// <summary>Logging that keeps the visitor's search text out of the log.</summary>
internal static class LoggerExtensions
{
    /// <summary>
    /// Logs a failure naming the exception's type after the message; never the exception's message or stack trace, which host code (hooks,
    /// projectors, ranking methods, parsers) can fill with the visitor's text.
    /// </summary>
    /// <param name="logger">The logger written to.</param>
    /// <param name="level">The entry's level.</param>
    /// <param name="exception">The failure, or null when there is none.</param>
    /// <param name="message">The message template.</param>
    /// <param name="args">The template's values, in order.</param>
    public static void LogWithoutText(this ILogger logger, LogLevel level, Exception? exception, string message, params object?[] args)
    {
        if (exception is null)
        {
            logger.Log(level, message, args);
        }
        else
        {
            logger.Log(level, message + " Exception: {ExceptionType}.", [.. args, exception.GetType().FullName]);
        }
    }
}
