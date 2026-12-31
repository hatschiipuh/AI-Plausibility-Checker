using BusinessService.Api.Mappers;
using BusinessService.Domain;

namespace BusinessService.Api.Managers.Tests;

public sealed class UserMapperTests
{
    [Fact]
    public void ToModel_MapsPublicFieldsOnly()
    {
        var user = new User { Id = Guid.NewGuid(), Email = "jane@example.com", DisplayName = "Jane Doe", PasswordHash = "hash" };

        var model = UserMapper.ToModel(user);

        Assert.Equal(user.Id, model.Id);
        Assert.Equal(user.Email, model.Email);
        Assert.Equal(user.DisplayName, model.DisplayName);
        Assert.DoesNotContain(typeof(Contracts.UserModel).GetProperties(), property => property.Name == nameof(User.PasswordHash));
    }
}
