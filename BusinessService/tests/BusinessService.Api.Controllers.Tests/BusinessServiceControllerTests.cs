using BusinessService.Api.Contracts;
using System.Security.Claims;
using BusinessService.Api.Controllers;
using BusinessService.Api.Managers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using ValidationScoringApiException = BusinessService.Api.Clients.ValidationScoringService.ApiException;

namespace BusinessService.Api.Controllers.Tests;

public sealed class BusinessServiceControllerTests
{
    private readonly Mock<IBusinessServiceManager> managerMock = new();

    [Fact]
    public async Task CreateValidationAsync_ReturnsBadRequest_WhenArgumentExceptionThrown()
    {
        var userId = Guid.NewGuid();
        managerMock
            .Setup(m => m.CreateValidationAsync(It.IsAny<Guid>(), It.IsAny<CreateValidationRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ArgumentException("invalid payload"));

        var controller = CreateController(userId);

        var result = await controller.CreateValidationAsync(new CreateValidationRequest { Question = "Q", InitialAnswer = "A" }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal("invalid payload", badRequest.Value);
    }

    [Fact]
    public async Task GetValidationDetailsAsync_ReturnsNotFound_WhenManagerThrowsKeyNotFound()
    {
        var userId = Guid.NewGuid();
        managerMock
            .Setup(m => m.GetValidationDetailsAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new KeyNotFoundException());

        var controller = CreateController(userId);

        var result = await controller.GetValidationDetailsAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task ValidateStepAsync_ReturnsBadGateway_WhenScoringServiceFails()
    {
        managerMock
            .Setup(m => m.ValidateStepAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<ValidateStepRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ValidationScoringApiException("failed", 502, "", new Dictionary<string, IEnumerable<string>>(), null!));

        var controller = CreateController(Guid.NewGuid());

        var result = await controller.ValidateStepAsync(Guid.NewGuid(), new ValidateStepRequest { StepId = Guid.NewGuid(), UserAnswer = "A" }, CancellationToken.None);

        var status = Assert.IsType<StatusCodeResult>(result.Result);
        Assert.Equal(StatusCodes.Status502BadGateway, status.StatusCode);
    }

    [Fact]
    public async Task ValidateStepAsync_ReturnsBadGateway_WhenConnectionFails()
    {
        managerMock
            .Setup(m => m.ValidateStepAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<ValidateStepRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("unavailable"));

        var controller = CreateController(Guid.NewGuid());

        var result = await controller.ValidateStepAsync(Guid.NewGuid(), new ValidateStepRequest { StepId = Guid.NewGuid(), UserAnswer = "A" }, CancellationToken.None);

        var status = Assert.IsType<StatusCodeResult>(result.Result);
        Assert.Equal(StatusCodes.Status502BadGateway, status.StatusCode);
    }

    [Fact]
    public async Task ValidateStepAsync_ReturnsGatewayTimeout_WhenDownstreamCallTimesOut()
    {
        // HttpClient reports its own timeout this way.
        managerMock
            .Setup(m => m.ValidateStepAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<ValidateStepRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TaskCanceledException("timeout", new TimeoutException()));

        var controller = CreateController(Guid.NewGuid());

        var result = await controller.ValidateStepAsync(Guid.NewGuid(), new ValidateStepRequest { StepId = Guid.NewGuid() }, CancellationToken.None);

        var status = Assert.IsType<StatusCodeResult>(result.Result);
        Assert.Equal(StatusCodes.Status504GatewayTimeout, status.StatusCode);
    }

    [Fact]
    public async Task ValidateStepAsync_ReturnsGatewayTimeout_WhenScoringServiceReportsTimeout()
    {
        managerMock
            .Setup(m => m.ValidateStepAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<ValidateStepRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ValidationScoringApiException("timeout", 504, "", new Dictionary<string, IEnumerable<string>>(), null!));

        var controller = CreateController(Guid.NewGuid());

        var result = await controller.ValidateStepAsync(Guid.NewGuid(), new ValidateStepRequest { StepId = Guid.NewGuid() }, CancellationToken.None);

        var status = Assert.IsType<StatusCodeResult>(result.Result);
        Assert.Equal(StatusCodes.Status504GatewayTimeout, status.StatusCode);
    }

    [Fact]
    public async Task ValidateStepAsync_DoesNotMapRequestAbortedByTheCaller()
    {
        managerMock
            .Setup(m => m.ValidateStepAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<ValidateStepRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TaskCanceledException("aborted"));

        var controller = CreateController(Guid.NewGuid());

        await Assert.ThrowsAsync<TaskCanceledException>(() => controller.ValidateStepAsync(
            Guid.NewGuid(), new ValidateStepRequest { StepId = Guid.NewGuid() }, CancellationToken.None));
    }

    [Fact]
    public async Task ValidateStepAsync_ReturnsMessageWithoutParameterName()
    {
        managerMock
            .Setup(m => m.ValidateStepAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<ValidateStepRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ArgumentException("User answer is required.", "request"));

        var controller = CreateController(Guid.NewGuid());

        var result = await controller.ValidateStepAsync(Guid.NewGuid(), new ValidateStepRequest { StepId = Guid.NewGuid() }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal("User answer is required.", badRequest.Value);
    }

    [Fact]
    public async Task ValidateStepAsync_ReturnsConflict_WhenValidationIsCompleted()
    {
        var userId = Guid.NewGuid();
        managerMock
            .Setup(m => m.ValidateStepAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<ValidateStepRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ConflictException("already completed"));

        var controller = CreateController(userId);

        var result = await controller.ValidateStepAsync(Guid.NewGuid(), new ValidateStepRequest { StepId = Guid.NewGuid() }, CancellationToken.None);

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal("already completed", conflict.Value);
    }

    private BusinessServiceController CreateController(Guid userId)
    {
        var controller = new BusinessServiceController(managerMock.Object);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(
                    new ClaimsIdentity(
                        new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString()) },
                        "TestAuth"))
            }
        };

        return controller;
    }
}
