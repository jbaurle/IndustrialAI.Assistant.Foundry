# Evaluation 2026-12-15, structured output

Agent files of commit a3c1d26: the JSON schema from `agent/diagnosis-schema.json` and the adjusted
answer format in `agent/instructions.txt`. The API builds `answer` as Markdown from the JSON, so the
evaluators score the same kind of text as before.

Rule checks (`tools/RunEvaluation.cs`, 3 runs per case): 30/30 runs passed, including the new
severity check (four cases with `expectedSeverity`).

AI-assisted evaluators (`labs/evaluation/evaluate.py`, judge gpt-5-mini, scale 1 to 5):

- Groundedness: 4.89 (27 of 30 rows scored)
- Relevance: 4.96 (23 of 30 rows scored)
- Tool call accuracy: 4.18 (22 of 30 rows scored)

The run before structured output (`2026-12-14-fresh-setup`) scored 4.82, 4.91 and 4.14. That run
used a different agent with its own vector store, and with about 25 scored rows and a model as judge
the differences are within the variation between runs. The result: structured output did not make
the scores worse. It does not show an improvement.

Averages are over the scored rows. Rows without a function call cannot get a tool call accuracy
score, and the judge returned no result for some other rows.

Lower scores:

- unanswerable-last-service, tool call accuracy 1 in all three runs: the agent calls
  get_machine_status for a service date question. Same pattern as before, caused by the instruction
  to call the tool for every question about a specific machine.
- manual-critical-temperature, tool call accuracy 2 in two runs: same pattern for a question about a
  documented limit.
- vibration-machine-4 (runs 1 and 2) and manual-critical-temperature (run 2), groundedness 4.

Files: `results.jsonl` (API answers), `scores.json` (evaluator output), `rule-checks-3-runs.txt`.
