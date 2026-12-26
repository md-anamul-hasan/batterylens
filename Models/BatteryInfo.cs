using System;
using System.Collections.Generic;
using System.Linq;

namespace BatteryLens.Models;

/// <summary>The battery as the app shows it. Every reading is null until Windows reports it: a made-up default would look measured.</summary>
public class BatteryInfo
{
    public const string NotReported = "Not reported";

    public bool HasPhysicalBattery { get; set; } = true;
    public string DeviceName { get; set; } = NotReported;
    public string Manufacturer { get; set; } = NotReported;
    public string SerialNumber { get; set; } = NotReported;
    public string Chemistry { get; set; } = NotReported;
    public string ModelName { get; set; } = NotReported;

    /// <summary>Each battery on its own; the capacities below are their sum.</summary>
    public List<BatteryPack> Packs { get; set; } = new();

    // Capacities in milliWatt-hours (mWh)
    public double? DesignCapacityMwh { get; set; }
    public double? FullChargeCapacityMwh { get; set; }
    public double? CurrentCapacityMwh { get; set; }

    /// <summary>Charge percentage from Windows itself, for batteries that report no capacities.</summary>
    public double? ReportedChargePercentage { get; set; }

    // Percentages (0 - 100)
    public double? ChargePercentage => Percent(CurrentCapacityMwh, FullChargeCapacityMwh) ?? ReportedChargePercentage;

    public double? HealthPercentage => Percent(FullChargeCapacityMwh, DesignCapacityMwh);

    public bool HasHealth => HealthPercentage.HasValue;

    public double? WearLevelPercentage => HealthPercentage is { } health ? Math.Round(100.0 - health, 1) : null;

    internal static double? Percent(double? part, double? whole) =>
        part.HasValue && whole > 0 ? Math.Clamp(Math.Round(part.Value / whole.Value * 100.0, 1), 0.0, 100.0) : null;

    // Cycle Count
    public int? CycleCount { get; set; }
    public int MaxDesignCycles { get; set; } = 500;
    public double? CycleLifespanRemainingPercentage => MaxDesignCycles > 0 && CycleCount is { } cycles
        ? Math.Max(0.0, Math.Round((1.0 - (double)cycles / MaxDesignCycles) * 100.0, 1))
        : null;

    // Power Status
    public bool? IsAcOnline { get; set; }
    public string BatteryStatusString { get; set; } = NotReported; // Charging, Discharging, AC Connected - Idle, Full
    public bool IsCharging { get; set; }
    public bool IsDischarging { get; set; }

    /// <summary>How many readings in a row showed the battery draining on AC power. One alone can be a short load peak.</summary>
    public int AcDrainReadings { get; set; }

    // Electrical Measurements
    public double? VoltageMillivolts { get; set; } // e.g. 11.4V nominal
    public double? ChargeRateMilliwatts { get; set; } // Positive for charging, negative for discharge

    public double? VoltageVolts => VoltageMillivolts is { } mv ? Math.Round(mv / 1000.0, 2) : null;
    public double? RateWatts => ChargeRateMilliwatts is { } mw ? Math.Round(Math.Abs(mw) / 1000.0, 1) : null;

    // Time Estimates
    public TimeSpan? EstimatedRemainingRunTime { get; set; }
    public TimeSpan? EstimatedTimeToFullCharge { get; set; }

    // Temperature (if supported)
    public double? TemperatureCelsius { get; set; }

    // DataSource info
    public string DataSource { get; set; } = "WMI & Windows Power Subsystem";
    public DateTime LastUpdated { get; set; } = DateTime.Now;

    public List<BatteryHistoryPoint> RecentHistory { get; set; } = new();

    /// <summary>Takes over all readings of the given packs. What one pack does not report stays null in the total.</summary>
    public void UsePacks(List<BatteryPack> packs)
    {
        Packs = packs;
        DesignCapacityMwh = BatteryPack.Total(packs, p => p.DesignCapacityMwh);
        FullChargeCapacityMwh = BatteryPack.Total(packs, p => p.FullChargeCapacityMwh);
        CycleCount = packs.Max(p => p.CycleCount);
        UsePackStatus();
    }

    /// <summary>Refreshes only the readings that change from second to second.</summary>
    public void UsePackStatus()
    {
        CurrentCapacityMwh = BatteryPack.Total(Packs, p => p.RemainingCapacityMwh);
        ChargeRateMilliwatts = BatteryPack.Total(Packs, p => p.RateMilliwatts);
        // Voltages of separate packs cannot be added or compared with one threshold
        VoltageMillivolts = Packs.Count == 1 ? Packs[0].VoltageMillivolts : null;

        if (Packs.Any(p => p.IsCharging.HasValue)) IsCharging = Packs.Any(p => p.IsCharging == true);
        // One pack may drain while the other charges; that is not a drain of the laptop
        if (Packs.Any(p => p.IsDischarging.HasValue)) IsDischarging = !IsCharging && Packs.Any(p => p.IsDischarging == true);
        if (Packs.Any(p => p.IsAcOnline.HasValue)) IsAcOnline = Packs.Any(p => p.IsAcOnline == true);
    }

    /// <summary>Fills readings that are still missing from a second source, if it describes the same batteries.</summary>
    public void FillMissing(List<BatteryPack> source)
    {
        if (source.Count == 0 || (Packs.Count > 0 && Packs.Count != source.Count)) return;
        if (Packs.Count == 0) Packs = source;

        DesignCapacityMwh ??= BatteryPack.Total(source, p => p.DesignCapacityMwh);
        FullChargeCapacityMwh ??= BatteryPack.Total(source, p => p.FullChargeCapacityMwh);
        CycleCount ??= source.Max(p => p.CycleCount);
        FillName(source[0]);
    }

    public void FillName(BatteryPack pack)
    {
        if (ModelName == NotReported && !string.IsNullOrWhiteSpace(pack.Name)) ModelName = pack.Name;
        if (Manufacturer == NotReported && !string.IsNullOrWhiteSpace(pack.Manufacturer)) Manufacturer = pack.Manufacturer;
        if (SerialNumber == NotReported && !string.IsNullOrWhiteSpace(pack.SerialNumber)) SerialNumber = pack.SerialNumber;
        if (Chemistry == NotReported && !string.IsNullOrWhiteSpace(pack.Chemistry)) Chemistry = pack.Chemistry;
    }

    /// <summary>Call once per reading, after the power state is known.</summary>
    public void CountAcDrain() => AcDrainReadings = IsAcOnline == true && IsDischarging ? AcDrainReadings + 1 : 0;

    public BatteryInfo Clone()
    {
        return new BatteryInfo
        {
            HasPhysicalBattery = this.HasPhysicalBattery,
            Packs = new List<BatteryPack>(this.Packs),
            ReportedChargePercentage = this.ReportedChargePercentage,
            AcDrainReadings = this.AcDrainReadings,
            DeviceName = this.DeviceName,
            Manufacturer = this.Manufacturer,
            SerialNumber = this.SerialNumber,
            Chemistry = this.Chemistry,
            ModelName = this.ModelName,
            DesignCapacityMwh = this.DesignCapacityMwh,
            FullChargeCapacityMwh = this.FullChargeCapacityMwh,
            CurrentCapacityMwh = this.CurrentCapacityMwh,
            CycleCount = this.CycleCount,
            MaxDesignCycles = this.MaxDesignCycles,
            IsAcOnline = this.IsAcOnline,
            BatteryStatusString = this.BatteryStatusString,
            IsCharging = this.IsCharging,
            IsDischarging = this.IsDischarging,
            VoltageMillivolts = this.VoltageMillivolts,
            ChargeRateMilliwatts = this.ChargeRateMilliwatts,
            EstimatedRemainingRunTime = this.EstimatedRemainingRunTime,
            EstimatedTimeToFullCharge = this.EstimatedTimeToFullCharge,
            TemperatureCelsius = this.TemperatureCelsius,
            DataSource = this.DataSource,
            LastUpdated = this.LastUpdated,
            RecentHistory = new List<BatteryHistoryPoint>(this.RecentHistory)
        };
    }
}

public class BatteryHistoryPoint
{
    public DateTime Timestamp { get; set; }
    public double? CapacityMwh { get; set; }
    public double Percentage { get; set; }
    public bool IsCharging { get; set; }

    public string StateString => IsCharging ? "Charging" : "Discharging";
    public string StateColor => IsCharging ? "#10B981" : "#38BDF8";
}
