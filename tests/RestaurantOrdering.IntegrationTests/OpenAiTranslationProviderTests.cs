using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;
using RestaurantOrdering.Infrastructure.Translation;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed class OpenAiTranslationProviderTests
{
    [Theory]
    [InlineData("ar", "en", "شاورما دجاج", "Chicken shawarma")]
    [InlineData("ar", "de", "شاورما دجاج", "Hähnchen-Schawarma")]
    [InlineData("de", "en", "Linsensuppe", "Lentil soup")]
    public async Task SendsContextAndIndependentlyAssessesStructuredTranslation(
        string source, string target, string original, string translated)
    {
        var calls = new List<JsonElement>();
        var ledger = new RecordingLedger();
        using var handler = new Stub(async (message, cancellationToken) =>
        {
            message.RequestUri!.Should().Be("https://api.openai.com/v1/responses");
            message.Headers.Authorization!.Scheme.Should().Be("Bearer");
            var body = await message.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            calls.Add(body);
            message.Headers.GetValues("X-Client-Request-Id").Single()
                .Should().Be(ledger.Begun.Keys.Last().ToString("N"));
            return calls.Count == 1 ? Answer(new { targetLocale = target, name = translated, description = (string?)null, address = (string?)null })
                : Answer(new { targetLocale = target, decision = "verified", keepSourceName = false });
        });

        var request = Request(source, target, original);
        var result = await Provider(handler, ledger: ledger).TranslateAsync(request, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.TranslatedFields!.Name.Should().Be(translated);
        result.Assessment!.Outcome.Should().Be(TranslationAssessmentOutcome.Verified);
        calls.Should().HaveCount(2);
        ledger.Begun.Values.Select(row => row.Category).Should()
            .Equal(AiOperationCategory.Translation, AiOperationCategory.SemanticEvaluation);
        ledger.Begun.Values.Should().OnlyContain(row => row.Attempt == request.Attempt);
        ledger.Finished.Values.Should().OnlyContain(row => row.Outcome == AiOperationOutcome.Succeeded && row.Usage.Total == 110);

        var data = JsonSerializer.Deserialize<JsonElement>(calls[0].GetProperty("input").GetString()!);
        data.GetProperty("sourceLocale").GetString().Should().Be(source);
        data.GetProperty("targetLocale").GetString().Should().Be(target);
        var context = data.GetProperty("context");
        context.GetProperty("entityType").GetString().Should().Be("MenuItem");
        context.GetProperty("restaurantName").GetString().Should().Be("Test Kitchen");
        context.GetProperty("parentCategoryName").GetString().Should().Be("Synthetic category");
        context.GetProperty("sizeLabels")[0].GetString().Should().Be("Regular");
        context.TryGetProperty("cuisine", out _).Should().BeFalse();
        data.GetRawText().Should().NotContain("IdempotencyKey");
        calls[0].GetProperty("store").GetBoolean().Should().BeFalse();
        calls[0].GetProperty("model").GetString().Should().Be("test-configured-model");
        calls[0].GetProperty("text").GetProperty("format").GetProperty("strict").GetBoolean().Should().BeTrue();
        calls[1].GetProperty("input").GetString().Should().NotContain("Test Kitchen");
        calls[1].GetProperty("instructions").GetString().Should().Contain("Independently compare");
    }

    [Theory]
    [InlineData("bad", TranslationReason.OutputInvalid)]
    [InlineData("missing", TranslationReason.OutputInvalid)]
    [InlineData("extra", TranslationReason.OutputInvalid)]
    [InlineData("duplicate", TranslationReason.OutputInvalid)]
    [InlineData("long", TranslationReason.OutputInvalid)]
    [InlineData("required", TranslationReason.OutputInvalid)]
    [InlineData("wrong-locale", TranslationReason.LocaleMismatch)]
    [InlineData("markup", TranslationReason.UnsafeText)]
    [InlineData("refusal", TranslationReason.OutputInvalid)]
    public async Task BlocksInvalidProviderOutputBeforeAssessment(string scenario, string expected)
    {
        using var handler = new Stub((_, _) => Task.FromResult(scenario switch
        {
            "bad" => WrapCandidate("invalid JSON"),
            "missing" => Answer(new { targetLocale = "en", name = "Dish", description = (string?)null }),
            "extra" => Answer(new { targetLocale = "en", name = "Dish", description = (string?)null, address = (string?)null, instruction = "invalid" }),
            "duplicate" => WrapCandidate("""
                {"targetLocale":"en","name":"Dish","name":"Injected value","description":null,"address":null}
                """),
            "long" => Answer(new { targetLocale = "en", name = new string('x', 151), description = (string?)null, address = (string?)null }),
            "required" => Answer(new { targetLocale = "en", name = "", description = (string?)null, address = (string?)null }),
            "wrong-locale" => Answer(new { targetLocale = "de", name = "Suppe", description = (string?)null, address = (string?)null }),
            "markup" => Answer(new { targetLocale = "en", name = "&lt;script&gt;", description = (string?)null, address = (string?)null }),
            _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    status = "completed", output = new[] { new { type = "message", role = "assistant",
                        content = new[] { new { type = "refusal", refusal = "synthetic" } } } }
                })
            }
        }));

        var result = await Provider(handler).TranslateAsync(Request("ar", "en", "صنف"), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.IsRetryable.Should().BeFalse();
        result.ErrorCode.Should().Be(expected);
        handler.Calls.Should().Be(1);
    }

    [Theory]
    [InlineData(429, "PROVIDER_THROTTLED", true)]
    [InlineData(401, "PROVIDER_UNAUTHORIZED", false)]
    [InlineData(503, "PROVIDER_FAILURE", true)]
    public async Task ClassifiesHttpErrorsAndBoundsRetry(int status, string code, bool retryable)
    {
        using var handler = new Stub((_, _) =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)status) { Content = JsonContent.Create(new { }) };
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(40));
            return Task.FromResult(response);
        });

        var result = await Provider(handler).TranslateAsync(Request("ar", "en", "صنف"), CancellationToken.None);
        result.ErrorCode.Should().Be(code);
        result.IsRetryable.Should().Be(retryable);
        result.RetryAfter.Should().Be(retryable ? TimeSpan.FromSeconds(40) : null);
        result.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task ThrottledAssessmentReturnsRetryAfterToExistingQueue()
    {
        var count = 0;
        using var handler = new Stub((_, _) =>
        {
            if (++count == 1)
            {
                return Task.FromResult(Answer(new { targetLocale = "en", name = "Soup", description = (string?)null, address = (string?)null }));
            }
            var throttled = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = JsonContent.Create(new { }) };
            throttled.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(1));
            return Task.FromResult(throttled);
        });

        var result = await Provider(handler).TranslateAsync(Request("ar", "en", "شوربة"), CancellationToken.None);
        result.IsSuccess.Should().BeFalse();
        result.IsRetryable.Should().BeTrue();
        result.RetryAfter.Should().Be(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task TimesOutAndDoesNotStartNetworkWithMissingConfiguration()
    {
        var ledger = new RecordingLedger();
        using var handler = new Stub(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException();
        });

        var missing = await Provider(handler, apiKey: "").TranslateAsync(Request("ar", "en", "صنف"), CancellationToken.None);
        missing.ErrorCode.Should().Be("PROVIDER_NOT_CONFIGURED");
        handler.Calls.Should().Be(0);

        var timeout = await Provider(handler, timeout: 1, ledger: ledger).TranslateAsync(Request("ar", "en", "صنف"), CancellationToken.None);
        timeout.ErrorCode.Should().Be("PROVIDER_TIMEOUT");
        timeout.IsRetryable.Should().BeTrue();
        var finished = ledger.Finished.Values.Single();
        finished.Outcome.Should().Be(AiOperationOutcome.TimedOut);
        finished.Usage.Total.Should().BeNull();
    }

    private static OpenAiTranslationProvider Provider(Stub handler, string apiKey = "test-only", int timeout = 5,
        RecordingLedger? ledger = null) =>
        new(new ClientFactory(handler), Options.Create(new OpenAiTranslationOptions
        {
            ApiKey = apiKey, Model = "test-configured-model", TimeoutSeconds = timeout
        }), ledger ?? new RecordingLedger());

    private static TranslationProviderRequest Request(string source, string target, string original) =>
        new(source, target, new(original), "synthetic-translation",
            new TranslationContext(TranslatableEntityType.MenuItem, "Test Kitchen", "Synthetic category", ["Regular"]),
            new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "test-worker", DateTime.UtcNow));

    private static HttpResponseMessage Answer<T>(T payload) => WrapCandidate(JsonSerializer.Serialize(payload));

    private static HttpResponseMessage WrapCandidate(string json) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new
        {
            usage = new { input_tokens = 100, output_tokens = 10, total_tokens = 110,
                input_tokens_details = new { cached_tokens = 20, cache_write_tokens = 0 } },
            status = "completed", output = new[] { new { type = "message", role = "assistant",
                content = new[] { new { type = "output_text", text = json } } } }
        })
    };

    private sealed class RecordingLedger : IAiTranslationUsageLedger
    {
        public Dictionary<Guid, (TranslationProviderAttempt Attempt, AiOperationCategory Category)> Begun { get; } = [];
        public Dictionary<Guid, (AiOperationOutcome Outcome, OpenAiUsageMetadata Usage)> Finished { get; } = [];

        public Task<bool> BeginAsync(Guid operationId, TranslationProviderAttempt attempt,
            AiOperationCategory category, string model, CancellationToken cancellationToken)
        {
            Begun.Add(operationId, (attempt, category));
            return Task.FromResult(true);
        }

        public Task<bool> MarkDispatchAsync(Guid operationId, TranslationProviderAttempt attempt, CancellationToken cancellationToken) =>
            Task.FromResult(Begun.TryGetValue(operationId, out var recorded) && recorded.Attempt == attempt);

        public Task FinishAsync(Guid operationId, TranslationProviderAttempt attempt, AiOperationOutcome outcome,
            OpenAiUsageMetadata usage, CancellationToken cancellationToken)
        {
            Finished.Add(operationId, (outcome, usage));
            return Task.CompletedTask;
        }
    }

    private sealed class Stub(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handle) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return handle(request, cancellationToken);
        }
    }

    private sealed class ClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false)
        {
            BaseAddress = new Uri("https://api.openai.com/")
        };
    }
}
