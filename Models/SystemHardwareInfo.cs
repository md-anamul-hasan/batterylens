using System;

namespace BatteryLens.Models;

public enum FormFactorRole
{
    Desktop,
    Laptop,
    Workstation,
    Server,
    Tablet,
    VirtualMachine,
    Unknown
}

public class SystemHardwareInfo
{
    public string ComputerName { get; set; } = Environment.MachineName;
    public string Manufacturer { get; set; } = "Unknown Manufacturer";
    public string Model { get; set; } = "Unknown Model";
    public FormFactorRole Role { get; set; } = FormFactorRole.Unknown;
    public string RoleString => Role switch
    {
        FormFactorRole.Desktop => "Desktop Workstation / Tower",
        FormFactorRole.Laptop => "Mobile Laptop / Notebook",
        FormFactorRole.Workstation => "High-Performance Workstation",
        FormFactorRole.Server => "Enterprise Server",
        FormFactorRole.Tablet => "Tablet / Convertible PC",
        FormFactorRole.VirtualMachine => "Virtual Machine",
        _ => "Computer (type not reported)"
    };

    public string ChassisType { get; set; } = "Unknown";
    public bool IsDesktop => Role == FormFactorRole.Desktop || Role == FormFactorRole.Workstation || Role == FormFactorRole.Server;
    public bool IsLaptop => Role == FormFactorRole.Laptop || Role == FormFactorRole.Tablet;

    // Motherboard
    public string MotherboardManufacturer { get; set; } = "Unknown";
    public string MotherboardProduct { get; set; } = "Unknown";

    // Processor
    public string ProcessorName { get; set; } = "Unknown processor";
    public int? ProcessorCores { get; set; }
    public double? ProcessorMaxGhz { get; set; }
    public int? CpuLoadPercentage { get; set; }

    // Memory & OS
    public double? TotalPhysicalMemoryGb { get; set; }
    public string OsVersion { get; set; } = "Unknown";
    public string BiosVersion { get; set; } = "N/A";
    public string BiosDate { get; set; } = "N/A";

    // Power Configuration
    public string ActivePowerPlan { get; set; } = "Unknown";
    public string PowerDeliverySource { get; set; } = "Unknown";
    public string PsuDescription { get; set; } = "Not measured";
    public bool HasUpsBattery { get; set; } = false;
    public string UpsDescription { get; set; } = "No USB/HID Uninterruptible Power Supply (UPS) detected";
}
