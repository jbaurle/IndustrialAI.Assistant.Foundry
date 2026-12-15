# Runs the same three evaluators as evaluate.py, but in Foundry (cloud evaluation via the Evals API).
# The run appears in the new Foundry portal under Evaluations. Nothing is scored locally.
# Run tools/RunEvaluation.cs first, then from the repo root:
#   labs/evaluation/.venv/Scripts/python labs/evaluation/cloud_evaluate.py

import json
import os
import time
from datetime import date

from azure.ai.projects import AIProjectClient
from azure.identity import DefaultAzureCredential

from evaluate import RESULTS, TOOL_DEFINITIONS, project_endpoint

JUDGE = os.environ.get("JUDGE_DEPLOYMENT", "gpt-5-mini")
NAME = os.environ.get("EVALUATION_NAME", f"diagnostics-cloud-{date.today().isoformat()}")

# Shape of one dataset row. The evaluators read it through data_mapping ({{item.<field>}}).
ITEM_SCHEMA = {
    "type": "object",
    "properties": {
        "id": {"type": "string"},
        "query": {"type": "string"},
        "response": {"type": "string"},
        "context": {"type": "string"},
        "tool_calls": {"type": "array"},
        "tool_definitions": {"type": "array"},
    },
    "required": ["query", "response"],
}


def criterion(name: str, mapping: dict) -> dict:
    return {
        "type": "azure_ai_evaluator",
        "name": name,
        "evaluator_name": f"builtin.{name}",
        "initialization_parameters": {"deployment_name": JUDGE},
        "data_mapping": {field: f"{{{{item.{column}}}}}" for field, column in mapping.items()},
    }


def load_rows() -> list[dict]:
    rows = []
    with RESULTS.open(encoding="utf-8") as source:
        for line in source:
            row = json.loads(line)
            rows.append(
                {
                    "id": f"{row['id']}#{row['run']}",
                    "query": row["query"],
                    "response": row["response"],
                    "context": row["context"],
                    "tool_calls": row["tool_calls"],
                    "tool_definitions": TOOL_DEFINITIONS,
                }
            )
    return rows


def main() -> None:
    project = AIProjectClient(endpoint=project_endpoint(), credential=DefaultAzureCredential())
    client = project.get_openai_client()

    evaluation = client.evals.create(
        name=NAME,
        data_source_config={"type": "custom", "item_schema": ITEM_SCHEMA, "include_sample_schema": False},
        # The service rejects a run if a row has a field an evaluator supports but the mapping leaves out,
        # hence tool_definitions for groundedness and response for tool_call_accuracy.
        testing_criteria=[
            criterion("groundedness", {"query": "query", "response": "response", "context": "context", "tool_definitions": "tool_definitions"}),
            criterion("relevance", {"query": "query", "response": "response"}),
            criterion("tool_call_accuracy", {"query": "query", "response": "response", "tool_calls": "tool_calls", "tool_definitions": "tool_definitions"}),
        ],
    )

    # The rows go inline with the run, so no dataset upload or storage account is needed.
    run = client.evals.runs.create(
        eval_id=evaluation.id,
        name=NAME,
        data_source={
            "type": "jsonl",
            "source": {"type": "file_content", "content": [{"item": row} for row in load_rows()]},
        },
    )

    print(f"Eval {evaluation.id}, run {run.id} started")

    while run.status not in ("completed", "failed", "canceled"):
        time.sleep(10)
        run = client.evals.runs.retrieve(run_id=run.id, eval_id=evaluation.id)
        print(f"  {run.status}")

    print()
    print(f"Status: {run.status}")

    if run.error:
        print(f"Error: {run.error}")

    for result in run.per_testing_criteria_results or []:
        print(f"{result.testing_criteria}: {result.passed} passed, {result.failed} failed")

    print()
    print(f"Foundry portal: {run.report_url}")


if __name__ == "__main__":
    main()
