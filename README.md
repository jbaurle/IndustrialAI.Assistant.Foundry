# Industrial AI Assistant

A support assistant for machine diagnostics, built on Microsoft Foundry and .NET 10. It answers
questions such as "Why is machine 3 overheating?" by combining two sources:

- **Documentation** through File Search (RAG) over four machine manuals in `knowledge/`.
- **Live machine data** through function calling: the agent calls `get_machine_status`, the API runs
  it against simulated sensor values.

The repo also contains an evaluation set with rule checks and AI-assisted evaluators, and a WPF
desktop client.

![Desktop app answering "Why is machine 3 overheating?"](docs/screenshots/desktop-machine-3.png)

## Architecture

```mermaid
flowchart LR
    Desktop["WPF desktop app&nbsp;&nbsp;"] -->|"POST /api/diagnostics"| Api["ASP.NET Core API&nbsp;&nbsp;"]
    Eval["RunEvaluation.cs&nbsp;&nbsp;"] -->|"POST /api/diagnostics"| Api
    Api -->|"Responses API"| Agent["Foundry agent&nbsp;&nbsp;<br/>gpt-5-mini"]
    Agent --> FileSearch["File Search&nbsp;&nbsp;<br/>knowledge/*.txt&nbsp;&nbsp;"]
    Agent -.->|"get_machine_status&nbsp;&nbsp;"| Api
    Api --> Machines["MachineDataService&nbsp;&nbsp;<br/>simulated values&nbsp;&nbsp;"]
```

The agent decides which tools to use. File Search runs inside Foundry. `get_machine_status` is a
function tool: Foundry returns the call to the API, the API runs it and sends the result back until
the agent has its answer. The API returns the answer, the cited files and every tool call.

## Repository layout

| Path | Content |
| --- | --- |
| `agent/instructions.txt` | Agent instructions |
| `agent/machine-tool.json` | Definition of the `get_machine_status` function tool |
| `knowledge/` | The four manuals the agent searches |
| `tools/SetupAgent.cs` | Creates or updates the agent from `agent/` and `knowledge/` |
| `IndustrialAI.Assistant.Api/` | Minimal API with the endpoint `POST /api/diagnostics` |
| `IndustrialAI.Assistant.Desktop/` | WPF client (Windows only) |
| `eval/cases.json` | 10 evaluation cases |
| `tools/RunEvaluation.cs` | Rule checks: tool calls, values in the answer, cited sources |
| `labs/evaluation/` | AI-assisted evaluators (Python, `azure-ai-evaluation`), local and in Foundry |
| `eval/runs/` | Saved evaluation runs with summaries |
| `docs/` | Step-by-step guides per phase |

## Prerequisites

- Azure subscription with a Microsoft Foundry project and a `gpt-5-mini` model deployment
- Role **Foundry User** (or Owner) on the Foundry project; for the Python evaluators also
  **Cognitive Services OpenAI User** on the Foundry resource
- [.NET SDK](https://dotnet.microsoft.com/download) 10 or later (tested with 11.0.101), [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli)
- Python 3.11 or later (tested with 3.11 and 3.13), only for `labs/evaluation`
- Windows, only for the desktop app

Authentication uses `DefaultAzureCredential`. There are no API keys; sign in with `az login`.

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

Instead of user secrets, all .NET projects, tools and Python scripts also read the environment
variables `Foundry__ProjectEndpoint` and `Foundry__AgentName`. `Foundry__ModelDeployment` changes the
model deployment for `SetupAgent.cs` (default `gpt-5-mini`).

To remove everything `SetupAgent.cs` created: `dotnet run tools/SetupAgent.cs --delete`.

## Step-by-step guides

1. [Agent with File Search](docs/01-agent-and-file-search.md)
2. [.NET API](docs/02-api.md)
3. [Tool calling with live machine data](docs/03-tool-calling.md)
4. [Evaluation](docs/04-evaluation.md)
5. [WPF desktop app](docs/05-desktop-app.md)

## Results

A fresh agent created with `SetupAgent.cs` passed 30 of 30 rule-check runs (10 cases, 3 runs each).
The AI-assisted evaluators scored groundedness 4.82 (28 rows scored), relevance 4.91 (22 rows) and
tool call accuracy 4.14 (21 rows) on a scale of 1 to 5. Details in [eval/runs/2026-12-14-fresh-setup](eval/runs/2026-12-14-fresh-setup/summary.md).

## Limitations

- Local demo: the API has no authentication and runs on HTTP only.
- The machine data is simulated (`MachineDataService.cs`, machines 1 to 5).
- `Azure.AI.Extensions.OpenAI` 2.0.0 is built against `OpenAI` 2.9.1. Do not add a direct reference
  to a newer `OpenAI` package: it compiles, but fails at runtime with a `MissingMethodException`.
- Agent runs with tool calls and File Search take 20 to 60 seconds.
- Answers come from a language model and can vary between runs; the evaluation shows how much.

## Articles

The project is described in an article on [parago.de](https://www.parago.de). The link follows when
it is published.

## License

[MIT](LICENSE)
