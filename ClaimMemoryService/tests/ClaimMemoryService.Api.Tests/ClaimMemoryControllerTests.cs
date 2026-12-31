using System.Security.Claims;
using ClaimMemoryService.Api.Contracts;
using ClaimMemoryService.Api.Controllers;
using ClaimMemoryService.Api.Managers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace ClaimMemoryService.Api.Tests;

public sealed class ClaimMemoryControllerTests
{
    [Fact]
    public async Task MissingUserIdReturnsUnauthorized()
    {
        var controller = CreateController();
        var result = await controller.SearchAsync(new SearchRequest(), CancellationToken.None);
        Assert.IsType<UnauthorizedResult>(result.Result);
    }

    [Fact]
    public async Task ConflictReturns409()
    {
        var manager = new Mock<IClaimMemoryManager>();
        manager.Setup(m => m.SupersedeAsync(It.IsAny<Guid>(), It.IsAny<SupersedeRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ClaimConflictException("The existing claim is not active."));
        var controller = CreateController(manager.Object);

        var result = await controller.SupersedeAsync(new SupersedeRequest(), CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result.Result);
    }

    [Fact]
    public async Task UnexpectedInvalidOperationIsNotMappedToBadRequest()
    {
        var manager = new Mock<IClaimMemoryManager>();
        manager.Setup(m => m.SupersedeAsync(It.IsAny<Guid>(), It.IsAny<SupersedeRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("internal"));
        var controller = CreateController(manager.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            controller.SupersedeAsync(new SupersedeRequest(), CancellationToken.None));
    }

    private static ClaimMemoryController CreateController() => new(Mock.Of<IClaimMemoryManager>())
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
    };

    private static ClaimMemoryController CreateController(IClaimMemoryManager manager) => new(manager)
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new System.Security.Claims.Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())], "Test"))
            }
        }
    };
}
