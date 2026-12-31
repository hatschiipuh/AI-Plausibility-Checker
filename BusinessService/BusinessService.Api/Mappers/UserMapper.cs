using BusinessService.Api.Contracts;
using BusinessService.Domain;
using Riok.Mapperly.Abstractions;

namespace BusinessService.Api.Mappers;

// Unmapped members are build errors (RMG012, RMG020 in the project file).
// Every member that is not mapped must therefore be ignored explicitly here.
[Mapper]
public static partial class UserMapper
{
    // Credentials and navigation properties never leave the service.
    [MapperIgnoreSource(nameof(User.PasswordHash))]
    [MapperIgnoreSource(nameof(User.Validations))]
    public static partial UserModel ToModel(User user);
}
