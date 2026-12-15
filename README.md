# Industrial AI Assistant (Foundry)

A support assistant for machine diagnostics, built on Microsoft Foundry and .NET 10. It answers
questions such as "Why is machine 3 overheating?" by combining two sources:

- **Documentation** through File Search (RAG) over four machine manuals in `knowledge/`.
- **Live machine data** through function calling. The agent calls `get_machine_status`, and the API
  runs it against simulated sensor values.

The repo also contains an evaluation set with rule checks and AI-assisted evaluators, and a WPF
desktop client.

The article [How to build a support assistant with Microsoft Foundry and .NET 10](https://www.parago.de/en/blog/how-to-build-a-support-assistant-with-microsoft-foundry-and-dotnet-10/)
describes the project step by step.

![Desktop app answering "Why is machine 3 overheating?"](docs/screenshots/desktop-machine-3.png)

## Architecture

![Architecture: desktop app and evaluation call the API, the API runs the Foundry agent, the agent uses File Search and calls get_machine_status back in the API](docs/architecture.png)

Diagram source: [docs/architecture.mmd](docs/architecture.mmd) (Mermaid).

The agent decides which tools to use. File Search runs inside Foundry. `get_machine_status` is a
function tool. Foundry returns the call to the API. The API runs it and sends the result back. This
repeats until the agent has its answer. The agent answers with JSON (summary, severity, facts,
causes, missing data, diagnostic steps). The API returns it as `diagnosis` and as Markdown in
`answer`, with the cited files and every tool call.

## Repository layout

| Path | Content |
| --- | --- |
| `agent/instructions.txt` | Agent instructions |
| `agent/machine-tool.json` | Definition of the `get_machine_status` function tool |
| `agent/diagnosis-schema.json` | JSON schema of the agent's answer (structured output) |
| `knowledge/` | The four manuals the agent searches |
| `tools/SetupAgent.cs` | Creates or updates the agent from `agent/` and `knowledge/` |
| `IndustrialAI.Assistant.Api/` | Minimal API with the endpoint `POST /api/diagnostics` |
| `IndustrialAI.Assistant.Desktop/` | WPF client (Windows only) |
| `eval/cases.json` | 10 evaluation cases |
| `tools/RunEvaluation.cs` | Rule checks: tool calls, values in the answer, cited sources |
| `labs/evaluation/` | AI-assisted evaluators (Python, `azure-ai-evaluation`), local and in Foundry |
| `labs/structured-output/` | Lab: checks whether File Search still returns citations with a JSON schema |
| `eval/runs/` | Saved evaluation runs with summaries |
| `docs/` | Step-by-step guides per phase and the article as PDF |

## Prerequisites

- Azure subscription with a Microsoft Foundry project and a `gpt-5-mini` model deployment
- Role **Foundry User** (or Owner) on the Foundry project
- For the Python evaluators, also **Cognitive Services OpenAI User** on the Foundry resource
- [.NET SDK](https://dotnet.microsoft.com/download) 10 or later (tested with 11.0.101), [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli)
- Python 3.11 or later (tested with 3.11 and 3.13), only for `labs/evaluation`
- Windows, only for the desktop app

Authentication uses `DefaultAzureCredential`. There are no API keys. Sign in with `az login`.

## Quickstart

Run all commands from the repo root.

```bash
az login

# 1. Configuration: project endpoint from the Foundry portal (project overview), any agent name.
dotnet user-secrets set "Foundry:ProjectEndpoint" "https://<resource>.services.ai.azure.com/api/projects/<project>" --project IndustrialAI.Assistant.Api
dotnet user-secrets set "Foundry:AgentName" "IndustrialSupportAgent" --project IndustrialAI.Assistant.Api

# 2. Create the agent: uploads knowledge/, creates the vector store, saves the agent version.
dotnet run tools/SetupAgent.cs

# 3. Start the API on http://localhost:5054.
dotnet run --project IndustrialAI.Assistant.Api

# 4. In a second terminal: ask a question.
curl -X POST http://localhost:5054/api/diagnostics -H "Content-Type: application/json" -d "{\"question\": \"Why is machine 3 overheating?\"}"

# 5. Run the evaluation (3 runs per case).
dotnet run tools/RunEvaluation.cs 3

# 6. Windows: start the desktop app.
dotnet run --project IndustrialAI.Assistant.Desktop
```

You can set environment variables instead of user secrets. All .NET projects, tools and Python
scripts read `Foundry__ProjectEndpoint` and `Foundry__AgentName`. `Foundry__ModelDeployment` changes
the model deployment for `SetupAgent.cs` (default `gpt-5-mini`).

To remove everything `SetupAgent.cs` created: `dotnet run tools/SetupAgent.cs --delete`.

## Step-by-step guides

1. [Agent with File Search](docs/01-agent-and-file-search.md)
2. [.NET API](docs/02-api.md)
3. [Tool calling with live machine data](docs/03-tool-calling.md)
4. [Evaluation](docs/04-evaluation.md)
5. [WPF desktop app](docs/05-desktop-app.md)
6. [Structured output](docs/06-structured-output.md)

## Results

An example run with the current agent files passed 30 of 30 rule-check runs (10 cases, 3 runs
each, including the severity check). The AI-assisted evaluators scored groundedness 4.89 (27 rows
scored), relevance 4.96 (23 rows) and tool call accuracy 4.18 (22 rows) on a scale of 1 to 5.
Details in [eval/runs/2026-12-15-structured-output](eval/runs/2026-12-15-structured-output/summary.md).
Your own runs will differ: the answers and the judge are language models.

## Limitations

- The API is a local demo. It has no authentication and runs on HTTP only.
- The machine data is simulated (`MachineDataService.cs`, machines 1 to 5).
- `Azure.AI.Extensions.OpenAI` 2.0.0 is built against `OpenAI` 2.9.1. Do not add a direct reference
  to a newer `OpenAI` package. The project compiles but fails at runtime with a
  `MissingMethodException`.
- Agent runs with tool calls and File Search take 20 to 60 seconds.
- Answers come from a language model and can vary between runs. The evaluation shows how much.

## Articles

- [How to build a support assistant with Microsoft Foundry and .NET 10](https://www.parago.de/en/blog/how-to-build-a-support-assistant-with-microsoft-foundry-and-dotnet-10/), December 2026, also as [PDF](docs/how-to-build-a-support-assistant-with-microsoft-foundry-and-dotnet-10.pdf).

## License

[MIT](LICENSE)
