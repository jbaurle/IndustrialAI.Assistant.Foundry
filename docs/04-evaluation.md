# 4. Evaluation

Goal: measure whether the agent uses the right tools, returns the right values and cites the right
sources, over several runs per question.

## Why the API returns tool calls

`/api/diagnostics` returns `toolCalls` together with the answer. This field lists every
`get_machine_status` call with arguments and result, and every `file_search` call with its queries and the retrieved chunks
(file name, score, text). The API requests the chunks with
`IncludedProperties = { IncludedResponseProperty.FileSearchCallResults }`. A test can check what the
agent did, not only what it wrote.

## Rule checks

`eval/cases.json` holds 10 cases. They cover:

- single machines
- a comparison of two machines
- an unknown machine
- questions the manuals answer
- the alarm history (old values, not live)
- a German question
- an unanswerable question

Each case defines:

- `expectedMachineIds`: machine IDs for `get_machine_status`, `null` = any, `[]` = no call
- `answerMustContain`: values the answer must contain (comma decimals count too)
- `answerMustNotMatch`: regexes the answer must not match, e.g. an invented service date
- `expectedSources`: files that must be cited
- `expectToolError`: the tool must return an error (unknown machine)
- `expectedSeverity`: `severity` of the structured answer (step 6), e.g. `warning` for machine 3

Steps:

1. Start the API.
2. `dotnet run tools/RunEvaluation.cs 3` runs every case 3 times. The exit code is 1 if a run failed.
3. The output separates "no file_search call" from "searched but not cited".
4. The script writes every answered run to `eval/results.jsonl` for the next step.

## AI-assisted evaluators

`labs/evaluation/evaluate.py` scores `eval/results.jsonl` with groundedness, relevance and tool call
accuracy from `azure-ai-evaluation`, judged by `gpt-5-mini`. The script also uploads the run to the
Foundry project (portal, Evaluations).

```bash
python -m venv labs/evaluation/.venv
labs/evaluation/.venv/Scripts/pip install -r labs/evaluation/requirements.txt   # macOS/Linux: .venv/bin/pip
labs/evaluation/.venv/Scripts/python labs/evaluation/evaluate.py
```

`labs/evaluation/cloud_evaluate.py` runs the same evaluators in Foundry through the Evals API. The
script sends the rows inline with the run. The run needs no storage account.

Environment variables: `JUDGE_DEPLOYMENT` (default `gpt-5-mini`), `EVALUATION_NAME`.

## Pitfalls

- One passing run proves little. A rare failure (1 of 30 runs without sources) appeared only with
  several runs per case.
- gpt-5 judges are reasoning models. Pass `is_reasoning_model=True`.
- Pass the credential to the evaluator, not in `model_config`. `azure-ai-evaluation` 1.18.12 rejects it
  there.
- A small judge deployment hits 429 token limits. Retries succeed, but some rows can stay unscored.
- The data mapping must include every row field that an evaluator supports. Otherwise the Evals API
  rejects the run.
- Tool call accuracy cannot score rows without function calls.

## Saved runs

The saved runs are examples from one Foundry project. Each summary names the commit of the agent
files. Your own runs will differ, because both the answers and the judge come from language models.

- `eval/runs/2026-12-14-fresh-setup/`: an agent created with `SetupAgent.cs`, before structured
  output, 30 of 30 rule-check runs.
- `eval/runs/2026-12-15-structured-output/`: with structured output (step 6), 30 of 30 runs
  including the severity check.
