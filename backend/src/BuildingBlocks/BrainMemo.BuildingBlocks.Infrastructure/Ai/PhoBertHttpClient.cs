using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BrainMemo.BuildingBlocks.Abstractions.Ai;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BrainMemo.BuildingBlocks.Infrastructure.Ai;

/// <summary>
/// Production HTTP client for the internal Python PhoBERT ONNX moderation service.
/// Enforces strict wire-contract parsing, bounded transient retries with exponential backoff,
/// per-attempt timeouts, and zero PII/secret leakage in logs and exceptions.
/// </summary>
public sealed class PhoBertHttpClient : IPhoBertClient
{
    private const string ModerateEndpoint = "v1/moderate";
    private const string ModerateBatchEndpoint = "v1/moderate/batch";
    private const string InfoEndpoint = "v1/info";
    private const string LegacyScoreEndpoint = "score";
    private const string ReadyEndpoint = "ready";
    private const long MaxBackoffDelayMs = 5_000;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        AllowTrailingCommas = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _httpClient;
    private readonly PhoBertOptions _options;
    private readonly IPhoBertRetryDelay _retryDelay;
    private readonly ILogger<PhoBertHttpClient> _logger;

    public PhoBertHttpClient(
        HttpClient httpClient,
        IOptions<PhoBertOptions> options,
        ILogger<PhoBertHttpClient> logger,
        IPhoBertRetryDelay? retryDelay = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _retryDelay = retryDelay ?? new SystemPhoBertRetryDelay();
    }

    public async Task<ModerationScore> Score(string text, CancellationToken ct = default)
    {
        EnsureEnabled();
        ValidateText(text);

        WireScoreRequest payload = new(text);
        string body = await SendWithRetryAsync(
            HttpMethod.Post,
            LegacyScoreEndpoint,
            payload,
            includeApiKey: true,
            batchSize: 1,
            ct).ConfigureAwait(false);

        WireScoreResponse wire = DeserializeStrict<WireScoreResponse>(body, LegacyScoreEndpoint);
        return ValidateAndMapLegacyScore(wire);
    }

    public async Task<PhoBertModerationResult> ModerateAsync(
        PhoBertModerationRequest request,
        CancellationToken ct = default)
    {
        EnsureEnabled();
        ValidateRequest(request);

        WireCommentInput payload = ToWireInput(request);
        string body = await SendWithRetryAsync(
            HttpMethod.Post,
            ModerateEndpoint,
            payload,
            includeApiKey: true,
            batchSize: 1,
            ct).ConfigureAwait(false);

        WireModerationResult wire = DeserializeStrict<WireModerationResult>(body, ModerateEndpoint);
        PhoBertModerationResult result = ValidateAndMapModerationResult(wire, ModerateEndpoint);
        if (!string.Equals(result.CommentId, request.CommentId, StringComparison.Ordinal))
        {
            throw CreateContractError(
                PhoBertFailureKind.InvalidSchema,
                ModerateEndpoint,
                $"PhoBERT /{ModerateEndpoint} returned a mismatched comment_id.");
        }

        _logger.LogInformation(
            "PhoBERT moderation completed on /{Endpoint}: action={Action}, label={PredictedLabel}, trigger={TriggerLayer}, score={ViolationScore}, model={ModelVersion}, latencyMs={LatencyMs}.",
            ModerateEndpoint,
            result.Action,
            result.PredictedLabel,
            result.TriggerLayer,
            result.ViolationScore,
            result.ModelVersion,
            result.LatencyMs);

        return result;
    }

    public async Task<IReadOnlyList<PhoBertModerationResult>> ModerateBatchAsync(
        IReadOnlyList<PhoBertModerationRequest> requests,
        CancellationToken ct = default)
    {
        EnsureEnabled();
        ValidateBatchRequests(requests);

        WireBatchModerationRequest payload = new(requests.Select(ToWireInput).ToArray());
        string body = await SendWithRetryAsync(
            HttpMethod.Post,
            ModerateBatchEndpoint,
            payload,
            includeApiKey: true,
            batchSize: requests.Count,
            ct).ConfigureAwait(false);

        List<WireModerationResult> wireItems = DeserializeStrict<List<WireModerationResult>>(body, ModerateBatchEndpoint);

        PhoBertModerationResult[] results = new PhoBertModerationResult[wireItems.Count];
        for (int i = 0; i < wireItems.Count; i++)
        {
            results[i] = ValidateAndMapModerationResult(wireItems[i], ModerateBatchEndpoint);
        }

        ValidateBatchCommentIdCorrelation(requests, results);

        _logger.LogInformation(
            "PhoBERT batch moderation completed on /{Endpoint}: batchSize={BatchSize}, flaggedCount={FlaggedCount}.",
            ModerateBatchEndpoint,
            results.Length,
            results.Count(static r => r.IsViolation));

        return results;
    }

    public async Task<PhoBertServiceInfo> GetInfoAsync(CancellationToken ct = default)
    {
        EnsureEnabled();

        string body = await SendWithRetryAsync(
            HttpMethod.Get,
            InfoEndpoint,
            payload: null,
            includeApiKey: true,
            batchSize: null,
            ct).ConfigureAwait(false);

        WireServiceInfoResponse wire = DeserializeStrict<WireServiceInfoResponse>(body, InfoEndpoint);
        return ValidateAndMapServiceInfo(wire);
    }

    public async Task<PhoBertReadinessStatus> IsReadyAsync(CancellationToken ct = default)
    {
        if (!_options.Enabled)
        {
            return new PhoBertReadinessStatus(
                IsReady: false,
                Status: "disabled",
                ModelVersion: null,
                FailureKind: PhoBertFailureKind.ServiceUnavailable,
                DiagnosticCode: "DISABLED");
        }

        try
        {
            // Readiness probe intentionally executes a single unauthenticated attempt without retries.
            string body = await SendSingleAttemptAsync(
                HttpMethod.Get,
                ReadyEndpoint,
                payload: null,
                includeApiKey: false,
                attempt: 1,
                maxAttempts: 1,
                ct).ConfigureAwait(false);

            WireReadyResponse wire = DeserializeStrict<WireReadyResponse>(body, ReadyEndpoint);
            if (!string.Equals(wire.Status, "ready", StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(wire.ModelVersion))
            {
                return new PhoBertReadinessStatus(
                    IsReady: false,
                    Status: "not_ready",
                    ModelVersion: null,
                    FailureKind: PhoBertFailureKind.InvalidSchema,
                    DiagnosticCode: "INVALID_SCHEMA");
            }

            return new PhoBertReadinessStatus(
                IsReady: true,
                Status: "ready",
                ModelVersion: wire.ModelVersion);
        }
        catch (PhoBertClientException ex)
        {
            string diagnostic = ex.StatusCode.HasValue
                ? $"HTTP_{ex.StatusCode.Value.ToString(CultureInfo.InvariantCulture)}"
                : ex.FailureKind.ToString().ToUpperInvariant();

            string statusText = ex.FailureKind == PhoBertFailureKind.ServiceUnavailable
                ? "not_ready"
                : "unavailable";

            _logger.LogWarning(
                "PhoBERT readiness probe /{Endpoint} reported {Status} (failureKind={FailureKind}, statusCode={StatusCode}).",
                ReadyEndpoint,
                statusText,
                ex.FailureKind,
                ex.StatusCode);

            return new PhoBertReadinessStatus(
                IsReady: false,
                Status: statusText,
                ModelVersion: null,
                FailureKind: ex.FailureKind,
                DiagnosticCode: diagnostic);
        }
    }

    private async Task<string> SendWithRetryAsync(
        HttpMethod method,
        string relativeEndpoint,
        object? payload,
        bool includeApiKey,
        int? batchSize,
        CancellationToken ct)
    {
        int maxRetries = Math.Clamp(_options.MaxRetries, 0, PhoBertOptions.MaxAllowedRetries);
        int maxAttempts = 1 + maxRetries;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                return await SendSingleAttemptAsync(
                    method,
                    relativeEndpoint,
                    payload,
                    includeApiKey,
                    attempt,
                    maxAttempts,
                    ct).ConfigureAwait(false);
            }
            catch (PhoBertClientException ex) when (ex.IsTransient && attempt < maxAttempts)
            {
                TimeSpan delay = CalculateBackoffDelay(attempt);
                _logger.LogWarning(
                    "Transient PhoBERT failure on /{Endpoint} (attempt {Attempt}/{MaxAttempts}, batchSize={BatchSize}, failureKind={FailureKind}, statusCode={StatusCode}). Retrying in {DelayMs}ms.",
                    relativeEndpoint,
                    attempt,
                    maxAttempts,
                    batchSize,
                    ex.FailureKind,
                    ex.StatusCode,
                    (long)delay.TotalMilliseconds);

                await _retryDelay.DelayAsync(delay, ct).ConfigureAwait(false);
            }
            catch (PhoBertClientException ex)
            {
                _logger.LogError(
                    "PhoBERT request failed on /{Endpoint} (attempt {Attempt}/{MaxAttempts}, batchSize={BatchSize}, failureKind={FailureKind}, isTransient={IsTransient}, statusCode={StatusCode}).",
                    relativeEndpoint,
                    attempt,
                    maxAttempts,
                    batchSize,
                    ex.FailureKind,
                    ex.IsTransient,
                    ex.StatusCode);
                throw;
            }
        }

        throw new PhoBertClientException(
            PhoBertFailureKind.ServerError,
            $"PhoBERT request to /{relativeEndpoint} exhausted all retry attempts.");
    }

    private async Task<string> SendSingleAttemptAsync(
        HttpMethod method,
        string relativeEndpoint,
        object? payload,
        bool includeApiKey,
        int attempt,
        int maxAttempts,
        CancellationToken ct)
    {
        using HttpRequestMessage requestMessage = BuildRequestMessage(method, relativeEndpoint, payload, includeApiKey);
        using CancellationTokenSource attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        attemptCts.CancelAfter(_options.GetTimeout());

        HttpResponseMessage response;
        try
        {
            response = await _httpClient
                .SendAsync(requestMessage, HttpCompletionOption.ResponseContentRead, attemptCts.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new PhoBertClientException(
                PhoBertFailureKind.Timeout,
                $"PhoBERT request to /{relativeEndpoint} timed out after {_options.TimeoutSeconds.ToString(CultureInfo.InvariantCulture)}s (attempt {attempt.ToString(CultureInfo.InvariantCulture)}/{maxAttempts.ToString(CultureInfo.InvariantCulture)}).",
                statusCode: null,
                innerException: ex);
        }
        catch (HttpRequestException ex)
        {
            throw new PhoBertClientException(
                PhoBertFailureKind.NetworkError,
                $"PhoBERT network communication failed on /{relativeEndpoint} (attempt {attempt.ToString(CultureInfo.InvariantCulture)}/{maxAttempts.ToString(CultureInfo.InvariantCulture)}).",
                statusCode: ex.StatusCode.HasValue ? (int)ex.StatusCode.Value : null,
                innerException: ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw ClassifyHttpStatusFailure(response.StatusCode, relativeEndpoint);
            }

            try
            {
                return await response.Content.ReadAsStringAsync(attemptCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new PhoBertClientException(
                    PhoBertFailureKind.Timeout,
                    $"Reading PhoBERT response from /{relativeEndpoint} timed out after {_options.TimeoutSeconds.ToString(CultureInfo.InvariantCulture)}s.",
                    statusCode: (int)response.StatusCode,
                    innerException: ex);
            }
            catch (HttpRequestException ex)
            {
                throw new PhoBertClientException(
                    PhoBertFailureKind.NetworkError,
                    $"Network stream interrupted while reading PhoBERT response from /{relativeEndpoint}.",
                    statusCode: (int)response.StatusCode,
                    innerException: ex);
            }
        }
    }

    private HttpRequestMessage BuildRequestMessage(
        HttpMethod method,
        string relativeEndpoint,
        object? payload,
        bool includeApiKey)
    {
        Uri requestUri = _httpClient.BaseAddress is not null
            ? new Uri(relativeEndpoint, UriKind.Relative)
            : new Uri(_options.GetNormalizedBaseUri(), relativeEndpoint);

        HttpRequestMessage message = new(method, requestUri);
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        if (includeApiKey && !string.IsNullOrWhiteSpace(_options.InternalApiKey))
        {
            message.Headers.TryAddWithoutValidation(
                PhoBertModerationConstants.InternalApiKeyHeaderName,
                _options.InternalApiKey);
        }

        if (payload is not null)
        {
            string json = JsonSerializer.Serialize(payload, SerializerOptions);
            message.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        return message;
    }

    private TimeSpan CalculateBackoffDelay(int attempt)
    {
        int baseMs = Math.Clamp(_options.RetryBaseDelayMs, 0, PhoBertOptions.MaxRetryBaseDelayMs);
        if (baseMs == 0)
        {
            return TimeSpan.Zero;
        }

        long scaled = (long)baseMs * (1L << Math.Min(attempt - 1, 10));
        long bounded = Math.Min(scaled, MaxBackoffDelayMs);
        return TimeSpan.FromMilliseconds(bounded);
    }

    private void EnsureEnabled()
    {
        if (!_options.Enabled)
        {
            throw new PhoBertClientException(
                PhoBertFailureKind.ServiceUnavailable,
                "PhoBERT AI client is disabled by configuration.");
        }
    }

    private static PhoBertClientException ClassifyHttpStatusFailure(HttpStatusCode statusCode, string endpoint)
    {
        int code = (int)statusCode;
        return statusCode switch
        {
            HttpStatusCode.Unauthorized => new PhoBertClientException(
                PhoBertFailureKind.Unauthorized,
                $"PhoBERT service rejected authentication with HTTP 401 on /{endpoint}.",
                code),
            HttpStatusCode.UnprocessableEntity => new PhoBertClientException(
                PhoBertFailureKind.UnprocessableEntity,
                $"PhoBERT service rejected payload validation with HTTP 422 on /{endpoint}.",
                code),
            HttpStatusCode.ServiceUnavailable => new PhoBertClientException(
                PhoBertFailureKind.ServiceUnavailable,
                $"PhoBERT service is unavailable (HTTP 503) on /{endpoint}.",
                code),
            HttpStatusCode.InternalServerError => new PhoBertClientException(
                PhoBertFailureKind.ServerError,
                $"PhoBERT service returned HTTP 500 on /{endpoint}.",
                code),
            >= HttpStatusCode.InternalServerError => new PhoBertClientException(
                PhoBertFailureKind.ServerError,
                $"PhoBERT service returned HTTP {code.ToString(CultureInfo.InvariantCulture)} on /{endpoint}.",
                code),
            _ => new PhoBertClientException(
                PhoBertFailureKind.UnexpectedStatusCode,
                $"PhoBERT service returned unexpected HTTP {code.ToString(CultureInfo.InvariantCulture)} on /{endpoint}.",
                code),
        };
    }

    private T DeserializeStrict<T>(string body, string endpoint)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            throw CreateContractError(
                PhoBertFailureKind.InvalidJson,
                endpoint,
                $"PhoBERT /{endpoint} returned an empty response body.");
        }

        try
        {
            T? deserialized = JsonSerializer.Deserialize<T>(body, SerializerOptions);
            if (deserialized is null)
            {
                throw CreateContractError(
                    PhoBertFailureKind.InvalidJson,
                    endpoint,
                    $"PhoBERT /{endpoint} returned a null JSON payload.");
            }

            return deserialized;
        }
        catch (JsonException ex)
        {
            throw new PhoBertClientException(
                PhoBertFailureKind.InvalidJson,
                $"PhoBERT /{endpoint} returned malformed JSON.",
                statusCode: (int)HttpStatusCode.OK,
                innerException: ex);
        }
    }

    private PhoBertModerationResult ValidateAndMapModerationResult(WireModerationResult? wire, string endpoint)
    {
        if (wire is null)
        {
            throw CreateContractError(
                PhoBertFailureKind.InvalidSchema,
                endpoint,
                $"PhoBERT /{endpoint} returned a null moderation item.");
        }

        if (string.IsNullOrWhiteSpace(wire.Action))
        {
            throw CreateContractError(
                PhoBertFailureKind.InvalidSchema,
                endpoint,
                $"PhoBERT /{endpoint} response is missing required field 'action'.");
        }

        if (!PhoBertModerationActionParser.TryParseStrict(wire.Action, out PhoBertModerationAction action))
        {
            throw CreateContractError(
                PhoBertFailureKind.UnknownAction,
                endpoint,
                $"PhoBERT /{endpoint} returned unrecognized moderation action.");
        }

        if (string.IsNullOrWhiteSpace(wire.RecommendedAction))
        {
            throw CreateContractError(
                PhoBertFailureKind.InvalidSchema,
                endpoint,
                $"PhoBERT /{endpoint} response is missing required field 'recommended_action'.");
        }

        if (!PhoBertModerationActionParser.TryParseStrict(wire.RecommendedAction, out PhoBertModerationAction recommendedAction))
        {
            throw CreateContractError(
                PhoBertFailureKind.UnknownAction,
                endpoint,
                $"PhoBERT /{endpoint} returned unrecognized recommended_action.");
        }

        if (recommendedAction != action)
        {
            throw CreateContractError(
                PhoBertFailureKind.InvalidSchema,
                endpoint,
                $"PhoBERT /{endpoint} returned mismatched 'action' and 'recommended_action'.");
        }

        if (string.IsNullOrWhiteSpace(wire.CommentId)
            || string.IsNullOrWhiteSpace(wire.ModelVersion)
            || !wire.IsViolation.HasValue
            || !wire.AutoHide.HasValue
            || !wire.NotifyAdmin.HasValue
            || !IsUnitProbability(wire.ViolationScore)
            || string.IsNullOrWhiteSpace(wire.PredictedLabel)
            || !IsValidProbabilityMap(wire.CalibratedProbs)
            || string.IsNullOrWhiteSpace(wire.TriggerLayer)
            || string.IsNullOrWhiteSpace(wire.Reason)
            || !IsNonNegativeFinite(wire.LatencyMs)
            || !wire.AttitudeFlag.HasValue)
        {
            throw CreateContractError(
                PhoBertFailureKind.InvalidSchema,
                endpoint,
                $"PhoBERT /{endpoint} response violated required ModerationResult schema fields.");
        }

        if ((wire.NegativeScore.HasValue && !IsUnitProbability(wire.NegativeScore))
            || (wire.ToxicAttitudeScore.HasValue && !IsUnitProbability(wire.ToxicAttitudeScore))
            || (wire.ConstructiveScore.HasValue && !IsUnitProbability(wire.ConstructiveScore))
            || (wire.SentimentProbs is not null && !IsValidProbabilityMap(wire.SentimentProbs)))
        {
            throw CreateContractError(
                PhoBertFailureKind.InvalidSchema,
                endpoint,
                $"PhoBERT /{endpoint} response contained out-of-range auxiliary scores.");
        }

        IReadOnlyDictionary<string, double> calibratedProbs =
            new ReadOnlyDictionary<string, double>(new Dictionary<string, double>(wire.CalibratedProbs!, StringComparer.Ordinal));

        IReadOnlyDictionary<string, double>? sentimentProbs = wire.SentimentProbs is null
            ? null
            : new ReadOnlyDictionary<string, double>(new Dictionary<string, double>(wire.SentimentProbs, StringComparer.Ordinal));

        return new PhoBertModerationResult(
            CommentId: wire.CommentId,
            ModelVersion: wire.ModelVersion,
            Action: action,
            RecommendedAction: recommendedAction,
            IsViolation: wire.IsViolation.Value,
            AutoHideRecommended: wire.AutoHide.Value,
            NotifyAdminRecommended: wire.NotifyAdmin.Value,
            ViolationScore: wire.ViolationScore!.Value,
            PredictedLabel: wire.PredictedLabel,
            CalibratedProbs: calibratedProbs,
            TriggerLayer: wire.TriggerLayer,
            Reason: wire.Reason,
            LatencyMs: wire.LatencyMs!.Value,
            Sentiment: wire.Sentiment,
            NegativeScore: wire.NegativeScore,
            SentimentProbs: sentimentProbs,
            ToxicAttitudeScore: wire.ToxicAttitudeScore,
            ConstructiveScore: wire.ConstructiveScore,
            AttitudeFlag: wire.AttitudeFlag.Value);
    }

    private ModerationScore ValidateAndMapLegacyScore(WireScoreResponse wire)
    {
        if (!string.IsNullOrWhiteSpace(wire.Action)
            && !PhoBertModerationActionParser.TryParseStrict(wire.Action, out _))
        {
            throw CreateContractError(
                PhoBertFailureKind.UnknownAction,
                LegacyScoreEndpoint,
                $"PhoBERT /{LegacyScoreEndpoint} returned unrecognized moderation action.");
        }

        if (!string.IsNullOrWhiteSpace(wire.RecommendedAction)
            && !PhoBertModerationActionParser.TryParseStrict(wire.RecommendedAction, out _))
        {
            throw CreateContractError(
                PhoBertFailureKind.UnknownAction,
                LegacyScoreEndpoint,
                $"PhoBERT /{LegacyScoreEndpoint} returned unrecognized recommended_action.");
        }

        if (!IsUnitProbability(wire.Score)
            || !wire.Flagged.HasValue
            || string.IsNullOrWhiteSpace(wire.Label)
            || string.IsNullOrWhiteSpace(wire.Model))
        {
            throw CreateContractError(
                PhoBertFailureKind.InvalidSchema,
                LegacyScoreEndpoint,
                $"PhoBERT /{LegacyScoreEndpoint} response violated required ScoreResponse schema fields.");
        }

        return new ModerationScore(
            Score: wire.Score!.Value,
            Flagged: wire.Flagged.Value,
            Label: wire.Label,
            Model: wire.Model);
    }

    private PhoBertServiceInfo ValidateAndMapServiceInfo(WireServiceInfoResponse wire)
    {
        if (string.IsNullOrWhiteSpace(wire.ModelVersion)
            || string.IsNullOrWhiteSpace(wire.OnnxFile)
            || !wire.LexicalEnsemble.HasValue
            || !IsUnitProbability(wire.LexicalAlpha)
            || !wire.AttitudeDetector.HasValue
            || !wire.SarcasmDetector.HasValue
            || !wire.SentimentEnabled.HasValue
            || !IsUnitProbability(wire.TLow)
            || !IsUnitProbability(wire.THigh)
            || wire.TLow!.Value >= wire.THigh!.Value
            || (wire.TAttitude.HasValue && !IsUnitProbability(wire.TAttitude))
            || !wire.AdvisoryOnly.HasValue)
        {
            throw CreateContractError(
                PhoBertFailureKind.InvalidSchema,
                InfoEndpoint,
                $"PhoBERT /{InfoEndpoint} response violated required info schema fields.");
        }

        return new PhoBertServiceInfo(
            ModelVersion: wire.ModelVersion,
            OnnxFile: wire.OnnxFile,
            LexicalEnsemble: wire.LexicalEnsemble.Value,
            LexicalAlpha: wire.LexicalAlpha!.Value,
            AttitudeDetector: wire.AttitudeDetector.Value,
            SarcasmDetector: wire.SarcasmDetector.Value,
            SentimentEnabled: wire.SentimentEnabled.Value,
            TLow: wire.TLow.Value,
            THigh: wire.THigh.Value,
            TAttitude: wire.TAttitude,
            AdvisoryOnly: wire.AdvisoryOnly.Value);
    }

    private void ValidateBatchCommentIdCorrelation(
        IReadOnlyList<PhoBertModerationRequest> requests,
        PhoBertModerationResult[] results)
    {
        HashSet<string> expectedIds = new(StringComparer.Ordinal);
        for (int i = 0; i < requests.Count; i++)
        {
            expectedIds.Add(requests[i].CommentId);
        }

        HashSet<string> seenResponseIds = new(StringComparer.Ordinal);
        for (int i = 0; i < results.Length; i++)
        {
            string responseCommentId = results[i].CommentId;
            if (!seenResponseIds.Add(responseCommentId))
            {
                throw CreateContractError(
                    PhoBertFailureKind.InvalidSchema,
                    ModerateBatchEndpoint,
                    $"PhoBERT /{ModerateBatchEndpoint} returned duplicate comment_id entries.");
            }

            if (!expectedIds.Contains(responseCommentId))
            {
                throw CreateContractError(
                    PhoBertFailureKind.InvalidSchema,
                    ModerateBatchEndpoint,
                    $"PhoBERT /{ModerateBatchEndpoint} returned an unexpected comment_id not present in the request.");
            }
        }

        if (seenResponseIds.Count != expectedIds.Count)
        {
            throw CreateContractError(
                PhoBertFailureKind.InvalidSchema,
                ModerateBatchEndpoint,
                $"PhoBERT /{ModerateBatchEndpoint} response is missing one or more requested comment_id values.");
        }

        if (results.Length != requests.Count)
        {
            throw CreateContractError(
                PhoBertFailureKind.InvalidSchema,
                ModerateBatchEndpoint,
                $"PhoBERT /{ModerateBatchEndpoint} returned {results.Length.ToString(CultureInfo.InvariantCulture)} items for batch size {requests.Count.ToString(CultureInfo.InvariantCulture)}.");
        }

        for (int i = 0; i < requests.Count; i++)
        {
            if (!string.Equals(results[i].CommentId, requests[i].CommentId, StringComparison.Ordinal))
            {
                throw CreateContractError(
                    PhoBertFailureKind.InvalidSchema,
                    ModerateBatchEndpoint,
                    $"PhoBERT /{ModerateBatchEndpoint} response comment_id did not match the corresponding request item.");
            }
        }
    }

    private PhoBertClientException CreateContractError(
        PhoBertFailureKind failureKind,
        string endpoint,
        string safeMessage)
    {
        _logger.LogError(
            "PhoBERT contract violation on /{Endpoint}: failureKind={FailureKind}.",
            endpoint,
            failureKind);

        return new PhoBertClientException(
            failureKind,
            safeMessage,
            statusCode: (int)HttpStatusCode.OK);
    }

    private static WireCommentInput ToWireInput(PhoBertModerationRequest request) =>
        new(request.CommentId, request.Text, request.UserId, request.PostId);

    private static void ValidateText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new PhoBertClientException(
                PhoBertFailureKind.InvalidInput,
                "Moderation text must not be empty or whitespace.");
        }

        if (text.Length > PhoBertModerationConstants.MaxTextLength)
        {
            throw new PhoBertClientException(
                PhoBertFailureKind.InvalidInput,
                $"Moderation text exceeds maximum length of {PhoBertModerationConstants.MaxTextLength.ToString(CultureInfo.InvariantCulture)} characters.");
        }
    }

    private static void ValidateRequest(PhoBertModerationRequest? request)
    {
        if (request is null)
        {
            throw new PhoBertClientException(
                PhoBertFailureKind.InvalidInput,
                "Moderation request must not be null.");
        }

        if (string.IsNullOrWhiteSpace(request.CommentId))
        {
            throw new PhoBertClientException(
                PhoBertFailureKind.InvalidInput,
                "CommentId must not be empty or whitespace.");
        }

        if (request.CommentId.Length > PhoBertModerationConstants.MaxCommentIdLength)
        {
            throw new PhoBertClientException(
                PhoBertFailureKind.InvalidInput,
                $"CommentId exceeds maximum length of {PhoBertModerationConstants.MaxCommentIdLength.ToString(CultureInfo.InvariantCulture)} characters.");
        }

        ValidateText(request.Text);

        if (request.UserId is not null
            && (string.IsNullOrWhiteSpace(request.UserId) || request.UserId.Length > PhoBertModerationConstants.MaxMetadataIdLength))
        {
            throw new PhoBertClientException(
                PhoBertFailureKind.InvalidInput,
                $"UserId must be non-whitespace and at most {PhoBertModerationConstants.MaxMetadataIdLength.ToString(CultureInfo.InvariantCulture)} characters when provided.");
        }

        if (request.PostId is not null
            && (string.IsNullOrWhiteSpace(request.PostId) || request.PostId.Length > PhoBertModerationConstants.MaxMetadataIdLength))
        {
            throw new PhoBertClientException(
                PhoBertFailureKind.InvalidInput,
                $"PostId must be non-whitespace and at most {PhoBertModerationConstants.MaxMetadataIdLength.ToString(CultureInfo.InvariantCulture)} characters when provided.");
        }
    }

    private static void ValidateBatchRequests(IReadOnlyList<PhoBertModerationRequest>? requests)
    {
        if (requests is null || requests.Count == 0)
        {
            throw new PhoBertClientException(
                PhoBertFailureKind.InvalidInput,
                "Batch moderation request must contain at least 1 item.");
        }

        if (requests.Count > PhoBertModerationConstants.MaxBatchSize)
        {
            throw new PhoBertClientException(
                PhoBertFailureKind.InvalidInput,
                $"Batch moderation request exceeds maximum limit of {PhoBertModerationConstants.MaxBatchSize.ToString(CultureInfo.InvariantCulture)} items.");
        }

        HashSet<string> seenRequestIds = new(StringComparer.Ordinal);
        for (int i = 0; i < requests.Count; i++)
        {
            ValidateRequest(requests[i]);
            if (!seenRequestIds.Add(requests[i].CommentId))
            {
                throw new PhoBertClientException(
                    PhoBertFailureKind.InvalidInput,
                    "Batch moderation request must not contain duplicate CommentId values.");
            }
        }
    }

    private static bool IsUnitProbability(double? value) =>
        value.HasValue
        && !double.IsNaN(value.Value)
        && !double.IsInfinity(value.Value)
        && value.Value is >= 0.0 and <= 1.0;

    private static bool IsNonNegativeFinite(double? value) =>
        value.HasValue
        && !double.IsNaN(value.Value)
        && !double.IsInfinity(value.Value)
        && value.Value >= 0.0;

    private static bool IsValidProbabilityMap(Dictionary<string, double>? probs)
    {
        if (probs is null || probs.Count == 0)
        {
            return false;
        }

        foreach (KeyValuePair<string, double> pair in probs)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || !IsUnitProbability(pair.Value))
            {
                return false;
            }
        }

        return true;
    }
}
