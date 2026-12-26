using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using BatteryLens.Models;

namespace BatteryLens.Services;

public class ReportExporter
{
    public static async Task<string> ExportHtmlReportAsync(BatteryInfo battery, DiagnosticRecommendation recommendation, SystemHardwareInfo? system = null, bool includeComputerName = false)
    {
        system ??= new SystemHardwareInfo();

        return await Task.Run(() =>
        {
            string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string fileName = $"BatteryLens_{(system.IsDesktop ? "Desktop" : "Laptop")}_Report_{DateTime.Now:yyyyMMdd_HHmmss}.html";
            string filePath = Path.Combine(desktopDir, fileName);

            File.WriteAllText(filePath, BuildHtml(battery, recommendation, system, includeComputerName));
            return filePath;
        });
    }

    /// <summary>Appends one line of HTML; every inserted value is escaped, because hardware names come from the firmware.</summary>
    private static void AppendHtml(StringBuilder sb, FormattableString html)
    {
        var values = html.GetArguments().Select(v => v is string or null ? (object)WebUtility.HtmlEncode(v as string ?? string.Empty) : v).ToArray();
        sb.AppendLine(string.Format(CultureInfo.CurrentCulture, html.Format, values));
    }

    internal static string BuildHtml(BatteryInfo battery, DiagnosticRecommendation recommendation, SystemHardwareInfo system, bool includeComputerName)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"en\">");
        sb.AppendLine("<head>");
        sb.AppendLine("  <meta charset=\"UTF-8\">");
        sb.AppendLine("  <meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\">");
        AppendHtml(sb, $"  <title>BatteryLens - {system.RoleString} Power &amp; Hardware Report</title>");
        sb.AppendLine("  <style>");
        sb.AppendLine("    :root { --bg: #0b0f19; --card: #111827; --card-alt: #1f2937; --text: #f8fafc; --muted: #94a3b8; --accent: #38bdf8; --border: #374151; }");
        sb.AppendLine("    body { font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, Helvetica, Arial, sans-serif; background: var(--bg); color: var(--text); padding: 32px; margin: 0; }");
        sb.AppendLine("    .container { max-width: 920px; margin: 0 auto; }");
        sb.AppendLine("    .header { display: flex; justify-content: space-between; align-items: center; border-bottom: 2px solid var(--border); padding-bottom: 20px; margin-bottom: 26px; }");
        sb.AppendLine("    .brand { font-size: 26px; font-weight: 800; color: #38bdf8; display: flex; align-items: center; gap: 10px; }");
        sb.AppendLine("    .badge { display: inline-block; padding: 6px 14px; border-radius: 9999px; font-size: 13px; font-weight: 700; text-transform: uppercase; }");
        sb.AppendLine("    .verdict-box { background: rgba(56, 189, 248, 0.08); border-left: 6px solid #38bdf8; border-radius: 10px; padding: 22px; margin-bottom: 26px; }");
        sb.AppendLine("    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(260px, 1fr)); gap: 18px; margin-bottom: 26px; }");
        sb.AppendLine("    .card { background: var(--card); border: 1px solid var(--border); border-radius: 12px; padding: 20px; }");
        sb.AppendLine("    .metric-value { font-size: 30px; font-weight: 800; margin: 8px 0 4px; color: #38bdf8; }");
        sb.AppendLine("    .metric-label { font-size: 12px; color: var(--muted); text-transform: uppercase; letter-spacing: 0.5px; font-weight: 700; }");
        sb.AppendLine("    .bar-wrap { background: #334155; height: 18px; border-radius: 8px; overflow: hidden; margin: 15px 0 10px; display: flex; }");
        sb.AppendLine("    .bar-actual { background: #10b981; height: 100%; }");
        sb.AppendLine("    .bar-wear { background: #ef4444; height: 100%; }");
        sb.AppendLine("    table { width: 100%; border-collapse: collapse; margin-top: 15px; }");
        sb.AppendLine("    th, td { text-align: left; padding: 12px 14px; border-bottom: 1px solid var(--border); font-size: 13.5px; }");
        sb.AppendLine("    th { color: var(--muted); }");
        sb.AppendLine("    .tag-pass { color: #10b981; font-weight: 600; }");
        sb.AppendLine("    .tag-warn { color: #f59e0b; font-weight: 600; }");
        sb.AppendLine("    .tag-fail { color: #ef4444; font-weight: 600; }");
        sb.AppendLine("    .action-list { padding-left: 20px; line-height: 1.6; }");
        sb.AppendLine("    .footer { text-align: center; color: var(--muted); font-size: 12px; margin-top: 40px; border-top: 1px solid var(--border); padding-top: 20px; }");
        sb.AppendLine("    @media print { body { background: white; color: black; } .card, .verdict-box { border: 1px solid #ccc; background: white; color: black; } }");
        sb.AppendLine("  </style>");
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");
        sb.AppendLine("  <div class=\"container\">");

        // Header
        sb.AppendLine("    <div class=\"header\">");
        sb.AppendLine("      <div>");
        sb.AppendLine("        <div class=\"brand\">⚡ BatteryLens</div>");
        AppendHtml(sb, $"        <div style=\"color: var(--muted); margin-top: 4px;\">{system.RoleString} Power Subsystem &amp; Health Analysis</div>");
        sb.AppendLine("      </div>");
        AppendHtml(sb, $"      <div style=\"text-align: right; color: var(--muted); font-size: 13px;\">Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}</div>");
        if (includeComputerName) AppendHtml(sb, $"      <div style=\"color: var(--muted); font-size: 13px;\">Computer: <strong>{system.ComputerName}</strong></div>");
        sb.AppendLine("    </div>");

        // Verdict Box
        string urgencyBg = recommendation.Urgency switch
        {
            UrgencyLevel.Critical => "#ef4444",
            UrgencyLevel.High => "#f97316",
            UrgencyLevel.Medium => "#f59e0b",
            UrgencyLevel.Low => "#3b82f6",
            _ => "#10b981"
        };

        AppendHtml(sb, $"    <div class=\"verdict-box\" style=\"border-color: {urgencyBg};\">");
        AppendHtml(sb, $"      <div style=\"display: flex; justify-content: space-between; align-items: center; margin-bottom: 10px;\">");
        AppendHtml(sb, $"        <span class=\"badge\" style=\"background: {urgencyBg}; color: white;\">{recommendation.Verdict}</span>");
        if (recommendation.ReadingsExpected > 0) AppendHtml(sb, $"        <span style=\"font-size: 13px; color: var(--muted);\">Based on {recommendation.ReadingsReported} of {recommendation.ReadingsExpected} readings</span>");
        AppendHtml(sb, $"      </div>");
        AppendHtml(sb, $"      <h2 style=\"margin: 0 0 8px 0; font-size: 22px;\">{recommendation.Headline}</h2>");
        AppendHtml(sb, $"      <p style=\"color: #cbd5e1; margin: 0 0 12px 0; font-size: 15px; font-weight: 500;\">{recommendation.Subtitle}</p>");
        AppendHtml(sb, $"      <p style=\"color: var(--muted); margin: 0; font-size: 14px; line-height: 1.5;\">{recommendation.SummaryText}</p>");
        sb.AppendLine("    </div>");

        // Host System Hardware Summary Card
        sb.AppendLine("    <div class=\"card\" style=\"margin-bottom: 24px;\">");
        sb.AppendLine("      <div class=\"metric-label\">HOST COMPUTER ARCHITECTURE &amp; TELEMETRY</div>");
        sb.AppendLine("      <div style=\"display: grid; grid-template-columns: repeat(auto-fit, minmax(200px, 1fr)); gap: 14px; margin-top: 12px;\">");
        AppendHtml(sb, $"        <div><span style=\"color: var(--muted); font-size: 12px;\">Form Factor</span><br><strong>{system.RoleString} ({system.ChassisType})</strong></div>");
        AppendHtml(sb, $"        <div><span style=\"color: var(--muted); font-size: 12px;\">Motherboard</span><br><strong>{system.MotherboardManufacturer} {system.MotherboardProduct}</strong></div>");
        AppendHtml(sb, $"        <div><span style=\"color: var(--muted); font-size: 12px;\">Processor</span><br><strong>{system.ProcessorName}</strong></div>");
        AppendHtml(sb, $"        <div><span style=\"color: var(--muted); font-size: 12px;\">RAM &amp; Power Plan</span><br><strong>{Show(system.TotalPhysicalMemoryGb, "F0", " GB")} | {system.ActivePowerPlan}</strong></div>");
        sb.AppendLine("      </div>");
        sb.AppendLine("    </div>");

        // Decision Trio (Do you need a Charger, Battery, or PC?)
        sb.AppendLine("    <h3 style=\"margin-top: 24px; margin-bottom: 14px;\">🎯 Component Assessment: Do You Need Replacement?</h3>");
        sb.AppendLine("    <div class=\"grid\">");

        // Charger / PSU
        sb.AppendLine("      <div class=\"card\">");
        AppendHtml(sb, $"        <div class=\"metric-label\">{recommendation.ChargerVerdict.ComponentName}</div>");
        AppendHtml(sb, $"        <div style=\"color: {recommendation.ChargerVerdict.StatusBadgeColor}; font-weight: 800; font-size: 18px; margin: 8px 0;\">{recommendation.ChargerVerdict.ActionRecommendation}</div>");
        AppendHtml(sb, $"        <div style=\"font-size: 13px; color: var(--muted); line-height: 1.4;\">{recommendation.ChargerVerdict.Reason}</div>");
        AppendHtml(sb, $"        <div style=\"margin-top: 12px; font-size: 12px; color: #38bdf8;\">Est. Cost: <strong>{recommendation.ChargerVerdict.CostEstimate}</strong></div>");
        sb.AppendLine("      </div>");

        // Battery
        sb.AppendLine("      <div class=\"card\">");
        AppendHtml(sb, $"        <div class=\"metric-label\">{recommendation.BatteryVerdict.ComponentName}</div>");
        AppendHtml(sb, $"        <div style=\"color: {recommendation.BatteryVerdict.StatusBadgeColor}; font-weight: 800; font-size: 18px; margin: 8px 0;\">{recommendation.BatteryVerdict.ActionRecommendation}</div>");
        AppendHtml(sb, $"        <div style=\"font-size: 13px; color: var(--muted); line-height: 1.4;\">{recommendation.BatteryVerdict.Reason}</div>");
        AppendHtml(sb, $"        <div style=\"margin-top: 12px; font-size: 12px; color: #38bdf8;\">Est. Cost: <strong>{recommendation.BatteryVerdict.CostEstimate}</strong></div>");
        sb.AppendLine("      </div>");

        // Laptop/PC
        sb.AppendLine("      <div class=\"card\">");
        AppendHtml(sb, $"        <div class=\"metric-label\">{recommendation.PcVerdict.ComponentName}</div>");
        AppendHtml(sb, $"        <div style=\"color: {recommendation.PcVerdict.StatusBadgeColor}; font-weight: 800; font-size: 18px; margin: 8px 0;\">{recommendation.PcVerdict.ActionRecommendation}</div>");
        AppendHtml(sb, $"        <div style=\"font-size: 13px; color: var(--muted); line-height: 1.4;\">{recommendation.PcVerdict.Reason}</div>");
        AppendHtml(sb, $"        <div style=\"margin-top: 12px; font-size: 12px; color: #38bdf8;\">Est. Cost: <strong>{recommendation.PcVerdict.CostEstimate}</strong></div>");
        sb.AppendLine("      </div>");

        sb.AppendLine("    </div>");

        // Capacity Comparison (only if physical battery is present)
        if (battery.HasPhysicalBattery)
        {
            sb.AppendLine("    <div class=\"card\" style=\"margin-bottom: 26px;\">");
            sb.AppendLine("      <h4 style=\"margin: 0 0 10px 0;\">Original Design vs. Current Usable Capacity</h4>");
            sb.AppendLine("      <div style=\"display: flex; justify-content: space-between; font-size: 14px;\">");
            AppendHtml(sb, $"        <span>Full Charge Capacity: <strong>{Show(battery.FullChargeCapacityMwh, "N0", " mWh")}</strong></span>");
            AppendHtml(sb, $"        <span>Original Design: <strong>{Show(battery.DesignCapacityMwh, "N0", " mWh")}</strong></span>");
            sb.AppendLine("      </div>");
            if (battery.HealthPercentage is { } health && battery.WearLevelPercentage is { } wear)
            {
                string healthCss = health.ToString(CultureInfo.InvariantCulture), wearCss = wear.ToString(CultureInfo.InvariantCulture);
                sb.AppendLine("      <div class=\"bar-wrap\">");
                AppendHtml(sb, $"        <div class=\"bar-actual\" style=\"width: {healthCss}%;\" title=\"Usable: {healthCss}%\"></div>");
                AppendHtml(sb, $"        <div class=\"bar-wear\" style=\"width: {wearCss}%;\" title=\"Wear Gap: {wearCss}%\"></div>");
                sb.AppendLine("      </div>");
                AppendHtml(sb, $"      <div style=\"font-size: 12px; color: var(--muted); text-align: right;\">Permanent Degradation: -{Math.Max(0, battery.DesignCapacityMwh!.Value - battery.FullChargeCapacityMwh!.Value):N0} mWh ({wear:F1}% lost)</div>");
            }
            sb.AppendLine("    </div>");
        }

        // Diagnostics Checklist Table
        sb.AppendLine("    <div class=\"card\" style=\"margin-bottom: 26px;\">");
        sb.AppendLine("      <h4 style=\"margin: 0 0 10px 0;\">Detailed Diagnostic Subsystem Checklist</h4>");
        sb.AppendLine("      <table>");
        sb.AppendLine("        <thead><tr><th>Category</th><th>Sensor / Parameter</th><th>Measured Value</th><th>Condition</th></tr></thead>");
        sb.AppendLine("        <tbody>");
        foreach (var check in recommendation.Checks)
        {
            string tagClass = check.Severity == "Critical" ? "tag-fail" : (check.Severity == "Warning" ? "tag-warn" : "tag-pass");
            AppendHtml(sb, $"          <tr><td>{check.Category}</td><td><strong>{check.Name}</strong></td><td>{check.Value}</td><td class=\"{tagClass}\">{check.Assessment}</td></tr>");
        }
        sb.AppendLine("        </tbody>");
        sb.AppendLine("      </table>");
        sb.AppendLine("    </div>");

        // Recommended Action Steps
        if (recommendation.ActionSteps.Count > 0)
        {
            sb.AppendLine("    <div class=\"card\" style=\"margin-bottom: 26px;\">");
            sb.AppendLine("      <h4 style=\"margin: 0 0 10px 0;\">Recommended Next Steps</h4>");
            sb.AppendLine("      <ul class=\"action-list\">");
            foreach (var step in recommendation.ActionSteps)
            {
                AppendHtml(sb, $"        <li style=\"margin-bottom: 8px;\">{step}</li>");
            }
            sb.AppendLine("      </ul>");
            sb.AppendLine("    </div>");
        }

        // Footer
        sb.AppendLine("    <div class=\"footer\">");
        sb.AppendLine("      Generated by BatteryLens — Windows 11 Power &amp; Hardware Health Analyzer.<br>");
        sb.AppendLine("      Powered by WMI, ACPI, and Windows Kernel Power Subsystem.");
        sb.AppendLine("    </div>");

        sb.AppendLine("  </div>");
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");

        return sb.ToString();
    }

    private static string Show(double? value, string format, string unit) =>
        value is { } v ? v.ToString(format, CultureInfo.CurrentCulture) + unit : BatteryInfo.NotReported;
}
