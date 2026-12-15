using System.Text;

namespace IndustrialAI.Assistant.Api;

// The agent's answer, as defined by agent/diagnosis-schema.json.
public sealed record Diagnosis(
    string Summary,
    string Severity,
    string[] ObservedFacts,
    PossibleCause[] PossibleCauses,
    string[] MissingData,
    string[] DiagnosticSteps)
{
    // Markdown for clients that show text and for the evaluators. Empty sections are left out.
    public string ToMarkdown()
    {
        var markdown = new StringBuilder(Summary.Trim()).AppendLine();

        AppendList(markdown, "Observed facts", ObservedFacts);
        AppendList(markdown, "Possible causes", PossibleCauses.Select(c => $"{c.Cause} (confidence: {c.Confidence})"));
        AppendList(markdown, "Additional data needed", MissingData);
        AppendList(markdown, "Recommended diagnostic steps", DiagnosticSteps, numbered: true);

        return markdown.ToString().Trim();
    }

    private static void AppendList(StringBuilder markdown, string heading, IEnumerable<string> items, bool numbered = false)
    {
        var list = items.Where(item => !string.IsNullOrWhiteSpace(item)).ToList();

        if (list.Count == 0)
        {
            return;
        }

        markdown.AppendLine().AppendLine($"## {heading}");

        for (var i = 0; i < list.Count; i++)
        {
            markdown.AppendLine($"{(numbered ? $"{i + 1}." : "-")} {list[i].Trim()}");
        }
    }
}

public sealed record PossibleCause(string Cause, string Confidence);
