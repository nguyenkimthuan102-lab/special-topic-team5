using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using BrainMemo.AI.Infrastructure.Persistence;
using BrainMemo.Course.Contracts;
using BrainMemo.Course.Contracts.Dtos;
using BrainMemo.Course.Contracts.Enums;
using BrainMemo.Discovery.Infrastructure.Persistence;
using BrainMemo.Identity.Contracts;
using BrainMemo.Learning.Infrastructure.Persistence;
using BrainMemo.Moderation.Infrastructure.Persistence;
using BrainMemo.Notification.Infrastructure.Persistence;
using BrainMemo.Profile.Contracts;
using BrainMemo.Profile.Contracts.Dtos;
using BrainMemo.SharedKernel.Pagination;
using BrainMemo.SharedKernel.Results;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Xunit;
using Xunit.Abstractions;

namespace WebApi.Tests.Moderation;

/// <summary>
/// Full HTTP pipeline end-to-end verification of Comment Creation -> PhoBERT AI Moderation
/// -> Scan Log Persistence -> Admin Moderation Queue -> Admin Resolve &amp; Authorization.
/// Covers both deterministic fault-injection scenarios (down, 401, 500, malformed JSON, timeout)
/// and live end-to-end inference against a real running PhoBERT ONNX AI Service.
/// </summary>
public sealed class CommentModerationEndToEndTests(ITestOutputHelper output)
{
    private const string TestSigningKey = "brainmemo-phobert-e2e-signing-key-2026-32bytes";

    private static readonly Guid CourseId = Guid.Parse("01960000-0000-7000-8000-100000000001");
    private static readonly Guid InstructorId = Guid.Parse("01960000-0000-7000-8000-200000000001");
    private static readonly Guid LearnerId = Guid.Parse("01960000-0000-7000-8000-300000000001");
    private static readonly Guid AdminId = Guid.Parse("01960000-0000-7000-8000-400000000001");

    // =========================================================================
    // SCENARIO 3: AI Service down / unreachable -> comment saved, NOT marked safe
    // =========================================================================
    [Fact]
    public async Task Scenario3_AiServiceUnavailable_PreservesComment_AndMarksScanPendingRetryNeverSafe()
    {
        int unusedPort = GetFreeTcpPort();
        await using ModerationE2EFactory factory = new(
            phoBertBaseUrl: $"http://127.0.0.1:{unusedPort}",
            phoBertApiKey: "test-key",
            maxRetries: 0,
            timeoutSeconds: 5);

        using HttpClient learnerClient = CreateAuthenticatedClient(factory, LearnerId, "LEARNER");
        using HttpClient adminClient = CreateAuthenticatedClient(factory, AdminId, "ADMIN");

        HttpResponseMessage createResp = await learnerClient.PostAsJsonAsync(
            $"/api/v1/courses/{CourseId}/comments",
            new { content = "Bình luận gửi khi AI Service đang tắt" });

        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        using JsonDocument createdDoc = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync());
        Guid commentId = createdDoc.RootElement.GetProperty("id").GetGuid();

        // Comment MUST remain persisted and visible
        HttpResponseMessage listResp = await learnerClient.GetAsync($"/api/v1/courses/{CourseId}/comments");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        string listBody = await listResp.Content.ReadAsStringAsync();
        Assert.Contains(commentId.ToString(), listBody, StringComparison.OrdinalIgnoreCase);

        // Scan log MUST record PENDING_RETRY (NetworkError) and NEVER KEEP/safe
        HttpResponseMessage scanResp = await adminClient.GetAsync($"/api/v1/admin/ai/moderation-scans/comments/{commentId}");
        Assert.Equal(HttpStatusCode.OK, scanResp.StatusCode);
        using JsonDocument scanDoc = JsonDocument.Parse(await scanResp.Content.ReadAsStringAsync());
        Assert.Equal("PENDING_RETRY", scanDoc.RootElement.GetProperty("status").GetString());
        Assert.Equal("NetworkError", scanDoc.RootElement.GetProperty("failureKind").GetString());
        Assert.Equal(JsonValueKind.Null, scanDoc.RootElement.GetProperty("recommendedAction").ValueKind);
        Assert.False(scanDoc.RootElement.GetProperty("flagged").GetBoolean());
        Assert.True(scanDoc.RootElement.GetProperty("nextRetryAt").ValueKind != JsonValueKind.Null);
    }

    // =========================================================================
    // SCENARIO 4: Wrong API key -> 401 categorized clearly, ZERO blind retries
    // =========================================================================
    [Fact]
    public async Task Scenario4_WrongApiKey_CategorizesUnauthorized_NoBlindRetry_PreservesComment()
    {
        await using LocalStubAiServer stubAi = new((_, _) => (401, """{"detail":"Invalid or missing internal API key."}"""));
        await using ModerationE2EFactory factory = new(
            phoBertBaseUrl: stubAi.BaseUrl,
            phoBertApiKey: "wrong-internal-api-key",
            maxRetries: 2,
            timeoutSeconds: 3);

        using HttpClient learnerClient = CreateAuthenticatedClient(factory, LearnerId, "LEARNER");
        using HttpClient adminClient = CreateAuthenticatedClient(factory, AdminId, "ADMIN");

        HttpResponseMessage createResp = await learnerClient.PostAsJsonAsync(
            $"/api/v1/courses/{CourseId}/comments",
            new { content = "Bình luận test sai API key" });

        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        using JsonDocument createdDoc = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync());
        Guid commentId = createdDoc.RootElement.GetProperty("id").GetGuid();

        // Must NOT retry HTTP 401!
        Assert.Equal(1, stubAi.RequestCount);

        HttpResponseMessage scanResp = await adminClient.GetAsync($"/api/v1/admin/ai/moderation-scans/comments/{commentId}");
        Assert.Equal(HttpStatusCode.OK, scanResp.StatusCode);
        using JsonDocument scanDoc = JsonDocument.Parse(await scanResp.Content.ReadAsStringAsync());
        Assert.Equal("FAILED", scanDoc.RootElement.GetProperty("status").GetString());
        Assert.Equal("Unauthorized", scanDoc.RootElement.GetProperty("failureKind").GetString());
        Assert.Equal(1, scanDoc.RootElement.GetProperty("attemptCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, scanDoc.RootElement.GetProperty("nextRetryAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, scanDoc.RootElement.GetProperty("recommendedAction").ValueKind);
    }

    // =========================================================================
    // SCENARIO 5: AI Service returns HTTP 500 and malformed JSON -> safe handling
    // =========================================================================
    [Fact]
    public async Task Scenario5_AiServerErrors_Http500AndInvalidJson_HandledSafely_NeverMarkedSafe()
    {
        // 5a. HTTP 500 -> transient (retries bounded by PhoBertHttpClient, then PENDING_RETRY)
        await using LocalStubAiServer server500 = new((_, _) => (500, """{"detail":"internal error"}"""));
        await using ModerationE2EFactory factory500 = new(
            phoBertBaseUrl: server500.BaseUrl,
            phoBertApiKey: "valid-key",
            maxRetries: 1,
            timeoutSeconds: 3);

        using HttpClient learner500 = CreateAuthenticatedClient(factory500, LearnerId, "LEARNER");
        using HttpClient admin500 = CreateAuthenticatedClient(factory500, AdminId, "ADMIN");

        HttpResponseMessage resp500 = await learner500.PostAsJsonAsync(
            $"/api/v1/courses/{CourseId}/comments",
            new { content = "Bình luận khi AI trả 500" });
        Assert.Equal(HttpStatusCode.Created, resp500.StatusCode);
        Guid c500 = JsonDocument.Parse(await resp500.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();

        Assert.Equal(2, server500.RequestCount); // 1 initial + 1 transient retry

        using JsonDocument scan500 = JsonDocument.Parse(
            await (await admin500.GetAsync($"/api/v1/admin/ai/moderation-scans/comments/{c500}")).Content.ReadAsStringAsync());
        Assert.Equal("PENDING_RETRY", scan500.RootElement.GetProperty("status").GetString());
        Assert.Equal("ServerError", scan500.RootElement.GetProperty("failureKind").GetString());
        Assert.Equal(JsonValueKind.Null, scan500.RootElement.GetProperty("recommendedAction").ValueKind);

        // 5b. Invalid JSON -> non-transient (0 retries, FAILED)
        await using LocalStubAiServer serverBadJson = new((_, _) => (200, "not-valid-json{{{"));
        await using ModerationE2EFactory factoryBadJson = new(
            phoBertBaseUrl: serverBadJson.BaseUrl,
            phoBertApiKey: "valid-key",
            maxRetries: 2,
            timeoutSeconds: 3);

        using HttpClient learnerBad = CreateAuthenticatedClient(factoryBadJson, LearnerId, "LEARNER");
        using HttpClient adminBad = CreateAuthenticatedClient(factoryBadJson, AdminId, "ADMIN");

        HttpResponseMessage respBad = await learnerBad.PostAsJsonAsync(
            $"/api/v1/courses/{CourseId}/comments",
            new { content = "Bình luận khi AI trả JSON hỏng" });
        Assert.Equal(HttpStatusCode.Created, respBad.StatusCode);
        Guid cBad = JsonDocument.Parse(await respBad.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();

        Assert.Equal(1, serverBadJson.RequestCount); // Zero retries on contract violation

        using JsonDocument scanBad = JsonDocument.Parse(
            await (await adminBad.GetAsync($"/api/v1/admin/ai/moderation-scans/comments/{cBad}")).Content.ReadAsStringAsync());
        Assert.Equal("FAILED", scanBad.RootElement.GetProperty("status").GetString());
        Assert.Equal("InvalidJson", scanBad.RootElement.GetProperty("failureKind").GetString());
        Assert.Equal(JsonValueKind.Null, scanBad.RootElement.GetProperty("recommendedAction").ValueKind);
    }

    // =========================================================================
    // SCENARIO 6: Timeout -> comment preserved, scan marked PENDING_RETRY (Timeout)
    // =========================================================================
    [Fact]
    public async Task Scenario6_AiServiceTimeout_PreservesComment_AndMarksScanPendingRetryTimeout()
    {
        await using LocalStubAiServer slowServer = new((_, _) =>
        {
            Thread.Sleep(2500);
            return (200, "{}");
        });

        await using ModerationE2EFactory factory = new(
            phoBertBaseUrl: slowServer.BaseUrl,
            phoBertApiKey: "valid-key",
            maxRetries: 0,
            timeoutSeconds: 1);

        using HttpClient learnerClient = CreateAuthenticatedClient(factory, LearnerId, "LEARNER");
        using HttpClient adminClient = CreateAuthenticatedClient(factory, AdminId, "ADMIN");

        HttpResponseMessage createResp = await learnerClient.PostAsJsonAsync(
            $"/api/v1/courses/{CourseId}/comments",
            new { content = "Bình luận test timeout AI Service" });

        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        Guid commentId = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();

        HttpResponseMessage scanResp = await adminClient.GetAsync($"/api/v1/admin/ai/moderation-scans/comments/{commentId}");
        Assert.Equal(HttpStatusCode.OK, scanResp.StatusCode);
        using JsonDocument scanDoc = JsonDocument.Parse(await scanResp.Content.ReadAsStringAsync());
        Assert.Equal("PENDING_RETRY", scanDoc.RootElement.GetProperty("status").GetString());
        Assert.Equal("Timeout", scanDoc.RootElement.GetProperty("failureKind").GetString());
        Assert.Equal(JsonValueKind.Null, scanDoc.RootElement.GetProperty("recommendedAction").ValueKind);
    }

    // =========================================================================
    // SCENARIO 8 (Authorization guard): Anonymous 401, Non-Admin 403
    // =========================================================================
    [Fact]
    public async Task AdminModerationEndpoints_EnforceAuthenticationAndAdminAuthorization()
    {
        int unusedPort = GetFreeTcpPort();
        await using ModerationE2EFactory factory = new(
            phoBertBaseUrl: $"http://127.0.0.1:{unusedPort}",
            phoBertApiKey: "test-key",
            maxRetries: 0,
            timeoutSeconds: 5);

        using HttpClient anon = factory.CreateClient();
        using HttpClient learner = CreateAuthenticatedClient(factory, LearnerId, "LEARNER");
        using HttpClient admin = CreateAuthenticatedClient(factory, AdminId, "ADMIN");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/v1/admin/reports")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/v1/admin/ai/moderation-scans")).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await learner.GetAsync("/api/v1/admin/reports")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await learner.GetAsync("/api/v1/admin/ai/moderation-scans")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/v1/admin/reports")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/v1/admin/ai/moderation-scans")).StatusCode);
    }

    // =========================================================================
    // LIVE E2E AGAINST REAL RUNNING PHOBERT ONNX AI SERVICE:
    // Scenarios 1, 2, 4 (live), 7 (consecutive), 8 (admin inspect & resolve)
    // =========================================================================
    [Fact]
    [Trait("Category", "LivePhoBert")]
    public async Task LivePhoBert_FullEndToEnd_Scenarios1_2_4_7_8()
    {
        string? liveUrl = Environment.GetEnvironmentVariable("PHOBERT_LIVE_BASE_URL");
        string? liveKey = Environment.GetEnvironmentVariable("PHOBERT_LIVE_API_KEY");
        if (string.IsNullOrWhiteSpace(liveUrl) || string.IsNullOrWhiteSpace(liveKey))
        {
            output.WriteLine("Skipped LivePhoBert E2E: PHOBERT_LIVE_BASE_URL / PHOBERT_LIVE_API_KEY not set.");
            return;
        }

        await using ModerationE2EFactory factory = new(
            phoBertBaseUrl: liveUrl,
            phoBertApiKey: liveKey,
            maxRetries: 1,
            timeoutSeconds: 15);

        using HttpClient anonClient = factory.CreateClient();
        using HttpClient learnerClient = CreateAuthenticatedClient(factory, LearnerId, "LEARNER");
        using HttpClient adminClient = CreateAuthenticatedClient(factory, AdminId, "ADMIN");

        // 0. Live readiness check proves Backend reaches REAL PhoBERT model bundle
        HttpResponseMessage readyResp = await anonClient.GetAsync("/health/ready");
        string readyBody = await readyResp.Content.ReadAsStringAsync();
        output.WriteLine($"[LIVE READY] HTTP {(int)readyResp.StatusCode}: {readyBody}");
        Assert.Equal(HttpStatusCode.OK, readyResp.StatusCode);
        Assert.Contains("phobert-v2-mod-0.3.1-dual-sarcasm", readyBody, StringComparison.Ordinal);
        Assert.DoesNotContain(liveKey, readyBody, StringComparison.Ordinal);

        // 1. SCENARIO 1: Normal clean comment -> saved + KEEP + NO moderation report
        HttpResponseMessage cleanResp = await learnerClient.PostAsJsonAsync(
            $"/api/v1/courses/{CourseId}/comments",
            new { content = "Bài giảng này rất dễ hiểu và chi tiết, cảm ơn giảng viên nhiều ạ!" });
        Assert.Equal(HttpStatusCode.Created, cleanResp.StatusCode);
        Guid cleanCommentId = JsonDocument.Parse(await cleanResp.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();

        using JsonDocument cleanScan = JsonDocument.Parse(
            await (await adminClient.GetAsync($"/api/v1/admin/ai/moderation-scans/comments/{cleanCommentId}")).Content.ReadAsStringAsync());
        output.WriteLine($"[SCENARIO 1 CLEAN] {cleanScan.RootElement}");
        Assert.Equal("COMPLETED", cleanScan.RootElement.GetProperty("status").GetString());
        Assert.Equal("KEEP", cleanScan.RootElement.GetProperty("recommendedAction").GetString());
        Assert.False(cleanScan.RootElement.GetProperty("flagged").GetBoolean());
        Assert.Equal(JsonValueKind.Null, cleanScan.RootElement.GetProperty("moderationReportId").ValueKind);

        // 2. SCENARIO 2: Violating comments (unaccented toxic, sarcasm/attitude, severe hard-block)
        var violatingCases = new[]
        {
            (Name: "unaccented_toxic", Text: "may bi ngu a, noi chuyen vo duyen vkl", ExpectedAction: "REPORT_ADMIN"),
            (Name: "sarcasm_attitude", Text: "dễ thế mà cũng kêu", ExpectedAction: "REPORT_ADMIN"),
            (Name: "severe_hardblock", Text: "Địt mẹ thằng óc chó này, cút khỏi lớp đi!", ExpectedAction: "AUTO_HIDE_NO_ADMIN"),
        };

        List<(string Name, Guid CommentId, Guid ReportId)> flaggedItems = [];
        foreach (var testCase in violatingCases)
        {
            HttpResponseMessage resp = await learnerClient.PostAsJsonAsync(
                $"/api/v1/courses/{CourseId}/comments",
                new { content = testCase.Text });
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            Guid commentId = JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();

            using JsonDocument scan = JsonDocument.Parse(
                await (await adminClient.GetAsync($"/api/v1/admin/ai/moderation-scans/comments/{commentId}")).Content.ReadAsStringAsync());
            output.WriteLine($"[SCENARIO 2 {testCase.Name}] {scan.RootElement}");

            Assert.Equal("COMPLETED", scan.RootElement.GetProperty("status").GetString());
            Assert.Equal(testCase.ExpectedAction, scan.RootElement.GetProperty("recommendedAction").GetString());
            Assert.True(scan.RootElement.GetProperty("flagged").GetBoolean());
            Guid reportId = scan.RootElement.GetProperty("moderationReportId").GetGuid();
            Assert.NotEqual(Guid.Empty, reportId);
            flaggedItems.Add((testCase.Name, commentId, reportId));
        }

        // Verify NONE of the flagged comments (not even AUTO_HIDE_NO_ADMIN) were auto-deleted before Admin decision!
        string commentsBeforeAdmin = await (await learnerClient.GetAsync($"/api/v1/courses/{CourseId}/comments?pageSize=50")).Content.ReadAsStringAsync();
        foreach (var item in flaggedItems)
        {
            Assert.Contains(item.CommentId.ToString(), commentsBeforeAdmin, StringComparison.OrdinalIgnoreCase);
        }

        // 3. SCENARIO 7: 5 consecutive comments -> stable, no duplicates, no dropped data
        string[] consecutiveTexts =
        [
            "Cho mình hỏi ở chương 2 dùng thuật toán nào ạ?",
            "Khóa học này trình bày rất rõ ràng.",
            "Con chó nhà mình hôm nay cũng ốm giống trong video, thương quá.",
            "Sản phẩm hơi chậm một chút nhưng nhìn chung ổn, mong cải thiện thêm.",
            "Trình độ kiểu này chắc cháu tiểu học cũng làm được, đúng là vô dụng mà cứ thích lên mặt.",
        ];
        List<Guid> consecutiveCommentIds = [];
        foreach (string text in consecutiveTexts)
        {
            HttpResponseMessage r = await learnerClient.PostAsJsonAsync(
                $"/api/v1/courses/{CourseId}/comments",
                new { content = text });
            Assert.Equal(HttpStatusCode.Created, r.StatusCode);
            consecutiveCommentIds.Add(JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid());
        }

        using JsonDocument allScans = JsonDocument.Parse(
            await (await adminClient.GetAsync($"/api/v1/admin/ai/moderation-scans?courseId={CourseId}&pageSize=50")).Content.ReadAsStringAsync());
        int totalScans = allScans.RootElement.GetProperty("totalItems").GetInt32();
        output.WriteLine($"[SCENARIO 7 CONSECUTIVE] Total scan logs recorded: {totalScans}");
        Assert.Equal(1 + violatingCases.Length + consecutiveTexts.Length, totalScans); // 9 exact scans

        // 4. SCENARIO 8: Admin views AI reports queue, inspects target content, resolves with COMMENT_DELETE & REJECTED
        HttpResponseMessage reportsResp = await adminClient.GetAsync("/api/v1/admin/reports?status=PENDING&source=AI&targetType=COMMENT&pageSize=50");
        Assert.Equal(HttpStatusCode.OK, reportsResp.StatusCode);
        string reportsJson = await reportsResp.Content.ReadAsStringAsync();
        output.WriteLine($"[SCENARIO 8 PENDING AI REPORTS] {reportsJson}");
        using JsonDocument reportsDoc = JsonDocument.Parse(reportsJson);
        Assert.True(reportsDoc.RootElement.GetProperty("items").GetArrayLength() >= 4); // 3 violating + 1 veiled attack

        // Inspect target content of severe flagged comment
        var severeItem = flaggedItems.Single(x => x.Name == "severe_hardblock");
        HttpResponseMessage targetResp = await adminClient.GetAsync($"/api/v1/admin/reports/{severeItem.ReportId}/target-content");
        Assert.Equal(HttpStatusCode.OK, targetResp.StatusCode);
        string targetBody = await targetResp.Content.ReadAsStringAsync();
        Assert.Contains(severeItem.CommentId.ToString(), targetBody, StringComparison.OrdinalIgnoreCase);

        // Admin ACCEPTS severe report and applies COMMENT_DELETE sanction
        HttpResponseMessage acceptResp = await adminClient.PostAsJsonAsync(
            $"/api/v1/admin/reports/{severeItem.ReportId}/resolve",
            new
            {
                decision = "ACCEPTED",
                reason = "Xác nhận bình luận chứa ngôn từ xúc phạm nặng theo đề xuất AI.",
                sanctions = new[]
                {
                    new
                    {
                        sanctionType = "COMMENT_DELETE",
                        targetId = severeItem.CommentId,
                        reason = "Xóa bình luận vi phạm quy tắc cộng đồng",
                    }
                }
            });
        Assert.Equal(HttpStatusCode.OK, acceptResp.StatusCode);
        using JsonDocument acceptedDoc = JsonDocument.Parse(await acceptResp.Content.ReadAsStringAsync());
        Assert.Equal("ACCEPTED", acceptedDoc.RootElement.GetProperty("status").GetString());

        // NOW the comment IS soft-deleted and no longer returned in public comment listing!
        string commentsAfterAdmin = await (await learnerClient.GetAsync($"/api/v1/courses/{CourseId}/comments?pageSize=50")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(severeItem.CommentId.ToString(), commentsAfterAdmin, StringComparison.OrdinalIgnoreCase);

        // Admin REJECTS another AI report -> comment remains visible
        var sarcasmItem = flaggedItems.Single(x => x.Name == "sarcasm_attitude");
        HttpResponseMessage rejectResp = await adminClient.PostAsJsonAsync(
            $"/api/v1/admin/reports/{sarcasmItem.ReportId}/resolve",
            new
            {
                decision = "REJECTED",
                reason = "Admin xem xét ngữ cảnh và giữ lại bình luận.",
            });
        Assert.Equal(HttpStatusCode.OK, rejectResp.StatusCode);
        Assert.Contains(sarcasmItem.CommentId.ToString(), commentsAfterAdmin, StringComparison.OrdinalIgnoreCase);

        // Audit logs captured admin actions
        HttpResponseMessage auditResp = await adminClient.GetAsync("/api/v1/admin/audit-logs?pageSize=20");
        Assert.Equal(HttpStatusCode.OK, auditResp.StatusCode);
        string auditJson = await auditResp.Content.ReadAsStringAsync();
        Assert.Contains("COMMENTDELETED", auditJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("REPORTACCEPTED", auditJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("REPORTREJECTED", auditJson, StringComparison.OrdinalIgnoreCase);

        // 5. SCENARIO 4 LIVE: Wrong API key against REAL running PhoBERT AI Service -> 401 FAILED, no retry
        await using ModerationE2EFactory wrongKeyFactory = new(
            phoBertBaseUrl: liveUrl,
            phoBertApiKey: "wrong-live-key-99999",
            maxRetries: 2,
            timeoutSeconds: 10);
        using HttpClient badKeyLearner = CreateAuthenticatedClient(wrongKeyFactory, LearnerId, "LEARNER");
        using HttpClient badKeyAdmin = CreateAuthenticatedClient(wrongKeyFactory, AdminId, "ADMIN");

        HttpResponseMessage badKeyCommentResp = await badKeyLearner.PostAsJsonAsync(
            $"/api/v1/courses/{CourseId}/comments",
            new { content = "Bình luận test sai API key với AI Service thật" });
        Assert.Equal(HttpStatusCode.Created, badKeyCommentResp.StatusCode);
        Guid badKeyCommentId = JsonDocument.Parse(await badKeyCommentResp.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();

        using JsonDocument badKeyScan = JsonDocument.Parse(
            await (await badKeyAdmin.GetAsync($"/api/v1/admin/ai/moderation-scans/comments/{badKeyCommentId}")).Content.ReadAsStringAsync());
        output.WriteLine($"[SCENARIO 4 LIVE WRONG KEY] {badKeyScan.RootElement}");
        Assert.Equal("FAILED", badKeyScan.RootElement.GetProperty("status").GetString());
        Assert.Equal("Unauthorized", badKeyScan.RootElement.GetProperty("failureKind").GetString());
        Assert.Equal(1, badKeyScan.RootElement.GetProperty("attemptCount").GetInt32());
    }

    private static HttpClient CreateAuthenticatedClient(WebApplicationFactory<Program> factory, Guid userId, string role)
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateJwt(userId, role));
        return client;
    }

    private static string CreateJwt(Guid userId, string role)
    {
        SymmetricSecurityKey key = new(Encoding.UTF8.GetBytes(TestSigningKey));
        SigningCredentials creds = new(key, SecurityAlgorithms.HmacSha256);

        JwtSecurityToken token = new(
            issuer: "brainmemo-api",
            audience: "brainmemo-web",
            claims:
            [
                new Claim("sub", userId.ToString("D")),
                new Claim("role", role),
                new Claim("account_status", "ACTIVE"),
            ],
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(30),
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static int GetFreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed class ModerationE2EFactory(
        string phoBertBaseUrl,
        string phoBertApiKey,
        int maxRetries,
        int timeoutSeconds) : WebApplicationFactory<Program>
    {
        private readonly string _dbSuffix = Guid.NewGuid().ToString("N");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:Issuer"] = "brainmemo-api",
                    ["Jwt:Audience"] = "brainmemo-web",
                    ["Jwt:SigningKey"] = TestSigningKey,
                    ["Cors:AllowedOrigins"] = "http://localhost:5173",
                    ["Outbox:Enabled"] = "false",
                    ["Notification:RetryWorkerEnabled"] = "false",
                    ["AiModeration:Enabled"] = "true",
                    ["AiModeration:RetryWorkerEnabled"] = "false",
                    ["AiModeration:MaxScanAttempts"] = "3",
                    ["AiModeration:RetryBaseDelaySeconds"] = "10",
                    ["PhoBert:Enabled"] = "true",
                    ["PhoBert:BaseUrl"] = phoBertBaseUrl,
                    ["PhoBert:InternalApiKey"] = phoBertApiKey,
                    ["PhoBert:TimeoutSeconds"] = timeoutSeconds.ToString(),
                    ["PhoBert:MaxRetries"] = maxRetries.ToString(),
                    ["PhoBert:RetryBaseDelayMs"] = "10",
                });
            });

            builder.ConfigureServices(services =>
            {
                ReplaceDbContextWithInMemory<LearningDbContext>(services, $"e2e_lrn_{_dbSuffix}");
                ReplaceDbContextWithInMemory<AiDbContext>(services, $"e2e_ai_{_dbSuffix}");
                ReplaceDbContextWithInMemory<ModerationDbContext>(services, $"e2e_mod_{_dbSuffix}");
                ReplaceDbContextWithInMemory<DiscoveryDbContext>(services, $"e2e_dsc_{_dbSuffix}");
                ReplaceDbContextWithInMemory<NotificationDbContext>(services, $"e2e_ntf_{_dbSuffix}");

                services.RemoveAll<ICourseContract>();
                services.AddScoped<ICourseContract>(_ => new StubCourseContract());

                services.RemoveAll<IIdentityContract>();
                services.AddScoped<IIdentityContract>(_ => new StubIdentityContract());

                services.RemoveAll<IProfileContract>();
                services.AddScoped<IProfileContract>(_ => new StubProfileContract());
            });
        }

        private static void ReplaceDbContextWithInMemory<TContext>(IServiceCollection services, string dbName)
            where TContext : DbContext
        {
            ServiceDescriptor[] descriptors = services
                .Where(d => d.ServiceType == typeof(DbContextOptions<TContext>)
                    || d.ServiceType == typeof(TContext)
                    || d.ServiceType.FullName?.Contains($"IDbContextOptionsConfiguration`1[[{typeof(TContext).FullName}", StringComparison.Ordinal) == true)
                .ToArray();

            foreach (ServiceDescriptor d in descriptors)
            {
                services.Remove(d);
            }

            services.AddDbContext<TContext>(options => options.UseInMemoryDatabase(dbName));
        }
    }

    private sealed class StubCourseContract : ICourseContract
    {
        public Result<CourseAccessDto> GetCourseAccess(Guid courseId, Guid? viewerUserId, AccessPurpose purpose = AccessPurpose.Normal) =>
            Result.Success(new CourseAccessDto(
                Exists: true,
                EffectiveState: "ACTIVE",
                AccessMode: "PUBLIC",
                OwnerUserId: InstructorId,
                IsOwner: viewerUserId == InstructorId,
                EnrollmentStatus: "ACTIVE",
                CanViewInfo: true,
                CanReadContent: true,
                CanLearn: true,
                ReasonCode: "OK"));

        public Result<ChapterAccessResult> CheckChapterAccess(Guid courseId, Guid chapterId, Guid? viewerUserId) =>
            Result.Success(new ChapterAccessResult(true, true, "OK"));
        public Result<IReadOnlyList<CourseSummaryDto>> GetCourseSummaries(IReadOnlyList<Guid> courseIds, Guid? viewerUserId) =>
            Result.Success<IReadOnlyList<CourseSummaryDto>>([]);
        public Result<Page<CourseSummaryDto>> ListUserCourses(Guid userId, UserCourseRelation relation, CourseAudience audience, Guid? afterId, int limit) =>
            Result.Success(new Page<CourseSummaryDto>([], null, false));
        public Result<BrainMemo.Course.Contracts.Dtos.ReportTargetDto> ResolveReportTarget(Guid courseId, Guid reporterUserId) =>
            Result.Success(new BrainMemo.Course.Contracts.Dtos.ReportTargetDto(courseId, "Test Course", InstructorId, "PUBLIC", true));
        public Result HideCourse(Guid courseId, Guid sanctionId, Guid actorAdminId) => Result.Success();
        public Result RestoreCourse(Guid courseId, Guid sanctionId, ActorKind actor) => Result.Success();
        public Result<string> PermanentlyDeleteCourse(Guid courseId, Guid actorAdminId) => Result.Success("Test Course");
        public Result<Page<Guid>> ListActiveLearnerIds(Guid courseId, Guid? afterId, int limit) => Result.Success(new Page<Guid>([], null, false));
        public Result<Page<CourseSnapshotDto>> ListCourseSnapshots(Guid? afterId, int limit) => Result.Success(new Page<CourseSnapshotDto>([], null, false));
        public Result<Page<EnrollmentFactDto>> ListEnrollmentFacts(DateTimeOffset? after, int limit) => Result.Success(new Page<EnrollmentFactDto>([], null, false));
        public Result<Page<NominationFactDto>> ListNominationFacts(DateTimeOffset? after, int limit) => Result.Success(new Page<NominationFactDto>([], null, false));
    }

    private sealed class StubIdentityContract : IIdentityContract
    {
        public Task<Result<AccountStatusDto>> GetAccountStatus(Guid userId, CancellationToken ct = default) =>
            Task.FromResult(Result.Success(new AccountStatusDto("ACTIVE", null, null, true)));
        public Task<Result<bool>> IsAdmin(Guid userId, CancellationToken ct = default) =>
            Task.FromResult(Result.Success(userId == AdminId));
        public Task<Result<bool>> IsLastAdmin(Guid userId, CancellationToken ct = default) =>
            Task.FromResult(Result.Success(false));
        public Task<Result<IReadOnlyList<UserSummaryDto>>> GetUserSummary(IReadOnlyList<Guid> userIds, CancellationToken ct = default) =>
            Task.FromResult(Result.Success<IReadOnlyList<UserSummaryDto>>([]));
        public Task<Result<Page<Guid>>> ListActiveUserIds(Guid? afterId, int limit, CancellationToken ct = default) =>
            Task.FromResult(Result.Success(new Page<Guid>([], null, false)));
        public Task<Result<Guid?>> FindUserIdByEmail(string email, CancellationToken ct = default) =>
            Task.FromResult(Result.Success<Guid?>(null));
        public Task<Result> LockAccount(Guid userId, LockType type, DateTimeOffset? until, string reason, Guid sanctionId, Guid actorAdminId, CancellationToken ct = default) =>
            Task.FromResult(Result.Success());
        public Task<Result> UnlockAccount(Guid userId, string reason, Guid actorAdminId, CancellationToken ct = default) =>
            Task.FromResult(Result.Success());
    }

    private sealed class StubProfileContract : IProfileContract
    {
        public Task<Result<PublicProfileDto>> GetPublicProfile(Guid userId, CancellationToken ct = default) =>
            Task.FromResult(Result.Success(new PublicProfileDto(userId, $"User-{userId.ToString()[..6]}", null, null, DateTimeOffset.UtcNow, true)));

        public Task<Result<IReadOnlyList<DisplayInfoDto>>> GetDisplayInfo(IReadOnlyList<Guid> userIds, CancellationToken ct = default) =>
            Task.FromResult(Result.Success<IReadOnlyList<DisplayInfoDto>>(
                userIds.Select(id => new DisplayInfoDto(id, $"User-{id.ToString()[..6]}", null)).ToArray()));
    }

    /// <summary>
    /// Minimal loopback HTTP server for fault-injection scenarios (401, 500, malformed JSON, timeout)
    /// testing real TCP + HttpClient + PhoBertHttpClient serialization/retry/timeout behavior.
    /// </summary>
    private sealed class LocalStubAiServer : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loopTask;
        private int _requestCount;

        public LocalStubAiServer(Func<string, string?, (int StatusCode, string Body)> responder)
        {
            int port = GetFreeTcpPort();
            BaseUrl = $"http://127.0.0.1:{port}";
            _listener.Prefixes.Add(BaseUrl + "/");
            _listener.Start();

            _loopTask = Task.Run(async () =>
            {
                while (!_cts.IsCancellationRequested)
                {
                    HttpListenerContext ctx;
                    try
                    {
                        ctx = await _listener.GetContextAsync().ConfigureAwait(false);
                    }
                    catch
                    {
                        break;
                    }

                    Interlocked.Increment(ref _requestCount);
                    try
                    {
                        string path = ctx.Request.Url?.AbsolutePath ?? "/";
                        string? apiKey = ctx.Request.Headers["X-Internal-Api-Key"];
                        (int statusCode, string body) = responder(path, apiKey);

                        byte[] bytes = Encoding.UTF8.GetBytes(body);
                        ctx.Response.StatusCode = statusCode;
                        ctx.Response.ContentType = "application/json; charset=utf-8";
                        ctx.Response.ContentLength64 = bytes.Length;
                        await ctx.Response.OutputStream.WriteAsync(bytes, _cts.Token).ConfigureAwait(false);
                        ctx.Response.Close();
                    }
                    catch
                    {
                        try { ctx.Response.Abort(); } catch { }
                    }
                }
            });
        }

        public string BaseUrl { get; }
        public int RequestCount => Volatile.Read(ref _requestCount);

        public async ValueTask DisposeAsync()
        {
            await _cts.CancelAsync().ConfigureAwait(false);
            try { _listener.Stop(); } catch { }
            try { _listener.Close(); } catch { }
            try { await _loopTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
            _cts.Dispose();
        }
    }
}
