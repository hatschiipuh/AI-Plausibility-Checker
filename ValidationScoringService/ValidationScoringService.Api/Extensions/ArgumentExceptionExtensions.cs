using System.Runtime.CompilerServices;

namespace ValidationScoringService.Api.Extensions;

public static class ArgumentExceptionExtensions
{
    extension(ArgumentException)
    {
        // Counterpart to ArgumentException.ThrowIfNullOrWhiteSpace for GUIDs.
        public static void ThrowIfEmpty(
            Guid argument, [CallerArgumentExpression(nameof(argument))] string? paramName = null)
        {
            if (argument == Guid.Empty)
            {
                throw new ArgumentException("The value must not be an empty GUID.", paramName);
            }
        }
    }

    extension(ArgumentException exception)
    {
        // ArgumentException.Message appends " (Parameter 'name')". Parameter names are internals
        // and must not reach clients, so responses use this message instead.
        public string ClientMessage =>
            string.IsNullOrEmpty(exception.ParamName)
                ? exception.Message
                : exception.Message.Replace(
                    $" (Parameter '{exception.ParamName}')", string.Empty, StringComparison.Ordinal);
    }
}
