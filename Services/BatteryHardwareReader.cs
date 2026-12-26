using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using BatteryLens.Models;

namespace BatteryLens.Services;

public class HardwareAuditResult
{
    public SystemHardwareInfo System { get; set; } = new();
    public BatteryInfo Battery { get; set; } = new();
}

public class BatteryHardwareReader
{
    public async Task<HardwareAuditResult> AuditSystemAndBatteryAsync()
    {
        return await Task.Run(() =>
        {
            var result = new HardwareAuditResult();
            var sys = result.System;
            var bat = result.Battery;

            // 1. Audit Host Hardware Platform & Chassis
            ReadSystemPlatformInfo(sys);

            // 2. Read Active Windows Power Plan
            ReadActivePowerPlan(sys);

            // 3. Audit Battery / UPS Subsystem via Win32 Native API
            ReadPowerStatus(bat);

            // 4. root\wmi reports measured capacities; Win32_Battery and powercfg fill what it leaves out
            var wmiPacks = ReadWmiPacks();
            var cimPacks = ReadCimPacks(bat);
            if (wmiPacks.Count + cimPacks.Count > 0) bat.HasPhysicalBattery = true;

            if (bat.HasPhysicalBattery)
            {
                if (wmiPacks.Count > 0) bat.UsePacks(wmiPacks);
                foreach (var pack in wmiPacks.Take(1)) bat.FillName(pack);
                bat.FillMissing(cimPacks);

                if (bat.CycleCount is null || bat.DesignCapacityMwh is null || bat.FullChargeCapacityMwh is null)
                {
                    bat.FillMissing(ReadPowercfgPacks());
                }
                bat.CountAcDrain();
            }

            // Check if there is an external UPS connected
            CheckForUpsDevice(sys, bat);

            // Desktop vs Laptop Data Source description
            if (!bat.HasPhysicalBattery)
            {
                sys.PowerDeliverySource = "Mains power (no battery)";
                bat.DeviceName = "Continuous AC Grid Line";
                bat.Manufacturer = sys.Manufacturer;
                bat.ModelName = sys.MotherboardProduct;
                bat.BatteryStatusString = "Direct AC Mains (Desktop PSU)";
                bat.DataSource = $"AC Mains ({sys.RoleString})";
            }
            else
            {
                sys.PowerDeliverySource = bat.IsAcOnline switch { true => "AC adapter", false => "Battery", null => "Unknown" };
                bat.DataSource = "Windows ACPI & WMI Subsystem";
            }

            bat.LastUpdated = DateTime.Now;
            return result;
        });
    }

    /// <summary>
    /// Lightweight periodic poll that queries only dynamic status metrics (voltage, charge rate, remaining capacity, AC state).
    /// Bypasses all static motherboard/CPU/BIOS queries and powercfg CLI executions to minimize CPU & I/O overhead.
    /// </summary>
    public async Task<bool> PollDynamicStatusAsync(BatteryInfo bat)
    {
        return await Task.Run(() =>
        {
            try
            {
                // 1. Fast Native Kernel Power API (direct unmanaged call, ~0ms)
                ReadPowerStatus(bat);

                // 2. Live ACPI electrical measurements
                if (bat.HasPhysicalBattery)
                {
                    if (bat.Packs.Count > 0 && bat.Packs.All(p => p.InstanceName != null))
                    {
                        // A pack that is not reported this time must not keep its old reading
                        foreach (var pack in bat.Packs) pack.ClearStatus();
                        ReadWmiStatus(name => bat.Packs.Find(p => string.Equals(p.InstanceName, name, StringComparison.OrdinalIgnoreCase)));
                        bat.UsePackStatus();
                    }
                    else
                    {
                        ReadCimPacks(bat);
                    }

                    if (bat.BatteryStatusString is BatteryInfo.NotReported or "Normal")
                    {
                        bat.BatteryStatusString = DescribeStatus(bat);
                    }
                    bat.CountAcDrain();
                }

                bat.LastUpdated = DateTime.Now;
                return true;
            }
            catch
            {
                return false;
            }
        });
    }

    private static void ReadPowerStatus(BatteryInfo bat)
    {
        if (!NativeMethods.GetSystemPowerStatus(out var status)) return;

        if (status.BatteryFlag == 128 || (status.ACLineStatus == 1 && status.BatteryFlag == 255 && status.BatteryLifePercent == 255))
        {
            // No system battery reported by kernel
            bat.HasPhysicalBattery = false;
            bat.IsAcOnline = true;
            bat.BatteryStatusString = "Direct AC Grid (No Battery)";
            return;
        }

        bat.HasPhysicalBattery = true;
        bat.IsAcOnline = status.ACLineStatus switch { 0 => false, 1 => true, _ => null };
        bat.IsCharging = status.BatteryFlag != 255 && (status.BatteryFlag & 8) != 0;
        bat.IsDischarging = !bat.IsCharging && bat.IsAcOnline == false;
        bat.ReportedChargePercentage = status.BatteryLifePercent <= 100 ? status.BatteryLifePercent : null;
        bat.EstimatedRemainingRunTime = status.BatteryLifeTime > 0 ? TimeSpan.FromSeconds(status.BatteryLifeTime) : null;
    }

    private static string DescribeStatus(BatteryInfo bat) => bat.IsAcOnline switch
    {
        true when bat.IsCharging => "Charging",
        true => bat.ChargePercentage >= 99 ? "Fully Charged (AC Connected)" : "AC Connected - Idle",
        false => "Discharging",
        null => BatteryInfo.NotReported
    };

    /// <summary>Reads the root\wmi battery classes. Each class is read on its own, because some drivers support only part of them.</summary>
    private static List<BatteryPack> ReadWmiPacks()
    {
        var packs = new SortedDictionary<string, BatteryPack>(StringComparer.OrdinalIgnoreCase);
        BatteryPack Get(string name)
        {
            if (!packs.TryGetValue(name, out var pack)) packs[name] = pack = new BatteryPack { InstanceName = name };
            return pack;
        }

        ForEachWmi("SELECT * FROM BatteryStaticData", obj =>
        {
            var pack = Get(InstanceName(obj));
            pack.DesignCapacityMwh = Positive(obj["DesignedCapacity"]);
            pack.Name = obj["DeviceName"]?.ToString();
            pack.Manufacturer = obj["ManufactureName"]?.ToString();
            pack.SerialNumber = obj["SerialNumber"]?.ToString();
        });
        ForEachWmi("SELECT * FROM BatteryFullChargedCapacity", obj => Get(InstanceName(obj)).FullChargeCapacityMwh = Positive(obj["FullChargedCapacity"]));
        // Batteries that do not count cycles report 0
        ForEachWmi("SELECT * FROM BatteryCycleCount", obj => Get(InstanceName(obj)).CycleCount = (int?)Positive(obj["CycleCount"]));
        ReadWmiStatus(Get);
        return packs.Values.ToList();
    }

    private static void ReadWmiStatus(Func<string, BatteryPack?> find) => ForEachWmi("SELECT * FROM BatteryStatus", obj =>
    {
        if (find(InstanceName(obj)) is not { } pack) return;

        pack.IsCharging = Flag(obj["Charging"]);
        pack.IsDischarging = Flag(obj["Discharging"]);
        pack.IsAcOnline = Flag(obj["PowerOnline"]);
        pack.RemainingCapacityMwh = Positive(obj["RemainingCapacity"]);
        pack.VoltageMillivolts = Positive(obj["Voltage"]);
        // Windows reports the two directions separately, both as positive numbers
        double? charge = Reading(obj["ChargeRate"]);
        double? discharge = Reading(obj["DischargeRate"]);
        pack.RateMilliwatts = discharge > 0 ? -discharge : charge ?? discharge;
    });

    private static void ForEachWmi(string query, Action<ManagementObject> read)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(new ManagementScope(@"\\.\root\wmi"), new ObjectQuery(query));
            using var collection = searcher.Get();
            foreach (ManagementObject obj in collection) read(obj);
        }
        catch
        {
            // Not supported by this battery's driver: its readings stay "Not reported"
        }
    }

    private static string InstanceName(ManagementObject obj) => obj["InstanceName"]?.ToString() ?? "battery";

    private static bool? Flag(object? value) => value is null ? null : Convert.ToBoolean(value);

    /// <summary>The driver reports 0xFFFFFFFF, or 0x80000000 for a rate, when it does not know a value.</summary>
    internal static double? Reading(object? value)
    {
        if (value is null) return null;
        double number = Convert.ToDouble(value);
        return number is >= 0 and < 0x80000000 ? number : null;
    }

    internal static double? Positive(object? value) => Reading(value) is > 0 and var number ? number : null;

    /// <summary>Win32_Battery: always present on laptops, but often without capacities. Also updates the status text of <paramref name="bat"/>.</summary>
    private static List<BatteryPack> ReadCimPacks(BatteryInfo bat)
    {
        var packs = new List<BatteryPack>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_Battery");
            using var collection = searcher.Get();
            foreach (ManagementObject obj in collection)
            {
                packs.Add(new BatteryPack
                {
                    Manufacturer = obj["Manufacturer"]?.ToString(),
                    SerialNumber = obj["DeviceID"]?.ToString(),
                    Chemistry = obj["Chemistry"] is { } chemistry ? DescribeChemistry(Convert.ToInt32(chemistry)) : null,
                    DesignCapacityMwh = Positive(obj["DesignCapacity"]),
                    FullChargeCapacityMwh = Positive(obj["FullChargeCapacity"])
                });

                // The status texts below are per battery; with several, the first one stands for the laptop
                if (packs.Count > 1) continue;
                if (obj["Name"]?.ToString() is { Length: > 0 } name) bat.DeviceName = name;
                bat.ReportedChargePercentage ??= Reading(obj["EstimatedChargeRemaining"]) is <= 100 and var percent ? percent : null;
                if (Positive(obj["EstimatedRunTime"]) is < 71155 and var minutes) bat.EstimatedRemainingRunTime = TimeSpan.FromMinutes(minutes);
                if (obj["BatteryStatus"] is { } status) bat.BatteryStatusString = DescribeCimStatus(Convert.ToInt32(status));
            }
        }
        catch
        {
            // Not available: the readings stay "Not reported"
        }
        return packs;
    }

    private static string? DescribeChemistry(int chemistry) => chemistry switch
    {
        1 => "Other",
        3 => "Lead Acid",
        4 => "Nickel Cadmium",
        5 => "Nickel Metal Hydride",
        6 => "Lithium-ion",
        7 => "Zinc air",
        8 => "Lithium Polymer",
        _ => null
    };

    private static string DescribeCimStatus(int status) => status switch
    {
        1 => "Discharging",
        2 => "Connected and charging",
        3 => "Fully Charged",
        4 => "Low",
        5 => "Critical",
        6 => "Charging",
        7 => "Charging and High",
        8 => "Charging and Low",
        9 => "Charging and Critical",
        10 => "Undefined",
        11 => "Partially Charged",
        _ => "Normal"
    };

    private void ReadSystemPlatformInfo(SystemHardwareInfo sys)
    {
        try
        {
            // Win32_ComputerSystem
            using var csSearcher = new ManagementObjectSearcher("SELECT Manufacturer, Model, PCSystemType, TotalPhysicalMemory FROM Win32_ComputerSystem");
            using var csCollection = csSearcher.Get();
            foreach (ManagementObject obj in csCollection)
            {
                sys.Manufacturer = obj["Manufacturer"]?.ToString() ?? sys.Manufacturer;
                sys.Model = obj["Model"]?.ToString() ?? sys.Model;

                if (obj["TotalPhysicalMemory"] != null)
                {
                    double bytes = Convert.ToDouble(obj["TotalPhysicalMemory"]);
                    sys.TotalPhysicalMemoryGb = Math.Round(bytes / (1024.0 * 1024.0 * 1024.0), 1);
                }

                if (obj["PCSystemType"] != null)
                {
                    int pcType = Convert.ToInt32(obj["PCSystemType"]);
                    sys.Role = pcType switch
                    {
                        1 => FormFactorRole.Desktop,
                        2 => FormFactorRole.Laptop,
                        3 => FormFactorRole.Workstation,
                        4 => FormFactorRole.Server,
                        5 => FormFactorRole.Server,
                        6 => FormFactorRole.Desktop,
                        7 => FormFactorRole.Server,
                        8 => FormFactorRole.Tablet,
                        _ => FormFactorRole.Unknown
                    };
                }
                break;
            }
        }
        catch { }

        // Win32_SystemEnclosure (Chassis type)
        try
        {
            using var encSearcher = new ManagementObjectSearcher("SELECT ChassisTypes FROM Win32_SystemEnclosure");
            using var encCollection = encSearcher.Get();
            foreach (ManagementObject obj in encCollection)
            {
                if (obj["ChassisTypes"] is ushort[] chassisArray && chassisArray.Length > 0)
                {
                    int c = chassisArray[0];
                    sys.ChassisType = c switch
                    {
                        3 => "Desktop",
                        4 => "Low Profile Desktop",
                        5 => "Pizza Box",
                        6 => "Mini Tower",
                        7 => "Tower",
                        8 => "Portable",
                        9 => "Laptop",
                        10 => "Notebook",
                        11 => "Handheld",
                        12 => "Docking Station",
                        14 => "Sub Notebook",
                        30 => "Tablet",
                        31 => "Convertible",
                        32 => "Detachable",
                        _ => sys.ChassisType
                    };

                    if (c == 9 || c == 10 || c == 14 || c == 30 || c == 31 || c == 32)
                    {
                        sys.Role = FormFactorRole.Laptop;
                    }
                }
                break;
            }
        }
        catch { }

        // Win32_BaseBoard (Motherboard)
        try
        {
            using var bbSearcher = new ManagementObjectSearcher("SELECT Manufacturer, Product FROM Win32_BaseBoard");
            using var bbCollection = bbSearcher.Get();
            foreach (ManagementObject obj in bbCollection)
            {
                sys.MotherboardManufacturer = obj["Manufacturer"]?.ToString() ?? sys.MotherboardManufacturer;
                sys.MotherboardProduct = obj["Product"]?.ToString() ?? sys.MotherboardProduct;
                break;
            }
        }
        catch { }

        // Win32_Processor
        try
        {
            using var procSearcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores, MaxClockSpeed, LoadPercentage FROM Win32_Processor");
            using var procCollection = procSearcher.Get();
            foreach (ManagementObject obj in procCollection)
            {
                sys.ProcessorName = obj["Name"]?.ToString()?.Trim() ?? sys.ProcessorName;
                if (obj["NumberOfCores"] != null) sys.ProcessorCores = Convert.ToInt32(obj["NumberOfCores"]);
                if (obj["MaxClockSpeed"] != null) sys.ProcessorMaxGhz = Math.Round(Convert.ToDouble(obj["MaxClockSpeed"]) / 1000.0, 2);
                if (obj["LoadPercentage"] != null) sys.CpuLoadPercentage = Convert.ToInt32(obj["LoadPercentage"]);
                break;
            }
        }
        catch { }

        // Win32_BIOS
        try
        {
            using var biosSearcher = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS");
            using var biosCollection = biosSearcher.Get();
            foreach (ManagementObject obj in biosCollection)
            {
                sys.BiosVersion = obj["SMBIOSBIOSVersion"]?.ToString() ?? sys.BiosVersion;
                if (obj["ReleaseDate"]?.ToString() is { Length: > 0 } rawBiosDate)
                {
                    try { sys.BiosDate = ManagementDateTimeConverter.ToDateTime(rawBiosDate).ToString("yyyy-MM-dd"); }
                    catch { sys.BiosDate = rawBiosDate; }
                }
                break;
            }
        }
        catch { }
    }

    private void ReadActivePowerPlan(SystemHardwareInfo sys)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powercfg",
                Arguments = "/getactivescheme",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            };

            using var proc = Process.Start(psi);
            if (proc != null)
            {
                string output = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(2000);

                var match = Regex.Match(output, @"\(([^)]+)\)");
                if (match.Success)
                {
                    sys.ActivePowerPlan = match.Groups[1].Value.Trim();
                }
            }
        }
        catch { }
    }

    private void CheckForUpsDevice(SystemHardwareInfo sys, BatteryInfo bat)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_PnPEntity WHERE ClassGuid = '{e6f1aa1c-7f3b-4861-b44c-3575b6da3961}' OR Description LIKE '%UPS%' OR Name LIKE '%UPS%'");
            using var collection = searcher.Get();

            foreach (ManagementObject obj in collection)
            {
                string name = obj["Name"]?.ToString() ?? string.Empty;
                string desc = obj["Description"]?.ToString() ?? string.Empty;
                if (!string.IsNullOrEmpty(name) || !string.IsNullOrEmpty(desc))
                {
                    sys.HasUpsBattery = true;
                    sys.UpsDescription = $"Connected: {name} ({desc})";
                    break;
                }
            }
        }
        catch { }
    }

    private static List<BatteryPack> ReadPowercfgPacks()
    {
        string tempXmlPath = Path.Combine(Path.GetTempPath(), $"batterylens_probe_{Guid.NewGuid():N}.xml");
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powercfg",
                Arguments = $"/batteryreport /output \"{tempXmlPath}\" /xml",
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc is null || !proc.WaitForExit(4000) || !File.Exists(tempXmlPath)) return new List<BatteryPack>();
            return ParsePowercfgReport(XDocument.Load(tempXmlPath));
        }
        catch
        {
            // powercfg is only a second source: without it the readings stay "Not reported"
            return new List<BatteryPack>();
        }
        finally
        {
            try { File.Delete(tempXmlPath); } catch { }
        }
    }

    internal static List<BatteryPack> ParsePowercfgReport(XDocument report)
    {
        var ns = report.Root?.Name.Namespace ?? XNamespace.None;
        return report.Descendants(ns + "Battery").Select(battery => new BatteryPack
        {
            Manufacturer = battery.Element(ns + "Manufacturer")?.Value,
            SerialNumber = battery.Element(ns + "SerialNumber")?.Value,
            Chemistry = battery.Element(ns + "Chemistry")?.Value,
            DesignCapacityMwh = Number(battery, ns, "DesignCapacity"),
            FullChargeCapacityMwh = Number(battery, ns, "FullChargeCapacity"),
            CycleCount = (int?)Number(battery, ns, "CycleCount")
        }).ToList();
    }

    private static double? Number(XElement battery, XNamespace ns, string name) =>
        double.TryParse(battery.Element(ns + name)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? Positive(value) : null;

    public async Task<string> GenerateOfficialHtmlReportAsync()
    {
        return await Task.Run(() =>
        {
            string outputPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                $"BatteryLens_Official_Report_{DateTime.Now:yyyyMMdd_HHmmss}.html"
            );

            var psi = new ProcessStartInfo
            {
                FileName = "powercfg",
                Arguments = $"/batteryreport /output \"{outputPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            };

            using var proc = Process.Start(psi);
            proc?.WaitForExit(6000);

            return File.Exists(outputPath) ? outputPath : string.Empty;
        });
    }
}
