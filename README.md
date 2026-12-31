# CPFHub.io .NET SDK: Brazilian CPF lookup API

🇺🇸 English · [🇧🇷 Português](#-português)

[![NuGet](https://img.shields.io/nuget/v/CPFHub)](https://www.nuget.org/packages/CPFHub)
[![CI](https://github.com/CPFHub-io/cpfhub-dotnet/actions/workflows/ci.yml/badge.svg)](https://github.com/CPFHub-io/cpfhub-dotnet/actions)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

Official .NET (C#) client for [CPFHub.io](https://www.cpfhub.io), the Brazilian CPF lookup API:

- **Simple lookup** (`GET /cpf/{cpf}`): name, gender and birth date for a CPF. 1 credit per CPF found; not found is free.
- **Real-time Receita Federal check** (`POST /cpf/realtime`): situação cadastral (registration status), death year and official proof, straight from Receita Federal. 1.5 credits, only on success.
- **Bulk** (`POST /cpf/bulk`): up to 10,000 CPFs per job (simple lookup). **Quota** (`GET /quota`): credits and plan, free.

**10,000+ companies · 50M+ validations · Free plan: 50 credits/month, no credit card**

## Install

```bash
dotnet add package CPFHub
```

> **Version 2.0.0, documented here, is not on NuGet yet.** The published 1.0.0 does not work. Until the release, [call the API over HTTP](https://www.cpfhub.io/en/documentation/getting-started).

.NET 6 and 8. Works with ASP.NET Core dependency injection.

## Quick start

```csharp
using CPFHub;

var client = new CPFHubClient(new HttpClient(), Environment.GetEnvironmentVariable("CPFHUB_API_KEY")!);

var person = await client.LookupAsync("123.456.789-09");
Console.WriteLine($"{person.Name} {person.Gender} {person.BirthDate}"); // Fulano de Tal M 15/06/1990
```

ASP.NET Core:

```csharp
builder.Services.AddCPFHub(builder.Configuration["CPFHub:ApiKey"]!);

// Keep the CPF out of the URL and require your app's own authentication.
app.MapPost("/customers/check", async (CheckRequest body, ICPFHubClient cpfhub) => await cpfhub.LookupAsync(body.Cpf))
    .RequireAuthorization();

record CheckRequest(string Cpf);
```

## Real-time check at Receita Federal

```csharp
var r = await client.LookupRealtimeAsync("12345678909", "15/06/1990"); // also "15061990" or "1990-06-15"

Console.WriteLine(r.Situation);   // "REGULAR"
Console.WriteLine(r.IsRegular);   // true
Console.WriteLine(r.DeathYear);   // null (null is NOT proof of life)
Console.WriteLine(r.ControlCode); // optional proof field
```

| `situation` | Meaning |
|---|---|
| `REGULAR` | In good standing (the only status with no pending issues) |
| `PENDENTE DE REGULARIZAÇÃO` | Missing tax return or registration update |
| `SUSPENSA` | Incorrect or incomplete registration |
| `CANCELADA` | Registration closed |
| `NULA` | Annulled |
| `TITULAR FALECIDO` | Death recorded |

- The death year is always present: an integer or null. Null is **not** proof of life.
- Proof fields (emission date and time, control code, `validationUrl`, `validationHtmlUrl`) are optional. `validationHtmlUrl` is a public link to personal data: keep it server-side.
- The SDK uses a 60 s timeout for this call and **never retries automatically**. `422` (e.g. birth date mismatch), `429`, `502` and `503` are not billed. Never retry a `422` with the same data. For `429`, `502` and `503`, wait the `Retry-After` seconds, or 2, 4 and 8 seconds, and stop after 3 attempts. After a timeout, don't retry blindly: the POST is not idempotent and may already have been billed. Check the quota first.

## Bulk

```csharp
var job = await client.BulkSubmitAsync(new[] { "12345678909", "11144477735" }, fileName: "customers.csv");
var status = await client.BulkWaitAsync(job.JobId); // polls GET /cpf/bulk/{jobId}
foreach (var row in status.Cpfs) Console.WriteLine($"{row.Cpf} {row.Found} {row.Name}");

var quota = await client.QuotaAsync();
Console.WriteLine($"{quota.Plan}: {quota.RemainingCredits} credits");
```

This SDK has no method for the real-time batch yet: call `POST /cpf/bulk/realtime` over HTTP.

## Errors

```csharp
try
{
    var person = await client.LookupAsync("12345678909");
}
catch (CPFHubNotFoundException)
{
    Console.WriteLine("Not found (not billed)");
}
catch (CPFHubRateLimitException e)
{
    Console.WriteLine($"Retry in {e.RetryAfter}s");
}
catch (CPFHubException e)
{
    Console.WriteLine($"{e.Status}: {e.Message}");
}
```

Every API error exposes the HTTP status, the API message (Portuguese) and, on `429`, the `Retry-After` seconds. Branch on the status, not the text.

| Status | Error | Meaning | Billed? |
|---|---|---|---|
| 400 | `CPFHubBadRequestException` | Invalid CPF or birth date | No |
| 401 | `CPFHubAuthenticationException` | Missing or invalid API key | No |
| 403 | `CPFHubForbiddenException` | Out of credits (plan without overage, e.g. Free) or account inactive | No |
| 404 | `CPFHubNotFoundException` | CPF not found | No |
| 422 | `CPFHubUnprocessableException` | Wrong check digit; on real time, Receita refused (e.g. birth date mismatch) | No |
| 429 | `CPFHubRateLimitException` | Rate limit: by default 30/min for simple CPF and CNPJ lookups combined, and 5/min for real time. Also too many pending batches, or the same CPF looked up over and over. Wait `RetryAfter` seconds; if it is over 60 seconds, stop and look for a loop | No |
| 5xx | `CPFHubServerException` | Temporary failure | 502 and 503: no. 500 on a POST: maybe, check the quota |
| — | `CPFHubTimeoutException` | Timeout (real time: 60 s by default) | Maybe: check the quota, or whether the batch exists, before trying again |

Invalid input (a CPF without 11 digits, an unknown date format, an empty or oversized batch) throws `ArgumentException` before any request.

Options: `new CPFHubClient(httpClient, new CPFHubOptions { ApiKey = "...", Timeout = TimeSpan.FromSeconds(30), RealtimeTimeout = TimeSpan.FromSeconds(60) })` or `services.AddCPFHub(o => { o.ApiKey = "..."; })`.

## Upgrading from 1.0.0

1.0.0 called a wrong URL (`/v1`) with a Bearer token, so every call failed. In 2.0.0, `LookupAsync` throws `CPFHubNotFoundException` on 404 instead of returning null, all errors are `CPFHubException` subclasses, and `AddCPFHub` registers a typed `HttpClient` correctly.

## Pricing

Free: 50 credits/month, no card (SLA 95%). Pro: monthly credit tiers, e.g. R$ 149/month for 1,000 credits (SLA 99%). Enterprise: custom (SLA 99.9%). Simple lookup = 1 credit, real time = 1.5 credits. [cpfhub.io/precos](https://www.cpfhub.io/precos)

## Links

[Free API key](https://app.cpfhub.io) · [Docs](https://www.cpfhub.io/documentacao) · [Real-time docs](https://www.cpfhub.io/documentacao/referencia/cpf-tempo-real) · [OpenAPI](https://www.cpfhub.io/openapi.yaml) · [MCP server for AI agents](https://github.com/CPFHub-io/cpfhub-mcp) · [Status](https://app.cpfhub.io/status) · [Changelog](CHANGELOG.md) · suporte@cpfhub.io

This package covers CPF only. For CNPJ lookup and identity verification, use the [REST API](https://www.cpfhub.io/en/documentation/getting-started) with the same key.

## License

MIT

---

## 🇧🇷 Português

SDK oficial em .NET (C#) da [CPFHub.io](https://www.cpfhub.io), a API de consulta de CPF:

- **Consulta Simples:** nome, gênero e data de nascimento. 1 crédito por CPF encontrado.
- **Consulta em Tempo Real na Receita Federal:** situação cadastral, ano do óbito e comprovante. 1,5 crédito, só quando dá certo. Exige a data de nascimento.
- Também tem lote (até 10.000 CPFs) e saldo.

```csharp
var client = new CPFHubClient(new HttpClient(), "SUA_API_KEY");

var pessoa = await client.LookupAsync("123.456.789-09");                  // Consulta Simples
var r = await client.LookupRealtimeAsync("12345678909", "15/06/1990");   // Tempo Real na Receita
Console.WriteLine($"{pessoa.Name} {r.Situation} {r.DeathYear}");    // DeathYear null não prova que a pessoa está viva
```

O SDK não repete chamadas sozinho. Data de nascimento divergente (422), 429, 502 e 503 não são cobrados. Depois de um timeout, confira o saldo antes de tentar de novo: a consulta pode ter sido cobrada. Plano grátis com 50 créditos por mês, sem cartão: [app.cpfhub.io](https://app.cpfhub.io).
