using System;
using System.Collections.Generic;
using System.Linq;

namespace BatteryLens.Models;

/// <summary>Readings of one battery as Windows reports them. Null means that Windows did not report the value.</summary>
public class BatteryPack
{
    /// <summary>The WMI instance, which ties the separate battery classes together.</summary>
    public string? InstanceName { get; set; }
    public string? Name { get; set; }
    public string? Manufacturer { get; set; }
    public string? SerialNumber { get; set; }
    public string? Chemistry { get; set; }

    public double? DesignCapacityMwh { get; set; }
    public double? FullChargeCapacityMwh { get; set; }
    public double? RemainingCapacityMwh { get; set; }
    public double? VoltageMillivolts { get; set; }

    /// <summary>Positive while charging, negative while discharging.</summary>
    public double? RateMilliwatts { get; set; }
    public int? CycleCount { get; set; }
    public bool? IsCharging { get; set; }
    public bool? IsDischarging { get; set; }
    public bool? IsAcOnline { get; set; }

    public double? HealthPercentage => BatteryInfo.Percent(FullChargeCapacityMwh, DesignCapacityMwh);

    public void ClearStatus()
    {
        RemainingCapacityMwh = VoltageMillivolts = RateMilliwatts = null;
        IsCharging = IsDischarging = IsAcOnline = null;
    }

    /// <summary>The sum over all packs, or null when any pack did not report it: a partial sum would look like wear.</summary>
    public static double? Total(IReadOnlyCollection<BatteryPack> packs, Func<BatteryPack, double?> reading) =>
        packs.Count > 0 && packs.All(p => reading(p).HasValue) ? packs.Sum(reading) : null;
}
