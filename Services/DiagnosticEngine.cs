using System;
using System.Collections.Generic;
using System.Linq;
using BatteryLens.Models;

namespace BatteryLens.Services;

public class DiagnosticEngine
{
    /// <summary>About 30 seconds at the app's polling rate. A strong laptop may draw on its battery for a moment with a healthy charger.</summary>
    public const int ConfirmedDrainReadings = 10;

    private const string NotReported = BatteryInfo.NotReported;

    public DiagnosticRecommendation Analyze(BatteryInfo battery, SystemHardwareInfo? system = null)
    {
        var rec = new DiagnosticRecommendation();
        system ??= new SystemHardwareInfo();

        // 1. DESKTOP / WORKSTATION COMPUTER ASSESSMENT (No internal battery cells)
        if (!battery.HasPhysicalBattery)
        {
            rec.Verdict = DiagnosticVerdict.NoBatteryDetected;
            rec.Urgency = UrgencyLevel.Normal;
            rec.Headline = $"{system.RoleString} — AC Grid Powered";
            string modelDisplay = system.MotherboardProduct is { Length: > 0 } board && board != "Unknown" ? board : system.Model;
            rec.Subtitle = $"{system.Manufacturer} {modelDisplay} ({system.ProcessorName})";
            rec.SummaryText = "Windows reports no battery, so this computer runs on mains power and has no battery cells to wear out. BatteryLens cannot measure a power supply: Windows does not report its voltages or wattage.";

            rec.ChargerVerdict = new ComponentVerdict
            {
                ComponentName = "Power Supply Unit (PSU)",
                ActionRecommendation = "NOT MEASURED",
                RequiresReplacement = false,
                StatusBadgeColor = "#64748B",
                Reason = "The computer is running, but its supply voltages are not measured: Windows does not report them.",
                CostEstimate = "N/A",
                IconKind = "PowerCord"
            };

            rec.BatteryVerdict = new ComponentVerdict
            {
                ComponentName = "Internal Battery Cells",
                ActionRecommendation = "NOT APPLICABLE",
                RequiresReplacement = false,
                StatusBadgeColor = "#64748B",
                Reason = "Windows reports no battery in this computer.",
                CostEstimate = "$0 (N/A)",
                IconKind = "BatteryOff"
            };

            rec.PcVerdict = new ComponentVerdict
            {
                ComponentName = "Desktop Workstation & Platform",
                ActionRecommendation = "NO ACTION",
                RequiresReplacement = false,
                StatusBadgeColor = "#10B981",
                Reason = $"{system.ProcessorName} ({Show(system.ProcessorCores, "F0", " cores")}), memory {Show(system.TotalPhysicalMemoryGb, "F0", " GB")}, power plan {system.ActivePowerPlan}. Its condition was not tested.",
                CostEstimate = "$0",
                IconKind = "Desktop"
            };

            rec.Checks.Add(new DiagnosticCheckItem
            {
                Category = "Platform",
                Name = "Chassis & Role",
                Value = $"{system.ChassisType} ({system.RoleString})",
                Assessment = "As reported by Windows",
                IsPassing = true,
                Severity = "Normal"
            });

            rec.Checks.Add(new DiagnosticCheckItem
            {
                Category = "Motherboard",
                Name = "Mainboard",
                Value = $"{system.MotherboardManufacturer} {system.MotherboardProduct}",
                Assessment = "As reported by Windows",
                IsPassing = true,
                Severity = "Normal"
            });

            rec.Checks.Add(new DiagnosticCheckItem
            {
                Category = "Processor",
                Name = "CPU & Current Load",
                Value = $"{system.ProcessorName} (load {ShowInText(system.CpuLoadPercentage, "F0", "%")})",
                Assessment = system.CpuLoadPercentage switch { null => NotReported, < 80 => "Nominal load", _ => "High CPU activity" },
                IsPassing = true,
                Severity = "Normal"
            });

            rec.Checks.Add(new DiagnosticCheckItem
            {
                Category = "Power Grid",
                Name = "Power Supply & Line State",
                Value = "Mains power, supply voltages not measured",
                Assessment = "No battery reported",
                IsPassing = true,
                Severity = "Normal"
            });

            rec.Checks.Add(new DiagnosticCheckItem
            {
                Category = "Power Plan",
                Name = "Windows Power Scheme",
                Value = system.ActivePowerPlan,
                Assessment = "Active Windows Configuration",
                IsPassing = true,
                Severity = "Normal"
            });

            rec.Checks.Add(new DiagnosticCheckItem
            {
                Category = "Battery Backup",
                Name = "Uninterruptible Power Supply (UPS)",
                Value = system.UpsDescription,
                Assessment = system.HasUpsBattery ? "Protected by UPS Battery" : "Standard Direct Wall Connection",
                IsPassing = true,
                Severity = system.HasUpsBattery ? "Normal" : "Normal"
            });

            rec.ActionSteps.Add("Nothing Windows reports points to a part that needs replacing.");
            rec.ActionSteps.Add("If you experience sudden shutdowns during gaming or heavy workloads, verify your ATX Power Supply wattage rating and GPU 12V PCIe power cable connections.");
            rec.ActionSteps.Add("To safeguard your desktop against power cuts or brownouts, consider an external USB Uninterruptible Power Supply (UPS) such as an APC Back-UPS or CyberPower 1000VA-1500VA unit.");
            rec.ActionSteps.Add("To explore laptop battery wear analytics and test degradation scenarios, click the 'Simulation & Test Lab' tab above.");
            return rec;
        }

        // 2. LAPTOP BATTERY TELEMETRY & DECISION LOGIC
        double? cycles = battery.CycleCount;
        // The rate while charging says how strong the charger is, not how much the computer draws
        double? dischargeRate = battery.IsDischarging ? Math.Abs(battery.ChargeRateMilliwatts ?? double.NaN) / 1000.0 : null;
        if (dischargeRate is double.NaN) dischargeRate = null;
        bool pluggedIn = battery.IsAcOnline == true;
        bool isCharging = battery.IsCharging;
        bool isDraining = battery.IsDischarging;
        bool drainConfirmed = pluggedIn && isDraining && battery.AcDrainReadings >= ConfirmedDrainReadings;
        ListReadings(rec, battery);

        rec.Checks.Add(new DiagnosticCheckItem
        {
            Category = "Battery Cell",
            Name = "Capacity Retention (Health)",
            Value = battery.HealthPercentage is null ? NotReported : $"{battery.HealthPercentage:F1}% ({battery.FullChargeCapacityMwh:N0} / {battery.DesignCapacityMwh:N0} mWh)",
            Assessment = battery.HealthPercentage is null ? NotReported : battery.HealthPercentage >= 80 ? "Good retention" : (battery.HealthPercentage >= 60 ? "Moderate degradation" : "Severe cell degradation"),
            IsPassing = !(battery.HealthPercentage < 70),
            Severity = !(battery.HealthPercentage < 80) ? "Normal" : (battery.HealthPercentage >= 60 ? "Warning" : "Critical")
        });

        rec.Checks.Add(new DiagnosticCheckItem
        {
            Category = "Battery Cell",
            Name = "Wear Level",
            Value = Show(battery.WearLevelPercentage, "F1", "% permanent loss"),
            Assessment = battery.WearLevelPercentage switch { null => NotReported, < 25 => "Normal chemical aging", _ => "Noticeable loss of mobile runtime" },
            IsPassing = !(battery.WearLevelPercentage >= 35),
            Severity = battery.WearLevelPercentage switch { null or < 25 => "Normal", < 45 => "Warning", _ => "Critical" }
        });

        rec.Checks.Add(new DiagnosticCheckItem
        {
            Category = "Battery Cell",
            Name = "Charge Cycles",
            Value = cycles is null ? NotReported : $"{cycles} cycles (Nominal ~{battery.MaxDesignCycles})",
            Assessment = cycles switch { null => NotReported, < 400 => "Healthy cycle lifespan", < 700 => "High cycle count", _ => "Exceeded nominal lifespan" },
            IsPassing = !(cycles >= 600),
            Severity = cycles switch { null or < 400 => "Normal", < 700 => "Warning", _ => "Critical" }
        });

        rec.Checks.Add(new DiagnosticCheckItem
        {
            Category = "Charger / AC",
            Name = "AC Power Adapter Status",
            Value = battery.IsAcOnline is null ? NotReported : pluggedIn ? (isCharging ? $"Charging ({ShowInText(battery.RateWatts, "0.#", " W")})" : "Plugged In, Idle / Not Charging") : "Operating on Battery",
            Assessment = battery.IsAcOnline is null ? NotReported : drainConfirmed ? "CRITICAL: Draining while plugged into AC" : pluggedIn && isDraining ? "Draining on AC, watching" : "Normal operation",
            IsPassing = !(pluggedIn && isDraining),
            Severity = drainConfirmed ? "Critical" : pluggedIn && isDraining ? "Warning" : "Normal"
        });

        rec.Checks.Add(new DiagnosticCheckItem
        {
            Category = "PC System",
            Name = "Power Draw on Battery",
            Value = dischargeRate is null ? "Only measured on battery" : $"{dischargeRate:F1} W | {Show(battery.VoltageVolts, "0.##", " V")}",
            Assessment = dischargeRate switch { null => "Not measured now", > 45.0 => "Unusually high power draw", _ => "Normal power consumption" },
            IsPassing = !(dischargeRate > 40.0),
            Severity = dischargeRate > 45.0 ? "Warning" : "Normal"
        });

        if (battery.Packs.Count > 1)
        {
            for (int i = 0; i < battery.Packs.Count; i++)
            {
                var pack = battery.Packs[i];
                rec.Checks.Add(new DiagnosticCheckItem
                {
                    Category = "Battery Cell",
                    Name = $"Battery {i + 1} of {battery.Packs.Count}",
                    Value = pack.HealthPercentage is null ? NotReported : $"{pack.HealthPercentage:F1}% ({pack.FullChargeCapacityMwh:N0} / {pack.DesignCapacityMwh:N0} mWh)",
                    Assessment = pack.HealthPercentage switch { null => NotReported, < 65 => "Worn", _ => "Good retention" },
                    IsPassing = !(pack.HealthPercentage < 65),
                    Severity = pack.HealthPercentage < 65 ? "Warning" : "Normal"
                });
            }
        }

        // Without both capacities there is no health figure, and every verdict below rests on it
        if (battery.HealthPercentage is not { } health || battery.WearLevelPercentage is not { } wear)
        {
            return NotEnoughData(rec, battery, drainConfirmed);
        }

        // Scenario: Faulty Charger
        if (drainConfirmed)
        {
            rec.Verdict = DiagnosticVerdict.ReplaceCharger;
            rec.Urgency = UrgencyLevel.High;
            rec.Headline = "Faulty Charger Detected: Replace Your AC Adapter";
            rec.Subtitle = "The laptop is plugged in, but its battery keeps draining.";
            rec.SummaryText = "Over the last readings the battery kept draining while Windows reported AC power, so the adapter supplies less than the computer uses. First rule out a weak adapter, a poor cable and a heavy workload; if it still drains with the original adapter and little running, replace the adapter.";

            rec.ChargerVerdict = new ComponentVerdict
            {
                ComponentName = "Charger / AC Adapter",
                ActionRecommendation = "REPLACE CHARGER",
                RequiresReplacement = true,
                StatusBadgeColor = "#EF4444",
                Reason = "The battery drained in every recent reading while connected. Possible causes: adapter too weak, damaged cable or worn plug.",
                CostEstimate = "$25 - $50",
                IconKind = "AlertTriangle"
            };

            rec.BatteryVerdict = new ComponentVerdict
            {
                ComponentName = "Laptop Battery Pack",
                ActionRecommendation = health < 65 ? "WORN — Check After the Charger" : "KEEP — Healthy",
                RequiresReplacement = false,
                StatusBadgeColor = health < 65 ? "#F59E0B" : "#10B981",
                Reason = $"Battery has {health:F0}% of its original capacity.",
                CostEstimate = "$0",
                IconKind = "CheckCircle"
            };

            rec.PcVerdict = new ComponentVerdict
            {
                ComponentName = "Laptop / Motherboard",
                ActionRecommendation = "KEEP — Healthy",
                RequiresReplacement = false,
                StatusBadgeColor = "#10B981",
                Reason = "Nothing Windows reports points to a fault in the computer.",
                CostEstimate = "$0",
                IconKind = "Laptop"
            };

            rec.ActionSteps.Add("Inspect the charging cable for physical crimping, loose plugs, or bent DC barrel/USB-C pins.");
            rec.ActionSteps.Add("Try plugging the charger into another wall outlet directly (avoid overloaded power strips).");
            rec.ActionSteps.Add("If using USB-C PD, verify your charger provides the laptop's required wattage (e.g. 65W or 100W, not a phone 18W brick).");
            rec.ActionSteps.Add("Order an OEM replacement charger matching your laptop's voltage and amperage specifications.");
            return rec;
        }

        // Scenario: Failing PC / Extreme Thermal Load
        if (dischargeRate >= 50.0 || (health < 40 && cycles > 850 && battery.VoltageMillivolts < 10000 && dischargeRate > 35.0))
        {
            rec.Verdict = DiagnosticVerdict.UpgradeOrServicePc;
            rec.Urgency = UrgencyLevel.High;
            rec.Headline = "Hardware Service or PC Upgrade Advised";
            rec.Subtitle = "The computer draws unusually much power from its battery.";
            rec.SummaryText = "The battery is being drained very fast. A game or other heavy work explains that; if it also happens when the computer is idle, clogged cooling, a background process or a hardware fault may be behind it. BatteryLens cannot see which.";

            rec.ChargerVerdict = new ComponentVerdict
            {
                ComponentName = "Charger / AC Adapter",
                ActionRecommendation = "INSPECT",
                RequiresReplacement = false,
                StatusBadgeColor = "#F59E0B",
                Reason = "Ensure charger wattage is high enough to handle extreme peak draws.",
                CostEstimate = "$0 - $45",
                IconKind = "Info"
            };

            rec.BatteryVerdict = new ComponentVerdict
            {
                ComponentName = "Laptop Battery Pack",
                ActionRecommendation = "DEGRADED",
                RequiresReplacement = health < 60,
                StatusBadgeColor = health < 60 ? "#EF4444" : "#F59E0B",
                Reason = $"Wear level {wear:F0}%. Battery suffers from rapid drain caused by system overload.",
                CostEstimate = "$50 - $90",
                IconKind = "AlertCircle"
            };

            rec.PcVerdict = new ComponentVerdict
            {
                ComponentName = "Laptop / Motherboard",
                ActionRecommendation = "SERVICE OR UPGRADE PC",
                RequiresReplacement = true,
                StatusBadgeColor = "#EF4444",
                Reason = "Excessive power draw, thermal throttling, or depreciated platform.",
                CostEstimate = "Upgrade to Modern Laptop ($450+)",
                IconKind = "AlertTriangle"
            };

            rec.ActionSteps.Add("Check Windows Task Manager for background processes consuming 100% CPU/GPU.");
            rec.ActionSteps.Add("Clean the laptop's heatsink fans with compressed air to prevent thermal power runaway.");
            rec.ActionSteps.Add("If the laptop is older than 6-7 years, purchasing a replacement battery rarely delivers good value compared to a modern efficient laptop.");
            return rec;
        }

        // Scenario: Degraded Battery
        if (health < 65.0 || wear > 35.0 || cycles >= 650)
        {
            rec.Verdict = DiagnosticVerdict.ReplaceBattery;
            rec.Urgency = health < 50 ? UrgencyLevel.Critical : UrgencyLevel.Medium;
            rec.Headline = "Battery Replacement Recommended";
            rec.Subtitle = $"Battery has degraded to {health:F0}% health with {wear:F0}% permanent capacity loss.";
            rec.SummaryText = "The battery holds much less than when it was new, or has passed the usual number of charge cycles. A replacement battery restores the running time. Nothing Windows reports points to a fault in the charger or the computer.";

            rec.ChargerVerdict = new ComponentVerdict
            {
                ComponentName = "Charger / AC Adapter",
                ActionRecommendation = "KEEP — Operational",
                RequiresReplacement = false,
                StatusBadgeColor = "#10B981",
                Reason = ChargerReason(battery),
                CostEstimate = "$0",
                IconKind = "CheckCircle"
            };

            rec.BatteryVerdict = new ComponentVerdict
            {
                ComponentName = "Laptop Battery Pack",
                ActionRecommendation = "REPLACE BATTERY",
                RequiresReplacement = true,
                StatusBadgeColor = "#EF4444",
                Reason = $"Only {battery.FullChargeCapacityMwh:N0} mWh remaining out of {battery.DesignCapacityMwh:N0} mWh original design.",
                CostEstimate = "$40 - $85",
                IconKind = "AlertTriangle"
            };

            rec.PcVerdict = new ComponentVerdict
            {
                ComponentName = "Laptop / Motherboard",
                ActionRecommendation = "KEEP — Good Health",
                RequiresReplacement = false,
                StatusBadgeColor = "#10B981",
                Reason = "Nothing Windows reports points to a fault in the computer.",
                CostEstimate = "$0",
                IconKind = "CheckCircle"
            };

            rec.ActionSteps.Add($"Search online for your exact laptop battery model code: '{battery.ModelName}' or laptop chassis model.");
            rec.ActionSteps.Add("Always purchase OEM or reputable certified replacement batteries with built-in thermal protection.");
            rec.ActionSteps.Add("Check if your battery is user-removable with external latches or requires a standard Phillips/Torx screwdriver to access.");
            rec.ActionSteps.Add("Safely recycle your old battery at a certified electronics recycling drop-off (Best Buy, Home Depot, etc.).");
            return rec;
        }

        // Scenario: plugged in but not charging. Most often a charge limit, never a reason to buy a charger by itself
        if (pluggedIn && !isCharging && (isDraining || (battery.ChargePercentage < 95 && !(Math.Abs(battery.ChargeRateMilliwatts ?? 0) >= 1500))))
        {
            return PluggedInNotCharging(rec, battery, health);
        }

        // Scenario: Calibration (Fuel Gauge Desynchronization). The limits are for packs of three cells in series; below 9 V it is a two-cell pack
        if (health >= 85 && !(cycles >= 500) && battery.VoltageMillivolts >= 9000 &&
            ((battery.ChargePercentage <= 20 && battery.VoltageMillivolts < 10800) ||
             (battery.ChargePercentage >= 30 && battery.VoltageMillivolts < 10400)))
        {
            rec.Verdict = DiagnosticVerdict.NeedsCalibration;
            rec.Urgency = UrgencyLevel.Low;
            rec.Headline = "Battery Gauge Calibration Advised";
            rec.Subtitle = "Sensor discrepancy detected between reported charge and cell voltage.";
            rec.SummaryText = "The battery management system's internal fuel gauge has slightly desynchronized from the actual chemical state. You do not need to buy any new parts; a simple calibration cycle will realign the percentage readout.";

            rec.ChargerVerdict = new ComponentVerdict
            {
                ComponentName = "Charger / AC Adapter",
                ActionRecommendation = "KEEP — Operational",
                RequiresReplacement = false,
                StatusBadgeColor = "#10B981",
                Reason = ChargerReason(battery),
                CostEstimate = "$0",
                IconKind = "CheckCircle"
            };

            rec.BatteryVerdict = new ComponentVerdict
            {
                ComponentName = "Laptop Battery Pack",
                ActionRecommendation = "CALIBRATE ONLY",
                RequiresReplacement = false,
                StatusBadgeColor = "#3B82F6",
                Reason = "Cells are healthy, but microcontroller fuel gauge needs synchronization.",
                CostEstimate = "$0",
                IconKind = "RefreshCw"
            };

            rec.PcVerdict = new ComponentVerdict
            {
                ComponentName = "Laptop / Motherboard",
                ActionRecommendation = "KEEP — Healthy",
                RequiresReplacement = false,
                StatusBadgeColor = "#10B981",
                Reason = "Nothing Windows reports points to a fault in the computer.",
                CostEstimate = "$0",
                IconKind = "CheckCircle"
            };

            rec.ActionSteps.Add("Charge your laptop fully to 100% and keep it plugged in for at least 2 extra hours.");
            rec.ActionSteps.Add("Unplug the charger and use the laptop until it automatically hibernates or shuts down at ~3-5%.");
            rec.ActionSteps.Add("Let it rest unplugged for 1-2 hours, then plug it back in and charge straight back to 100% uninterrupted.");
            return rec;
        }

        // Scenario: Healthy Laptop
        rec.Verdict = DiagnosticVerdict.Healthy;
        rec.Urgency = UrgencyLevel.Normal;
        rec.Headline = "Battery is in Good Health";
        rec.Subtitle = cycles is null ? $"Battery holds {health:F0}% of original capacity." : $"Battery holds {health:F0}% of original capacity with {cycles} cycles logged.";
        rec.SummaryText = "Nothing Windows reports points to a part that needs replacing.";

        rec.ChargerVerdict = new ComponentVerdict
        {
            ComponentName = "Charger / AC Adapter",
            ActionRecommendation = "KEEP — No Fault Seen",
            RequiresReplacement = false,
            StatusBadgeColor = "#10B981",
            Reason = ChargerReason(battery),
            CostEstimate = "$0",
            IconKind = "CheckCircle"
        };

        rec.BatteryVerdict = new ComponentVerdict
        {
            ComponentName = "Laptop Battery Pack",
            ActionRecommendation = "KEEP — Healthy Capacity",
            RequiresReplacement = false,
            StatusBadgeColor = "#10B981",
            Reason = $"{health:F0}% capacity remaining ({battery.FullChargeCapacityMwh:N0} mWh). Wear is {wear:F0}%.",
            CostEstimate = "$0",
            IconKind = "CheckCircle"
        };

        rec.PcVerdict = new ComponentVerdict
        {
            ComponentName = "Laptop / Motherboard",
            ActionRecommendation = "KEEP — No Fault Seen",
            RequiresReplacement = false,
            StatusBadgeColor = "#10B981",
            Reason = "Nothing Windows reports points to a fault in the computer.",
            CostEstimate = "$0",
            IconKind = "CheckCircle"
        };

        rec.MaintenanceTips.Add("Enable the 80% Charge Limit threshold in your laptop manufacturer software (Lenovo Vantage, MyASUS, Dell Power Manager, or HP Battery Optimizer) to double your battery lifespan.");
        rec.MaintenanceTips.Add("Avoid exposing the laptop to extreme heat (like leaving it in a hot car), which accelerates lithium degradation.");
        rec.MaintenanceTips.Add("Try not to let the battery frequently drop below 15% before plugging it in.");
        return rec;
    }

    private static string Show(double? value, string format, string unit) => value is { } v ? v.ToString(format) + unit : NotReported;

    private static string ShowInText(double? value, string format, string unit) => value is null ? "not reported" : Show(value, format, unit);

    private static string ChargerReason(BatteryInfo battery) => battery.IsAcOnline switch
    {
        true when battery.IsCharging => $"Connected and charging ({ShowInText(battery.RateWatts, "0.#", " W")}).",
        true when battery.IsDischarging => "Connected, but the battery is draining right now.",
        true => "Connected. The battery is not draining.",
        false => "Not connected now, so it was not checked. Plug it in to see whether it charges.",
        null => "Windows does not report whether a charger is connected."
    };

    private static void ListReadings(DiagnosticRecommendation rec, BatteryInfo battery)
    {
        var readings = new (string Name, bool Reported)[]
        {
            ("original capacity", battery.DesignCapacityMwh.HasValue),
            ("full-charge capacity", battery.FullChargeCapacityMwh.HasValue),
            ("charge level", battery.ChargePercentage.HasValue),
            ("charge cycles", battery.CycleCount.HasValue),
            ("charger connection", battery.IsAcOnline.HasValue),
            ("charge or discharge rate", battery.ChargeRateMilliwatts.HasValue),
            ("voltage", battery.VoltageMillivolts.HasValue)
        };
        rec.ReadingsExpected = readings.Length;
        rec.ReadingsReported = readings.Count(r => r.Reported);
        rec.MissingReadings.AddRange(readings.Where(r => !r.Reported).Select(r => r.Name));
    }

    private static DiagnosticRecommendation NotEnoughData(DiagnosticRecommendation rec, BatteryInfo battery, bool drainConfirmed)
    {
        rec.Verdict = DiagnosticVerdict.NotEnoughData;
        rec.Urgency = UrgencyLevel.Low;
        rec.Headline = "Not Enough Data for a Verdict";
        rec.Subtitle = $"Windows does not report: {string.Join(", ", rec.MissingReadings)}.";
        rec.SummaryText = "Battery health is the full-charge capacity compared with the original capacity. Windows does not report both for this battery, so BatteryLens gives no advice on replacing anything.";
        rec.ChargerVerdict = NotAssessed("Charger / AC Adapter", drainConfirmed
            ? "The battery keeps draining while connected. Try the original adapter and a wall outlet."
            : ChargerReason(battery));
        rec.BatteryVerdict = NotAssessed("Laptop Battery Pack", "Its capacity is not reported.");
        rec.PcVerdict = NotAssessed("Laptop / Motherboard", "Not assessed without battery data.");
        rec.ActionSteps.Add("Press Refresh. If the readings stay missing, install the battery and chipset drivers from your laptop maker.");
        rec.ActionSteps.Add("Create the Windows battery report from the System page and look for DESIGN CAPACITY and FULL CHARGE CAPACITY.");
        rec.ActionSteps.Add("Many laptop makers show battery health in the BIOS or in their own support app.");
        return rec;
    }

    private static DiagnosticRecommendation PluggedInNotCharging(DiagnosticRecommendation rec, BatteryInfo battery, double health)
    {
        rec.Verdict = DiagnosticVerdict.PluggedInNotCharging;
        rec.Urgency = UrgencyLevel.Low;
        rec.Headline = "Plugged In, Not Charging";
        rec.Subtitle = $"Charge level: {ShowInText(battery.ChargePercentage, "F0", "%")}. This is usually a setting, not a fault.";
        rec.SummaryText = "Many laptops stop charging at a charge limit, for example 60% or 80%, to protect the battery. Check that setting before you buy anything. BatteryLens advises a new charger only when the battery keeps draining while plugged in.";
        rec.ChargerVerdict = new ComponentVerdict
        {
            ComponentName = "Charger / AC Adapter",
            ActionRecommendation = "KEEP — Check the Charge Limit",
            StatusBadgeColor = "#3B82F6",
            Reason = battery.IsDischarging ? "Connected, but the battery is draining right now. Keep the app open: it needs about half a minute to tell a peak from a fault." : "Connected. The battery is neither charging nor draining.",
            CostEstimate = "$0",
            IconKind = "Info"
        };
        rec.BatteryVerdict = new ComponentVerdict
        {
            ComponentName = "Laptop Battery Pack",
            ActionRecommendation = "KEEP",
            StatusBadgeColor = "#10B981",
            Reason = $"Battery has {health:F0}% of its original capacity.",
            CostEstimate = "$0",
            IconKind = "CheckCircle"
        };
        rec.PcVerdict = new ComponentVerdict
        {
            ComponentName = "Laptop / Motherboard",
            ActionRecommendation = "KEEP — No Fault Seen",
            StatusBadgeColor = "#10B981",
            Reason = "Nothing Windows reports points to a fault in the computer.",
            CostEstimate = "$0",
            IconKind = "CheckCircle"
        };
        rec.ActionSteps.Add("Look for a charge limit or battery care setting in your laptop maker's app or in the BIOS.");
        rec.ActionSteps.Add("Turn the limit off for a test: if the battery then charges, everything is in order.");
        rec.ActionSteps.Add("If it still does not charge, try another wall outlet and an adapter with the wattage your laptop needs.");
        return rec;
    }

    private static ComponentVerdict NotAssessed(string component, string reason) => new()
    {
        ComponentName = component,
        ActionRecommendation = "NOT ASSESSED",
        StatusBadgeColor = "#64748B",
        Reason = reason,
        CostEstimate = "N/A",
        IconKind = "Info"
    };
}
