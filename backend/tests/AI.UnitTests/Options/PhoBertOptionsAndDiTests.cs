using BrainMemo.BuildingBlocks.Abstractions.Ai;
using BrainMemo.BuildingBlocks.Infrastructure.Ai;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace AI.UnitTests.Options;

public sealed class PhoBertOptionsAndDiTests
{
    [Fact]
    public void Validator_ValidOptions_Succeeds()
    {
        PhoBertOptionsValidator validator = new();
        ValidateOptionsResult result = validator.Validate(null, new PhoBertOptions
        {
            Enabled = true,
            BaseUrl = "http://ai-service:8000",
            InternalApiKey = "valid-secret-key",
            TimeoutSeconds = 10,
            MaxRetries = 2,
            RetryBaseDelayMs = 200,
            RequireApiKey = true,
        });

        Assert.True(result.Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-uri")]
    [InlineData("ftp://ai-service:8000")]
    [InlineData("http://user:pass@ai-service:8000")]
    public void Validator_InvalidBaseUrl_FailsWithoutLeakingCredentials(string baseUrl)
    {
        PhoBertOptionsValidator validator = new();
        ValidateOptionsResult result = validator.Validate(null, new PhoBertOptions
        {
            BaseUrl = baseUrl,
            TimeoutSeconds = 10,
            MaxRetries = 2,
            RetryBaseDelayMs = 200,
        });

        Assert.True(result.Failed);
        Assert.DoesNotContain("user:pass", result.FailureMessage ?? string.Empty, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 2, 200)]
    [InlineData(121, 2, 200)]
    [InlineData(10, -1, 200)]
    [InlineData(10, 6, 200)]
    [InlineData(10, 2, -1)]
    [InlineData(10, 2, 10_001)]
    public void Validator_OutOfRangeResilienceSettings_Fails(int timeoutSeconds, int maxRetries, int baseDelayMs)
    {
        PhoBertOptionsValidator validator = new();
        ValidateOptionsResult result = validator.Validate(null, new PhoBertOptions
        {
            BaseUrl = "http://localhost:8000",
            TimeoutSeconds = timeoutSeconds,
            MaxRetries = maxRetries,
            RetryBaseDelayMs = baseDelayMs,
        });

        Assert.True(result.Failed);
    }

    [Fact]
    public void AddPhoBertClient_ProductionWithoutApiKey_FailsValidationOnResolution()
    {
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PhoBert:Enabled"] = "true",
                ["PhoBert:BaseUrl"] = "http://ai-service:8000",
                ["PhoBert:InternalApiKey"] = "",
            })
            .Build();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddPhoBertClient(config, new FakeHostEnvironment("Production"));

        using ServiceProvider sp = services.BuildServiceProvider();

        OptionsValidationException ex = Assert.Throws<OptionsValidationException>(() =>
            sp.GetRequiredService<IOptions<PhoBertOptions>>().Value);

        Assert.Contains("PhoBert:InternalApiKey", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddPhoBertClient_DevelopmentWithoutApiKey_ResolvesIPhoBertClient()
    {
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PhoBert:Enabled"] = "true",
                ["PhoBert:BaseUrl"] = "http://localhost:8000",
                ["PhoBert:InternalApiKey"] = "",
            })
            .Build();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddPhoBertClient(config, new FakeHostEnvironment("Development"));

        using ServiceProvider sp = services.BuildServiceProvider();

        IPhoBertClient client = sp.GetRequiredService<IPhoBertClient>();
        Assert.IsType<PhoBertHttpClient>(client);
    }

    [Fact]
    public void ActionParser_StrictParsing_RejectsUnknownValues()
    {
        Assert.True(PhoBertModerationActionParser.TryParseStrict("KEEP", out PhoBertModerationAction keep));
        Assert.Equal(PhoBertModerationAction.Keep, keep);

        Assert.True(PhoBertModerationActionParser.TryParseStrict("REPORT_ADMIN", out PhoBertModerationAction report));
        Assert.Equal(PhoBertModerationAction.ReportAdmin, report);

        Assert.True(PhoBertModerationActionParser.TryParseStrict("AUTO_HIDE_NO_ADMIN", out PhoBertModerationAction hide));
        Assert.Equal(PhoBertModerationAction.AutoHideNoAdmin, hide);

        Assert.False(PhoBertModerationActionParser.TryParseStrict("keep", out _));
        Assert.False(PhoBertModerationActionParser.TryParseStrict("DELETE", out _));
        Assert.False(PhoBertModerationActionParser.TryParseStrict(null, out _));
        Assert.False(PhoBertModerationActionParser.TryParseStrict(string.Empty, out _));
    }

    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "BrainMemo.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
