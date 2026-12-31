namespace ValidationScoringService.Api.Llm;

// The LLM provider returned a response that is empty, malformed, or violates the expected structure.
// Mapped to 502 Bad Gateway.
public sealed class LLMResponseException : Exception
{
    public LLMResponseException(string message) : base(message)
    {
    }

    public LLMResponseException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
