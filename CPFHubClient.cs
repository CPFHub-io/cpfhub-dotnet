using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;

namespace CPFHub;

/// <summary>Client options.</summary>
public class CPFHubOptions
{
    /// <summary>Your API key from https://app.cpfhub.io</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>API base URL (default https://api.cpfhub.io, no version prefix).</summary>
    public string BaseUrl { get; set; } = CPFHubClient.DefaultBaseUrl;

    /// <summary>Timeout for lookup, quota and bulk calls (default 30 s).</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Timeout for the real-time Receita Federal lookup (default 60 s; keep it at 60 s or more).</summary>
    public TimeSpan RealtimeTimeout { get; set; } = TimeSpan.FromSeconds(60);
}

public interface ICPFHubClient
{
    /// <summary>Consulta Simples (GET /cpf/{cpf}): name, gender and birth date. 1 credit when found; 404 is free.</summary>
    Task<CPFHubResponse> LookupAsync(string cpf, CancellationToken cancellationToken = default);

    /// <summary>Consulta em Tempo Real at Receita Federal (POST /cpf/realtime). 1.5 credits, only on HTTP 200. Never retried automatically.</summary>
    Task<RealtimeResult> LookupRealtimeAsync(string cpf, string birthDate, CancellationToken cancellationToken = default);

    /// <summary>GET /quota: plan and credits. Free.</summary>
    Task<QuotaInfo> QuotaAsync(CancellationToken cancellationToken = default);

    /// <summary>POST /cpf/bulk: up to 10,000 CPFs (simple lookup; 1 credit per CPF found). Not idempotent.</summary>
    Task<BulkJob> BulkSubmitAsync(IEnumerable<string> cpfs, string? fileName = null, string? format = null, CancellationToken cancellationToken = default);

    /// <summary>GET /cpf/bulk/{jobId}: progress and results. Free.</summary>
    Task<BulkStatus> BulkStatusAsync(string jobId, CancellationToken cancellationToken = default);

    /// <summary>Polls BulkStatusAsync until the job is done or failed (or the token is cancelled).</summary>
    Task<BulkStatus> BulkWaitAsync(string jobId, TimeSpan? interval = null, CancellationToken cancellationToken = default);
}

/// <summary>Official .NET client for the CPFHub.io API. Header x-api-key, base https://api.cpfhub.io.</summary>
public class CPFHubClient : ICPFHubClient
{
    public const string DefaultBaseUrl = "https://api.cpfhub.io";
    public const int MaxBulkCpfs = 10_000;
    public static readonly string Version = typeof(CPFHubClient).Assembly.GetName().Version?.ToString(3) ?? "2.0.0";

    private static readonly Regex NonDigits = new(@"\D", RegexOptions.Compiled);
    private static readonly Regex BrDate = new(@"^(\d{2})/?(\d{2})/?(\d{4})$", RegexOptions.Compiled);
    private static readonly Regex IsoDate = new(@"^(\d{4})-(\d{2})-(\d{2})$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly CPFHubOptions _options;

    /// <summary>Recommended without dependency injection: does not follow redirects. Reuse the instance.</summary>
    public CPFHubClient(string apiKey)
        : this(new CPFHubOptions { ApiKey = apiKey })
    {
    }

    /// <summary>Recommended without dependency injection: does not follow redirects. Reuse the instance.</summary>
    public CPFHubClient(CPFHubOptions options)
        : this(new HttpClient(CreateHandler()) { Timeout = System.Threading.Timeout.InfiniteTimeSpan }, options)
    {
    }

    /// <summary>With your own HttpClient, set AllowAutoRedirect = false in its handler: .NET resends x-api-key on redirects.</summary>
    public CPFHubClient(HttpClient httpClient, string apiKey)
        : this(httpClient, new CPFHubOptions { ApiKey = apiKey })
    {
    }

    [ActivatorUtilitiesConstructor]
    public CPFHubClient(HttpClient httpClient, CPFHubOptions options)
    {
        _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (string.IsNullOrWhiteSpace(options.ApiKey))
        {
            throw new ArgumentException("ApiKey is required. Get a free key at https://app.cpfhub.io", nameof(options));
        }
    }

    public CPFHubOptions Options => _options;

    // A redirect would send x-api-key to another host.
    internal static SocketsHttpHandler CreateHandler() =>
        new() { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) };

    public Task<CPFHubResponse> LookupAsync(string cpf, CancellationToken cancellationToken = default) =>
        SendAsync<CPFHubResponse>(HttpMethod.Get, $"/cpf/{NormalizeCpf(cpf)}", null, _options.Timeout, false, cancellationToken);

    public async Task<RealtimeResult> LookupRealtimeAsync(string cpf, string birthDate, CancellationToken cancellationToken = default)
    {
        var body = new { cpf = NormalizeCpf(cpf), birthDate = NormalizeBirthDate(birthDate) };
        return await SendAsync<RealtimeResult>(HttpMethod.Post, "/cpf/realtime", body, _options.RealtimeTimeout, true, cancellationToken).ConfigureAwait(false);
    }

    public Task<QuotaInfo> QuotaAsync(CancellationToken cancellationToken = default) =>
        SendAsync<QuotaInfo>(HttpMethod.Get, "/quota", null, _options.Timeout, false, cancellationToken);

    public Task<BulkJob> BulkSubmitAsync(IEnumerable<string> cpfs, string? fileName = null, string? format = null, CancellationToken cancellationToken = default)
    {
        var list = (cpfs ?? throw new ArgumentNullException(nameof(cpfs))).ToList();
        if (list.Count == 0) throw new ArgumentException("cpfs must not be empty", nameof(cpfs));
        if (list.Count > MaxBulkCpfs) throw new ArgumentException($"At most {MaxBulkCpfs} CPFs per bulk request", nameof(cpfs));
        var body = new Dictionary<string, object> { ["cpfs"] = list };
        if (!string.IsNullOrEmpty(fileName)) body["fileName"] = fileName!;
        if (!string.IsNullOrEmpty(format)) body["format"] = format!;
        return SendAsync<BulkJob>(HttpMethod.Post, "/cpf/bulk", body, _options.Timeout, false, cancellationToken);
    }

    public Task<BulkStatus> BulkStatusAsync(string jobId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(jobId)) throw new ArgumentException("jobId is required", nameof(jobId));
        return SendAsync<BulkStatus>(HttpMethod.Get, $"/cpf/bulk/{Uri.EscapeDataString(jobId)}", null, _options.Timeout, false, cancellationToken);
    }

    public async Task<BulkStatus> BulkWaitAsync(string jobId, TimeSpan? interval = null, CancellationToken cancellationToken = default)
    {
        var delay = interval ?? TimeSpan.FromSeconds(2);
        while (true)
        {
            var status = await BulkStatusAsync(jobId, cancellationToken).ConfigureAwait(false);
            if (status.Finished) return status;
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Strips the mask. Throws ArgumentException unless the result has 11 digits.</summary>
    public static string NormalizeCpf(string cpf)
    {
        var digits = NonDigits.Replace(cpf ?? string.Empty, string.Empty);
        if (digits.Length != 11) throw new ArgumentException("Invalid CPF: it must have 11 digits.", nameof(cpf));
        return digits;
    }

    /// <summary>Accepts DD/MM/AAAA, DDMMAAAA or AAAA-MM-DD and returns DD/MM/AAAA.</summary>
    public static string NormalizeBirthDate(string birthDate)
    {
        var s = (birthDate ?? string.Empty).Trim();
        var m = BrDate.Match(s);
        if (m.Success) return $"{m.Groups[1].Value}/{m.Groups[2].Value}/{m.Groups[3].Value}";
        m = IsoDate.Match(s);
        if (m.Success) return $"{m.Groups[3].Value}/{m.Groups[2].Value}/{m.Groups[1].Value}";
        throw new ArgumentException("Invalid birth date: use DD/MM/AAAA.", nameof(birthDate));
    }

    /// <summary>Local check-digit validation (no API call, no credit).</summary>
    public static bool IsValidCpf(string cpf)
    {
        var d = NonDigits.Replace(cpf ?? string.Empty, string.Empty);
        if (d.Length != 11 || d.Distinct().Count() == 1) return false;
        foreach (var n in new[] { 9, 10 })
        {
            var sum = 0;
            for (var i = 0; i < n; i++) sum += (d[i] - '0') * (n + 1 - i);
            var r = sum * 10 % 11;
            if (r == 10) r = 0;
            if (r != d[n] - '0') return false;
        }
        return true;
    }

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, TimeSpan timeout, bool realtime, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, _options.BaseUrl.TrimEnd('/') + path);
        request.Headers.TryAddWithoutValidation("x-api-key", _options.ApiKey);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        request.Headers.TryAddWithoutValidation("User-Agent", $"cpfhub-dotnet/{Version}");
        if (body != null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);

        HttpResponseMessage response;
        string text;
        try
        {
            response = await _http.SendAsync(request, cts.Token).ConfigureAwait(false);
#if NET5_0_OR_GREATER
            text = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
#else
            text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
#endif
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            var msg = realtime
                ? $"Real-time lookup timed out after {timeout.TotalSeconds:0}s. It may have completed and been billed: do not retry blindly (check QuotaAsync first)."
                : $"Request timed out after {timeout.TotalSeconds:0}s.";
            throw new CPFHubTimeoutException(msg, ex);
        }
        catch (HttpRequestException ex)
        {
            throw new CPFHubException($"Could not reach CPFHub API: {ex.Message}", 0, null, null, ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                int? retryAfter = null;
                if (response.Headers.RetryAfter?.Delta is TimeSpan delta) retryAfter = (int)Math.Ceiling(delta.TotalSeconds);
                else if (response.Headers.RetryAfter?.Date is DateTimeOffset date) retryAfter = Math.Max(0, (int)Math.Ceiling((date - DateTimeOffset.UtcNow).TotalSeconds));
                throw CPFHubException.FromStatus(response.StatusCode, ErrorMessage(text, (int)response.StatusCode), retryAfter, text);
            }

            using var doc = JsonDocument.Parse(string.IsNullOrEmpty(text) ? "{}" : text);
            var root = doc.RootElement;
            var payload = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var data) && data.ValueKind != JsonValueKind.Null
                ? data
                : root;
            return payload.Deserialize<T>(Json) ?? throw new CPFHubException("Empty response from CPFHub API", (int)response.StatusCode);
        }
    }

    /// <summary>Reads both API error formats: {"error":{"message":"..."}} and {"error":"..."}.</summary>
    internal static string ErrorMessage(string? body, int status)
    {
        try
        {
            if (!string.IsNullOrEmpty(body))
            {
                using var doc = JsonDocument.Parse(body!);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object
                        && err.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                        return m.GetString()!;
                    if (root.TryGetProperty("message", out var top) && top.ValueKind == JsonValueKind.String)
                        return top.GetString()!;
                    if (root.TryGetProperty("error", out var es) && es.ValueKind == JsonValueKind.String)
                        return es.GetString()!;
                }
            }
        }
        catch (JsonException)
        {
        }
        return $"CPFHub API returned HTTP {status}";
    }
}
