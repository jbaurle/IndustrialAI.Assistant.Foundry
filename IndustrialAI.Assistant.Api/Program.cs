using System.Text.Json;
using System.Text.RegularExpressions;
using Azure.AI.Projects;
using Azure.Identity;
using IndustrialAI.Assistant.Api;
using IndustrialAI.Assistant.Api.Machines;
using OpenAI.Responses;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddSingleton<MachineDataService>();

var app = builder.Build();

// OpenAPI document at /openapi/v1.json in Development.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

#pragma warning disable OPENAI001

var foundryEndpoint = builder.Configuration["Foundry:ProjectEndpoint"] ?? throw new InvalidOperationException("Foundry:ProjectEndpoint is missing.");
var agentName = builder.Configuration["Foundry:AgentName"] ?? throw new InvalidOperationException("Foundry:AgentName is missing.");

var projectClient = new AIProjectClient(endpoint: new Uri(foundryEndpoint), tokenProvider: new DefaultAzureCredential());
var responsesClient = projectClient.ProjectOpenAIClient.GetProjectResponsesClientForAgent(agentName);

// File Search sometimes leaves inline citation markers in the text. The sources come from the annotations instead.
var citationMarker = new Regex(@"\s*\uE200?(?:file)?cite(?:\uE202?turn\d+file\d+)+\uE201?", RegexOptions.Compiled);

// The model often writes a space between the marker and the punctuation, which is left over as "flow ." after the marker is removed.
var spaceBeforePunctuation = new Regex(@"[ \t]+(?=[.,;:!?)])", RegexOptions.Compiled);

app.MapPost("/api/diagnostics", async (
    DiagnosticRequest request, MachineDataService machines, CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.Question))
    {
        return Results.BadRequest(new { error = "Question must not be empty." });
    }

    // FileSearchCallResults returns the retrieved chunks, which groundedness evaluation needs as context.
    var options = new CreateResponseOptions
    {
        InputItems = { ResponseItem.CreateUserMessageItem(request.Question) },
        IncludedProperties = { IncludedResponseProperty.FileSearchCallResults }
    };

    // The token is HttpContext.RequestAborted: when the client cancels, the agent run stops here too.
    var response = (await responsesClient.CreateResponseAsync(options, cancellationToken)).Value;

    var functionCalls = response.OutputItems.OfType<FunctionCallResponseItem>().ToList();
    var iterations = 0;
    var toolCalls = new List<ToolCall>();

    AddFileSearchCalls(response.OutputItems, toolCalls);

    while (functionCalls.Count > 0)
    {
        if (++iterations > 5)
        {
            return Results.Problem("The agent requested too many tool calls.", statusCode: 502);
        }

        var outputs = new List<FunctionCallOutputResponseItem>();

        foreach (var call in functionCalls)
        {
            string result;

            switch (call.FunctionName)
            {
                case "get_machine_status":
                    try
                    {
                        using var arguments = JsonDocument.Parse(call.FunctionArguments);
                        var machineId = arguments.RootElement.GetProperty("machineId").GetInt32();
                        var status = machines.GetMachineStatus(machineId);

                        result = status is not null
                            ? JsonSerializer.Serialize(status, JsonSerializerOptions.Web)
                            : JsonSerializer.Serialize(new { error = $"Machine {machineId} not found" });
                    }
                    catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
                    {
                        result = JsonSerializer.Serialize(new { error = "Invalid arguments, expected {\"machineId\": <int>}" });
                    }
                    break;

                default:
                    result = JsonSerializer.Serialize(new { error = $"Unknown function {call.FunctionName}" });
                    break;
            }

            outputs.Add(ResponseItem.CreateFunctionCallOutputItem(call.CallId, result));

            toolCalls.Add(new ToolCall(call.FunctionName, call.FunctionArguments.ToString(), result));
        }

        var followUp = new CreateResponseOptions
        {
            PreviousResponseId = response.Id,
            IncludedProperties = { IncludedResponseProperty.FileSearchCallResults }
        };

        foreach (var output in outputs)
        {
            followUp.InputItems.Add(output);
        }

        response = (await responsesClient.CreateResponseAsync(followUp, cancellationToken)).Value;
        AddFileSearchCalls(response.OutputItems, toolCalls);

        functionCalls = response.OutputItems.OfType<FunctionCallResponseItem>().ToList();
    }

    var sources = response.OutputItems
        .OfType<MessageResponseItem>()
        .SelectMany(message => message.Content)
        .SelectMany(part => part.OutputTextAnnotations)
        .OfType<FileCitationMessageAnnotation>()
        .Select(citation => citation.Filename)
        .Where(fileName => !string.IsNullOrEmpty(fileName))
        .Distinct()
        .ToList();

    // The agent answers with the JSON of agent/diagnosis-schema.json. Citation markers can sit inside its strings;
    // removing them from the raw text cleans every field at once.
    var outputText = spaceBeforePunctuation.Replace(citationMarker.Replace(response.GetOutputText(), string.Empty), string.Empty);
    Diagnosis? diagnosis;

    try
    {
        diagnosis = JsonSerializer.Deserialize<Diagnosis>(outputText, JsonSerializerOptions.Web);
    }
    catch (JsonException)
    {
        diagnosis = null;
    }

    if (diagnosis is null)
    {
        return Results.Problem("The agent did not answer with the diagnosis JSON. Run tools/SetupAgent.cs to update the agent.", statusCode: 502);
    }

    return Results.Ok(new
    {
        answer = diagnosis.ToMarkdown(),
        diagnosis,
        sources,
        toolCalls
    });
});

// File Search runs inside Foundry, outside the function-call loop. Record it so the eval can see it.
// Result holds the retrieved chunks (file name, score, text) as JSON.
static void AddFileSearchCalls(IEnumerable<ResponseItem> items, List<ToolCall> toolCalls)
{
    foreach (var call in items.OfType<FileSearchCallResponseItem>())
    {
        var chunks = call.Results.Select(chunk => new { filename = chunk.Filename, score = chunk.Score, text = chunk.Text });

        toolCalls.Add(new ToolCall("file_search", JsonSerializer.Serialize(call.Queries), JsonSerializer.Serialize(chunks)));
    }
}

#pragma warning restore OPENAI001

app.Run();

public sealed record DiagnosticRequest(string Question);
public sealed record ToolCall(string Name, string Arguments, string Result);