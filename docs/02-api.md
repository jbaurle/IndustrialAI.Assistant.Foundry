# 2. .NET API

Goal: an ASP.NET Core endpoint that sends a question to the agent and returns the answer with its
sources.

Code: `IndustrialAI.Assistant.Api/Program.cs`.

## How it works

1. `AIProjectClient` with `DefaultAzureCredential` connects to the Foundry project.
2. `ProjectOpenAIClient.GetProjectResponsesClientForAgent(agentName)` returns a Responses API client
   bound to the agent. Model, instructions and tools come from the agent version in Foundry.
3. `CreateResponseAsync` runs the agent. The answer text is `response.GetOutputText()`.
4. The cited files come from `FileCitationMessageAnnotation.Filename` on the output text parts.
5. File Search can leave inline markers such as `fileciteturn0file1` in the text. A regex removes
   them. A second regex removes the space they leave before punctuation.

## Steps

1. Start the API: `dotnet run --project IndustrialAI.Assistant.Api`.
2. Send a question, with `curl` (README) or `IndustrialAI.Assistant.Api.http` in Visual Studio or
   VS Code.
3. Expected response, shortened:

   ```json
   {
     "answer": "## Possible causes ...",
     "sources": ["pump-and-flow-sensor.txt", "cooling-system-diagnostics.txt"],
     "toolCalls": [{ "name": "file_search", "arguments": "[\"low coolant flow causes\"]", "result": "[...]" }]
   }
   ```

## Pitfalls

- Package versions: `Azure.AI.Projects` 2.0.1 and `Azure.AI.Extensions.OpenAI` 2.0.0.
  `Azure.AI.Extensions.OpenAI` is built against `OpenAI` 2.9.1. A direct reference to `OpenAI` 2.14.0
  compiles but fails at runtime with
  `MissingMethodException: ResponsesClient..ctor(ClientPipeline, OpenAIClientOptions)`. Do not
  reference the `OpenAI` package. NuGet adds version 2.9.1 as a transitive dependency.
- Visual Studio `.http` requests time out after 20 seconds by default. Agent runs take 20 to 60
  seconds.
- The Foundry SDK types are marked experimental. `#pragma warning disable OPENAI001` in `Program.cs`
  silences the warning.
