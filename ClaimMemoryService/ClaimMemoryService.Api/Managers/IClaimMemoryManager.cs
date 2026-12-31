using ClaimMemoryService.Api.Contracts;

namespace ClaimMemoryService.Api.Managers;

public interface IClaimMemoryManager
{
    Task<SearchResponse> SearchAsync(Guid userId, SearchRequest request, CancellationToken cancellationToken);
    Task<CreateResponse> CreateAsync(Guid userId, CreateRequest request, CancellationToken cancellationToken);
    Task SeenAsync(Guid userId, SeenRequest request, CancellationToken cancellationToken);
    Task<SupersedeResponse> SupersedeAsync(Guid userId, SupersedeRequest request, CancellationToken cancellationToken);
    Task RefuteByValidationAsync(Guid userId, Guid validationId, CancellationToken cancellationToken);
    Task DeleteByValidationAsync(Guid userId, Guid validationId, CancellationToken cancellationToken);
    Task DeleteAllForUserAsync(Guid userId, CancellationToken cancellationToken);
    Task<ReembedResponse> ReembedAsync(CancellationToken cancellationToken);
}
