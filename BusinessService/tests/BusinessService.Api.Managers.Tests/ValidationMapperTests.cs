using BusinessService.Api.Mappers;
using BusinessService.Domain;

namespace BusinessService.Api.Managers.Tests;

public sealed class ValidationMapperTests
{
    [Fact]
    public void ToDetailsModel_OrdersStepsBySequence()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var validation = new Validation { Id = Guid.NewGuid(), Question = "Question?", CreatedAt = start };
        // The timestamps contradict the sequence to show that only the sequence decides the order.
        validation.Steps.Add(new ValidationStep { Id = Guid.NewGuid(), Inquiry = "second", Sequence = 2, CreatedAt = start.AddMinutes(1) });
        validation.Steps.Add(new ValidationStep { Id = Guid.NewGuid(), Inquiry = "first", Sequence = 1, CreatedAt = start.AddMinutes(2) });

        var model = ValidationMapper.ToDetailsModel(validation);

        Assert.Equal(["first", "second"], model.Steps.Select(step => step.Inquiry));
    }

    [Fact]
    public void ToModel_ReturnsTheUnscoredStepAsPendingStep()
    {
        var validation = new Validation { Id = Guid.NewGuid(), Question = "Question?", InitialAnswer = "Answer" };
        var pendingStep = new ValidationStep { Id = Guid.NewGuid(), Inquiry = "Since when?" };
        validation.Steps.Add(new ValidationStep { Id = Guid.NewGuid(), Inquiry = "Question?", UserAnswer = "Answer", Score = 0.5 });
        validation.Steps.Add(pendingStep);

        Assert.Equal(pendingStep.Id, ValidationMapper.ToModel(validation).PendingStepId);

        pendingStep.Score = 0.7;

        Assert.Null(ValidationMapper.ToModel(validation).PendingStepId);
    }

    [Fact]
    public void ProjectToListItemModels_MapsListFields()
    {
        var validation = new Validation
        {
            Id = Guid.NewGuid(),
            Question = "Question?",
            InitialAnswer = "Answer",
            IsCompleted = true,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };

        var item = Assert.Single(new[] { validation }.AsQueryable().ProjectToListItemModels());

        Assert.Equal(validation.Id, item.Id);
        Assert.Equal(validation.Question, item.Question);
        Assert.True(item.IsCompleted);
        Assert.Equal(validation.CreatedAt, item.CreatedAt);
    }
}
