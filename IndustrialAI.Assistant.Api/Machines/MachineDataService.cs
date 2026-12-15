namespace IndustrialAI.Assistant.Api.Machines;

public sealed record MachineStatus(
    int MachineId,
    double TemperatureC,
    double CoolantFlowLpm,
    double VibrationMmS,
    DateTimeOffset Timestamp);

// Simulated machine data. Later this can be replaced by a real source (OPC UA, MQTT, database).
public sealed class MachineDataService
{
    private static readonly Dictionary<int, (double TemperatureC, double CoolantFlowLpm, double VibrationMmS)> Machines = new()
    {
        [1] = (62.0, 18.5, 1.9),
        [2] = (71.5, 16.0, 2.6),
        [3] = (86.4, 12.3, 4.8),
        [4] = (65.0, 17.2, 7.4),
        [5] = (58.5, 19.0, 1.5),
    };

    public MachineStatus? GetMachineStatus(int machineId) =>
        Machines.TryGetValue(machineId, out var values)
            ? new MachineStatus(machineId, values.TemperatureC, values.CoolantFlowLpm, values.VibrationMmS, DateTimeOffset.UtcNow)
            : null;
}
