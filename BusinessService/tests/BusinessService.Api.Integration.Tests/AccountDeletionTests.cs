using System.Net;
using System.Net.Http.Json;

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

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        var request = Assert.Single(app.ClaimMemoryService.Requests);
        Assert.Equal(HttpMethod.Delete, request.Method);
        Assert.EndsWith("/Claims/DeleteAllForUser", request.Path);
        Assert.Equal(client.DefaultRequestHeaders.Authorization!.ToString(), request.Authorization);
    }

    [Fact]
    public async Task RejectsTheTokenOfADeletedAccount()
    {
        await using var app = new BusinessServiceApp();
        app.ClaimMemoryService.Respond = _ => new HttpResponseMessage(HttpStatusCode.NoContent);
        var client = await app.CreateClientForNewUserAsync();
        using var before = await client.GetAsync("/api/Auth/me");

        using var deleted = await client.DeleteAsync("/api/Auth/me");

        // The token has not expired, but its account is gone.
        using var me = await client.GetAsync("/api/Auth/me");
        using var details = await client.GetAsync(
            $"/api/BusinessService/Validations/GetValidationDetails?validationId={Guid.NewGuid()}");
        using var create = await client.PostAsJsonAsync(
            "/api/BusinessService/Validations/CreateValidation",
            new { question = "Where do you live?", initialAnswer = "In Germany." });
        using var deleteAgain = await client.DeleteAsync("/api/Auth/me");

        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.All(
            new[] { me, details, create, deleteAgain },
            response => Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode));
        Assert.Single(app.ClaimMemoryService.Requests);
    }

    [Fact]
    public async Task KeepsTheTokensOfOtherAccountsValid()
    {
        await using var app = new BusinessServiceApp();
        app.ClaimMemoryService.Respond = _ => new HttpResponseMessage(HttpStatusCode.NoContent);
        var deletedUser = await app.CreateClientForNewUserAsync();
        var otherUser = await app.CreateClientForNewUserAsync();

        using var deleted = await deletedUser.DeleteAsync("/api/Auth/me");
        using var other = await otherUser.GetAsync("/api/Auth/me");

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
    }
}
