using System.Net;
using System.Text;
using System.Text.Json;
using AI.UnitTests.Support;
using BrainMemo.BuildingBlocks.Abstractions.Ai;
using BrainMemo.BuildingBlocks.Infrastructure.Ai;
using Microsoft.Extensions.Options;
using Xunit;

namespace AI.UnitTests.Clients;

public sealed class PhoBertHttpClientTests
{
    private const string SecretApiKey = "super-secret-internal-key-9f8e7d6c";
    private const string SensitiveCommentText = "Bình luận chứa nội dung nhạy cảm user@example.com 0912345678";

    [Fact]
    public async Task ModerateAsync_KeepResponse_ParsesFullDtoAndSendsApiKeyHeader()
    {
        const string json = """
        {
          "comment_id": "c_clean",
          "model_version": "phobert-v2-mod-0.3.1-dual-sarcasm",
          "action": "KEEP",
          "recommended_action": "KEEP",
          "is_violation": false,
          "auto_hide": false,
          "notify_admin": false,
          "violation_score": 0.03,
          "predicted_label": "CLEAN",
          "calibrated_probs": { "CLEAN": 0.97, "OFFENSIVE": 0.02, "HATE": 0.01 },
          "trigger_layer": "phobert_onnx+lexical_ensemble",
          "reason": "Clean comment (score=0.030 < 0.28).",
          "latency_ms": 12.4,
          "sentiment": "POSITIVE",
          "negative_score": 0.02,
          "sentiment_probs": { "NEGATIVE": 0.02, "POSITIVE": 0.94, "NEUTRAL": 0.04 },
          "toxic_attitude_score": 0.04,
          "constructive_score": 0.81,
          "attitude_flag": false
        }
        """;

        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, _, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, json)));

        PhoBertModerationResult result = await client.ModerateAsync(
            new PhoBertModerationRequest("c_clean", "Bài viết rất hay!", "user-42", "course-99"));

        Assert.Equal("c_clean", result.CommentId);
        Assert.Equal("phobert-v2-mod-0.3.1-dual-sarcasm", result.ModelVersion);
        Assert.Equal(PhoBertModerationAction.Keep, result.Action);
        Assert.Equal(PhoBertModerationAction.Keep, result.RecommendedAction);
        Assert.False(result.IsViolation);
        Assert.False(result.AutoHideRecommended);
        Assert.False(result.NotifyAdminRecommended);
        Assert.Equal(0.03, result.ViolationScore);
        Assert.Equal("CLEAN", result.PredictedLabel);
        Assert.Equal(0.97, result.CalibratedProbs["CLEAN"]);
        Assert.Equal("phobert_onnx+lexical_ensemble", result.TriggerLayer);
        Assert.Equal("POSITIVE", result.Sentiment);
        Assert.Equal(0.02, result.NegativeScore);
        Assert.Equal(0.04, result.ToxicAttitudeScore);
        Assert.Equal(0.81, result.ConstructiveScore);
        Assert.False(result.AttitudeFlag);
        Assert.Equal(12.4, result.LatencyMs);

        CapturedHttpRequest captured = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, captured.Method);
        Assert.EndsWith("/v1/moderate", captured.RequestUri!.ToString(), StringComparison.Ordinal);
        Assert.True(captured.Headers.TryGetValue(PhoBertModerationConstants.InternalApiKeyHeaderName, out string[]? values));
        Assert.Equal(SecretApiKey, Assert.Single(values!));

        using JsonDocument reqDoc = JsonDocument.Parse(captured.Body!);
        Assert.Equal("c_clean", reqDoc.RootElement.GetProperty("comment_id").GetString());
        Assert.Equal("Bài viết rất hay!", reqDoc.RootElement.GetProperty("text").GetString());
        Assert.Equal("user-42", reqDoc.RootElement.GetProperty("user_id").GetString());
        Assert.Equal("course-99", reqDoc.RootElement.GetProperty("post_id").GetString());
    }

    [Fact]
    public async Task ModerateAsync_ReportAdminAttitudeResponse_ParsesDualBranchFields()
    {
        const string json = """
        {
          "comment_id": "c_att",
          "model_version": "phobert-v2-mod-0.3.1-dual-sarcasm",
          "action": "REPORT_ADMIN",
          "recommended_action": "REPORT_ADMIN",
          "is_violation": true,
          "auto_hide": false,
          "notify_admin": true,
          "violation_score": 0.08,
          "predicted_label": "CLEAN",
          "calibrated_probs": { "CLEAN": 0.92, "OFFENSIVE": 0.06, "HATE": 0.02 },
          "trigger_layer": "attitude_detector",
          "reason": "Negative/toxic attitude detected (toxic_attitude=0.960 >= 0.26, negative=0.970); reported to admin queue.",
          "latency_ms": 18.5,
          "sentiment": "NEGATIVE",
          "negative_score": 0.97,
          "sentiment_probs": { "NEGATIVE": 0.97, "POSITIVE": 0.01, "NEUTRAL": 0.02 },
          "toxic_attitude_score": 0.96,
          "constructive_score": 0.03,
          "attitude_flag": true
        }
        """;

        (PhoBertHttpClient client, _, _, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, json)));

        PhoBertModerationResult result = await client.ModerateAsync(
            new PhoBertModerationRequest("c_att", "dễ thế mà cũng kêu"));

        Assert.Equal(PhoBertModerationAction.ReportAdmin, result.Action);
        Assert.Equal(PhoBertModerationAction.ReportAdmin, result.RecommendedAction);
        Assert.True(result.IsViolation);
        Assert.False(result.AutoHideRecommended);
        Assert.True(result.NotifyAdminRecommended);
        Assert.Equal("attitude_detector", result.TriggerLayer);
        Assert.True(result.AttitudeFlag);
        Assert.Equal(0.96, result.ToxicAttitudeScore);
        Assert.Equal("NEGATIVE", result.Sentiment);
        Assert.Equal(0.97, result.NegativeScore);
        Assert.Equal(0.03, result.ConstructiveScore);
    }

    [Fact]
    public async Task ModerateAsync_AutoHideNoAdminResponse_PreservesAdvisoryActionWithoutSideEffects()
    {
        const string json = """
        {
          "comment_id": "c_hard",
          "model_version": "phobert-v2-mod-0.3.1-dual-sarcasm",
          "action": "AUTO_HIDE_NO_ADMIN",
          "recommended_action": "AUTO_HIDE_NO_ADMIN",
          "is_violation": true,
          "auto_hide": true,
          "notify_admin": false,
          "violation_score": 1.0,
          "predicted_label": "HATE",
          "calibrated_probs": { "CLEAN": 0.0, "OFFENSIVE": 0.0, "HATE": 1.0 },
          "trigger_layer": "rule_filter",
          "reason": "Matched hard-block rule; auto-hidden without admin escalation.",
          "latency_ms": 1.2,
          "sentiment": "NEGATIVE",
          "negative_score": 1.0,
          "sentiment_probs": { "NEGATIVE": 1.0, "POSITIVE": 0.0, "NEUTRAL": 0.0 },
          "toxic_attitude_score": 0.95,
          "constructive_score": 0.01,
          "attitude_flag": true
        }
        """;

        (PhoBertHttpClient client, _, _, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, json)));

        PhoBertModerationResult result = await client.ModerateAsync(
            new PhoBertModerationRequest("c_hard", "severe sample"));

        Assert.Equal(PhoBertModerationAction.AutoHideNoAdmin, result.Action);
        Assert.Equal(PhoBertModerationAction.AutoHideNoAdmin, result.RecommendedAction);
        Assert.True(result.IsViolation);
        Assert.True(result.AutoHideRecommended);
        Assert.False(result.NotifyAdminRecommended);
        Assert.Equal(1.0, result.ViolationScore);
        Assert.Equal("HATE", result.PredictedLabel);
        Assert.Equal("rule_filter", result.TriggerLayer);
    }

    [Fact]
    public async Task ModerateAsync_Timeout_RetriesWithExponentialBackoffAndThrowsTransientException()
    {
        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, RecordingRetryDelay delays, _) = CreateClient(
            async (_, _, ct) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                return JsonResponse(HttpStatusCode.OK, ValidModerationJson("c1"));
            },
            options =>
            {
                options.TimeoutSeconds = 1;
                options.MaxRetries = 2;
                options.RetryBaseDelayMs = 150;
            });

        PhoBertClientException ex = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.ModerateAsync(new PhoBertModerationRequest("c1", "xin chào")));

        Assert.Equal(PhoBertFailureKind.Timeout, ex.FailureKind);
        Assert.True(ex.IsTransient);
        Assert.Null(ex.StatusCode);
        Assert.Equal(3, handler.CallCount);
        Assert.Equal([TimeSpan.FromMilliseconds(150), TimeSpan.FromMilliseconds(300)], delays.Delays);
    }

    [Fact]
    public async Task ModerateAsync_CallerCancellation_PropagatesOperationCanceledWithoutRetry()
    {
        using CancellationTokenSource cts = new();
        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, RecordingRetryDelay delays, _) = CreateClient(
            (_, _, ct) =>
            {
                cts.Cancel();
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, ValidModerationJson("c1")));
            },
            options => options.MaxRetries = 3);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.ModerateAsync(new PhoBertModerationRequest("c1", "xin chào"), cts.Token));

        Assert.Equal(1, handler.CallCount);
        Assert.Empty(delays.Delays);
    }

    [Fact]
    public async Task ModerateAsync_NetworkFailure_RetriesTransientlyAndRecoversWhenServiceReturns()
    {
        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, RecordingRetryDelay delays, _) = CreateClient(
            (_, attempt, _) =>
            {
                if (attempt < 3)
                {
                    throw new HttpRequestException("Connection refused");
                }

                return Task.FromResult(JsonResponse(HttpStatusCode.OK, ValidModerationJson("c_net")));
            },
            options =>
            {
                options.MaxRetries = 2;
                options.RetryBaseDelayMs = 100;
            });

        PhoBertModerationResult result = await client.ModerateAsync(
            new PhoBertModerationRequest("c_net", "xin chào"));

        Assert.Equal(PhoBertModerationAction.Keep, result.Action);
        Assert.Equal(3, handler.CallCount);
        Assert.Equal([TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(200)], delays.Delays);
    }

    [Fact]
    public async Task ModerateAsync_NetworkFailureExhausted_ThrowsTransientNetworkError()
    {
        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, RecordingRetryDelay delays, _) = CreateClient(
            (_, _, _) => throw new HttpRequestException("DNS lookup failed"),
            options =>
            {
                options.MaxRetries = 2;
                options.RetryBaseDelayMs = 50;
            });

        PhoBertClientException ex = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.ModerateAsync(new PhoBertModerationRequest("c1", "xin chào")));

        Assert.Equal(PhoBertFailureKind.NetworkError, ex.FailureKind);
        Assert.True(ex.IsTransient);
        Assert.Equal(3, handler.CallCount);
        Assert.Equal(2, delays.Delays.Count);
    }

    [Fact]
    public async Task ModerateAsync_Http401_FailsFastAsNonTransientWithoutRetry()
    {
        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, RecordingRetryDelay delays, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.Unauthorized, """{"detail":"Invalid or missing internal API key."}""")),
            options => options.MaxRetries = 3);

        PhoBertClientException ex = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.ModerateAsync(new PhoBertModerationRequest("c1", "xin chào")));

        Assert.Equal(PhoBertFailureKind.Unauthorized, ex.FailureKind);
        Assert.False(ex.IsTransient);
        Assert.Equal(401, ex.StatusCode);
        Assert.Equal(1, handler.CallCount);
        Assert.Empty(delays.Delays);
    }

    [Fact]
    public async Task ModerateAsync_Http422_FailsFastAsNonTransientWithoutRetry()
    {
        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, RecordingRetryDelay delays, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.UnprocessableEntity, """{"detail":"validation error"}""")),
            options => options.MaxRetries = 3);

        PhoBertClientException ex = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.ModerateAsync(new PhoBertModerationRequest("c1", "xin chào")));

        Assert.Equal(PhoBertFailureKind.UnprocessableEntity, ex.FailureKind);
        Assert.False(ex.IsTransient);
        Assert.Equal(422, ex.StatusCode);
        Assert.Equal(1, handler.CallCount);
        Assert.Empty(delays.Delays);
    }

    [Fact]
    public async Task ModerateAsync_Http500_RetriesBoundedTimesAndThrowsTransientServerError()
    {
        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, RecordingRetryDelay delays, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.InternalServerError, """{"detail":"boom"}""")),
            options =>
            {
                options.MaxRetries = 2;
                options.RetryBaseDelayMs = 200;
            });

        PhoBertClientException ex = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.ModerateAsync(new PhoBertModerationRequest("c1", "xin chào")));

        Assert.Equal(PhoBertFailureKind.ServerError, ex.FailureKind);
        Assert.True(ex.IsTransient);
        Assert.Equal(500, ex.StatusCode);
        Assert.Equal(3, handler.CallCount);
        Assert.Equal([TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(400)], delays.Delays);
    }

    [Fact]
    public async Task ModerateAsync_Http503_RetriesBoundedTimesAndThrowsTransientServiceUnavailable()
    {
        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, RecordingRetryDelay delays, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.ServiceUnavailable, """{"detail":"Model bundle not loaded yet."}""")),
            options =>
            {
                options.MaxRetries = 2;
                options.RetryBaseDelayMs = 100;
            });

        PhoBertClientException ex = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.ModerateAsync(new PhoBertModerationRequest("c1", "xin chào")));

        Assert.Equal(PhoBertFailureKind.ServiceUnavailable, ex.FailureKind);
        Assert.True(ex.IsTransient);
        Assert.Equal(503, ex.StatusCode);
        Assert.Equal(3, handler.CallCount);
        Assert.Equal([TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(200)], delays.Delays);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{not-valid-json")]
    [InlineData("null")]
    public async Task ModerateAsync_InvalidJson_FailsFastAsNonTransientWithoutRetry(string malformedBody)
    {
        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, RecordingRetryDelay delays, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, malformedBody)),
            options => options.MaxRetries = 3);

        PhoBertClientException ex = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.ModerateAsync(new PhoBertModerationRequest("c1", "xin chào")));

        Assert.Equal(PhoBertFailureKind.InvalidJson, ex.FailureKind);
        Assert.False(ex.IsTransient);
        Assert.Equal(1, handler.CallCount);
        Assert.Empty(delays.Delays);
    }

    [Theory]
    [InlineData("DELETE_NOW", "DELETE_NOW")]
    [InlineData("keep", "keep")]
    [InlineData("BLOCK_USER", "BLOCK_USER")]
    [InlineData("KEEP", "UNKNOWN_ACTION")]
    public async Task ModerateAsync_UnknownAction_NeverCoercesToKeepAndDoesNotRetry(
        string actionValue,
        string recommendedActionValue)
    {
        string json = ValidModerationJson("c1", action: actionValue, recommendedAction: recommendedActionValue);

        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, RecordingRetryDelay delays, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, json)),
            options => options.MaxRetries = 3);

        PhoBertClientException ex = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.ModerateAsync(new PhoBertModerationRequest("c1", "xin chào")));

        Assert.Equal(PhoBertFailureKind.UnknownAction, ex.FailureKind);
        Assert.False(ex.IsTransient);
        Assert.Equal(1, handler.CallCount);
        Assert.Empty(delays.Delays);
    }

    [Theory]
    [InlineData("""{"comment_id":"c1","action":"KEEP","recommended_action":"KEEP"}""")]
    [InlineData("""{"comment_id":"c1","model_version":"v1","action":"KEEP","recommended_action":"REPORT_ADMIN","is_violation":false,"auto_hide":false,"notify_admin":false,"violation_score":0.1,"predicted_label":"CLEAN","calibrated_probs":{"CLEAN":0.9},"trigger_layer":"phobert_onnx","reason":"ok","latency_ms":5.0,"attitude_flag":false}""")]
    [InlineData("""{"comment_id":"c1","model_version":"v1","action":"KEEP","recommended_action":"KEEP","is_violation":false,"auto_hide":false,"notify_admin":false,"violation_score":1.5,"predicted_label":"CLEAN","calibrated_probs":{"CLEAN":0.9},"trigger_layer":"phobert_onnx","reason":"ok","latency_ms":5.0,"attitude_flag":false}""")]
    [InlineData("""{"comment_id":"c1","model_version":"v1","action":"KEEP","recommended_action":"KEEP","is_violation":false,"auto_hide":false,"notify_admin":false,"violation_score":0.1,"predicted_label":"CLEAN","calibrated_probs":{},"trigger_layer":"phobert_onnx","reason":"ok","latency_ms":5.0,"attitude_flag":false}""")]
    [InlineData("""{"comment_id":"c1","model_version":"v1","action":"KEEP","recommended_action":"KEEP","is_violation":false,"auto_hide":false,"notify_admin":false,"violation_score":0.1,"predicted_label":"CLEAN","calibrated_probs":{"CLEAN":0.9},"trigger_layer":"phobert_onnx","reason":"ok","latency_ms":-1.0,"attitude_flag":false}""")]
    [InlineData("""{"comment_id":"c1","model_version":"v1","action":"KEEP","recommended_action":"KEEP","is_violation":false,"auto_hide":false,"notify_admin":false,"violation_score":0.1,"predicted_label":"CLEAN","calibrated_probs":{"CLEAN":0.9},"trigger_layer":"phobert_onnx","reason":"ok","latency_ms":5.0,"toxic_attitude_score":1.2,"attitude_flag":false}""")]
    public async Task ModerateAsync_InvalidSchema_FailsFastAsNonTransientWithoutRetry(string invalidPayload)
    {
        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, RecordingRetryDelay delays, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, invalidPayload)),
            options => options.MaxRetries = 3);

        PhoBertClientException ex = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.ModerateAsync(new PhoBertModerationRequest("c1", "xin chào")));

        Assert.Equal(PhoBertFailureKind.InvalidSchema, ex.FailureKind);
        Assert.False(ex.IsTransient);
        Assert.Equal(1, handler.CallCount);
        Assert.Empty(delays.Delays);
    }

    [Fact]
    public async Task ModerateBatchAsync_ValidBatchUpTo128Items_SendsExpectedPayloadAndMapsResults()
    {
        PhoBertModerationRequest[] batch = Enumerable.Range(1, PhoBertModerationConstants.MaxBatchSize)
            .Select(i => new PhoBertModerationRequest($"c_{i}", $"Bình luận số {i}"))
            .ToArray();

        string responseJson = "[" + string.Join(",", batch.Select(r => ValidModerationJson(r.CommentId))) + "]";

        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, _, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, responseJson)));

        IReadOnlyList<PhoBertModerationResult> results = await client.ModerateBatchAsync(batch);

        Assert.Equal(PhoBertModerationConstants.MaxBatchSize, results.Count);
        Assert.Equal("c_1", results[0].CommentId);
        Assert.Equal("c_128", results[^1].CommentId);

        CapturedHttpRequest captured = Assert.Single(handler.Requests);
        Assert.EndsWith("/v1/moderate/batch", captured.RequestUri!.ToString(), StringComparison.Ordinal);
        Assert.Equal(SecretApiKey, Assert.Single(captured.Headers[PhoBertModerationConstants.InternalApiKeyHeaderName]));

        using JsonDocument doc = JsonDocument.Parse(captured.Body!);
        Assert.Equal(128, doc.RootElement.GetProperty("comments").GetArrayLength());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(129)]
    public async Task ModerateBatchAsync_InvalidBatchCount_RejectsBeforeSendingHttpRequest(int batchSize)
    {
        PhoBertModerationRequest[] batch = Enumerable.Range(1, batchSize)
            .Select(i => new PhoBertModerationRequest($"c_{i}", "xin chào"))
            .ToArray();

        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, _, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, "[]")));

        PhoBertClientException ex = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.ModerateBatchAsync(batch));

        Assert.Equal(PhoBertFailureKind.InvalidInput, ex.FailureKind);
        Assert.False(ex.IsTransient);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task ModerateAsync_MismatchedCommentId_ThrowsInvalidSchemaWithoutRetry()
    {
        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, RecordingRetryDelay delays, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, ValidModerationJson("c_other"))),
            options => options.MaxRetries = 3);

        PhoBertClientException ex = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.ModerateAsync(new PhoBertModerationRequest("c_expected", "xin chào")));

        Assert.Equal(PhoBertFailureKind.InvalidSchema, ex.FailureKind);
        Assert.False(ex.IsTransient);
        Assert.Equal(1, handler.CallCount);
        Assert.Empty(delays.Delays);
    }

    [Fact]
    public async Task ModerateBatchAsync_MissingCommentIdInResponse_ThrowsInvalidSchema()
    {
        PhoBertModerationRequest[] batch =
        [
            new PhoBertModerationRequest("c_1", "Bình luận 1"),
            new PhoBertModerationRequest("c_2", "Bình luận 2"),
        ];

        string singleItemArray = "[" + ValidModerationJson("c_1") + "]";

        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, RecordingRetryDelay delays, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, singleItemArray)),
            options => options.MaxRetries = 3);

        PhoBertClientException ex = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.ModerateBatchAsync(batch));

        Assert.Equal(PhoBertFailureKind.InvalidSchema, ex.FailureKind);
        Assert.False(ex.IsTransient);
        Assert.Equal(1, handler.CallCount);
        Assert.Empty(delays.Delays);
    }

    [Fact]
    public async Task ModerateBatchAsync_ExtraCommentIdInResponse_ThrowsInvalidSchema()
    {
        PhoBertModerationRequest[] batch =
        [
            new PhoBertModerationRequest("c_1", "Bình luận 1"),
            new PhoBertModerationRequest("c_2", "Bình luận 2"),
        ];

        string extraItemArray = "["
            + ValidModerationJson("c_1") + ","
            + ValidModerationJson("c_2") + ","
            + ValidModerationJson("c_extra")
            + "]";

        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, RecordingRetryDelay delays, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, extraItemArray)),
            options => options.MaxRetries = 3);

        PhoBertClientException ex = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.ModerateBatchAsync(batch));

        Assert.Equal(PhoBertFailureKind.InvalidSchema, ex.FailureKind);
        Assert.False(ex.IsTransient);
        Assert.Equal(1, handler.CallCount);
        Assert.Empty(delays.Delays);
    }

    [Fact]
    public async Task ModerateBatchAsync_DuplicateCommentIdInResponse_ThrowsInvalidSchema()
    {
        PhoBertModerationRequest[] batch =
        [
            new PhoBertModerationRequest("c_1", "Bình luận 1"),
            new PhoBertModerationRequest("c_2", "Bình luận 2"),
        ];

        string duplicateIdArray = "["
            + ValidModerationJson("c_1") + ","
            + ValidModerationJson("c_1")
            + "]";

        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, RecordingRetryDelay delays, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, duplicateIdArray)),
            options => options.MaxRetries = 3);

        PhoBertClientException ex = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.ModerateBatchAsync(batch));

        Assert.Equal(PhoBertFailureKind.InvalidSchema, ex.FailureKind);
        Assert.False(ex.IsTransient);
        Assert.Equal(1, handler.CallCount);
        Assert.Empty(delays.Delays);
    }

    [Fact]
    public async Task ModerateBatchAsync_MismatchedOrSwappedCommentIds_ThrowsInvalidSchema()
    {
        PhoBertModerationRequest[] batch =
        [
            new PhoBertModerationRequest("c_1", "Bình luận 1"),
            new PhoBertModerationRequest("c_2", "Bình luận 2"),
        ];

        // Case 1: unknown/mismatched ID replacing c_2
        string unknownIdArray = "["
            + ValidModerationJson("c_1") + ","
            + ValidModerationJson("c_999")
            + "]";

        (PhoBertHttpClient client1, RecordingHttpMessageHandler handler1, RecordingRetryDelay delays1, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, unknownIdArray)),
            options => options.MaxRetries = 3);

        PhoBertClientException exUnknown = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client1.ModerateBatchAsync(batch));
        Assert.Equal(PhoBertFailureKind.InvalidSchema, exUnknown.FailureKind);
        Assert.False(exUnknown.IsTransient);
        Assert.Equal(1, handler1.CallCount);
        Assert.Empty(delays1.Delays);

        // Case 2: swapped order (c_2 returned before c_1)
        string swappedOrderArray = "["
            + ValidModerationJson("c_2") + ","
            + ValidModerationJson("c_1")
            + "]";

        (PhoBertHttpClient client2, RecordingHttpMessageHandler handler2, RecordingRetryDelay delays2, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, swappedOrderArray)),
            options => options.MaxRetries = 3);

        PhoBertClientException exSwapped = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client2.ModerateBatchAsync(batch));
        Assert.Equal(PhoBertFailureKind.InvalidSchema, exSwapped.FailureKind);
        Assert.False(exSwapped.IsTransient);
        Assert.Equal(1, handler2.CallCount);
        Assert.Empty(delays2.Delays);
    }

    [Fact]
    public async Task ModerateBatchAsync_BlankOrMissingCommentIdInResponse_ThrowsInvalidSchemaWithoutRetry()
    {
        PhoBertModerationRequest[] batch =
        [
            new PhoBertModerationRequest("c_1", "Bình luận 1"),
            new PhoBertModerationRequest("c_2", "Bình luận 2"),
        ];

        // Case 1: whitespace-only comment_id
        string blankIdArray = "["
            + ValidModerationJson("c_1") + ","
            + ValidModerationJson("   ")
            + "]";

        (PhoBertHttpClient client1, RecordingHttpMessageHandler handler1, RecordingRetryDelay delays1, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, blankIdArray)),
            options => options.MaxRetries = 3);

        PhoBertClientException exBlank = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client1.ModerateBatchAsync(batch));

        Assert.Equal(PhoBertFailureKind.InvalidSchema, exBlank.FailureKind);
        Assert.False(exBlank.IsTransient);
        Assert.Equal(1, handler1.CallCount);
        Assert.Empty(delays1.Delays);

        // Case 2: comment_id property omitted completely
        const string omittedIdItem = """
        {
          "model_version": "phobert-v2-mod-0.3.1-dual-sarcasm",
          "action": "KEEP",
          "recommended_action": "KEEP",
          "is_violation": false,
          "auto_hide": false,
          "notify_admin": false,
          "violation_score": 0.05,
          "predicted_label": "CLEAN",
          "calibrated_probs": { "CLEAN": 0.95, "OFFENSIVE": 0.03, "HATE": 0.02 },
          "trigger_layer": "phobert_onnx+lexical_ensemble",
          "reason": "Clean comment.",
          "latency_ms": 9.8,
          "attitude_flag": false
        }
        """;
        string missingPropArray = "[" + ValidModerationJson("c_1") + "," + omittedIdItem + "]";

        (PhoBertHttpClient client2, RecordingHttpMessageHandler handler2, RecordingRetryDelay delays2, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, missingPropArray)),
            options => options.MaxRetries = 3);

        PhoBertClientException exOmitted = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client2.ModerateBatchAsync(batch));

        Assert.Equal(PhoBertFailureKind.InvalidSchema, exOmitted.FailureKind);
        Assert.False(exOmitted.IsTransient);
        Assert.Equal(1, handler2.CallCount);
        Assert.Empty(delays2.Delays);
    }

    [Fact]
    public async Task ModerateBatchAsync_DuplicateCommentIdsInRequest_RejectsLocallyWithInvalidInput()
    {
        PhoBertModerationRequest[] duplicateRequestBatch =
        [
            new PhoBertModerationRequest("c_dup", "Bình luận 1"),
            new PhoBertModerationRequest("c_dup", "Bình luận 2"),
        ];

        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, RecordingRetryDelay delays, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, "[]")),
            options => options.MaxRetries = 3);

        PhoBertClientException ex = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.ModerateBatchAsync(duplicateRequestBatch));

        Assert.Equal(PhoBertFailureKind.InvalidInput, ex.FailureKind);
        Assert.False(ex.IsTransient);
        Assert.Equal(0, handler.CallCount);
        Assert.Empty(delays.Delays);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \t\r\n  ")]
    public async Task ModerateAndScore_EmptyOrWhitespaceText_RejectsLocallyWithInvalidInput(string badText)
    {
        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, _, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, ValidModerationJson("c1"))));

        PhoBertClientException exMod = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.ModerateAsync(new PhoBertModerationRequest("c1", badText)));
        PhoBertClientException exScore = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.Score(badText));

        Assert.Equal(PhoBertFailureKind.InvalidInput, exMod.FailureKind);
        Assert.Equal(PhoBertFailureKind.InvalidInput, exScore.FailureKind);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task ModerateAndScore_TextOver20000Chars_RejectsLocally_AndExact20000CharsSucceeds()
    {
        string tooLong = new('a', PhoBertModerationConstants.MaxTextLength + 1);
        string maxAllowed = new('a', PhoBertModerationConstants.MaxTextLength);

        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, _, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, ValidModerationJson("c1"))));

        PhoBertClientException exMod = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.ModerateAsync(new PhoBertModerationRequest("c1", tooLong)));
        PhoBertClientException exScore = await Assert.ThrowsAsync<PhoBertClientException>(() =>
            client.Score(tooLong));

        Assert.Equal(PhoBertFailureKind.InvalidInput, exMod.FailureKind);
        Assert.Equal(PhoBertFailureKind.InvalidInput, exScore.FailureKind);
        Assert.Equal(0, handler.CallCount);

        PhoBertModerationResult ok = await client.ModerateAsync(new PhoBertModerationRequest("c1", maxAllowed));
        Assert.Equal(PhoBertModerationAction.Keep, ok.Action);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task Score_LegacyEndpoint_PreservesBackwardsCompatibilityAndSendsApiKey()
    {
        const string json = """
        {
          "score": 0.65,
          "flagged": true,
          "label": "OFFENSIVE",
          "model": "phobert-v2-mod-0.3.1-dual-sarcasm",
          "comment_id": "score-123",
          "model_version": "phobert-v2-mod-0.3.1-dual-sarcasm",
          "action": "REPORT_ADMIN",
          "recommended_action": "REPORT_ADMIN",
          "is_violation": true,
          "auto_hide": false,
          "notify_admin": true,
          "violation_score": 0.65,
          "predicted_label": "OFFENSIVE",
          "calibrated_probs": { "CLEAN": 0.35, "OFFENSIVE": 0.52, "HATE": 0.13 },
          "trigger_layer": "phobert_onnx+lexical_ensemble",
          "reason": "Suspected violation",
          "latency_ms": 15.0,
          "attitude_flag": false
        }
        """;

        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, _, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, json)));

        ModerationScore score = await client.Score("nội dung thử nghiệm");

        Assert.Equal(0.65, score.Score);
        Assert.True(score.Flagged);
        Assert.Equal("OFFENSIVE", score.Label);
        Assert.Equal("phobert-v2-mod-0.3.1-dual-sarcasm", score.Model);

        CapturedHttpRequest captured = Assert.Single(handler.Requests);
        Assert.EndsWith("/score", captured.RequestUri!.ToString(), StringComparison.Ordinal);
        Assert.Equal(SecretApiKey, Assert.Single(captured.Headers[PhoBertModerationConstants.InternalApiKeyHeaderName]));
    }

    [Fact]
    public async Task GetInfoAsync_ValidPayload_MapsAllMetadataFields()
    {
        const string json = """
        {
          "model_version": "phobert-v2-mod-0.3.1-dual-sarcasm",
          "onnx_file": "model_int8.onnx",
          "lexical_ensemble": true,
          "lexical_alpha": 0.35,
          "attitude_detector": true,
          "sarcasm_detector": true,
          "sentiment_enabled": true,
          "t_low": 0.28,
          "t_high": 0.88,
          "t_attitude": 0.26,
          "advisory_only": true
        }
        """;

        (PhoBertHttpClient client, RecordingHttpMessageHandler handler, _, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, json)));

        PhoBertServiceInfo info = await client.GetInfoAsync();

        Assert.Equal("phobert-v2-mod-0.3.1-dual-sarcasm", info.ModelVersion);
        Assert.Equal("model_int8.onnx", info.OnnxFile);
        Assert.True(info.LexicalEnsemble);
        Assert.Equal(0.35, info.LexicalAlpha);
        Assert.True(info.AttitudeDetector);
        Assert.True(info.SarcasmDetector);
        Assert.True(info.SentimentEnabled);
        Assert.Equal(0.28, info.TLow);
        Assert.Equal(0.88, info.THigh);
        Assert.Equal(0.26, info.TAttitude);
        Assert.True(info.AdvisoryOnly);

        CapturedHttpRequest captured = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, captured.Method);
        Assert.EndsWith("/v1/info", captured.RequestUri!.ToString(), StringComparison.Ordinal);
        Assert.Equal(SecretApiKey, Assert.Single(captured.Headers[PhoBertModerationConstants.InternalApiKeyHeaderName]));
    }

    [Fact]
    public async Task IsReadyAsync_ReadyAndNotReady_NeverSendsApiKeyAndNeverRetries()
    {
        (PhoBertHttpClient readyClient, RecordingHttpMessageHandler readyHandler, RecordingRetryDelay readyDelays, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"status":"ready","model_version":"phobert-0.3.1"}""")),
            options => options.MaxRetries = 3);

        PhoBertReadinessStatus ready = await readyClient.IsReadyAsync();

        Assert.True(ready.IsReady);
        Assert.Equal("ready", ready.Status);
        Assert.Equal("phobert-0.3.1", ready.ModelVersion);
        CapturedHttpRequest readyReq = Assert.Single(readyHandler.Requests);
        Assert.EndsWith("/ready", readyReq.RequestUri!.ToString(), StringComparison.Ordinal);
        Assert.False(readyReq.Headers.ContainsKey(PhoBertModerationConstants.InternalApiKeyHeaderName));
        Assert.Empty(readyDelays.Delays);

        (PhoBertHttpClient unreadyClient, RecordingHttpMessageHandler unreadyHandler, RecordingRetryDelay unreadyDelays, _) = CreateClient(
            (_, _, _) => Task.FromResult(JsonResponse(HttpStatusCode.ServiceUnavailable, """{"detail":"Model bundle not loaded yet."}""")),
            options => options.MaxRetries = 3);

        PhoBertReadinessStatus unready = await unreadyClient.IsReadyAsync();

        Assert.False(unready.IsReady);
        Assert.Equal("not_ready", unready.Status);
        Assert.Equal(PhoBertFailureKind.ServiceUnavailable, unready.FailureKind);
        Assert.Equal("HTTP_503", unready.DiagnosticCode);
        Assert.Equal(1, unreadyHandler.CallCount);
        Assert.Empty(unreadyDelays.Delays);
    }

    [Fact]
    public async Task LogsAndExceptions_AcrossSuccessAndFailures_NeverLeakCommentTextPiiOrApiKey()
    {
        int scenario = 0;
        (PhoBertHttpClient client, _, _, CapturingLogger<PhoBertHttpClient> logger) = CreateClient(
            (_, _, _) =>
            {
                scenario++;
                return scenario switch
                {
                    1 => Task.FromResult(JsonResponse(HttpStatusCode.OK, ValidModerationJson("c_privacy"))),
                    2 => Task.FromResult(JsonResponse(HttpStatusCode.Unauthorized, """{"detail":"bad key"}""")),
                    3 => Task.FromResult(JsonResponse(HttpStatusCode.InternalServerError, """{"detail":"err"}""")),
                    _ => Task.FromResult(JsonResponse(HttpStatusCode.OK, "{bad-json")),
                };
            },
            options =>
            {
                options.MaxRetries = 0;
                options.InternalApiKey = SecretApiKey;
            });

        PhoBertModerationRequest sensitiveRequest = new(
            CommentId: "c_privacy",
            Text: SensitiveCommentText,
            UserId: "pii-user-secret-001",
            PostId: "pii-post-secret-002");

        List<string> observedTexts = [];

        // 1. Success path
        await client.ModerateAsync(sensitiveRequest);

        // 2. 401 failure
        PhoBertClientException ex401 = await Assert.ThrowsAsync<PhoBertClientException>(() => client.ModerateAsync(sensitiveRequest));
        observedTexts.Add(ex401.ToString());

        // 3. 500 failure
        PhoBertClientException ex500 = await Assert.ThrowsAsync<PhoBertClientException>(() => client.ModerateAsync(sensitiveRequest));
        observedTexts.Add(ex500.ToString());

        // 4. Invalid JSON failure
        PhoBertClientException exJson = await Assert.ThrowsAsync<PhoBertClientException>(() => client.ModerateAsync(sensitiveRequest));
        observedTexts.Add(exJson.ToString());

        foreach (CapturedLogEntry entry in logger.Entries)
        {
            observedTexts.Add(entry.Message);
            if (entry.ExceptionText is not null)
            {
                observedTexts.Add(entry.ExceptionText);
            }
        }

        Assert.NotEmpty(logger.Entries);

        foreach (string text in observedTexts)
        {
            Assert.DoesNotContain(SecretApiKey, text, StringComparison.Ordinal);
            Assert.DoesNotContain(SensitiveCommentText, text, StringComparison.Ordinal);
            Assert.DoesNotContain("user@example.com", text, StringComparison.Ordinal);
            Assert.DoesNotContain("0912345678", text, StringComparison.Ordinal);
            Assert.DoesNotContain("pii-user-secret-001", text, StringComparison.Ordinal);
            Assert.DoesNotContain("pii-post-secret-002", text, StringComparison.Ordinal);
        }
    }

    private static (
        PhoBertHttpClient Client,
        RecordingHttpMessageHandler Handler,
        RecordingRetryDelay RetryDelay,
        CapturingLogger<PhoBertHttpClient> Logger)
        CreateClient(
            Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> responder,
            Action<PhoBertOptions>? configureOptions = null)
    {
        PhoBertOptions options = new()
        {
            Enabled = true,
            BaseUrl = "http://phobert.internal:8000",
            InternalApiKey = SecretApiKey,
            TimeoutSeconds = 10,
            MaxRetries = 2,
            RetryBaseDelayMs = 100,
        };
        configureOptions?.Invoke(options);

        RecordingHttpMessageHandler handler = new(responder);
        HttpClient httpClient = new(handler)
        {
            BaseAddress = options.GetNormalizedBaseUri(),
            Timeout = Timeout.InfiniteTimeSpan,
        };

        RecordingRetryDelay retryDelay = new();
        CapturingLogger<PhoBertHttpClient> logger = new();
        PhoBertHttpClient client = new(
            httpClient,
            Microsoft.Extensions.Options.Options.Create(options),
            logger,
            retryDelay);
        return (client, handler, retryDelay, logger);
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, string content) =>
        new(statusCode)
        {
            Content = new StringContent(content, Encoding.UTF8, "application/json"),
        };

    private static string ValidModerationJson(
        string commentId,
        string action = "KEEP",
        string recommendedAction = "KEEP") =>
        $$"""
        {
          "comment_id": "{{commentId}}",
          "model_version": "phobert-v2-mod-0.3.1-dual-sarcasm",
          "action": "{{action}}",
          "recommended_action": "{{recommendedAction}}",
          "is_violation": false,
          "auto_hide": false,
          "notify_admin": false,
          "violation_score": 0.05,
          "predicted_label": "CLEAN",
          "calibrated_probs": { "CLEAN": 0.95, "OFFENSIVE": 0.03, "HATE": 0.02 },
          "trigger_layer": "phobert_onnx+lexical_ensemble",
          "reason": "Clean comment (score=0.050 < 0.28).",
          "latency_ms": 9.8,
          "sentiment": "NEUTRAL",
          "negative_score": 0.04,
          "sentiment_probs": { "NEGATIVE": 0.04, "POSITIVE": 0.16, "NEUTRAL": 0.80 },
          "toxic_attitude_score": 0.02,
          "constructive_score": 0.50,
          "attitude_flag": false
        }
        """;
}
