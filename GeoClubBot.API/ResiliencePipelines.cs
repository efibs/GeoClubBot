using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using Configuration;
using Infrastructure.OutputAdapters.AI.OpenRouter;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.Telemetry;

namespace GeoClubBot;

internal static class ResiliencePipelines
{
    /// <summary>
    /// Keeps events the pipeline handled itself out of the operator's alert channel.
    ///
    /// Polly reports a timeout at Error and a retry at Warning, and the Discord sink forwards
    /// everything from Warning up — so every slow provider call that was then retried successfully
    /// arrived as a failure someone had to look at, alongside the one line the caller writes when a
    /// call really does fail. Lowered rather than suppressed: the events still reach the telemetry
    /// stream, where flakiness is worth seeing.
    ///
    /// Only the events that describe an attempt the pipeline went on to handle are lowered. A circuit
    /// opening or a request the limiter turned away is left where it is: neither was handled, and both
    /// mean something the operator has to know.
    /// </summary>
    public static IServiceCollection AddResilienceTelemetryDefaults(this IServiceCollection services) =>
        services.Configure<TelemetryOptions>(options =>
            options.SeverityProvider = arguments => arguments.Event.EventName switch
            {
                "OnTimeout" or "OnRetry" or "ExecutionAttempt" => ResilienceEventSeverity.Information,
                _ => arguments.Event.Severity
            });

    public static void AddGeoGuessrApiResiliencePipeline(ResiliencePipelineBuilder<HttpResponseMessage> builder)
    {
        // Configure a token bucket rate limiter that WAITS, not throws
        var rateLimiter = new TokenBucketRateLimiter(new TokenBucketRateLimiterOptions
        {
            TokenLimit = 10,                   // up to 10 requests per second
            TokensPerPeriod = 10,              // refill 10 per period
            ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            QueueLimit = 100,                  // allow waiting for up to 100 queued requests
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        });

        // Define the retry strategy (exponential backoff)
        var retryStrategy = new HttpRetryStrategyOptions
        {
            MaxRetryAttempts = 3,
            Delay = TimeSpan.FromSeconds(1),
            BackoffType = DelayBackoffType.Exponential
        };

        // Define the circuit breaker
        var circuitBreakerStrategy = new HttpCircuitBreakerStrategyOptions
        {
            FailureRatio = 0.5,                    // trip if >=50% of samples fail
            SamplingDuration = TimeSpan.FromSeconds(30),
            MinimumThroughput = 10,                // need at least 10 samples before evaluation
            BreakDuration = TimeSpan.FromMinutes(5)
        };

        // Combine them into a pipeline
        builder
            .AddRateLimiter(rateLimiter)   // waits automatically if limit reached
            .AddRetry(retryStrategy)
            .AddCircuitBreaker(circuitBreakerStrategy);
    }

    /// <summary>
    /// Pipeline for fetching third-party guide content during ingestion.
    ///
    /// Deliberately slow. These are other people's sites being read in bulk by an unattended job, so
    /// the limiter is set for politeness rather than throughput; a nightly run has all night.
    /// </summary>
    /// <param name="attemptTimeout">
    /// Bounds one attempt, innermost, so it measures the fetch rather than the time spent queueing for
    /// a token or backing off from an earlier try. The whole call is bounded by the HttpClient's own
    /// timeout, which must therefore be the larger of the two.
    /// </param>
    public static void AddContentSourceResiliencePipeline(
        ResiliencePipelineBuilder<HttpResponseMessage> builder,
        TimeSpan attemptTimeout)
    {
        var rateLimiter = new TokenBucketRateLimiter(new TokenBucketRateLimiterOptions
        {
            TokenLimit = 2,
            TokensPerPeriod = 2,
            ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            QueueLimit = 256,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        });

        var retryStrategy = new HttpRetryStrategyOptions
        {
            MaxRetryAttempts = 2,
            Delay = TimeSpan.FromSeconds(3),
            BackoffType = DelayBackoffType.Exponential,
            ShouldRetryAfterHeader = true
        };

        var circuitBreakerStrategy = new HttpCircuitBreakerStrategyOptions
        {
            FailureRatio = 0.5,
            SamplingDuration = TimeSpan.FromSeconds(60),
            MinimumThroughput = 10,
            BreakDuration = TimeSpan.FromMinutes(5)
        };

        builder
            .AddRateLimiter(rateLimiter)
            .AddRetry(retryStrategy)
            .AddCircuitBreaker(circuitBreakerStrategy)
            .AddTimeout(attemptTimeout);
    }

    /// <summary>
    /// Burst a caller may use before pacing starts: enough for a question's embedding and completion to
    /// go out together, so a lone question is never slowed by the limiter.
    /// </summary>
    private const int OpenRouterBurst = 2;

    /// <summary>Longest a request waits for the provider's rate-limit window to turn over before retrying.</summary>
    internal static readonly TimeSpan MaxRateLimitWait = TimeSpan.FromSeconds(65);

    /// <summary>Slack past the stated reset, so a retry cannot land a moment before the window turns over.</summary>
    private static readonly TimeSpan RateLimitResetSlack = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan OpenRouterRetryBaseDelay = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Pipeline for the OpenRouter API, which caps free models per <em>minute</em> rather than per second.
    ///
    /// The order is the substance. Retry sits outside the rate limiter, so every attempt — retries
    /// included — waits for a token; with the limiter outermost, one token bought up to three upstream
    /// calls, and each retry was exactly the request that tipped the window over. The attempt timeout is
    /// innermost, so it measures the request rather than time spent queueing for a token or waiting out a
    /// 429. The whole call is bounded by the HttpClient's own timeout.
    /// </summary>
    /// <param name="rateLimiter">
    /// The key's limiter, from <see cref="CreateOpenRouterRateLimiter"/>. Shared with the health pipeline,
    /// so the two together stay within the budget.
    /// </param>
    public static void AddOpenRouterResiliencePipeline(
        ResiliencePipelineBuilder<HttpResponseMessage> builder,
        RateLimiter rateLimiter,
        TimeSpan attemptTimeout) =>
        ConfigureOpenRouterPipeline(
            builder,
            rateLimiter,
            attemptTimeout,
            OpenRouterRetryBaseDelay,
            TimeProvider.System);

    /// <summary>
    /// Pipeline for the provider health reads a catalog refresh makes: the key's rate limiter and an
    /// attempt timeout, and nothing else.
    ///
    /// No circuit breaker, because one shared with chat counted these reads: a refresh makes up to twenty
    /// in a row, so an endpoints route failing on its own — while chat answered — could open the circuit
    /// by itself and fail every question for two minutes. Even ignored by that breaker's predicate, they
    /// would have counted as successes, diluting the failures it exists to see and closing it from
    /// half-open while chat still failed. No retry, because a failed read only leaves a model unmeasured,
    /// which the selector treats as healthy: a retry would spend tokens questions wait for, on a figure
    /// nothing depends on. One request per read is what the configuration promises.
    /// </summary>
    /// <param name="rateLimiter">The same limiter the chat pipeline uses, so health reads queue with questions.</param>
    public static void AddOpenRouterHealthResiliencePipeline(
        ResiliencePipelineBuilder<HttpResponseMessage> builder,
        RateLimiter rateLimiter,
        TimeSpan attemptTimeout) =>
        builder
            .AddRateLimiter(rateLimiter)
            .AddTimeout(attemptTimeout);

    /// <summary>
    /// Pipeline for the species-range tool's reads of GBIF: one quick retry and an attempt timeout.
    ///
    /// Light on purpose. The model is waiting on the answer while this runs, and a failed read only
    /// tells it the database is unavailable, so one retry after half a second covers a dropped
    /// connection without making a struggling service hold the answer up. No circuit breaker or rate
    /// limiter: a question makes at most a few reads, and GBIF asks nothing of anonymous readers.
    /// </summary>
    public static void AddGbifResiliencePipeline(ResiliencePipelineBuilder<HttpResponseMessage> builder, TimeSpan attemptTimeout) =>
        builder
            .AddRetry(new HttpRetryStrategyOptions
            {
                MaxRetryAttempts = 1,
                Delay = TimeSpan.FromMilliseconds(500),
                BackoffType = DelayBackoffType.Constant,
                ShouldRetryAfterHeader = false
            })
            .AddTimeout(attemptTimeout);

    /// <summary>
    /// The one limiter every request on the OpenRouter key waits for, whichever pipeline sends it.
    /// </summary>
    /// <param name="requestsPerMinute">Should stay just under the provider's ceiling (20/min for free models).</param>
    public static RateLimiter CreateOpenRouterRateLimiter(int requestsPerMinute) =>
        new TokenBucketRateLimiter(CreateOpenRouterRateLimiterOptions(requestsPerMinute));

    /// <summary>The pipeline with its moving parts supplied, so tests can drive it without waiting in real time.</summary>
    internal static void ConfigureOpenRouterPipeline(
        ResiliencePipelineBuilder<HttpResponseMessage> builder,
        RateLimiter rateLimiter,
        TimeSpan attemptTimeout,
        TimeSpan retryBaseDelay,
        TimeProvider clock)
    {
        var retryStrategy = new HttpRetryStrategyOptions
        {
            // Deliberately low: a chat request already carries a server-side model fallback chain, so a
            // failure that reaches us has usually exhausted several models already.
            MaxRetryAttempts = 2,
            Delay = retryBaseDelay,
            BackoffType = DelayBackoffType.Exponential,
            ShouldHandle = async args =>
                args.Outcome.Result is { StatusCode: HttpStatusCode.TooManyRequests } limited
                    // The window turns over once. Still limited after waiting it out means something
                    // else is spending the same key, and waiting a second minute would only stall.
                    ? args.AttemptNumber == 0
                      && !await IsUpstreamChatRateLimitAsync(limited, args.Context.CancellationToken).ConfigureAwait(false)
                    : HttpClientResiliencePredicates.IsTransient(args.Outcome),
            DelayGenerator = args => ValueTask.FromResult(
                args.Outcome.Result is { } response ? ComputeRetryDelay(response, clock.GetUtcNow()) : null)
        };

        var circuitBreakerStrategy = new HttpCircuitBreakerStrategyOptions
        {
            FailureRatio = 0.5,
            SamplingDuration = TimeSpan.FromSeconds(60),
            MinimumThroughput = 5,
            BreakDuration = OpenRouterConfiguration.CircuitBreakDuration,
            // A 429 means we were early, not that the provider is down, and the retry already waits it
            // out. Counting it would open the circuit and fail every call for two minutes over pacing.
            ShouldHandle = args => ValueTask.FromResult(
                args.Outcome.Result?.StatusCode != HttpStatusCode.TooManyRequests
                && HttpClientResiliencePredicates.IsTransient(args.Outcome))
        };

        builder
            .AddRetry(retryStrategy)
            .AddCircuitBreaker(circuitBreakerStrategy)
            .AddRateLimiter(rateLimiter)
            .AddTimeout(attemptTimeout);
    }

    /// <summary>
    /// Paces requests evenly rather than releasing a minute's allowance in one lump.
    ///
    /// A bucket refilled all at once lets a quiet spell followed by a burst straddle the refill and send
    /// twice the budget within seconds — measured at 37 through a bucket of 18 — which is how a limiter
    /// set below the provider's 20/min still earned 429s. This bucket holds only a small burst and gains
    /// one token at a fixed interval, so no 60-second span can carry more than the burst plus one
    /// minute's ticks, and the two together are the budget.
    /// </summary>
    internal static TokenBucketRateLimiterOptions CreateOpenRouterRateLimiterOptions(int requestsPerMinute)
    {
        var budget = Math.Max(1, requestsPerMinute);
        var burst = Math.Clamp(budget - 1, 1, OpenRouterBurst);
        var steady = Math.Max(1, budget - burst);

        return new TokenBucketRateLimiterOptions
        {
            TokenLimit = burst,
            TokensPerPeriod = 1,
            // Rounded up to whole milliseconds: a period shortened by rounding would fit one tick too many
            // into a minute.
            ReplenishmentPeriod = TimeSpan.FromMilliseconds(Math.Ceiling(60_000d / steady)),
            // Waits rather than failures: a queued question is slower, a rejected one is lost. Sized well
            // above the concurrent callers — the answer limiter plus one ingestion run.
            QueueLimit = 64,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            AutoReplenishment = true
        };
    }

    /// <summary>
    /// How long to wait before retrying <paramref name="response"/>, or null for the ordinary backoff.
    ///
    /// A per-minute window cannot be retried out of in seconds: backoff at 2 s and 4 s lands both retries
    /// inside the window that refused the first, which is what production logged — three 429s in six
    /// seconds, each counted against the window. So a rate-limited response waits for the reset the
    /// provider states, and without one for the next wall-clock minute, where OpenRouter's free-model
    /// window turns over.
    /// </summary>
    internal static TimeSpan? ComputeRetryDelay(HttpResponseMessage response, DateTimeOffset now)
    {
        if (response.Headers.RetryAfter is { } retryAfter && (retryAfter.Delta ?? retryAfter.Date - now) is { } stated)
        {
            return ClampRateLimitWait(stated);
        }

        if (response.StatusCode != HttpStatusCode.TooManyRequests)
        {
            return null;
        }

        if (response.Headers.TryGetValues("X-RateLimit-Reset", out var values)
            && long.TryParse(values.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var reset))
        {
            // OpenRouter states milliseconds; a value this small can only be seconds.
            var resetsAt = reset > 100_000_000_000
                ? DateTimeOffset.FromUnixTimeMilliseconds(reset)
                : DateTimeOffset.FromUnixTimeSeconds(reset);

            return ClampRateLimitWait(resetsAt - now + RateLimitResetSlack);
        }

        var intoMinute = TimeSpan.FromTicks(now.UtcTicks % TimeSpan.TicksPerMinute);
        return ClampRateLimitWait(TimeSpan.FromMinutes(1) - intoMinute + RateLimitResetSlack);
    }

    private static TimeSpan ClampRateLimitWait(TimeSpan wait) =>
        wait < TimeSpan.Zero ? TimeSpan.Zero : wait > MaxRateLimitWait ? MaxRateLimitWait : wait;

    /// <summary>
    /// Whether a chat completion's 429 came from the head model's upstream provider running out of the
    /// capacity it shares among free users, rather than from our key's window.
    ///
    /// Waiting our window out cannot fix that, and the wait is what made it costly: a minute spent on
    /// one busy model put the attempt past the caller's patience, so the question failed instead of
    /// being retried against other models — on 2026-10-23 Gemma 4 answered every call with this 429
    /// while Nemotron Ultra and Super VL answered at once. Embeddings keep the wait, having no other
    /// model to turn to. The body is buffered by reading it, so the client still reads it afterwards.
    /// </summary>
    private static async Task<bool> IsUpstreamChatRateLimitAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.RequestMessage?.RequestUri?.AbsolutePath.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase) != true)
        {
            return false;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return OpenRouterFailureClassifier.IsUpstreamRateLimit(body);
    }
}
