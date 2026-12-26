using System;
using System.Linq;
using System.Xml.Linq;
using BatteryLens.Models;
using BatteryLens.Services;
using Xunit;

namespace BatteryLens.Tests;

/// <summary>What Windows does not report must never be shown, or used for advice, as if it were measured.</summary>
public class MissingReadingsTests
{
    private readonly DiagnosticEngine _engine = new();

    [Fact]
    public void Battery_Without_Readings_Gets_No_Verdict()
    {
        var rec = _engine.Analyze(new BatteryInfo { HasPhysicalBattery = true });

        Assert.NotEqual(DiagnosticVerdict.Healthy, rec.Verdict);
        Assert.DoesNotContain(rec.Checks, c => c.Value.Any(char.IsDigit));
        Assert.DoesNotContain(new[] { rec.ChargerVerdict, rec.BatteryVerdict, rec.PcVerdict }, v => v.RequiresReplacement);
    }

    [Fact]
    public void Charge_Limit_Is_Not_Reported_As_A_Faulty_Charger()
    {
        var rec = _engine.Analyze(Limited());

        Assert.False(rec.ChargerVerdict.RequiresReplacement);
        Assert.Contains("charge limit", rec.SummaryText);
    }

    [Fact]
    public void Desktop_Claims_Nothing_It_Did_Not_Measure()
    {
        var system = new SystemHardwareInfo { Role = FormFactorRole.Desktop };
        var rec = _engine.Analyze(new BatteryInfo { HasPhysicalBattery = false }, system);

        string everything = string.Join("\n", rec.Subtitle, rec.SummaryText, rec.ChargerVerdict.Reason, rec.PcVerdict.Reason,
            string.Join("\n", rec.Checks.Select(c => c.Value)));
        Assert.DoesNotContain("12V", rec.ChargerVerdict.Reason);
        Assert.Contains("not measured", rec.ChargerVerdict.Reason);
        Assert.DoesNotContain("B760M", everything);
        Assert.DoesNotContain("32 GB", everything);
    }

    [Fact]
    public void Fast_Charging_Is_Not_Mistaken_For_Power_Drain()
    {
        var battery = Limited();
        battery.IsCharging = true;
        battery.ChargeRateMilliwatts = 65000;

        Assert.Equal(DiagnosticVerdict.Healthy, _engine.Analyze(battery).Verdict);
    }

    [Fact]
    public void Report_Escapes_Hardware_Names()
    {
        var battery = Limited();
        var system = new SystemHardwareInfo { MotherboardProduct = "<script>alert(1)</script>" };

        string html = ReportExporter.BuildHtml(battery, _engine.Analyze(battery, system), system, includeComputerName: false);

        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("Computer: <strong>", html);
        Assert.Contains($"Computer: <strong>{Environment.MachineName}", ReportExporter.BuildHtml(battery, _engine.Analyze(battery, system), system, includeComputerName: true));
    }

    [Fact]
    public void Report_Shows_Missing_Readings_As_Not_Reported()
    {
        var battery = new BatteryInfo { HasPhysicalBattery = true };
        string html = ReportExporter.BuildHtml(battery, _engine.Analyze(battery), new SystemHardwareInfo(), includeComputerName: false);

        Assert.Contains("Original Design: <strong>Not reported</strong>", html);
        Assert.DoesNotContain("% lost", html);
    }

    [Fact]
    public void Battery_Without_Capacities_Names_What_Is_Missing()
    {
        var battery = new BatteryInfo { CycleCount = 700, IsAcOnline = false, ReportedChargePercentage = 55 };
        var rec = _engine.Analyze(battery);

        Assert.Equal(DiagnosticVerdict.NotEnoughData, rec.Verdict);
        Assert.Equal(55, battery.ChargePercentage);
        Assert.Contains("original capacity", rec.Subtitle);
        Assert.Equal(3, rec.ReadingsReported);
    }

    [Fact]
    public void Drain_On_Ac_Needs_Several_Readings_Before_A_Charger_Is_Blamed()
    {
        var battery = Limited();
        battery.IsDischarging = true;
        for (int i = 1; i < DiagnosticEngine.ConfirmedDrainReadings; i++) battery.CountAcDrain();
        Assert.False(_engine.Analyze(battery).ChargerVerdict.RequiresReplacement);

        battery.CountAcDrain();
        Assert.True(_engine.Analyze(battery).ChargerVerdict.RequiresReplacement);

        battery.IsDischarging = false;
        battery.CountAcDrain();
        Assert.False(_engine.Analyze(battery).ChargerVerdict.RequiresReplacement);
    }

    [Fact]
    public void Two_Batteries_Are_Added_Up_And_Listed()
    {
        var battery = new BatteryInfo();
        battery.UsePacks(
        [
            new BatteryPack { DesignCapacityMwh = 24000, FullChargeCapacityMwh = 23000, RemainingCapacityMwh = 11500, CycleCount = 40, RateMilliwatts = 0, VoltageMillivolts = 11800, IsDischarging = false, IsCharging = false },
            new BatteryPack { DesignCapacityMwh = 48000, FullChargeCapacityMwh = 20000, RemainingCapacityMwh = 10000, CycleCount = 600, RateMilliwatts = -9000, VoltageMillivolts = 11100, IsDischarging = true, IsCharging = false }
        ]);

        Assert.Equal(72000, battery.DesignCapacityMwh);
        Assert.Equal(59.7, battery.HealthPercentage);
        Assert.Equal(50, battery.ChargePercentage);
        Assert.Equal(600, battery.CycleCount);
        Assert.Equal(-9000, battery.ChargeRateMilliwatts);
        Assert.True(battery.IsDischarging);
        Assert.Contains(_engine.Analyze(battery).Checks, c => c.Name == "Battery 2 of 2" && c.Assessment == "Worn");
    }

    [Fact]
    public void A_Reading_Missing_From_One_Battery_Leaves_The_Total_Empty()
    {
        var battery = new BatteryInfo();
        battery.UsePacks([new BatteryPack { DesignCapacityMwh = 24000, FullChargeCapacityMwh = 23000 }, new BatteryPack { FullChargeCapacityMwh = 20000 }]);

        Assert.Null(battery.DesignCapacityMwh);
        Assert.Null(battery.HealthPercentage);
    }

    [Fact]
    public void Powercfg_Fills_Only_What_Is_Missing()
    {
        var report = XDocument.Parse("""
            <BatteryReport xmlns="http://schemas.microsoft.com/battery/2012"><Batteries><Battery>
              <Manufacturer>ACME</Manufacturer><DesignCapacity>50000</DesignCapacity><FullChargeCapacity>45000</FullChargeCapacity><CycleCount>0</CycleCount>
            </Battery></Batteries></BatteryReport>
            """);
        var battery = new BatteryInfo();
        battery.UsePacks([new BatteryPack { FullChargeCapacityMwh = 44000 }]);

        battery.FillMissing(BatteryHardwareReader.ParsePowercfgReport(report));

        Assert.Equal(50000, battery.DesignCapacityMwh);
        Assert.Equal(44000, battery.FullChargeCapacityMwh);
        Assert.Null(battery.CycleCount);
        Assert.Equal("ACME", battery.Manufacturer);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(uint.MaxValue)]
    [InlineData(0x80000000u)]
    [InlineData(0u)]
    public void Unknown_Driver_Values_Are_Not_Readings(uint? value) => Assert.Null(BatteryHardwareReader.Positive(value));

    [Fact]
    public void Two_Cell_Pack_Is_Not_Sent_To_Calibration()
    {
        var battery = Limited();
        battery.IsAcOnline = false;
        battery.IsDischarging = true;
        battery.VoltageMillivolts = 7700;

        Assert.Equal(DiagnosticVerdict.Healthy, _engine.Analyze(battery).Verdict);
    }

    /// <summary>A healthy battery held at 80% by the maker's charge limit.</summary>
    private static BatteryInfo Limited() => new()
    {
        HasPhysicalBattery = true,
        DesignCapacityMwh = 56000,
        FullChargeCapacityMwh = 53000,
        CurrentCapacityMwh = 42400,
        CycleCount = 60,
        IsAcOnline = true,
        IsCharging = false,
        IsDischarging = false,
        ChargeRateMilliwatts = 0,
        VoltageMillivolts = 12300
    };
}
