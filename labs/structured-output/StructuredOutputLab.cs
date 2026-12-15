#:package Azure.AI.Projects@2.0.1
#:package Azure.AI.Extensions.OpenAI@2.0.0
#:package Azure.Identity@1.21.0
#:package Microsoft.Extensions.Configuration.UserSecrets@10.0.0
#:package Microsoft.Extensions.Configuration.EnvironmentVariables@10.0.0
#:property NoWarn=OPENAI001
#:property PublishAot=false

// Lab: does File Search still return file citations when the agent answers with a JSON schema?
// Foundry rejects text.format per request when an agent is specified (HTTP 400 "Not allowed when agent is specified"),
// so the schema has to be part of the agent definition. The lab copies the latest version of the real agent
// (instructions, File Search, get_machine_status) into a temporary agent "<name>-structured-lab" with the JSON schema,
// asks a few questions, reports JSON valid, severity, citations and leftover markers, and deletes the lab agent again.
// The real agent is not changed.
//
// Run from the repo root: dotnet run labs/structured-output/StructuredOutputLab.cs

using System.Text.Json;
using System.Text.RegularExpressions;
using System.ClientModel;
using Azure.AI.Projects;
using Azure.AI.Projects.Agents;
using Azure.Identity;
using Microsoft.Extensions.Configuration;
using OpenAI.Responses;

var config = new ConfigurationBuilder()
    .AddUserSecrets("9a15fe24-66f3-420c-a2f8-0c82050bcbb0")
    .AddEnvironmentVariables()
    .Build();

var endpoint = config["Foundry:ProjectEndpoint"] ?? throw new InvalidOperationException("Foundry:ProjectEndpoint is missing.");
var agentName = config["Foundry:AgentName"] ?? throw new InvalidOperationException("Foundry:AgentName is missing.");

var projectClient = new AIProjectClient(new Uri(endpoint), new DefaultAzureCredential());
var admin = projectClient.AgentAdministrationClient;
var labAgentName = $"{agentName}-structured-lab";

// Strict mode: every property required, no extra properties.
const string schema = """
{
  "type": "object",
  "properties": {
    "summary": { "type": "string" },
    "severity": { "type": "string", "enum": ["ok", "warning", "critical", "unknown"] },
    "observedFacts": { "type": "array", "items": { "type": "string" } },
    "possibleCauses": {
      "type": "array",
      "items": {
        "type": "object",
        "properties": {
          "cause": { "type": "string" },
          "confidence": { "type": "string", "enum": ["low", "medium", "high"] }
        },
        "required": ["cause", "confidence"],
        "additionalProperties": false
      }
    },
    "missingData": { "type": "array", "items": { "type": "string" } },
    "diagnosticSteps": { "type": "array", "items": { "type": "string" } }
  },
  "required": ["summary", "severity", "observedFacts", "possibleCauses", "missingData", "diagnosticSteps"],
  "additionalProperties": false
}
""";

var textOptions = new ResponseTextOptions
{
    TextFormat = ResponseTextFormat.CreateJsonSchemaFormat("diagnosis", BinaryData.FromString(schema), jsonSchemaIsStrict: true)
};

ProjectsAgentVersion? latest = null;
await foreach (var version in admin.GetAgentVersionsAsync(agentName))
{
    if (latest is null || version.CreatedAt > latest.CreatedAt)
    {
        latest = version;
    }
}

var source = latest?.Definition as DeclarativeAgentDefinition
    ?? throw new InvalidOperationException($"Agent '{agentName}' not found or not a prompt agent.");

var labDefinition = new DeclarativeAgentDefinition(source.Model)
{
    Instructions = source.Instructions,
    ReasoningOptions = source.ReasoningOptions,
    TextOptions = textOptions
};

foreach (var tool in source.Tools)
{
    labDefinition.Tools.Add(tool);
}

var labVersion = (await admin.CreateAgentVersionAsync(labAgentName, new ProjectsAgentVersionCreationOptions(labDefinition))).Value;
Console.WriteLine($"Created {labAgentName} version {labVersion.Version} from {agentName} version {latest!.Version}");
Console.WriteLine();

var responses = projectClient.ProjectOpenAIClient.GetProjectResponsesClientForAgent(labAgentName);

// Same simulated values as MachineDataService.
var machines = new Dictionary<int, object>
{
    [1] = new { machineId = 1, temperatureC = 62.0, coolantFlowLpm = 18.5, vibrationMmS = 1.9 },
    [3] = new { machineId = 3, temperatureC = 86.4, coolantFlowLpm = 12.3, vibrationMmS = 4.8 },
    [4] = new { machineId = 4, temperatureC = 65.0, coolantFlowLpm = 17.2, vibrationMmS = 7.4 },
};

var citationMarker = new Regex(@"\uE200|\uE201|\uE202|filecite|turn\d+file\d+");

string[] questions =
[
    "Why is machine 3 overheating?",
    "What is the status of machine 7?",
    "Warum vibriert Maschine 4 so stark?",
];

try
{
    foreach (var question in questions)
    {
        Console.WriteLine($"=== {question}");

        try
        {
            var response = (await responses.CreateResponseAsync(new CreateResponseOptions
            {
                InputItems = { ResponseItem.CreateUserMessageItem(question) }
            })).Value;

            var calls = response.OutputItems.OfType<FunctionCallResponseItem>().ToList();
            var toolNames = new List<string>();
            CollectFileSearch(response, toolNames);

            for (var i = 0; calls.Count > 0 && i < 5; i++)
            {
                var followUp = new CreateResponseOptions { PreviousResponseId = response.Id };

                foreach (var call in calls)
                {
                    using var arguments = JsonDocument.Parse(call.FunctionArguments);
                    var id = arguments.RootElement.GetProperty("machineId").GetInt32();
                    var result = machines.TryGetValue(id, out var status) ? status : new { error = $"Machine {id} not found" };
                    followUp.InputItems.Add(ResponseItem.CreateFunctionCallOutputItem(call.CallId, JsonSerializer.Serialize(result)));
                    toolNames.Add($"{call.FunctionName}({id})");
                }

                response = (await responses.CreateResponseAsync(followUp)).Value;
                CollectFileSearch(response, toolNames);
                calls = response.OutputItems.OfType<FunctionCallResponseItem>().ToList();
            }

            var text = response.GetOutputText();
            var citations = response.OutputItems
                .OfType<MessageResponseItem>()
                .SelectMany(message => message.Content)
                .SelectMany(part => part.OutputTextAnnotations)
                .OfType<FileCitationMessageAnnotation>()
                .ToList();

            Console.WriteLine($"Tools:      {string.Join(", ", toolNames)}");
            Console.WriteLine($"Citations:  {citations.Count} ({string.Join(", ", citations.Select(c => c.Filename).Distinct())})");
            Console.WriteLine($"Markers:    {(citationMarker.IsMatch(text) ? "yes, inside the JSON text" : "none")}");

            try
            {
                using var json = JsonDocument.Parse(text);
                Console.WriteLine($"JSON:       valid, severity = {json.RootElement.GetProperty("severity").GetString()}");
            }
            catch (JsonException ex)
            {
                Console.WriteLine($"JSON:       INVALID ({ex.Message})");
            }

            Console.WriteLine(text);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Request failed: {ex.GetType().Name}: {ex.Message}");
        }

        Console.WriteLine();
    }
}
finally
{
    await admin.DeleteAgentAsync(labAgentName);
    Console.WriteLine($"Deleted {labAgentName}");
}

static void CollectFileSearch(ResponseResult response, List<string> toolNames)
{
    foreach (var _ in response.OutputItems.OfType<FileSearchCallResponseItem>())
    {
        toolNames.Add("file_search");
    }
}
