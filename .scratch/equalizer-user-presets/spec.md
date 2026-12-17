# User-Defined Equalizer Presets (Save & Delete)

Status: ready-for-agent

## Problem Statement

The 5-band equalizer currently includes 8 built-in presets plus a single unnamed `Custom` state. Listeners who tune custom EQ curves for different headphones, speakers, or genres cannot save multiple named profiles or remove old custom profiles.

## Solution

Extend `EqualizerSettings` (`equalizerSettings.xml`) with a backward-compatible `UserPresets` collection (`EqualizerUserPreset { Name, BandGains }`) and add `Сохранить...` and `Удалить` controls inside `EqualizerBody` (using the reusable themed `InputPromptWindow` via `IDialogService.PromptText`). Built-in preset names (`Flat..Vocal`) and `Custom` are protected against overwrite/deletion; saving under an existing user preset name updates its 5 gains; tweaking any slider switches the selection to `Custom` without mutating the saved user preset; deleting a user preset switches display to `Custom` while preserving the current live audio gains (no abrupt jump to Flat).

## Implementation Decisions

- **Workspace boundary**: Strictly inside `HW2_Shvaiko_V2/Task_3/` and `HW2_Shvaiko_V2/Task_3/Task_3.Tests/`.
- **Persistence (`Models/EqualizerPresets.cs` & `Models/EqualizerSettings.cs`)**: Add `IsReservedPresetName`, `EqualizerUserPreset`, and `EqualizerSettings.UserPresets` with sanitization (drop empty/reserved/duplicate names, normalize gains to `[-12..+12]`) and full backward compatibility with legacy `equalizerSettings.xml`.
- **ViewModel (`ViewModels/EqualizerViewModel.cs`)**: Add optional `IDialogService dialogService = null`, `UserPresets`, `CanDeleteSelectedPreset`, `SavePresetCommand`, `DeletePresetCommand`, `ValidateUserPresetName`, `SaveUserPreset`, `DeleteSelectedUserPreset`. Pass `_dialogService` from `MainViewModel`.
- **UI (`Views/MainWindow.xaml` & `Properties/Resources.resx`)**: Add `BtnSaveEqualizerPreset` (`Сохранить...`) and `BtnDeleteEqualizerPreset` (`Удалить`) in `EqualizerBody` footer next to `BtnResetEqualizer`.
- **Versioning**: Bump `Properties/AssemblyInfo.cs` to `0.12.0-beta.1`.

## Testing Decisions

- Verify `XmlEqualizerSettingsService` round-trip of `UserPresets`, sanitization of reserved/duplicate names, and legacy XML loading.
- Verify `EqualizerViewModel` save, overwrite, slider-tweak -> `Custom`, delete without audio jump, and reserved-name rejection.
- Verify `MainViewModel` startup/shutdown persistence and `MainWindow` `EqualizerBody` button bindings in STA UI.
