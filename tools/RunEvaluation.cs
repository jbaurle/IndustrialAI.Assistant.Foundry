#:property PublishAot=false

// Runs the evaluation cases against the diagnostics API and prints a pass rate per case.
// Checks: tool calls, values in the answer, cited sources, severity of the structured answer.
// Start the API first, then run from the repo root: dotnet run tools/RunEvaluation.cs [runsPerCase]
// The API address defaults to http://localhost:5054; set DIAGNOSTICS_API_URL to change it.
// Every answered run is also written to eval/results.jsonl for the AI-assisted evaluators (azure-ai-evaluation).

using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

var runsPerCase = args.Length > 0 && int.TryParse(args[0], out var parsed) && parsed > 0 ? parsed : 3;

var json = await File.ReadAllTextAsync("eval/cases.json");

var cases = JsonSerializer.Deserialize<List<EvalCase>>(json, JsonSerializerOptions.Web)
    ?? throw new InvalidOperationException("eval/cases.json is empty.");

Console.WriteLine($"{cases.Count} cases, {runsPerCase} runs each");
Console.WriteLine();

using var client = new HttpClient
{
    BaseAddress = new Uri(Environment.GetEnvironmentVariable("DIAGNOSTICS_API_URL") ?? "http://localhost:5054"),
    Timeout = TimeSpan.FromSeconds(120)
};

await using var jsonl = new StreamWriter("eval/results.jsonl");

var passedRuns = 0;
var passedCases = 0;

foreach (var testCase in cases)
{
    var results = new List<RunResult>();

    for (var run = 0; run < runsPerCase; run++)
    {
        var runResult = await RunAsync(client, testCase);
        results.Add(runResult);

        if (runResult.Response is not null)
        {
            await jsonl.WriteLineAsync(ToJsonLine(testCase, run + 1, runResult.Response));
        }
    }

    var passed = results.Count(r => r.Passed);
    passedRuns += passed;

    if (passed == runsPerCase)
    {
        passedCases++;
    }

    Console.WriteLine(
        $"{testCase.Id,-32} {passed}/{runsPerCase}" +
        $"   tools {results.Count(r => r.ToolsOk)}/{runsPerCase}" +
        $"   contains {results.Count(r => r.ContainsOk)}/{runsPerCase}" +
        $"   sources {results.Count(r => r.SourcesOk)}/{runsPerCase}" +
        $"   severity {results.Count(r => r.SeverityOk)}/{runsPerCase}");

    for (var i = 0; i < results.Count; i++)
    {
        foreach (var failure in results[i].Failures)
        {
            Console.WriteLine($"    run {i + 1}: {failure}");
        }
    }
}

Console.WriteLine();
Console.WriteLine($"Cases fully passed: {passedCases}/{cases.Count}, runs passed: {passedRuns}/{cases.Count * runsPerCase}");

return passedCases == cases.Count ? 0 : 1;

static async Task<RunResult> RunAsync(HttpClient client, EvalCase testCase)
{
    DiagnosticResult? result;

    try
    {
        using var response = await client.PostAsJsonAsync("/api/diagnostics", new { question = testCase.Question });

        if (!response.IsSuccessStatusCode)
        {
            return RunResult.Error($"HTTP {(int)response.StatusCode}");
        }

        result = await response.Content.ReadFromJsonAsync<DiagnosticResult>();
    }
    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
    {
        return RunResult.Error(ex.Message);
    }

    if (result is null)
    {
        return RunResult.Error("Empty response");
    }

    var failures = new List<string>();

    var toolsOk = CheckTools(testCase, result, failures);
    var containsOk = CheckContains(testCase, result, failures);
    var sourcesOk = CheckSources(testCase, result, failures);
    var severityOk = CheckSeverity(testCase, result, failures);

    return new RunResult(toolsOk, containsOk, sourcesOk, severityOk, failures) { Response = result };
}

// One line in the input format of azure-ai-evaluation: query and response for all evaluators,
// context (retrieved chunks plus live tool results) for groundedness, tool_calls for tool call accuracy.
// File Search is a built-in tool, so it goes into context, not into tool_calls.
static string ToJsonLine(EvalCase testCase, int run, DiagnosticResult result)
{
    var context = new List<string>();
    var toolCalls = new List<object>();

    foreach (var call in result.ToolCalls)
    {
        if (call.Name == "file_search")
        {
            foreach (var chunk in ReadChunks(call.Result))
            {
                context.Add($"[{chunk.Filename}]\n{chunk.Text}");
            }
        }
        else
        {
            toolCalls.Add(new
            {
                type = "tool_call",
                tool_call_id = $"call_{toolCalls.Count + 1}",
                name = call.Name,
                arguments = ReadArguments(call.Arguments)
            });

            context.Add($"[{call.Name} {call.Arguments}]\n{call.Result}");
        }
    }

    return JsonSerializer.Serialize(new
    {
        id = testCase.Id,
        run,
        query = testCase.Question,
        response = result.Answer,
        context = string.Join("\n\n", context.Distinct()),
        tool_calls = toolCalls,
        sources = result.Sources
    });
}

static Chunk[] ReadChunks(string json)
{
    try
    {
        return JsonSerializer.Deserialize<Chunk[]>(json, JsonSerializerOptions.Web) ?? [];
    }
    catch (JsonException)
    {
        return [];
    }
}

static object ReadArguments(string arguments)
{
    try
    {
        using var document = JsonDocument.Parse(arguments);
        return document.RootElement.Clone();
    }
    catch (JsonException)
    {
        return arguments;
    }
}

// null = any tool calls are fine, [] = no get_machine_status call expected.
static bool CheckTools(EvalCase testCase, DiagnosticResult result, List<string> failures)
{
    if (testCase.ExpectedMachineIds is null)
    {
        return true;
    }

    var otherCalls = result.ToolCalls
        .Where(call => call.Name is not ("get_machine_status" or "file_search"))
        .Select(call => call.Name)
        .Distinct()
        .ToList();

    var actual = result.ToolCalls
        .Where(call => call.Name == "get_machine_status")
        .Select(call => ReadMachineId(call.Arguments))
        .Distinct()
        .Order()
        .ToList();

    var expected = testCase.ExpectedMachineIds
        .Select(id => (int?)id)
        .Distinct()
        .Order()
        .ToList();

    if (otherCalls.Count == 0 && actual.SequenceEqual(expected))
    {
        var machineCalls = result.ToolCalls.Where(call => call.Name == "get_machine_status").ToList();

        if (testCase.ExpectToolError == true && !machineCalls.All(call => call.Result.Contains("\"error\"")))
        {
            failures.Add("tools: expected an error result from get_machine_status");
            return false;
        }

        return true;
    }

    var message = $"tools: expected [{string.Join(", ", expected)}], got [{string.Join(", ", actual.Select(id => id?.ToString() ?? "invalid"))}]";

    if (otherCalls.Count > 0)
    {
        message += $", other calls: {string.Join(", ", otherCalls)}";
    }

    failures.Add(message);
    return false;
}

static bool CheckContains(EvalCase testCase, DiagnosticResult result, List<string> failures)
{
    var missing = (testCase.AnswerMustContain ?? [])
        .Where(value => !ContainsValue(result.Answer, value))
        .ToList();

    // Patterns that must not appear, e.g. invented dates for an unanswerable question.
    var forbidden = (testCase.AnswerMustNotMatch ?? [])
        .Where(pattern => Regex.IsMatch(result.Answer, pattern, RegexOptions.IgnoreCase))
        .ToList();

    if (missing.Count == 0 && forbidden.Count == 0)
    {
        return true;
    }

    if (missing.Count > 0)
    {
        failures.Add($"contains: missing {string.Join(", ", missing)} in \"{Shorten(result.Answer)}\"");
    }

    if (forbidden.Count > 0)
    {
        failures.Add($"contains: forbidden pattern {string.Join(", ", forbidden)} in \"{Shorten(result.Answer)}\"");
    }

    return false;
}

// Expected sources must all be cited; extra sources are fine.
static bool CheckSources(EvalCase testCase, DiagnosticResult result, List<string> failures)
{
    var missing = (testCase.ExpectedSources ?? [])
        .Where(source => !result.Sources.Contains(source, StringComparer.OrdinalIgnoreCase))
        .ToList();

    if (missing.Count == 0)
    {
        return true;
    }

    var searched = result.ToolCalls.Any(call => call.Name == "file_search");

    failures.Add(searched
        ? $"sources: searched but not cited: {string.Join(", ", missing)}, got [{string.Join(", ", result.Sources)}]"
        : $"sources: no file_search call, missing {string.Join(", ", missing)}");
    return false;
}

// Severity from the structured answer (agent/diagnosis-schema.json); no expectedSeverity = not checked.
static bool CheckSeverity(EvalCase testCase, DiagnosticResult result, List<string> failures)
{
    if (testCase.ExpectedSeverity is null)
    {
        return true;
    }

    var actual = result.Diagnosis?.Severity;

    if (string.Equals(actual, testCase.ExpectedSeverity, StringComparison.OrdinalIgnoreCase))
    {
        return true;
    }

    failures.Add($"severity: expected {testCase.ExpectedSeverity}, got {actual ?? "none"}");
    return false;
}

static int? ReadMachineId(string arguments)
{
    try
    {
        using var document = JsonDocument.Parse(arguments);

        return document.RootElement.TryGetProperty("machineId", out var id) && id.TryGetInt32(out var value)
            ? value
            : null;
    }
    catch (JsonException)
    {
        return null;
    }
}

// Numbers match as whole numbers: "86.4" also matches "86,4", "62" also matches "62.0",
// but "62" does not match "162" or "62.5". Other text is a case-insensitive substring match.
static bool ContainsValue(string answer, string value)
{
    if (!Regex.IsMatch(value, @"^\d+(\.\d+)?$"))
    {
        return answer.Contains(value, StringComparison.OrdinalIgnoreCase);
    }

    var number = Regex.Escape(value).Replace(@"\.", "[.,]");

    return Regex.IsMatch(answer, $@"(?<!\d)(?<!\d[.,]){number}(?:[.,]0+)?(?![.,]?\d)");
}

static string Shorten(string text) =>
    text.Length <= 120 ? text.ReplaceLineEndings(" ") : text[..120].ReplaceLineEndings(" ") + "...";

public sealed record EvalCase(
    string Id,
    string Question,
    int[]? ExpectedMachineIds,
    string[]? AnswerMustContain,
    string[]? ExpectedSources,
    bool? ExpectToolError,
    string[]? AnswerMustNotMatch,
    string? ExpectedSeverity);
public sealed record ToolCall(string Name, string Arguments, string Result);
public sealed record DiagnosticResult(string Answer, Diagnosis? Diagnosis, string[] Sources, ToolCall[] ToolCalls);
public sealed record Diagnosis(string Severity);
public sealed record Chunk(string? Filename, double? Score, string? Text);

public sealed record RunResult(bool ToolsOk, bool ContainsOk, bool SourcesOk, bool SeverityOk, List<string> Failures)
{
    public DiagnosticResult? Response { get; init; }

    public bool Passed => ToolsOk && ContainsOk && SourcesOk && SeverityOk;

    public static RunResult Error(string message) => new(false, false, false, false, [message]);
}
