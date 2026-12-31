using System.Text.Json.Serialization;

namespace CPFHub;

/// <summary>Consulta Simples result (GET /cpf/{cpf}).</summary>
public record CPFHubResponse
{
    [JsonPropertyName("cpf")] public string Cpf { get; init; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;
    [JsonPropertyName("nameUpper")] public string NameUpper { get; init; } = string.Empty;
    /// <summary>"M", "F" or null when not available.</summary>
    [JsonPropertyName("gender")] public string? Gender { get; init; }
    /// <summary>DD/MM/AAAA, or null when not available (Day, Month and Year are null too).</summary>
    [JsonPropertyName("birthDate")] public string? BirthDate { get; init; }
    [JsonPropertyName("day")] public int? Day { get; init; }
    [JsonPropertyName("month")] public int? Month { get; init; }
    [JsonPropertyName("year")] public int? Year { get; init; }
    /// <summary>"birth_date_unavailable" when the birth date is not available.</summary>
    [JsonPropertyName("birthDateWarning")] public string? BirthDateWarning { get; init; }
}

/// <summary>Consulta em Tempo Real result (POST /cpf/realtime).</summary>
public record RealtimeResult
{
    [JsonPropertyName("cpf")] public string Cpf { get; init; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;
    [JsonPropertyName("birthDate")] public string BirthDate { get; init; } = string.Empty;
    /// <summary>Always present in the API response: a year or null. Null is NOT proof of life.</summary>
    [JsonPropertyName("deathYear")] public int? DeathYear { get; init; }
    /// <summary>REGULAR, PENDENTE DE REGULARIZAÇÃO, SUSPENSA, CANCELADA, NULA or TITULAR FALECIDO.</summary>
    [JsonPropertyName("situation")] public string Situation { get; init; } = string.Empty;
    [JsonPropertyName("emissionDate")] public string? EmissionDate { get; init; }
    [JsonPropertyName("emissionTime")] public string? EmissionTime { get; init; }
    [JsonPropertyName("controlCode")] public string? ControlCode { get; init; }
    /// <summary>Receita Federal verification link.</summary>
    [JsonPropertyName("validationUrl")] public string? ValidationUrl { get; init; }
    /// <summary>Proof page stored by CPFHub.io. Public link to personal data: keep it server-side.</summary>
    [JsonPropertyName("validationHtmlUrl")] public string? ValidationHtmlUrl { get; init; }

    [JsonIgnore] public bool IsRegular => Situation == "REGULAR";
}

/// <summary>GET /quota result.</summary>
public record QuotaInfo
{
    [JsonPropertyName("plan")] public string Plan { get; init; } = string.Empty;
    [JsonPropertyName("remainingCredits")] public int RemainingCredits { get; init; }
    [JsonPropertyName("usedCredits")] public decimal UsedCredits { get; init; }
    [JsonPropertyName("billingStatus")] public string BillingStatus { get; init; } = string.Empty;
    [JsonPropertyName("userId")] public string? UserId { get; init; }
    [JsonPropertyName("email")] public string? Email { get; init; }
}

/// <summary>POST /cpf/bulk result (HTTP 202).</summary>
public record BulkJob
{
    [JsonPropertyName("jobId")] public string JobId { get; init; } = string.Empty;
    [JsonPropertyName("status")] public string Status { get; init; } = string.Empty;
    [JsonPropertyName("totalRecords")] public int TotalRecords { get; init; }
    [JsonPropertyName("invalid")] public int Invalid { get; init; }
}

public record BulkResultItem
{
    [JsonPropertyName("cpf")] public string Cpf { get; init; } = string.Empty;
    [JsonPropertyName("found")] public bool Found { get; init; }
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("nameUpper")] public string? NameUpper { get; init; }
    [JsonPropertyName("gender")] public string? Gender { get; init; }
    [JsonPropertyName("birthDate")] public string? BirthDate { get; init; }
    [JsonPropertyName("day")] public int? Day { get; init; }
    [JsonPropertyName("month")] public int? Month { get; init; }
    [JsonPropertyName("year")] public int? Year { get; init; }
}

/// <summary>GET /cpf/bulk/{jobId} result.</summary>
public record BulkStatus
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;
    /// <summary>processing, done or failed.</summary>
    [JsonPropertyName("status")] public string Status { get; init; } = string.Empty;
    [JsonPropertyName("file_name")] public string? FileName { get; init; }
    [JsonPropertyName("total_records")] public int TotalRecords { get; init; }
    [JsonPropertyName("processed")] public int Processed { get; init; }
    [JsonPropertyName("found")] public int Found { get; init; }
    [JsonPropertyName("not_found")] public int NotFound { get; init; }
    [JsonPropertyName("skipped")] public int Skipped { get; init; }
    [JsonPropertyName("error")] public string? Error { get; init; }
    [JsonPropertyName("created_at")] public string? CreatedAt { get; init; }
    [JsonPropertyName("updated_at")] public string? UpdatedAt { get; init; }
    [JsonPropertyName("cpfs")] public List<BulkResultItem> Cpfs { get; init; } = new();

    [JsonIgnore] public bool Finished => Status is "done" or "failed";
}
