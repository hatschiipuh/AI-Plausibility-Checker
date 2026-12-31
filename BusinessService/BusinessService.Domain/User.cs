using System;
using System.Collections.Generic;

namespace BusinessService.Domain;

public sealed class User
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;
    public ICollection<Validation> Validations { get; set; } = new List<Validation>();
}
