using System.Net;
using System.Text;
using System.Text.Json;
using CPFHub;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace CPFHub.Tests;

/// <summary>Stub handler: records requests and replays queued responses. No network, no credits.</summary>
internal sealed class StubHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> _responses = new();
    public List<(HttpRequestMessage Request, string? Body)> Calls { get; } = new();

    public StubHandler Respond(HttpStatusCode status, string json, Action<HttpResponseMessage>? configure = null)
    {
        _responses.Enqueue((_, _) =>
        {
            var r = new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            configure?.Invoke(r);
            return Task.FromResult(r);
        });
        return this;
    }

    public StubHandler Hang()
    {
        _responses.Enqueue(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        });
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Calls.Add((request, request.Content == null ? null : await request.Content.ReadAsStringAsync(ct)));
        return await _responses.Dequeue()(request, ct);
    }
}

public class CPFHubClientTests
{
    private const string Person = """{"success":true,"data":{"cpf":"12345678909","name":"Fulano de Tal","nameUpper":"FULANO DE TAL","gender":"M","birthDate":"15/06/1990","day":15,"month":6,"year":1990}}""";

    private static (CPFHubClient Client, StubHandler Stub) Make(Action<StubHandler> setup, Action<CPFHubOptions>? opts = null)
    {
        var stub = new StubHandler();
        setup(stub);
        var options = new CPFHubOptions { ApiKey = "test-key" };
        opts?.Invoke(options);
        return (new CPFHubClient(new HttpClient(stub), options), stub);
    }

    [Fact]
    public void RequiresApiKey() =>
        Assert.Throws<ArgumentException>(() => new CPFHubClient(new HttpClient(), ""));

    [Fact]
    public async Task Lookup_GetsWithApiKeyAndUnwrapsData()
    {
        var (client, stub) = Make(s => s.Respond(HttpStatusCode.OK, Person));
        var p = await client.LookupAsync("123.456.789-09");
        var req = stub.Calls[0].Request;
        Assert.Equal(HttpMethod.Get, req.Method);
        Assert.Equal("https://api.cpfhub.io/cpf/12345678909", req.RequestUri!.ToString());
        Assert.Equal("test-key", req.Headers.GetValues("x-api-key").Single());
        Assert.False(req.Headers.Contains("Authorization"));
        Assert.StartsWith("cpfhub-dotnet/2.0.0", string.Join(" ", req.Headers.GetValues("User-Agent")));
        Assert.Equal("Fulano de Tal", p.Name);
        Assert.Equal("M", p.Gender);
        Assert.Equal("15/06/1990", p.BirthDate);
    }

    [Fact]
    public async Task Lookup_InvalidCpf_NoRequest()
    {
        var (client, stub) = Make(_ => { });
        await Assert.ThrowsAsync<ArgumentException>(() => client.LookupAsync("123"));
        Assert.Empty(stub.Calls);
    }

    [Theory]
    [InlineData(400, """{"success":false,"data":null,"error":{"message":"CPF inválido. Deve conter 11 dígitos."}}""", typeof(CPFHubBadRequestException), "CPF inválido. Deve conter 11 dígitos.")]
    [InlineData(401, """{"success":false,"error":"API Key inválida"}""", typeof(CPFHubAuthenticationException), "API Key inválida")]
    [InlineData(403, """{"success":false,"error":"Limite de créditos excedido"}""", typeof(CPFHubForbiddenException), "Limite de créditos excedido")]
    [InlineData(404, """{"success":false,"data":null,"error":{"message":"CPF não encontrado na base de dados"}}""", typeof(CPFHubNotFoundException), "CPF não encontrado na base de dados")]
    [InlineData(422, """{"success":false,"data":null,"error":{"message":"Dígito verificador incorreto."}}""", typeof(CPFHubUnprocessableException), "Dígito verificador incorreto.")]
    [InlineData(503, """{"success":false,"error":"usage_unavailable","message":"Tente novamente."}""", typeof(CPFHubServerException), "Tente novamente.")]
    public async Task Errors_AreTyped(int status, string body, Type expected, string message)
    {
        var (client, _) = Make(s => s.Respond((HttpStatusCode)status, body));
        var ex = await Assert.ThrowsAnyAsync<CPFHubException>(() => client.LookupAsync("12345678909"));
        Assert.IsType(expected, ex);
        Assert.Equal(status, ex.Status);
        Assert.Equal(message, ex.Message);
    }

    [Fact]
    public async Task RateLimit_RetryAfter_NoRetry()
    {
        var (client, stub) = Make(s => s
            .Respond((HttpStatusCode)429, """{"success":false,"data":null,"error":{"message":"Limite"}}""",
                r => r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(12)))
            .Respond(HttpStatusCode.OK, Person));
        var ex = await Assert.ThrowsAsync<CPFHubRateLimitException>(() => client.LookupAsync("12345678909"));
        Assert.Equal(12, ex.RetryAfter);
        Assert.Single(stub.Calls);
    }

    [Fact]
    public async Task Realtime_PostsBody_AndMapsFields()
    {
        var (client, stub) = Make(s => s.Respond(HttpStatusCode.OK,
            """{"success":true,"data":{"cpf":"12345678909","name":"FULANO DE TAL","birthDate":"15/06/1990","deathYear":null,"situation":"REGULAR","controlCode":"A1B2.C3D4.E5F6.7890"}}"""));
        var r = await client.LookupRealtimeAsync("123.456.789-09", "15061990");
        var (req, body) = stub.Calls[0];
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("https://api.cpfhub.io/cpf/realtime", req.RequestUri!.ToString());
        Assert.Equal("application/json", req.Content!.Headers.ContentType!.MediaType);
        using var doc = JsonDocument.Parse(body!);
        Assert.Equal("12345678909", doc.RootElement.GetProperty("cpf").GetString());
        Assert.Equal("15/06/1990", doc.RootElement.GetProperty("birthDate").GetString());
        Assert.Equal("REGULAR", r.Situation);
        Assert.True(r.IsRegular);
        Assert.Null(r.DeathYear);
        Assert.Null(r.ValidationUrl);
        Assert.Equal("A1B2.C3D4.E5F6.7890", r.ControlCode);
    }

    [Fact]
    public async Task Realtime_DeathYearInteger()
    {
        var (client, _) = Make(s => s.Respond(HttpStatusCode.OK, """{"success":true,"data":{"situation":"TITULAR FALECIDO","deathYear":2020}}"""));
        var r = await client.LookupRealtimeAsync("12345678909", "1950-01-02");
        Assert.Equal(2020, r.DeathYear);
    }

    [Fact]
    public void Realtime_DefaultTimeoutIsAtLeast60s() =>
        Assert.True(new CPFHubOptions().RealtimeTimeout >= TimeSpan.FromSeconds(60));

    [Fact]
    public async Task Realtime_InvalidBirthDate_NoRequest()
    {
        var (client, stub) = Make(_ => { });
        await Assert.ThrowsAsync<ArgumentException>(() => client.LookupRealtimeAsync("12345678909", "1990/06/15"));
        Assert.Empty(stub.Calls);
    }

    [Theory]
    [InlineData(422, typeof(CPFHubUnprocessableException))]
    [InlineData(502, typeof(CPFHubServerException))]
    [InlineData(503, typeof(CPFHubServerException))]
    public async Task Realtime_Errors_NotRetried(int status, Type expected)
    {
        var (client, stub) = Make(s => s
            .Respond((HttpStatusCode)status, """{"success":false,"data":null,"error":{"message":"x"}}""")
            .Respond(HttpStatusCode.OK, "{}"));
        var ex = await Assert.ThrowsAnyAsync<CPFHubException>(() => client.LookupRealtimeAsync("12345678909", "15/06/1990"));
        Assert.IsType(expected, ex);
        Assert.Single(stub.Calls);
    }

    [Fact]
    public async Task Realtime_Timeout_NotRetried()
    {
        var (client, stub) = Make(s => s.Hang().Respond(HttpStatusCode.OK, "{}"), o => o.RealtimeTimeout = TimeSpan.FromMilliseconds(50));
        var ex = await Assert.ThrowsAsync<CPFHubTimeoutException>(() => client.LookupRealtimeAsync("12345678909", "15/06/1990"));
        Assert.Contains("do not retry", ex.Message);
        Assert.Single(stub.Calls);
    }

    [Fact]
    public async Task Quota_GetsQuota()
    {
        var (client, stub) = Make(s => s.Respond(HttpStatusCode.OK,
            """{"success":true,"data":{"plan":"Básico","remainingCredits":750,"usedCredits":250.5,"billingStatus":"active","userId":"u","email":"e@x.com"}}"""));
        var q = await client.QuotaAsync();
        Assert.Equal("https://api.cpfhub.io/quota", stub.Calls[0].Request.RequestUri!.ToString());
        Assert.Equal(750, q.RemainingCredits);
        Assert.Equal(250.5m, q.UsedCredits);
    }

    [Fact]
    public async Task Bulk_SubmitAndWait()
    {
        var (client, stub) = Make(s => s
            .Respond(HttpStatusCode.Accepted, """{"success":true,"data":{"jobId":"job-1","status":"processing","totalRecords":2,"invalid":0}}""")
            .Respond(HttpStatusCode.OK, """{"success":true,"data":{"id":"job-1","status":"processing","cpfs":[]}}""")
            .Respond(HttpStatusCode.OK, """{"success":true,"data":{"id":"job-1","status":"done","found":1,"not_found":1,"cpfs":[{"cpf":"11144477735","found":true,"name":"Ana"}]}}"""));
        var job = await client.BulkSubmitAsync(new[] { "111.444.777-35", "52998224725" }, fileName: "x.csv");
        Assert.Equal("job-1", job.JobId);
        using (var doc = JsonDocument.Parse(stub.Calls[0].Body!))
        {
            Assert.Equal(2, doc.RootElement.GetProperty("cpfs").GetArrayLength());
            Assert.Equal("x.csv", doc.RootElement.GetProperty("fileName").GetString());
        }
        var status = await client.BulkWaitAsync("job-1", TimeSpan.FromMilliseconds(1));
        Assert.Equal("done", status.Status);
        Assert.Equal(1, status.NotFound);
        Assert.Equal("Ana", status.Cpfs[0].Name);
        Assert.Equal("https://api.cpfhub.io/cpf/bulk/job-1", stub.Calls[2].Request.RequestUri!.ToString());
    }

    [Fact]
    public async Task Bulk_Limits_NoRequest()
    {
        var (client, stub) = Make(_ => { });
        await Assert.ThrowsAsync<ArgumentException>(() => client.BulkSubmitAsync(Array.Empty<string>()));
        await Assert.ThrowsAsync<ArgumentException>(() => client.BulkSubmitAsync(Enumerable.Repeat("12345678909", 10_001)));
        Assert.Empty(stub.Calls);
    }

    [Fact]
    public void Helpers()
    {
        Assert.True(CPFHubClient.IsValidCpf("529.982.247-25"));
        Assert.False(CPFHubClient.IsValidCpf("11111111111"));
        Assert.False(CPFHubClient.IsValidCpf("52998224724"));
    }

    [Fact]
    public void DependencyInjection_ResolvesClient()
    {
        var services = new ServiceCollection();
        services.AddCPFHub("di-key");
        using var sp = services.BuildServiceProvider();
        var client = Assert.IsType<CPFHubClient>(sp.GetRequiredService<ICPFHubClient>());
        Assert.Equal("di-key", client.Options.ApiKey);
    }

    [Fact]
    public async Task Lookup_WithoutBirthDate()
    {
        var (client, _) = Make(s => s.Respond(HttpStatusCode.OK,
            """{"success":true,"data":{"cpf":"12345678909","name":"Fulano de Tal","gender":null,"birthDate":null,"day":null,"month":null,"year":null,"birthDateWarning":"birth_date_unavailable"}}"""));
        var p = await client.LookupAsync("12345678909");
        Assert.Null(p.BirthDate);
        Assert.Null(p.Year);
        Assert.Equal("birth_date_unavailable", p.BirthDateWarning);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DoesNotFollowRedirectsOrLogTheCpf(bool useDependencyInjection)
    {
        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        using var server = new HttpListener();
        server.Prefixes.Add($"http://localhost:{port}/");
        server.Start();
        var calls = 0;
        _ = Task.Run(async () =>
        {
            while (true)
            {
                var context = await server.GetContextAsync();
                Interlocked.Increment(ref calls);
                context.Response.StatusCode = 307;
                context.Response.RedirectLocation = $"http://localhost:{port}/other";
                context.Response.Close();
            }
        });

        var logs = new LogCollector();
        var options = new CPFHubOptions { ApiKey = "test-key", BaseUrl = $"http://localhost:{port}" };
        var collection = new ServiceCollection();
        collection.AddLogging(b => b.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
        collection.AddCPFHub(o => { o.ApiKey = options.ApiKey; o.BaseUrl = options.BaseUrl; });
        using var services = collection.BuildServiceProvider();
        ICPFHubClient client = useDependencyInjection ? services.GetRequiredService<ICPFHubClient>() : new CPFHubClient(options);

        var error = await Assert.ThrowsAnyAsync<CPFHubException>(() => client.LookupAsync("12345678909"));
        Assert.DoesNotContain("12345678909", error.Message);
        Assert.Equal(1, calls);
        Assert.DoesNotContain(logs.Messages, m => m.Contains("12345678909"));
    }
}

internal sealed class LogCollector : ILoggerProvider, ILogger
{
    public System.Collections.Concurrent.ConcurrentQueue<string> Messages { get; } = new();
    public ILogger CreateLogger(string categoryName) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull { Messages.Enqueue(state.ToString() ?? ""); return null; }
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Messages.Enqueue(formatter(state, exception));
    public void Dispose() { }
}
