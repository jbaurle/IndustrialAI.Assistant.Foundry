# 5. WPF desktop app

Goal: a desktop client that shows the answer and what it is based on.

Code: `IndustrialAI.Assistant.Desktop/`. WPF on `net10.0-windows`, Windows only.

## What it shows

- Question input with **Ask** and, while the agent runs, **Cancel**.
- The answer, rendered as Markdown (MdXaml).
- A side panel with the live values per machine from `get_machine_status` (or the error for an
  unknown machine), the cited files and the File Search queries.

![Comparison of machine 3 and the unknown machine 7](screenshots/desktop-machine-3-and-7.png)

## How it works

- `DiagnosticsClient` posts to `/api/diagnostics`. The app has no Foundry dependency; all agent
  logic stays in the API.
- `MainViewModel` uses CommunityToolkit.Mvvm. `[RelayCommand(IncludeCancelCommand = true)]` creates
  `AskCommand` and `AskCancelCommand`. The cancellation token goes through `HttpClient` to the API,
  which passes `RequestAborted` to the agent call, so Cancel stops the agent run too.
- The side panel reads `toolCalls` from the response.
- `appsettings.json` sets `Api:BaseUrl` (default `http://localhost:5054`) and `Api:TimeoutSeconds`
  (default 120).

## Steps

1. Start the API.
2. `dotnet run --project IndustrialAI.Assistant.Desktop`
3. Ask "Compare machine 3 and machine 7". Machine 3 shows its values, machine 7 shows
   "Machine 7 not found".

## Answer formatting

The answer format comes from the agent instructions: `##` headings, bullet lists, bold key values.
The app renders what the agent writes; it does not reformat it.
