using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace IndustrialAI.Assistant.Desktop;

public sealed partial class MainViewModel(DiagnosticsClient client, TimeSpan timeout) : ObservableObject
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AskCommand))]
    public partial string Question { get; set; } = "Why is machine 3 overheating?";

    [ObservableProperty]
    public partial string Answer { get; set; } = "";

    [ObservableProperty]
    public partial string? Error { get; set; }

    // ok, warning, critical or unknown; null while there is no answer.
    [ObservableProperty]
    public partial string? Severity { get; set; }

    // What the answer is based on: live values from get_machine_status, cited files, File Search queries.
    [ObservableProperty]
    public partial IReadOnlyList<MachineReading> LiveValues { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> Sources { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> SearchQueries { get; set; } = [];

    // AsyncRelayCommand disables the command while it runs, so IsBusy comes from the command itself.
    // IncludeCancelCommand generates AskCancelCommand, which cancels the token below.
    [RelayCommand(CanExecute = nameof(CanAsk), IncludeCancelCommand = true)]
    private async Task AskAsync(CancellationToken cancellationToken)
    {
        Error = null;
        Answer = "";
        Severity = null;
        LiveValues = [];
        Sources = [];
        SearchQueries = [];

        try
        {
            var result = await client.AskAsync(Question.Trim(), cancellationToken);

            Answer = result.Answer;
            Severity = result.Diagnosis?.Severity;
            Sources = result.Sources;
            LiveValues = result.ToolCalls
                .Where(call => call.Name == "get_machine_status")
                .Select(call => MachineReading.Parse(call.Arguments, call.Result))
                .ToList();
            SearchQueries = result.ToolCalls
                .Where(call => call.Name == "file_search")
                .SelectMany(call => ReadQueries(call.Arguments))
                .Distinct()
                .ToList();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Error = "Cancelled.";
        }
        catch (TaskCanceledException)
        {
            // HttpClient reports its own timeout as TaskCanceledException without a cancelled token.
            Error = $"The API did not answer within {timeout.TotalSeconds:0} seconds.";
        }
        catch (HttpRequestException ex)
        {
            Error = ex.Message;
        }
    }

    private bool CanAsk() => !string.IsNullOrWhiteSpace(Question);

    private static string[] ReadQueries(string arguments)
    {
        try
        {
            return JsonSerializer.Deserialize<string[]>(arguments) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

// One get_machine_status call: the values, or the error the tool returned.
public sealed record MachineReading(string Title, string? Temperature, string? CoolantFlow, string? Vibration, string? Error)
{
    public static MachineReading Parse(string arguments, string result)
    {
        try
        {
            using var args = JsonDocument.Parse(arguments);
            using var values = JsonDocument.Parse(result);

            var id = args.RootElement.TryGetProperty("machineId", out var machineId) ? machineId.ToString() : "?";
            var root = values.RootElement;

            if (root.TryGetProperty("error", out var error))
            {
                return new MachineReading($"Machine {id}", null, null, null, error.GetString());
            }

            // Invariant culture, so the values use the same decimal point as the answer text.
            var invariant = CultureInfo.InvariantCulture;

            return new MachineReading(
                $"Machine {id}",
                string.Create(invariant, $"{root.GetProperty("temperatureC").GetDouble():0.0} °C"),
                string.Create(invariant, $"{root.GetProperty("coolantFlowLpm").GetDouble():0.0} L/min"),
                string.Create(invariant, $"{root.GetProperty("vibrationMmS").GetDouble():0.0} mm/s"),
                null);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return new MachineReading("Unreadable tool result", null, null, null, result);
        }
    }
}
