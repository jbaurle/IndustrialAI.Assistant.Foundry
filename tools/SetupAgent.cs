#:package Azure.AI.Projects@2.0.1
#:package Azure.AI.Extensions.OpenAI@2.0.0
#:package Azure.Identity@1.21.0
#:package Microsoft.Extensions.Configuration.UserSecrets@10.0.0
#:package Microsoft.Extensions.Configuration.EnvironmentVariables@10.0.0
#:property NoWarn=OPENAI001
#:property PublishAot=false

// Creates or updates the Foundry agent from the files in this repo:
//   knowledge/*.txt              uploaded into a vector store for File Search (only when the agent has none yet)
//   agent/instructions.txt       the agent's instructions
//   agent/machine-tool.json      the get_machine_status function tool
//   agent/diagnosis-schema.json  the JSON schema of the answer (structured output)
// A new agent version is saved only when model, instructions, tool definition or schema changed.
//
// Run from the repo root:
//   dotnet run tools/SetupAgent.cs            create or update
//   dotnet run tools/SetupAgent.cs --delete   delete the agent, its vector store and the uploaded files

using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text.Json;
using System.Text.Json.Nodes;
using Azure.AI.Projects;
using Azure.AI.Projects.Agents;
using Azure.Identity;
using Microsoft.Extensions.Configuration;
using OpenAI.Files;
using OpenAI.Responses;
using OpenAI.VectorStores;

// Same user secrets as the API project; environment variables (Foundry__ProjectEndpoint) override them.
var config = new ConfigurationBuilder()
    .AddUserSecrets("9a15fe24-66f3-420c-a2f8-0c82050bcbb0")
    .AddEnvironmentVariables()
    .Build();

var endpoint = config["Foundry:ProjectEndpoint"] ?? throw new InvalidOperationException("Foundry:ProjectEndpoint is missing.");
var agentName = config["Foundry:AgentName"] ?? throw new InvalidOperationException("Foundry:AgentName is missing.");
var model = config["Foundry:ModelDeployment"] ?? "gpt-5-mini";

var projectClient = new AIProjectClient(new Uri(endpoint), new DefaultAzureCredential());
var admin = projectClient.AgentAdministrationClient;
var vectorStores = projectClient.ProjectOpenAIClient.GetVectorStoreClient();
var files = projectClient.ProjectOpenAIClient.GetOpenAIFileClient();

var latest = await GetLatestVersionAsync(admin, agentName);
var current = latest?.Definition as DeclarativeAgentDefinition;
var currentStoreIds = current?.Tools.OfType<FileSearchTool>().SelectMany(tool => tool.VectorStoreIds).Distinct().ToList() ?? [];

if (args.Contains("--delete"))
{
    if (latest is null)
    {
        Console.WriteLine($"Agent '{agentName}' does not exist. Nothing to do.");
        return;
    }

    await admin.DeleteAgentAsync(agentName);
    Console.WriteLine($"Deleted agent {agentName}");

    foreach (var storeId in currentStoreIds)
    {
        var fileIds = new List<string>();
        await foreach (var storeFile in vectorStores.GetVectorStoreFilesAsync(storeId))
        {
            fileIds.Add(storeFile.FileId);
        }

        await vectorStores.DeleteVectorStoreAsync(storeId);
        Console.WriteLine($"Deleted vector store {storeId}");

        foreach (var fileId in fileIds)
        {
            await files.DeleteFileAsync(fileId);
        }

        Console.WriteLine($"Deleted {fileIds.Count} files");
    }

    return;
}

Console.WriteLine(latest is null ? $"Agent '{agentName}' does not exist yet." : $"Agent '{agentName}', latest version {latest.Version}");

// The knowledge files are uploaded once. To upload changed files, delete the agent and run again.
var storeIds = currentStoreIds.Count > 0 ? currentStoreIds : [await CreateVectorStoreAsync(vectorStores, files, $"{agentName}-manuals")];

// LF line endings, so a Windows checkout with CRLF does not count as a change.
var instructions = (await File.ReadAllTextAsync("agent/instructions.txt")).ReplaceLineEndings("\n").Trim();
var tool = JsonNode.Parse(await File.ReadAllTextAsync("agent/machine-tool.json"))!;
var toolName = (string)tool["name"]!;
var toolDescription = (string)tool["description"]!;
var toolParameters = tool["parameters"]!;
const string DiagnosisFormatName = "diagnosis";
var diagnosisSchema = JsonNode.Parse(await File.ReadAllTextAsync("agent/diagnosis-schema.json"))!;

if (current is not null && IsUnchanged(current))
{
    Console.WriteLine("Model, instructions, tool and schema are unchanged. Nothing to do.");
    return;
}

var definition = new DeclarativeAgentDefinition(model)
{
    Instructions = instructions,
    ReasoningOptions = new ResponseReasoningOptions { ReasoningEffortLevel = ResponseReasoningEffortLevel.Low },
    // Structured output. Foundry rejects text.format per request when an agent is used, so it belongs here.
    TextOptions = new ResponseTextOptions
    {
        TextFormat = ResponseTextFormat.CreateJsonSchemaFormat(
            jsonSchemaFormatName: DiagnosisFormatName,
            jsonSchema: BinaryData.FromString(diagnosisSchema.ToJsonString()),
            jsonSchemaIsStrict: true)
    }
};

definition.Tools.Add(ResponseTool.CreateFileSearchTool(storeIds));
definition.Tools.Add(ResponseTool.CreateFunctionTool(
    functionName: toolName,
    functionParameters: BinaryData.FromString(toolParameters.ToJsonString()),
    strictModeEnabled: true,
    functionDescription: toolDescription));

var created = (await admin.CreateAgentVersionAsync(agentName, new ProjectsAgentVersionCreationOptions(definition))).Value;

Console.WriteLine($"Saved version {created.Version}");

bool IsUnchanged(DeclarativeAgentDefinition existing)
{
    var function = existing.Tools.OfType<FunctionTool>().SingleOrDefault(t => t.FunctionName == toolName);

    return existing.Model == model
        && existing.Instructions?.ReplaceLineEndings("\n").Trim() == instructions
        && function is not null
        && function.FunctionDescription == toolDescription
        && JsonNode.DeepEquals(JsonNode.Parse(function.FunctionParameters.ToString()), toolParameters)
        && JsonNode.DeepEquals(ReadSchema(existing.TextOptions?.TextFormat), diagnosisSchema);
}

// The json_schema format type is internal; its wire form is {"type":"json_schema","name":...,"schema":{...},"strict":true}.
static JsonNode? ReadSchema(ResponseTextFormat? format)
{
    if (format is null)
    {
        return null;
    }

    var json = JsonNode.Parse(ModelReaderWriter.Write(format, ModelReaderWriterOptions.Json).ToString());

    return (string?)json?["name"] == DiagnosisFormatName ? json["schema"] : null;
}

static async Task<ProjectsAgentVersion?> GetLatestVersionAsync(AgentAdministrationClient admin, string agentName)
{
    ProjectsAgentVersion? latest = null;

    try
    {
        await foreach (var version in admin.GetAgentVersionsAsync(agentName))
        {
            if (latest is null || version.CreatedAt > latest.CreatedAt)
            {
                latest = version;
            }
        }
    }
    catch (ClientResultException ex) when (ex.Status == 404)
    {
        return null;
    }

    return latest;
}

static async Task<string> CreateVectorStoreAsync(VectorStoreClient vectorStores, OpenAIFileClient files, string name)
{
    var options = new VectorStoreCreationOptions { Name = name };

    foreach (var path in Directory.GetFiles("knowledge", "*.txt").Order())
    {
        // Upload with the bare file name: the path overload stores "knowledge\x.txt", and that name ends up in the citations.
        await using var stream = File.OpenRead(path);
        var file = (await files.UploadFileAsync(stream, Path.GetFileName(path), FileUploadPurpose.Assistants)).Value;
        options.FileIds.Add(file.Id);
        Console.WriteLine($"Uploaded {Path.GetFileName(path)}");
    }

    var store = (await vectorStores.CreateVectorStoreAsync(options)).Value;

    // Indexing runs in the background; File Search finds nothing until it is completed.
    while (store.Status == VectorStoreStatus.InProgress)
    {
        await Task.Delay(TimeSpan.FromSeconds(2));
        store = (await vectorStores.GetVectorStoreAsync(store.Id)).Value;
    }

    if (store.Status != VectorStoreStatus.Completed || store.FileCounts.Failed > 0)
    {
        throw new InvalidOperationException($"Vector store {store.Id}: status {store.Status}, {store.FileCounts.Failed} files failed.");
    }

    Console.WriteLine($"Created vector store {name} ({store.Id}) with {store.FileCounts.Completed} files");
    return store.Id;
}
