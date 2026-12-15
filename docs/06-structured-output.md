# 6. Structured output

Goal: the agent answers with JSON instead of Markdown, so clients and the evaluation can use
individual fields such as the severity.

Code: `agent/diagnosis-schema.json`, `agent/instructions.txt`, `tools/SetupAgent.cs`,
`IndustrialAI.Assistant.Api/Diagnosis.cs`, lab in `labs/structured-output/`.

## How it works

- `agent/diagnosis-schema.json` defines the answer with the fields `summary`, `severity` (`ok`,
  `warning`, `critical`, `unknown`), `observedFacts`, `possibleCauses` with `confidence`,
  `missingData` and `diagnosticSteps`. The schema is strict. Every field is required, and extra
  fields are not allowed.
- `SetupAgent.cs` sets the schema as `TextOptions` on the agent definition and saves a new agent
  version when the schema changes.
- The instructions describe what each field contains. `severity` is `unknown` when the machine is
  not found, when no limits are documented, or when the question is not about a machine's state.
- The API deserializes the answer into `Diagnosis` and returns it as `diagnosis`. It builds `answer`
  as Markdown from `diagnosis`, so the desktop app and the evaluators work as before. If the answer
  is not valid JSON, the API returns 502. This happens, for example, when the agent has not been
  updated.
- Live values and sources do not come from the JSON. They still come from the tool calls and the
  citation annotations, so the model cannot change them.

Response, shortened:

```json
{
  "answer": "Machine 3 is in a warning state ...\n\n## Observed facts\n- ...",
  "diagnosis": {
    "summary": "Machine 3 is in a warning state ...",
    "severity": "warning",
    "observedFacts": ["Live temperature 86.4 °C ..."],
    "possibleCauses": [{ "cause": "Insufficient coolant flow ...", "confidence": "high" }],
    "missingData": ["Pump running status ..."],
    "diagnosticSteps": ["Verify pump running status ..."]
  },
  "sources": ["machine-3-manual.txt", "pump-and-flow-sensor.txt"],
  "toolCalls": [...]
}
```

## Steps

1. Optional: run `dotnet run labs/structured-output/StructuredOutputLab.cs`. The lab copies the agent
   into a temporary agent with the schema and asks three questions. It prints JSON validity,
   severity and citations, then deletes the temporary agent.
2. `dotnet run tools/SetupAgent.cs` saves the agent version with the schema.
3. Start the API and ask "Why is machine 3 overheating?". `diagnosis.severity` is `warning`.
4. Run `dotnet run tools/RunEvaluation.cs 3`. The output has a `severity` column. Four cases define
   `expectedSeverity`. With 3 runs per case, 30 of 30 runs passed. The AI-assisted evaluators
   scored slightly higher than before structured output, see
   [eval/runs/2026-12-15-structured-output](../eval/runs/2026-12-15-structured-output/summary.md).

![Severity badge for machine 3](screenshots/desktop-machine-3.png)

## Pitfalls

- Foundry rejects `text.format` on a request that uses an agent. It returns HTTP 400
  `invalid_payload` with "Not allowed when agent is specified" and param `text`. The schema must be
  part of the agent definition.
- File Search still returns `FileCitationMessageAnnotation`s with JSON output. No inline markers
  appeared in the lab. A citation points to a position in the JSON text, not to a field, so sources
  are known per answer, not per fact.
- The old instructions asked for Markdown. The agent wrote it into the JSON strings, e.g. `**bold**`,
  and put headings and sub-bullets into separate array entries. The instructions now ask for plain
  text with one item per entry.
- `severity` is one value per answer. With several machines it is the most severe one.
- The section headings in `answer` come from the API and are in English, even for a German question.
