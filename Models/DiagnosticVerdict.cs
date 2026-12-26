namespace BatteryLens.Models;

public enum DiagnosticVerdict
{
    Healthy,
    ReplaceBattery,
    ReplaceCharger,
    UpgradeOrServicePc,
    NeedsCalibration,
    NoBatteryDetected,
    PluggedInNotCharging,
    NotEnoughData
}

public enum UrgencyLevel
{
    Normal,
    Low,
    Medium,
    High,
    Critical
}
