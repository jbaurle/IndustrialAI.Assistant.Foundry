# 1. Agent with File Search

Goal: a Foundry agent that answers questions from the machine manuals and cites them.

## What gets created

`tools/SetupAgent.cs` creates three things in the Foundry project:

1. The four files from `knowledge/`, uploaded with purpose `assistants`.
2. A vector store `<agent name>-manuals` with these files. Indexing runs in the background. The script
   waits until indexing completes, because File Search finds nothing before that.
3. A prompt agent with model `gpt-5-mini` (reasoning effort low) and the instructions from
   `agent/instructions.txt`. It has two tools, File Search on the vector store and the function tool
   from `agent/machine-tool.json` (used from step 3 on).

## Steps

1. Sign in: `az login`.
2. Set the project endpoint and agent name (see README, Quickstart step 1).
3. Run `dotnet run tools/SetupAgent.cs`. Expected output:

   ```
   Agent 'IndustrialSupportAgent' does not exist yet.
   Uploaded cooling-system-diagnostics.txt
   Uploaded machine-3-manual.txt
   Uploaded pump-and-flow-sensor.txt
   Uploaded temperature-alarm-history.txt
   Created vector store IndustrialSupportAgent-manuals (vs_...) with 4 files
   Saved version 1
   ```

4. In the Foundry portal (ai.azure.com), open the project, then Agents, then your agent. Ask
   "What can cause low coolant flow?" in the Playground. The answer cites `pump-and-flow-sensor.txt`.

## Change the agent

- Edit `agent/instructions.txt`, `agent/machine-tool.json` or `agent/diagnosis-schema.json` (step 6),
  then run `SetupAgent.cs` again. It saves a new agent version only when the model, the
  instructions, the tools or the schema have changed.
- `SetupAgent.cs` builds the agent definition from the repo files. The new version drops settings
  that you changed only in the portal.
- `--delete` deletes the agent named in the configuration, its vector store and the uploaded files.
- `SetupAgent.cs` does not upload changed knowledge files again. Run
  `dotnet run tools/SetupAgent.cs --delete`, then create the agent again.

## Pitfalls

- Every change is a new agent version. Changes in the portal Playground reach the API only after
  **Save**. The API always uses the latest version.
- Upload files with their bare file name. With the path overload of `UploadFileAsync`, the stored
  name is `knowledge\machine-3-manual.txt`, and that name appears in every citation.
- The new Foundry portal cannot add function tools to an agent (December 2026). Its tool dialog
  offers OpenAPI, MCP, A2A and catalog tools only. Add function tools with the SDK.
