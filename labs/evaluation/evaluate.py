# Scores eval/results.jsonl with the AI-assisted evaluators of azure-ai-evaluation.
# Run tools/RunEvaluation.cs first, then from the repo root:
#   labs/evaluation/.venv/Scripts/python labs/evaluation/evaluate.py
#
# Judge model: JUDGE_DEPLOYMENT (default gpt-5-mini) in the Foundry resource of the project endpoint.
# Login: DefaultAzureCredential (az login). Needs the role "Cognitive Services OpenAI User" on the resource.

import json
import os
from datetime import date
from pathlib import Path
from urllib.parse import urlparse

from azure.ai.evaluation import (
    GroundednessEvaluator,
    RelevanceEvaluator,
    ToolCallAccuracyEvaluator,
    evaluate,
)
from azure.identity import DefaultAzureCredential

ROOT = Path(__file__).resolve().parents[2]
RESULTS = ROOT / "eval" / "results.jsonl"
INPUT = Path(__file__).parent / "input.jsonl"
OUTPUT = Path(__file__).parent / "scores.json"

# The tool definition the agent was created with (tools/SetupAgent.cs).
TOOL_DEFINITIONS = [json.loads((ROOT / "agent" / "machine-tool.json").read_text(encoding="utf-8"))]

USER_SECRETS_ID = "9a15fe24-66f3-420c-a2f8-0c82050bcbb0"


def project_endpoint() -> str:
    # Same configuration as the .NET projects: environment variable first, then the API's user secrets.
    if endpoint := os.environ.get("Foundry__ProjectEndpoint"):
        return endpoint

    if os.name == "nt":
        secrets = Path(os.environ["APPDATA"]) / "Microsoft" / "UserSecrets" / USER_SECRETS_ID / "secrets.json"
    else:
        secrets = Path.home() / ".microsoft" / "usersecrets" / USER_SECRETS_ID / "secrets.json"

    return json.loads(secrets.read_text(encoding="utf-8-sig"))["Foundry:ProjectEndpoint"]


def openai_endpoint() -> str:
    # https://<resource>.services.ai.azure.com/api/projects/<project> -> https://<resource>.openai.azure.com/
    resource = urlparse(project_endpoint()).hostname.split(".")[0]
    return f"https://{resource}.openai.azure.com/"


def write_input() -> None:
    # The evaluators read their inputs from columns, so tool_definitions is added to every row.
    with RESULTS.open(encoding="utf-8") as source, INPUT.open("w", encoding="utf-8") as target:
        for line in source:
            row = json.loads(line)
            row["tool_definitions"] = TOOL_DEFINITIONS
            target.write(json.dumps(row, ensure_ascii=False) + "\n")


def main() -> None:
    write_input()

    credential = DefaultAzureCredential()
    model_config = {
        "azure_endpoint": openai_endpoint(),
        "azure_deployment": os.environ.get("JUDGE_DEPLOYMENT", "gpt-5-mini"),
        "api_version": "2025-04-01-preview",
    }

    # The credential goes to the evaluator, not into model_config: 1.18.12 rejects it there (isinstance on typing.Any).
    # gpt-5 models are reasoning models and do not accept the default sampling parameters.
    options = {"credential": credential, "is_reasoning_model": True}

    result = evaluate(
        data=str(INPUT),
        evaluators={
            "groundedness": GroundednessEvaluator(model_config, **options),
            "relevance": RelevanceEvaluator(model_config, **options),
            "tool_call_accuracy": ToolCallAccuracyEvaluator(model_config, **options),
        },
        evaluator_config={
            "groundedness": {"column_mapping": {"query": "${data.query}", "response": "${data.response}", "context": "${data.context}"}},
            "relevance": {"column_mapping": {"query": "${data.query}", "response": "${data.response}"}},
            "tool_call_accuracy": {
                "column_mapping": {
                    "query": "${data.query}",
                    "tool_calls": "${data.tool_calls}",
                    "tool_definitions": "${data.tool_definitions}",
                }
            },
        },
        output_path=str(OUTPUT),
        # Uploads metrics and rows to the Foundry project: portal, Evaluations.
        azure_ai_project=project_endpoint(),
        evaluation_name=os.environ.get("EVALUATION_NAME", f"diagnostics-{date.today().isoformat()}"),
        credential=credential,
    )

    print()
    print(f"{'case':<32} run  ground  relev  tools")

    for row in result["rows"]:
        print(
            f"{row['inputs.id']:<32} {row['inputs.run']:>3}"
            f"  {score(row, 'groundedness', 'groundedness'):>6}"
            f"  {score(row, 'relevance', 'relevance'):>5}"
            f"  {score(row, 'tool_call_accuracy', 'tool_call_accuracy'):>5}"
        )

    print()
    for name, value in sorted(result["metrics"].items()):
        print(f"{name}: {value}")

    print()
    print(f"Foundry portal: {result.get('studio_url') or 'upload failed, see log above'}")


def score(row: dict, evaluator: str, metric: str) -> str:
    value = row.get(f"outputs.{evaluator}.{metric}")
    return "-" if value is None or value != value else str(value)


if __name__ == "__main__":
    main()
