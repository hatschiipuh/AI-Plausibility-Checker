using System.Threading;
using System.Threading.Tasks;
using ValidationScoringService.Api.Contracts;
using ValidationScoringService.Api.Llm.Model;

namespace ValidationScoringService.Api.Llm;

public interface ILLMClient
{
    Task<LLMResultModel> EvaluateStepAsync(VSScoreStepRequest request, CancellationToken cancellationToken);
    Task<VSExtractClaimsResponse> ExtractClaimsAsync(VSExtractClaimsRequest request, CancellationToken cancellationToken);
}
