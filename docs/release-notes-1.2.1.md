## BatteryLens 1.2.1

This release corrects wrong readings and wrong advice. If an older version told you to replace a charger or a battery, please check again with this one.

### Fixed
- Values that Windows does not report are shown as "Not reported". Older versions showed built-in example numbers as if they were measured, and used them for the verdict. Without both battery capacities there is now no verdict.
- A laptop that stops charging at a charge limit (for example 80%) is no longer told to replace its charger.
- Fast charging is no longer taken for an excessive power draw.
- Laptops with two batteries are read correctly: capacities are added up and each battery is listed.
- Desktops are no longer told that their power supply voltages are stable. The app cannot measure them.

### Changed
- The "confidence" percentage is replaced by the number of readings Windows reported.
- Reports leave out the name of the computer unless you ask for it.

### Files
| File | Purpose |
|---|---|
| `BatteryLens-Setup-1.2.1.exe` | Installer (self-contained, no .NET install needed) |
| `SHA256SUMS.txt` | Checksum for the file above |

Verify a download: `Get-FileHash .\BatteryLens-Setup-1.2.1.exe -Algorithm SHA256` and compare with `SHA256SUMS.txt`.

Builds are not code-signed yet, so Windows SmartScreen may warn about an unknown publisher.

Full list of changes: [CHANGELOG.md](https://github.com/md-anamul-hasan/batterylens/blob/main/CHANGELOG.md).
