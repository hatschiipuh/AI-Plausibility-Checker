using System.Security.Claims;
using BusinessService.Api.Contracts;
using BusinessService.Api.Controllers;
using BusinessService.Api.Managers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using ClaimMemoryApiException = BusinessService.Api.Clients.ClaimMemoryService.ApiException;

namespace BusinessService.Api.Controllers.Tests;

public sealed class AuthControllerTests
{
    private readonly Mock<IAuthManager> managerMock = new();

    [Fact]
    public async Task RegisterAsync_ReturnsOk_WhenRegistrationSucceeds()
    {
        var expectedResponse = new AuthResponse
        {
            AccessToken = "token",
            User = new UserModel { Id = Guid.NewGuid(), Email = "jane@example.com", DisplayName = "Jane Doe" }
        };

        managerMock
            .Setup(m => m.RegisterAsync(It.IsAny<RegisterRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedResponse);

        var controller = CreateController();

        var result = await controller.RegisterAsync(
            new RegisterRequest { Email = "jane@example.com", DisplayName = "Jane Doe", Password = "supersecret123" },
            CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(expectedResponse, okResult.Value);
    }

    [Fact]
    public async Task RegisterAsync_ReturnsBadRequest_WhenManagerThrowsArgumentException()
    {
        managerMock
            .Setup(m => m.RegisterAsync(It.IsAny<RegisterRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ArgumentException("invalid payload"));

        var controller = CreateController();

        var result = await controller.RegisterAsync(
            new RegisterRequest { Email = "", DisplayName = "", Password = "" },
            CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal("invalid payload", badRequest.Value);
    }

    [Fact]
    public async Task RegisterAsync_ReturnsConflict_WhenManagerThrowsConflictException()
    {
        managerMock
            .Setup(m => m.RegisterAsync(It.IsAny<RegisterRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ConflictException("email already exists"));

        var controller = CreateController();

        var result = await controller.RegisterAsync(
            new RegisterRequest { Email = "jane@example.com", DisplayName = "Jane Doe", Password = "supersecret123" },
            CancellationToken.None);

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal("email already exists", conflict.Value);
    }

    [Fact]
    public async Task LoginAsync_ReturnsOk_WhenCredentialsAreValid()
    {
        var expectedResponse = new AuthResponse
        {
            AccessToken = "token",
            User = new UserModel { Id = Guid.NewGuid(), Email = "jane@example.com", DisplayName = "Jane Doe" }
        };

        managerMock
            .Setup(m => m.LoginAsync(It.IsAny<LoginRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedResponse);

        var controller = CreateController();

        var result = await controller.LoginAsync(
            new LoginRequest { Email = "jane@example.com", Password = "supersecret123" },
            CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(expectedResponse, okResult.Value);
    }

    [Fact]
    public async Task LoginAsync_ReturnsUnauthorized_WhenCredentialsAreInvalid()
    {
        managerMock
            .Setup(m => m.LoginAsync(It.IsAny<LoginRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UnauthorizedAccessException("Invalid email or password."));

        var controller = CreateController();

        var result = await controller.LoginAsync(
            new LoginRequest { Email = "jane@example.com", Password = "wrong" },
            CancellationToken.None);

        var unauthorized = Assert.IsType<UnauthorizedObjectResult>(result.Result);
        Assert.Equal("Invalid email or password.", unauthorized.Value);
    }

    [Fact]
    public async Task GetCurrentUserAsync_ReturnsOk_WhenUserIsAuthenticated()
    {
        var userId = Guid.NewGuid();
        var expectedUser = new UserModel { Id = userId, Email = "jane@example.com", DisplayName = "Jane Doe" };

        managerMock
            .Setup(m => m.GetCurrentUserAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedUser);

        var controller = CreateController(userId);

        var result = await controller.GetCurrentUserAsync(CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(expectedUser, okResult.Value);
    }

    [Fact]
    public async Task GetCurrentUserAsync_ReturnsUnauthorized_WhenNoUserClaimPresent()
    {
        var controller = CreateController();
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity())
            }
        };

        var result = await controller.GetCurrentUserAsync(CancellationToken.None);

        Assert.IsType<UnauthorizedResult>(result.Result);
        managerMock.Verify(
            m => m.GetCurrentUserAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task GetCurrentUserAsync_ReturnsNotFound_WhenManagerThrowsKeyNotFoundException()
    {
        var userId = Guid.NewGuid();
        managerMock
            .Setup(m => m.GetCurrentUserAsync(userId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new KeyNotFoundException());

        var controller = CreateController(userId);

        var result = await controller.GetCurrentUserAsync(CancellationToken.None);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task DeleteCurrentUserAsync_ReturnsNoContent_WhenDeletionSucceeds()
    {
        var userId = Guid.NewGuid();
        managerMock
            .Setup(m => m.DeleteCurrentUserAsync(userId, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var controller = CreateController(userId);

        var result = await controller.DeleteCurrentUserAsync(CancellationToken.None);

        Assert.IsType<NoContentResult>(result);
    }

    [Theory]
    [InlineData(500, StatusCodes.Status502BadGateway)]
    [InlineData(504, StatusCodes.Status504GatewayTimeout)]
    public async Task DeleteCurrentUserAsync_ReturnsGatewayStatus_WhenClaimMemoryServiceFails(
        int downstreamStatusCode, int expectedStatusCode)
    {
        var userId = Guid.NewGuid();
        managerMock
            .Setup(m => m.DeleteCurrentUserAsync(userId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ClaimMemoryApiException(
                "failed", downstreamStatusCode, "", new Dictionary<string, IEnumerable<string>>(), null!));

        var controller = CreateController(userId);

        var result = await controller.DeleteCurrentUserAsync(CancellationToken.None);

        var status = Assert.IsType<StatusCodeResult>(result);
        Assert.Equal(expectedStatusCode, status.StatusCode);
    }

    [Fact]
    public async Task DeleteCurrentUserAsync_ReturnsGatewayTimeout_WhenClaimMemoryCallTimesOut()
    {
        var userId = Guid.NewGuid();
        managerMock
            .Setup(m => m.DeleteCurrentUserAsync(userId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TaskCanceledException("timeout", new TimeoutException()));

        var controller = CreateController(userId);

        var result = await controller.DeleteCurrentUserAsync(CancellationToken.None);

        var status = Assert.IsType<StatusCodeResult>(result);
        Assert.Equal(StatusCodes.Status504GatewayTimeout, status.StatusCode);
    }

    [Fact]
    public async Task DeleteCurrentUserAsync_ReturnsUnauthorized_WhenNoUserClaimPresent()
    {
        var controller = CreateController();

        var result = await controller.DeleteCurrentUserAsync(CancellationToken.None);

        Assert.IsType<UnauthorizedResult>(result);
        managerMock.Verify(
            m => m.DeleteCurrentUserAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task DeleteCurrentUserAsync_ReturnsNotFound_WhenManagerThrowsKeyNotFoundException()
    {
        var userId = Guid.NewGuid();
        managerMock
            .Setup(m => m.DeleteCurrentUserAsync(userId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new KeyNotFoundException());

        var controller = CreateController(userId);

        var result = await controller.DeleteCurrentUserAsync(CancellationToken.None);

        Assert.IsType<NotFoundResult>(result);
    }

    private AuthController CreateController(Guid? userId = null)
    {
        var controller = new AuthController(managerMock.Object);

        var claims = userId.HasValue
            ? new[] { new Claim(ClaimTypes.NameIdentifier, userId.Value.ToString()) }
            : Array.Empty<Claim>();

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, userId.HasValue ? "TestAuth" : null))
            }
        };

        return controller;
    }
}
