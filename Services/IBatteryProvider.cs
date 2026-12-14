using VoltDock.Models;

namespace VoltDock.Services;

public record BatteryReading(
    string Id,
    string Name,
    string Vendor,
    DeviceCategory Category,
    ConnectionProtocol Protocol,
    int? BatteryPercent,
    bool IsCharging,
    bool IsConnected,
    string ProviderSource,
    bool IsExactPercent = true,
    string? ContainerKey = null,
    bool IsStandby = false,
    int? PollingRateHz = null
);

public interface IBatteryProvider
{
    string ProviderName { get; }
    IReadOnlyList<BatteryReading> QueryDevices(List<string> diagnostics);
}
