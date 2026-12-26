# Changelog

All notable changes to BatteryLens. Versioning follows [Semantic Versioning](https://semver.org/); the version lives in `Directory.Build.props`.

## [1.2.1] - 2026-12-27

### Fixed
- **Values that Windows does not report are no longer invented.** A missing reading used to show a built-in number (54,000 mWh, 85 cycles, 11.4 V and others) and counted towards the health figure, the verdict and the report. It now reads "Not reported", and without both capacities the app gives no verdict.
- The `powercfg` battery report is now used when readings are missing. Before, it never ran.
- A laptop that stops charging at a charge limit is no longer told to replace its charger. That advice now needs about 30 seconds of continuous drain on AC power.
- Fast charging (50 W and more) is no longer taken for an excessive power draw, and discharge power is read at all.
- Laptops with two batteries: capacities are added up and each battery is listed in the checks.
- Two-cell batteries are no longer sent to calibration because of their lower voltage.
- Desktops: no more claims about supply voltages, which the app cannot measure, and no example hardware when details cannot be read.

### Changed
- The fixed "confidence" percentage is replaced by the number of readings Windows reported.
- Reports escape hardware names. The computer name is left out unless you tick the box on the System page.

## [1.2.0] - 2026-11-19

### Changed
- New look: Technical Glassmorphism v1.0, the design system of mdanamulhasan.com. Slate canvas, Precision Cobalt accent with PLM teal highlights in dark mode, hairline borders, crisp 6/10/14 px corners, restrained shadows.

## [1.1.0] - 2026-10-22

First open-source release (MIT). Earlier builds were a paid product; this release removes licensing entirely, so every feature is free.

### Added
- Reads battery design and full-charge capacity, cycles, charge state and power draw from Windows.
- Verdicts for the charger, the battery and the computer (KEEP / REPLACE / CALIBRATE) with typical costs.
- Simulator with sample batteries and live sliders; works on desktops and VMs.
- HTML report export and the official Windows battery report.
- Buying guide and calibration steps; light and dark themes; self-contained installer.

### Removed
- Licence-key activation, the licence dialog, evaluation limits and the licence-server connection. Everything is unlocked.
