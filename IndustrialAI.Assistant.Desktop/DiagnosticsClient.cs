using System.Net.Http;
using System.Net.Http.Json;

namespace IndustrialAI.Assistant.Desktop;

// Calls the diagnostics API. All Foundry logic stays in the API.
public sealed class DiagnosticsClient(HttpClient http)
{
    public async Task<DiagnosticResult> AskAsync(string question, CancellationToken cancellationToken = default)
    {
        using var response = await http.PostAsJsonAsync("/api/diagnostics", new { question }, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"API returned {(int)response.StatusCode} {response.ReasonPhrase}.");
        }

        return await response.Content.ReadFromJsonAsync<DiagnosticResult>(cancellationToken)
            ?? throw new HttpRequestException("API returned an empty response.");
    }
}

public sealed record DiagnosticResult(string Answer, Diagnosis? Diagnosis, string[] Sources, ToolCall[] ToolCalls);

// The app shows the answer as Markdown; from the structured part it only needs the severity.
public sealed record Diagnosis(string Severity);
public sealed record ToolCall(string Name, string Arguments, string Result);
