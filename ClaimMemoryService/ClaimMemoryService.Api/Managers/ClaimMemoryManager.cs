using System.Buffers.Binary;
using ClaimMemoryService.Api.Clients;
using ClaimMemoryService.Api.Contracts;
using ClaimMemoryService.Api.Extensions;
using ClaimMemoryService.Api.Mappers;
using ClaimMemoryService.Domain;
using ClaimMemoryService.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClaimMemoryService.Api.Managers;

public sealed class ClaimMemoryManager(
    ClaimMemoryDbContext dbContext,
    IEmbeddingClient embeddingClient,
    IOptions<EmbeddingSettings> embeddingSettings,
    IOptions<SearchSettings> searchSettings,
    ILogger<ClaimMemoryManager> logger) : IClaimMemoryManager
{
    public async Task<SearchResponse> SearchAsync(Guid userId, SearchRequest request, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfEmpty(userId);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Texts);
        if (request.Texts.Count > ClaimLimits.MaximumClaims
            || request.Texts.Any(text => string.IsNullOrWhiteSpace(text) || text.Length > ClaimLimits.MaximumTextCharacters))
        {
            throw new ArgumentException("The claim texts are invalid.", nameof(request));
        }

        if (request.Texts.Count == 0)
        {
            return new SearchResponse();
        }

        var embeddings = await GetEmbeddingsAsync(request.Texts, cancellationToken).ConfigureAwait(false);
        var model = embeddingSettings.Value.Model;
        var claims = await dbContext.Claims.AsNoTracking()
            .Where(claim => claim.UserId == userId && claim.Status == ClaimStatus.Active
                && claim.EmbeddingModel == model)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var candidates = new List<(Claim Claim, float[] Vector)>();
        foreach (var claim in claims)
        {
            if (!TryConvertToVector(claim.Embedding, out var vector))
            {
                logger.LogWarning("Skipping claim {ClaimId} with an invalid embedding.", claim.Id);
                continue;
            }

            candidates.Add((claim, vector));
        }

        return new SearchResponse
        {
            Results = embeddings.Select(embedding => new SearchResultModel
            {
                Candidates = candidates
                    .Select(candidate => ClaimMapper.ToCandidate(candidate.Claim, CosineSimilarity(embedding, candidate.Vector)))
                    .OrderByDescending(candidate => candidate.Similarity)
                    .ThenBy(candidate => candidate.Id)
                    .Take(searchSettings.Value.TopK)
                    .ToList()
            }).ToList()
        };
    }

    public async Task<CreateResponse> CreateAsync(Guid userId, CreateRequest request, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfEmpty(userId);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Claims);
        if (request.Claims.Count > ClaimLimits.MaximumClaims)
        {
            throw new ArgumentException("Too many claims.", nameof(request));
        }

        foreach (var claim in request.Claims)
        {
            ValidateClaim(claim);
        }

        if (request.Claims.Count == 0)
        {
            return new CreateResponse();
        }

        var embeddings = await GetEmbeddingsAsync(
            request.Claims.Select(claim => claim.Text).ToList(), cancellationToken).ConfigureAwait(false);
        var now = DateTime.UtcNow;
        var claims = request.Claims.Select((claim, index) =>
            CreateClaim(userId, claim, embeddings[index], now)).ToList();
        dbContext.Claims.AddRange(claims);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new CreateResponse { Ids = claims.Select(claim => claim.Id).ToList() };
    }

    public async Task SeenAsync(Guid userId, SeenRequest request, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfEmpty(userId);
        ArgumentNullException.ThrowIfNull(request);
        var claim = await FindClaimAsync(userId, request.Id, cancellationToken).ConfigureAwait(false);
        claim.LastConfirmedAt = DateTime.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<SupersedeResponse> SupersedeAsync(Guid userId, SupersedeRequest request, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfEmpty(userId);
        ArgumentNullException.ThrowIfNull(request);
        ValidateClaim(request.Claim);
        var previous = await FindClaimAsync(userId, request.ExistingClaimId, cancellationToken).ConfigureAwait(false);
        if (previous.Status != ClaimStatus.Active)
        {
            throw new ClaimConflictException("The existing claim is not active.");
        }

        if (request.Claim.ValidFrom is { } start
            && (start == DateOnly.MinValue || previous.ValidFrom is { } previousStart && start < previousStart))
        {
            throw new ArgumentException("The superseding claim has an invalid start date.", nameof(request));
        }

        var embeddings = await GetEmbeddingsAsync([request.Claim.Text], cancellationToken).ConfigureAwait(false);
        var claim = CreateClaim(userId, request.Claim, embeddings[0], DateTime.UtcNow);
        claim.SupersedesClaimId = previous.Id;
        claim.PreviousStatus = previous.Status;
        claim.PreviousValidTo = previous.ValidTo;

        if (claim.ValidFrom is null || claim.ValidFrom == previous.ValidFrom)
        {
            previous.Status = ClaimStatus.Superseded;
        }
        else
        {
            var end = claim.ValidFrom.Value.AddDays(-1);
            if (previous.ValidTo is null || previous.ValidTo > end)
            {
                previous.ValidTo = end;
            }
        }

        dbContext.Claims.Add(claim);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new SupersedeResponse { Id = claim.Id };
    }

    public async Task RefuteByValidationAsync(Guid userId, Guid validationId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfEmpty(userId);
        ArgumentException.ThrowIfEmpty(validationId);
        var refutedClaims = await dbContext.Claims
            .Where(claim => claim.UserId == userId && claim.CreatedInValidationId == validationId
                && claim.Status != ClaimStatus.Refuted)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (refutedClaims.Count == 0)
        {
            return;
        }

        // RestoreSupersededClaim needs the predecessors, their other successors (siblings)
        // and the successors of the refuted claims. Nothing else of the user is loaded.
        var refutedIds = refutedClaims.Select(claim => claim.Id).ToList();
        var previousIds = refutedClaims
            .Where(claim => claim.SupersedesClaimId is not null)
            .Select(claim => claim.SupersedesClaimId!.Value)
            .Distinct()
            .ToList();
        var linkedIds = previousIds.Concat(refutedIds).ToList();
        var relatedClaims = await dbContext.Claims
            .Where(claim => claim.UserId == userId
                && (previousIds.Contains(claim.Id)
                    || claim.SupersedesClaimId != null && linkedIds.Contains(claim.SupersedesClaimId.Value)))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var claims = refutedClaims.Concat(relatedClaims).DistinctBy(claim => claim.Id).ToList();

        while (refutedClaims.Count > 0)
        {
            var claim = refutedClaims.Find(candidate =>
                !refutedClaims.Exists(successor => successor.SupersedesClaimId == candidate.Id));
            if (claim is null)
            {
                logger.LogWarning("Cannot resolve the claim history for validation {ValidationId}.", validationId);
                foreach (var unresolved in refutedClaims)
                {
                    unresolved.Status = ClaimStatus.Refuted;
                }

                break;
            }

            RestoreSupersededClaim(claim, claims);
            claim.Status = ClaimStatus.Refuted;
            refutedClaims.Remove(claim);
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteByValidationAsync(Guid userId, Guid validationId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfEmpty(userId);
        ArgumentException.ThrowIfEmpty(validationId);
        var claims = await dbContext.Claims
            .Where(claim => claim.UserId == userId && claim.CreatedInValidationId == validationId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        dbContext.Claims.RemoveRange(claims);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAllForUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfEmpty(userId);
        var claims = await dbContext.Claims.Where(claim => claim.UserId == userId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        dbContext.Claims.RemoveRange(claims);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<ReembedResponse> ReembedAsync(CancellationToken cancellationToken)
    {
        var model = embeddingSettings.Value.Model;
        var claims = await dbContext.Claims.Where(claim => claim.EmbeddingModel != model)
            .OrderBy(claim => claim.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var count = 0;
        foreach (var claim in claims)
        {
            var embeddings = await GetEmbeddingsAsync([claim.Text], cancellationToken).ConfigureAwait(false);
            claim.Embedding = ConvertToBytes(embeddings[0]);
            claim.EmbeddingModel = model;
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            count++;
        }

        return new ReembedResponse { Count = count };
    }

    private void RestoreSupersededClaim(Claim claim, List<Claim> claims)
    {
        if (claim.SupersedesClaimId is not { } previousId || claim.PreviousStatus is not { } previousStatus)
        {
            return;
        }

        var previous = claims.Find(candidate => candidate.Id == previousId);
        if (previous is null)
        {
            LogRestoreBlocked(previousId, claim.Id, "PreviousMissing");
            return;
        }

        var siblings = claims.Where(candidate => candidate.SupersedesClaimId == previousId
            && candidate.Id != claim.Id && candidate.Status != ClaimStatus.Refuted).ToList();
        var successors = claims.Where(candidate => candidate.SupersedesClaimId == claim.Id
            && candidate.Status != ClaimStatus.Refuted).ToList();
        var restoreBlocker = previous.Status == ClaimStatus.Refuted ? "PreviousRefuted"
            : siblings.Count != 0 ? "PreviousSupersededBySibling"
            : successors.Count > 1 ? "MultipleSuccessors"
            : null;
        if (restoreBlocker is not null)
        {
            LogRestoreBlocked(previousId, claim.Id, restoreBlocker);
            return;
        }

        if (successors.Count == 0)
        {
            previous.Status = previousStatus;
            previous.ValidTo = claim.PreviousValidTo;
            return;
        }

        var successor = successors[0];
        var successorStart = successor.ValidFrom ?? DateOnly.MinValue;
        var historyBlocker = successorStart == DateOnly.MinValue ? "SuccessorWithoutStartDate"
            : previous.ValidFrom is { } previousStart && successorStart <= previousStart ? "SuccessorStartsBeforePrevious"
            : null;
        if (historyBlocker is not null)
        {
            logger.LogWarning(
                "Cannot resolve the claim history between {PreviousId} and {SuccessorId} for refuted claim {ClaimId}: {Reason}.",
                previous.Id, successor.Id, claim.Id, historyBlocker);
            return;
        }

        var end = successorStart.AddDays(-1);
        previous.Status = previousStatus;
        previous.ValidTo = claim.PreviousValidTo is { } previousEnd && previousEnd < end ? previousEnd : end;
        successor.SupersedesClaimId = previous.Id;
        successor.PreviousStatus = previousStatus;
        successor.PreviousValidTo = claim.PreviousValidTo;
    }

    private void LogRestoreBlocked(Guid previousId, Guid claimId, string reason) =>
        logger.LogWarning("Cannot restore superseded claim {PreviousId} for refuted claim {ClaimId}: {Reason}.",
            previousId, claimId, reason);

    private async Task<Claim> FindClaimAsync(Guid userId, Guid id, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfEmpty(id);
        return await dbContext.Claims.FirstOrDefaultAsync(
            claim => claim.Id == id && claim.UserId == userId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException("Claim not found.");
    }

    private async Task<IReadOnlyList<float[]>> GetEmbeddingsAsync(
        IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        var vectors = await embeddingClient.EmbedAsync(texts, cancellationToken).ConfigureAwait(false);
        var dimension = embeddingSettings.Value.Dimensions[embeddingSettings.Value.Model];
        if (vectors is null || vectors.Count != texts.Count
            || vectors.Any(vector => vector is null || vector.Length != dimension
                || vector.Any(value => !float.IsFinite(value)) || vector.All(value => value == 0)))
        {
            throw new HttpRequestException("The embeddings response is invalid.");
        }

        return vectors;
    }

    private Claim CreateClaim(Guid userId, ClaimModel model, float[] vector, DateTime now)
    {
        var claim = ClaimMapper.ToClaim(model);
        claim.Id = Guid.NewGuid();
        claim.UserId = userId;
        claim.CreatedAt = now;
        claim.LastConfirmedAt = now;
        claim.Status = ClaimStatus.Active;
        claim.Embedding = ConvertToBytes(vector);
        claim.EmbeddingModel = embeddingSettings.Value.Model;
        return claim;
    }

    private static void ValidateClaim(ClaimModel? claim)
    {
        if (claim is null || !Enum.IsDefined(claim.Category) || !Enum.IsDefined(claim.Subject)
            || string.IsNullOrWhiteSpace(claim.Text) || claim.Text.Length > ClaimLimits.MaximumTextCharacters
            || claim.ValidFrom is { } start && claim.ValidTo is { } end && end < start
            || claim.CreatedInValidationId == Guid.Empty
            || claim.CreatedInStepId == Guid.Empty)
        {
            throw new ArgumentException("The claim is invalid.", nameof(claim));
        }
    }

    private static byte[] ConvertToBytes(float[] vector)
    {
        var bytes = new byte[vector.Length * sizeof(float)];
        for (var index = 0; index < vector.Length; index++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(index * sizeof(float), sizeof(float)), vector[index]);
        }

        return bytes;
    }

    private bool TryConvertToVector(byte[] bytes, out float[] vector)
    {
        var dimension = embeddingSettings.Value.Dimensions[embeddingSettings.Value.Model];
        vector = [];
        if (bytes is null || bytes.Length != dimension * sizeof(float))
        {
            return false;
        }

        vector = new float[dimension];
        for (var index = 0; index < vector.Length; index++)
        {
            vector[index] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(index * sizeof(float), sizeof(float)));
        }

        return vector.All(float.IsFinite) && vector.Any(value => value != 0);
    }

    private static double CosineSimilarity(float[] left, float[] right)
    {
        double product = 0;
        double leftLength = 0;
        double rightLength = 0;
        for (var index = 0; index < left.Length; index++)
        {
            product += (double)left[index] * right[index];
            leftLength += (double)left[index] * left[index];
            rightLength += (double)right[index] * right[index];
        }

        return Math.Clamp(product / Math.Sqrt(leftLength * rightLength), -1, 1);
    }
}
