using System;
using System.Collections.Generic;

namespace BusinessService.Domain;

public sealed class Validation
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public string Question { get; set; } = string.Empty;
    public string InitialAnswer { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public bool IsCompleted { get; set; }

    public ICollection<ValidationStep> Steps { get; set; } = new List<ValidationStep>();
}
