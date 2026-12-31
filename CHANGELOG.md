# Changelog

## 2.0.0 (unreleased)

- Fixed: requests go to `https://api.cpfhub.io` with the `x-api-key` header and the `data` envelope is unwrapped. 1.0.0 called `/v1` with a Bearer token and every call failed.
- New: `LookupRealtimeAsync` (Consulta em Tempo Real at Receita Federal, `POST /cpf/realtime`): `Situation`, `DeathYear` (null is not proof of life) and optional proof fields. 60 s default timeout, never retried automatically.
- New: `BulkSubmitAsync`, `BulkStatusAsync`, `BulkWaitAsync`, `QuotaAsync`.
- New: typed exceptions (`CPFHubBadRequestException`, `CPFHubAuthenticationException`, `CPFHubForbiddenException`, `CPFHubNotFoundException`, `CPFHubUnprocessableException`, `CPFHubRateLimitException` with `RetryAfter`, `CPFHubServerException`, `CPFHubTimeoutException`).
- Breaking: `LookupAsync` throws `CPFHubNotFoundException` on 404 instead of returning null. `CPFHubResponse.Gender` is nullable.
- Fixed `AddCPFHub` (typed `HttpClient`); new `AddCPFHub(Action<CPFHubOptions>)`. The client no longer mutates `HttpClient.DefaultRequestHeaders`.
- Breaking: `CPFHubResponse.BirthDate`, `Day`, `Month` and `Year` are nullable; new `BirthDateWarning`. A CPF without a birth date used to fail to deserialize.
- Security: `AddCPFHub` and the new constructors without `HttpClient` do not follow redirects, so `x-api-key` never reaches another host. `AddCPFHub` no longer logs the request URL, which contains the CPF.
- Targets .NET 6 and .NET 8. NuGet publishing now happens only on version tags, after tests pass.

## 1.0.0

- Initial release (broken: wrong base URL and auth header).
