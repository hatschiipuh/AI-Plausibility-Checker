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
}
