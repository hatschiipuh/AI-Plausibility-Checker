using System.Security.Claims;
using BusinessService.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;

namespace BusinessService.Api.Security;

// Explicit exception to the Controller/Manager naming rule: ASP.NET Core requires a class derived
// from JwtBearerEvents to take part in the validation of a token.
public sealed class AccountJwtBearerEvents(BusinessDbContext dbContext) : JwtBearerEvents
{
    // A token stays cryptographically valid until it expires. Without this check the token of a
    // deleted account would be accepted for the rest of its lifetime.
    public override async Task TokenValidated(TokenValidatedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var userIdValue = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdValue, out var userId)
            || !await dbContext.Users.AsNoTracking()
                .AnyAsync(user => user.Id == userId, context.HttpContext.RequestAborted).ConfigureAwait(false))
        {
            context.Fail("The account of this token does not exist.");
        }
    }
}
