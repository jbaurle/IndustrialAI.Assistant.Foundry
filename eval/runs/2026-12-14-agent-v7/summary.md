# Evaluation 2026-12-14, agent v7

Rule checks (tools/RunEvaluation.cs, 10 runs per case): 100/100 runs passed.

AI-assisted evaluators (labs/evaluation/evaluate.py, judge gpt-5-mini, 1 run per case, scale 1 to 5):

- Groundedness: 4.9
- Relevance: 4.8
- Tool call accuracy: 4.57 (7 rows; the 3 manual-only rows have no tool calls)

Lower scores:

- unanswerable-last-service, tool call accuracy 2: get_machine_status is not needed for a service date question. The v7 instructions require it for every machine question. Accepted.
- vibration-machine-4, groundedness 4: no limits documented for machine 4, the answer still lists possible causes.
- manual-critical-temperature and alarm-history-not-live, relevance 4: correct but short.

Files: results.jsonl (API answers), scores.json (evaluator output), rule-checks-10-runs.txt.
