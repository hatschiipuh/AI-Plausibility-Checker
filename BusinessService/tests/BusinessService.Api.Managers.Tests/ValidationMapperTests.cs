using BusinessService.Api.Mappers;
using BusinessService.Domain;

namespace BusinessService.Api.Managers.Tests;

public sealed class ValidationMapperTests
{
    [Fact]
    public void ToDetailsModel_OrdersStepsByCreationTime()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var validation = new Validation { Id = Guid.NewGuid(), Question = "Question?", CreatedAt = start };
        validation.Steps.Add(new ValidationStep { Id = Guid.NewGuid(), Inquiry = "second", CreatedAt = start.AddMinutes(2) });
        validation.Steps.Add(new ValidationStep { Id = Guid.NewGuid(), Inquiry = "first", CreatedAt = start.AddMinutes(1) });

        var model = ValidationMapper.ToDetailsModel(validation);

        Assert.Equal(["first", "second"], model.Steps.Select(step => step.Inquiry));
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
