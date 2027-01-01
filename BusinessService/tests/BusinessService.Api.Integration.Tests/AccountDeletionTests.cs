using System.Net;

namespace BusinessService.Api.Integration.Tests;

public sealed class AccountDeletionTests
{
    [Fact]
    public async Task KeepsTheAccountWhenTheClaimsCannotBeDeleted()
    {
        await using var app = new BusinessServiceApp();
        var client = await app.CreateClientForNewUserAsync();

        // The stub answers with 500 until a test configures it.
        using var failed = await client.DeleteAsync("/api/Auth/me");
        using var stillThere = await client.GetAsync("/api/Auth/me");

        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, stillThere.StatusCode);
    }

    [Fact]
    public async Task ReportsATimeoutOfTheClaimMemoryServiceAsGatewayTimeout()
    {
        await using var app = new BusinessServiceApp { DownstreamTimeout = TimeSpan.FromMilliseconds(200) };
        app.ClaimMemoryService.NeverResponds = true;
        var client = await app.CreateClientForNewUserAsync();

        using var response = await client.DeleteAsync("/api/Auth/me");

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
    }

    [Fact]
    public async Task DeletesTheClaimsOnBehalfOfTheUserBeforeTheAccount()
    {
        await using var app = new BusinessServiceApp();
        app.ClaimMemoryService.Respond = _ => new HttpResponseMessage(HttpStatusCode.NoContent);
        var client = await app.CreateClientForNewUserAsync();

        using var deleted = await client.DeleteAsync("/api/Auth/me");
        using var gone = await client.GetAsync("/api/Auth/me");

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        var request = Assert.Single(app.ClaimMemoryService.Requests);
        Assert.Equal(HttpMethod.Delete, request.Method);
        Assert.EndsWith("/Claims/DeleteAllForUser", request.Path);
        Assert.Equal(client.DefaultRequestHeaders.Authorization!.ToString(), request.Authorization);
    }
}
