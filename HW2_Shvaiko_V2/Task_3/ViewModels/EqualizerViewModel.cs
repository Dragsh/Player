using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using Task_3.Models;
using Task_3.Services;

namespace Task_3.ViewModels
{
    /// <summary>
    /// ViewModel встроенного 5-полосного эквалайзера: управляет полосами, пресетами,
    /// включением/обходом (Bypass) и состоянием сворачивания панели.
    /// </summary>
    public sealed class EqualizerViewModel : ViewModelBase
    {
        private readonly IAudioPlayerService _audioPlayer;
        private readonly List<EqualizerBandViewModel> _bands;
        private readonly ObservableCollection<string> _presetNames;
        private readonly double[] _customBandGains = EqualizerBands.CreateFlatGains();

        private bool _hasCustomBandGains;
        private bool _isExpanded;
        private bool _isEnabled = true;
        private string _selectedPresetName = EqualizerPresets.FlatPresetName;
        private bool _isApplyingPreset;
        private bool _hasUserModifiedSettings;

        public IReadOnlyList<EqualizerBandViewModel> Bands { get; }

        public ObservableCollection<string> PresetNames => _presetNames;

        public bool HasUserModifiedSettings => _hasUserModifiedSettings;

        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (SetProperty(ref _isExpanded, value))
                    OnPropertyChanged(nameof(ExpandToggleGlyph));
            }
        }

        public string ExpandToggleGlyph => _isExpanded ? "▲" : "▼";

        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (!SetProperty(ref _isEnabled, value))
                    return;

                _hasUserModifiedSettings = true;
                _audioPlayer.EqualizerEnabled = value;
            }
        }

        public string SelectedPresetName
        {
            get => _selectedPresetName;
            set
            {
                if (_isApplyingPreset || string.IsNullOrWhiteSpace(value))
                    return;

                if (string.Equals(_selectedPresetName, value, StringComparison.Ordinal))
                    return;

                if (string.Equals(value, EqualizerPresets.CustomPresetName, StringComparison.OrdinalIgnoreCase))
                {
                    _hasUserModifiedSettings = true;
                    ApplyCustomPresetInternal();
                    return;
                }

                if (EqualizerPresets.TryGetPreset(value, out EqualizerPreset preset))
                {
                    _hasUserModifiedSettings = true;
                    ApplyPresetInternal(preset);
                }
            }
        }

        public ICommand ToggleExpandedCommand { get; }
        public ICommand ResetCommand { get; }

        public EqualizerViewModel(IAudioPlayerService audioPlayer)
        {
            _audioPlayer = audioPlayer ?? throw new ArgumentNullException(nameof(audioPlayer));

            _bands = EqualizerBands.Default
                .Select(def => new EqualizerBandViewModel(def, OnBandGainChangedByUser))
                .ToList();
            Bands = _bands.AsReadOnly();

            var presetList = new List<string>(EqualizerPresets.BuiltInNames.Count + 1)
            {
                EqualizerPresets.CustomPresetName
            };
            presetList.AddRange(EqualizerPresets.BuiltInNames);
            _presetNames = new ObservableCollection<string>(presetList);

            ToggleExpandedCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
            ResetCommand = new RelayCommand(Reset);

            PushStateToAudioPlayer();
        }

        public void Reset()
        {
            _hasUserModifiedSettings = true;
            _hasCustomBandGains = false;
            Array.Clear(_customBandGains, 0, _customBandGains.Length);

            if (EqualizerPresets.TryGetPreset(EqualizerPresets.FlatPresetName, out EqualizerPreset flat))
                ApplyPresetInternal(flat);
        }

        /// <summary>
        /// Применяет сохранённые настройки при старте приложения (панель остаётся свёрнутой).
        /// </summary>
        public void ApplyLoadedSettings(EqualizerSettings settings)
        {
            EqualizerSettings normalized = (settings ?? EqualizerSettings.CreateDefault()).Normalize();

            _isApplyingPreset = true;
            try
            {
                if (_isEnabled != normalized.IsEnabled)
                {
                    _isEnabled = normalized.IsEnabled;
                    OnPropertyChanged(nameof(IsEnabled));
                }

                for (int i = 0; i < _bands.Count; i++)
                    _bands[i].SetGainSilently(normalized.BandGains[i]);

                if (string.Equals(normalized.PresetName, EqualizerPresets.CustomPresetName, StringComparison.Ordinal))
                {
                    CaptureCurrentBandsAsCustom();
                }

                UpdateDisplayedPresetName(normalized.PresetName);
            }
            finally
            {
                _isApplyingPreset = false;
            }

            PushStateToAudioPlayer();
        }

        public EqualizerSettings CreatePersistenceSnapshot()
        {
            return new EqualizerSettings
            {
                IsEnabled = _isEnabled,
                PresetName = _selectedPresetName,
                BandGains = _bands.Select(b => b.GainDb).ToList()
            }.Normalize();
        }

        private void OnBandGainChangedByUser(int bandIndex, double gainDb)
        {
            if (_isApplyingPreset)
                return;

            _hasUserModifiedSettings = true;
            _audioPlayer.SetEqualizerBandGain(bandIndex, gainDb);
            CaptureCurrentBandsAsCustom();

            _isApplyingPreset = true;
            try
            {
                UpdateDisplayedPresetName(EqualizerPresets.CustomPresetName);
            }
            finally
            {
                _isApplyingPreset = false;
            }
        }

        private void ApplyPresetInternal(EqualizerPreset preset)
        {
            _isApplyingPreset = true;
            try
            {
                for (int i = 0; i < _bands.Count; i++)
                    _bands[i].SetGainSilently(preset.BandGains[i]);

                UpdateDisplayedPresetName(preset.Name);
            }
            finally
            {
                _isApplyingPreset = false;
            }

            _audioPlayer.SetEqualizerBandGains(preset.BandGains);
        }

        private void ApplyCustomPresetInternal()
        {
            _isApplyingPreset = true;
            try
            {
                if (_hasCustomBandGains)
                {
                    for (int i = 0; i < _bands.Count; i++)
                        _bands[i].SetGainSilently(_customBandGains[i]);
                }
                else
                {
                    // Если ручных изменений ещё не было, сохраняем текущие положения ползунков как основу Custom.
                    CaptureCurrentBandsAsCustom();
                }

                UpdateDisplayedPresetName(EqualizerPresets.CustomPresetName);
            }
            finally
            {
                _isApplyingPreset = false;
            }

            _audioPlayer.SetEqualizerBandGains(_customBandGains);
        }

        private void CaptureCurrentBandsAsCustom()
        {
            for (int i = 0; i < _bands.Count; i++)
                _customBandGains[i] = _bands[i].GainDb;

            _hasCustomBandGains = true;
        }

        private void UpdateDisplayedPresetName(string presetName)
        {
            if (!string.Equals(_selectedPresetName, presetName, StringComparison.Ordinal))
            {
                _selectedPresetName = presetName;
                OnPropertyChanged(nameof(SelectedPresetName));
            }
        }

        private void PushStateToAudioPlayer()
        {
            _audioPlayer.EqualizerEnabled = _isEnabled;
            _audioPlayer.SetEqualizerBandGains(_bands.Select(b => b.GainDb).ToArray());
        }
    }
}
