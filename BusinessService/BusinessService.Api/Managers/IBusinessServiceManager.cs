using BusinessService.Api.Contracts;

namespace BusinessService.Api.Managers;

public interface IBusinessServiceManager
{
    Task<ValidationModel> CreateValidationAsync(Guid currentUserId, CreateValidationRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<ValidationListItemModel>> GetValidationsForCurrentUserAsync(Guid currentUserId, CancellationToken cancellationToken);
    Task<ValidationDetailsModel> GetValidationDetailsAsync(Guid currentUserId, Guid validationId, CancellationToken cancellationToken);
    Task<ValidateStepResponse> ValidateStepAsync(Guid currentUserId, Guid validationId, ValidateStepRequest request, CancellationToken cancellationToken);
}
