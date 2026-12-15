# Evaluation 2026-12-14, fresh setup

A new agent created from this repo with `tools/SetupAgent.cs` (own vector store, instructions as in
`agent/instructions.txt`, same instructions as agent v8 of the original setup). It shows what a reader
gets after following the README.

Rule checks (`tools/RunEvaluation.cs`, 3 runs per case): 30/30 runs passed.

AI-assisted evaluators (`labs/evaluation/evaluate.py`, judge gpt-5-mini, scale 1 to 5):

- Groundedness: 4.82 (28 of 30 rows scored)
- Relevance: 4.91 (22 of 30 rows scored)
- Tool call accuracy: 4.14 (21 of 30 rows scored)

Not every row got a score. Rows without a function call (manual-low-coolant-flow,
alarm-history-not-live) cannot get a tool call accuracy score, and the judge returned no result for
some other rows. Averages are over the scored rows.

Lower scores:

- manual-critical-temperature, tool call accuracy 2: the agent calls get_machine_status for a question
  about a documented limit, which needs no live values.
- unanswerable-last-service, tool call accuracy 2: same pattern; a service date question needs no live
  values. The instructions require a status call for every question about a specific machine.
- vibration-machine-4, groundedness 4: no limits are documented for machine 4, the answer still lists
  possible causes.

Files: `results.jsonl` (API answers), `scores.json` (evaluator output), `rule-checks-3-runs.txt`.
