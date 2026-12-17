# Visualizer Enhancement: Oscilloscope Mode & Peak Color Styles

Status: ready-for-agent

## Problem Statement

The built-in visualizer currently supports FFT spectrum bars (`SpectrumAndLevel`), stereo VU meters (`LevelOnly`), and `Off`, using a single fixed peak-cap color. Classic Winamp fans expect a live time-domain oscilloscope mode and selectable visual/peak-coloring styles (such as height-mapped gradient peaks and a warm fire palette).

## Solution

Extend `AudioAnalyzerSampleProvider` and `AudioSpectrumSnapshot` to capture a zero-crossing trigger-aligned 128-point time-domain `Waveform` alongside FFT bands (zero added audio-thread allocations), add `VisualizerMode.Oscilloscope` to the left-click cycle (`Spectrum -> Oscilloscope -> LevelOnly -> Off`), and introduce `VisualizerStyle { Classic, GradientPeaks, Fire }` selectable via a right-click `VisualizerContextMenu` on the visualizer LCD display (with both `VisualizerMode` and `VisualizerStyle` persisted backward-compatibly in `SessionState`).

## Implementation Decisions

- **Workspace boundary**: Strictly inside `HW2_Shvaiko_V2/Task_3/` and `HW2_Shvaiko_V2/Task_3/Task_3.Tests/`.
- **Models**: Append `Oscilloscope = 3` to `VisualizerMode` (preserving existing enum values), add `VisualizerStyle { Classic = 0, GradientPeaks = 1, Fire = 2 }`, extend `AudioSpectrumSnapshot` with optional `Waveform` (`DefaultWaveformCount = 128`), and persist `VisualizerStyle` in `SessionState` (default `Classic`).
- **Rendering (`SpectrumVisualizerControl`)**: Draw smooth zero-crossing oscilloscope trace + compact L/R meters, pre-frozen 16-step gradient LUT brushes for zero-allocation `GradientPeaks` and `Fire` styles, and smooth waveform decay to zero when paused/stopped.
- **UI (`MainWindow.xaml`)**: Left-click on `VisualizerBorder` cycles the 4 modes; right-click opens `VisualizerContextMenu` for direct mode and style selection.
- **Versioning**: Bump `Properties/AssemblyInfo.cs` to `0.13.0-beta.1`.

## Testing Decisions

- Verify zero-crossing triggered waveform extraction and `Reset()` in `AudioAnalyzerSampleProvider`.
- Verify `SessionState` round-trip of `Oscilloscope` and `VisualizerStyle` plus legacy XML defaults.
- Verify `MainViewModel` 4-mode cycling, direct mode/style commands, early-edit protection, and shutdown persistence.
- Verify `SpectrumVisualizerControl` oscilloscope smooth decay and `MainWindow` right-click `VisualizerContextMenu` in STA UI.
