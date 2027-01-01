using BusinessService.Api.Contracts;
using BusinessService.Domain;
using Riok.Mapperly.Abstractions;

namespace BusinessService.Api.Mappers;

// Unmapped members are build errors (RMG012, RMG020 in the project file).
// Every member that is not mapped must therefore be ignored explicitly here.
[Mapper]
public static partial class ValidationMapper
{
    [MapperIgnoreSource(nameof(Validation.User))]
    [MapperIgnoreSource(nameof(Validation.CreatedAt))]
    [MapProperty(nameof(Validation.Steps), nameof(ValidationModel.PendingStepId), Use = nameof(ToPendingStepId))]
    public static partial ValidationModel ToModel(Validation validation);

    [MapperIgnoreSource(nameof(Validation.User))]
    [MapProperty(nameof(Validation.Steps), nameof(ValidationDetailsModel.Steps), Use = nameof(ToStepModels))]
    public static partial ValidationDetailsModel ToDetailsModel(Validation validation);

    // Translated to SQL by EF Core, so only the mapped columns are loaded.
    public static partial IQueryable<ValidationListItemModel> ProjectToListItemModels(this IQueryable<Validation> validations);

    [MapperIgnoreSource(nameof(Validation.UserId))]
    [MapperIgnoreSource(nameof(Validation.User))]
    [MapperIgnoreSource(nameof(Validation.InitialAnswer))]
    [MapperIgnoreSource(nameof(Validation.Steps))]
    private static partial ValidationListItemModel ToListItemModel(Validation validation);

    [MapperIgnoreSource(nameof(ValidationStep.ValidationId))]
    [MapperIgnoreSource(nameof(ValidationStep.Validation))]
    [MapperIgnoreSource(nameof(ValidationStep.Sequence))]
    private static partial ValidationStepModel ToStepModel(ValidationStep step);

    private static List<ValidationStepModel> ToStepModels(ICollection<ValidationStep> steps) =>
        steps.OrderBy(step => step.Sequence).Select(ToStepModel).ToList();

    // A step is pending until it is scored.
    private static Guid? ToPendingStepId(ICollection<ValidationStep> steps) =>
        steps.FirstOrDefault(step => step.Score is null)?.Id;
}
