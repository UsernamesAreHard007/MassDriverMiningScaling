# MassDriverMiningScaling (AuroraPatch mod)

**Targets Aurora C# 3.3.1.** (Validates all required methods, fields, and the single `i7.dn` read inside `i7.e3` at startup; refuses to patch if anything no longer matches.)

Makes **Mass Driver capacity** grow with your race's **mining productivity** (*Improved Mining Production* tech):

```text
factor = 1 + (mining production / 10 - 1) × Strength   (clamped to [MinimumFactor, MaximumFactor])
```

With default settings (`Strength = 1.0`, `BaselineMiningProduction = 10`), scaling is proportional:

| Mining Production (`MineProduction`) | Multiplier | Per Mass Driver |
|---|---|---|
| `10` (starting tech) | `×1.0` | `5,000 tons` (vanilla) |
| `12` (+20%) | `×1.2` | `6,000 tons` |
| `20` (2× starting) | `×2.0` | `10,000 tons` |

The **Mass Driver Capacity** row on the population summary is rewritten to match (e.g., `18,000 tons (x1.2 mining)`).

> [!CAUTION]
> **Do not report bugs on a modded save file.** Never submit bug reports to the Aurora developer using a save file created or played with this (or any other) mod installed.

## What problem it solves

In vanilla Aurora, every Mass Driver moves a fixed `5,000 tons` per increment-year regardless of technology. As your mines improve, mass drivers fall behind and force you to spam extra drivers just to keep up. This mod ties Mass Driver throughput directly to your race's `MineProduction` so research improves your logistics immediately on the next increment.

## Install (pre-built `.zip`)

1. Ensure **AuroraPatch** is already installed in your Aurora folder (providing `AuroraPatch.exe` and `0Harmony.dll`).
2. Download the release `.zip` and extract it into `<Aurora>\Patches\` so that `MassDriverMiningScaling.dll` sits inside `<Aurora>\Patches\MassDriverMiningScaling\`.
3. Launch Aurora via `AuroraPatch.exe`, tick **MassDriverMiningScaling**, and check `AuroraPatch.log` for:
   ```text
   [MassDriverMiningScaling] Active ... Summary row updated: yes.
   ```

## Things worth knowing

- **No saved data or database edits:** Purely an in-memory Harmony transpiler—`i7.dn` itself is never modified, so saves stay completely clean and removing the mod immediately restores vanilla behavior.
- **Fail-safe:** If a future Aurora update shifts `i7.e3(decimal)`, `i7.dn`, `i7.l`, `aj.bp`, or `l4.cd`, the mod logs `NOT applied` and changes nothing. If only the cosmetic population summary method (`i7.k` with 20 parameters) is missing, capacity scaling still works and the log notes that the summary row shows the unscaled value.

## Building from source

If you prefer to compile the mod yourself (or adjust the tuning knobs in `MassDriverMiningScaling.cs`):

1. Ensure the **.NET Framework 4.8 targeting pack** and **.NET SDK** are installed.
2. *(Optional)* Edit the tuning knobs inside `ScalingLogic` in `MassDriverMiningScaling.cs`:
   - `BaselineMiningProduction` (default `10m`; mining production at which factor is `1.0`)
   - `Strength` (default `1.0m`; `1.0` = proportional, `0.5` = half, `0` = off, `2.0` = double)
   - `MinimumFactor` (default `1.0m`; floor multiplier)
   - `MaximumFactor` (default `0m`; `0` = no upper cap)
3. Open a terminal in the project folder and run:
   ```powershell
   dotnet build -c Release -p:AuroraRoot="C:\Path\To\Aurora"
   ```
   *(Replace `"C:\Path\To\Aurora"` with the path to your Aurora 3.3.1 installation folder.)*
4. The build automatically copies `MassDriverMiningScaling.dll` into `<Aurora>\Patches\MassDriverMiningScaling\`.

*(Note: For release binaries, add `<DebugType>none</DebugType>` and `<DebugSymbols>false</DebugSymbols>` to `MassDriverMiningScaling.csproj` so no local paths are embedded in the compiled `.dll`.)*