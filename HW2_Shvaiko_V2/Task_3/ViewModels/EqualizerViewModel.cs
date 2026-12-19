using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using Task_3.Models;
using Task_3.Properties;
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
        private readonly IDialogService _dialogService;
        private readonly List<EqualizerBandViewModel> _bands;
        private readonly List<EqualizerPreset> _userPresets = new List<EqualizerPreset>();
        private readonly ObservableCollection<string> _presetNames;
        private readonly double[] _customBandGains = EqualizerBands.CreateFlatGains();

        private bool _hasCustomBandGains;
        private bool _isExpanded;
        private bool _isEnabled = true;
        private string _selectedPresetName = EqualizerPresets.FlatPresetName;
        private bool _isApplyingPreset;
        private bool _hasUserModifiedEnabled;
        private bool _hasUserModifiedGainsOrPreset;
        private bool _hasUserModifiedUserPresets;

        public IReadOnlyList<EqualizerBandViewModel> Bands { get; }

        public ObservableCollection<string> PresetNames => _presetNames;

        public IReadOnlyList<EqualizerPreset> UserPresets => _userPresets.AsReadOnly();

        public bool CanDeleteSelectedPreset => TryFindUserPreset(_selectedPresetName, out _);

        public bool HasUserModifiedSettings =>
            _hasUserModifiedEnabled || _hasUserModifiedGainsOrPreset || _hasUserModifiedUserPresets;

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

                _hasUserModifiedEnabled = true;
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
                    _hasUserModifiedGainsOrPreset = true;
                    ApplyCustomPresetInternal();
                    return;
                }

                if (EqualizerPresets.TryGetPreset(value, out EqualizerPreset preset))
                {
                    _hasUserModifiedGainsOrPreset = true;
                    ApplyPresetInternal(preset);
                    return;
                }

                if (TryFindUserPreset(value, out EqualizerPreset userPreset))
                {
                    _hasUserModifiedGainsOrPreset = true;
                    ApplyPresetInternal(userPreset);
                }
            }
        }

        public ICommand ToggleExpandedCommand { get; }
        public ICommand ResetCommand { get; }
        public ICommand SavePresetCommand { get; }
        public ICommand DeletePresetCommand { get; }

        public EqualizerViewModel(IAudioPlayerService audioPlayer, IDialogService dialogService = null)
        {
            _audioPlayer = audioPlayer ?? throw new ArgumentNullException(nameof(audioPlayer));
            _dialogService = dialogService;

            _bands = EqualizerBands.Default
                .Select(def => new EqualizerBandViewModel(def, OnBandGainChangedByUser))
                .ToList();
            Bands = _bands.AsReadOnly();

            _presetNames = new ObservableCollection<string>();
            RebuildPresetNames();

            ToggleExpandedCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
            ResetCommand = new RelayCommand(Reset);
            SavePresetCommand = new RelayCommand(PromptAndSaveUserPreset);
            DeletePresetCommand = new RelayCommand(() => DeleteSelectedUserPreset(), () => CanDeleteSelectedPreset);

            PushStateToAudioPlayer();
        }

        public static string ValidateUserPresetName(string name)
        {
            string trimmed = (name ?? string.Empty).Trim();
            if (trimmed.Length == 0)
                return Resources.EqualizerPresetEmptyNameError;

            if (EqualizerPresets.IsReservedPresetName(trimmed))
                return Resources.EqualizerPresetReservedNameError;

            return string.Empty;
        }

        public bool SaveUserPreset(string name)
        {
            if (!string.IsNullOrEmpty(ValidateUserPresetName(name)))
                return false;

            string trimmed = name.Trim();
            double[] currentGains = _bands.Select(b => b.GainDb).ToArray();
            var preset = new EqualizerPreset(trimmed, currentGains);

            int existingIndex = FindUserPresetIndex(trimmed);
            if (existingIndex >= 0)
                _userPresets[existingIndex] = preset;
            else
                _userPresets.Add(preset);

            _hasUserModifiedUserPresets = true;
            _hasUserModifiedGainsOrPreset = true;
            _isApplyingPreset = true;
            try
            {
                RebuildPresetNames();
                UpdateDisplayedPresetName(preset.Name, forceNotify: true);
            }
            finally
            {
                _isApplyingPreset = false;
            }

            OnPropertyChanged(nameof(UserPresets));
            return true;
        }

        public bool DeleteSelectedUserPreset()
        {
            int index = FindUserPresetIndex(_selectedPresetName);
            if (index < 0)
                return false;

            _userPresets.RemoveAt(index);
            CaptureCurrentBandsAsCustom();
            _hasUserModifiedUserPresets = true;
            _hasUserModifiedGainsOrPreset = true;

            _isApplyingPreset = true;
            try
            {
                RebuildPresetNames();
                UpdateDisplayedPresetName(EqualizerPresets.CustomPresetName, forceNotify: true);
            }
            finally
            {
                _isApplyingPreset = false;
            }

            OnPropertyChanged(nameof(UserPresets));
            return true;
        }

        public void Reset()
        {
            _hasUserModifiedGainsOrPreset = true;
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
                if (!_hasUserModifiedEnabled && _isEnabled != normalized.IsEnabled)
                {
                    _isEnabled = normalized.IsEnabled;
                    OnPropertyChanged(nameof(IsEnabled));
                }

                if (!_hasUserModifiedUserPresets)
                {
                    _userPresets.Clear();
                    if (normalized.UserPresets != null)
                    {
                        foreach (EqualizerUserPreset userPreset in normalized.UserPresets)
                        {
                            if (userPreset != null && string.IsNullOrEmpty(ValidateUserPresetName(userPreset.Name)))
                                _userPresets.Add(new EqualizerPreset(userPreset.Name.Trim(), userPreset.BandGains.ToArray()));
                        }
                    }
                }
                else if (normalized.UserPresets != null)
                {
                    // Если пользователь успел создать/изменить пресет до завершения загрузки,
                    // аккуратно добавляем неконфликтующие сохранённые пресеты, чтобы ничего не потерять.
                    foreach (EqualizerUserPreset userPreset in normalized.UserPresets)
                    {
                        if (userPreset != null &&
                            string.IsNullOrEmpty(ValidateUserPresetName(userPreset.Name)) &&
                            FindUserPresetIndex(userPreset.Name) < 0)
                        {
                            _userPresets.Add(new EqualizerPreset(userPreset.Name.Trim(), userPreset.BandGains.ToArray()));
                        }
                    }
                }

                RebuildPresetNames();

                string targetPresetName = _selectedPresetName;
                if (!_hasUserModifiedGainsOrPreset)
                {
                    for (int i = 0; i < _bands.Count; i++)
                        _bands[i].SetGainSilently(normalized.BandGains[i]);

                    if (string.Equals(normalized.PresetName, EqualizerPresets.CustomPresetName, StringComparison.Ordinal))
                        CaptureCurrentBandsAsCustom();

                    targetPresetName = normalized.PresetName;
                }

                UpdateDisplayedPresetName(targetPresetName, forceNotify: true);
            }
            finally
            {
                _isApplyingPreset = false;
            }

            OnPropertyChanged(nameof(UserPresets));
            PushStateToAudioPlayer();
        }

        public EqualizerSettings CreatePersistenceSnapshot()
        {
            return new EqualizerSettings
            {
                IsEnabled = _isEnabled,
                PresetName = _selectedPresetName,
                BandGains = _bands.Select(b => b.GainDb).ToList(),
                UserPresets = _userPresets.Select(p => new EqualizerUserPreset
                {
                    Name = p.Name,
                    BandGains = new List<double>(p.BandGains)
                }).ToList()
            }.Normalize();
        }

        private void OnBandGainChangedByUser(int bandIndex, double gainDb)
        {
            if (_isApplyingPreset)
                return;

            _hasUserModifiedGainsOrPreset = true;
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

        private void UpdateDisplayedPresetName(string presetName, bool forceNotify = false)
        {
            bool changed = !string.Equals(_selectedPresetName, presetName, StringComparison.Ordinal);
            if (changed || forceNotify)
            {
                _selectedPresetName = presetName;
                OnPropertyChanged(nameof(SelectedPresetName));
            }

            OnPropertyChanged(nameof(CanDeleteSelectedPreset));
            (DeletePresetCommand as RelayCommand)?.RaiseCanExecuteChanged();
        }

        private void PromptAndSaveUserPreset()
        {
            if (_dialogService == null)
                return;

            string initialName = CanDeleteSelectedPreset ? _selectedPresetName : string.Empty;
            string enteredName = _dialogService.PromptText(
                Resources.EqualizerSavePresetPromptTitle,
                Resources.EqualizerSavePresetPromptLabel,
                initialName,
                ValidateUserPresetName);

            if (!string.IsNullOrWhiteSpace(enteredName))
                SaveUserPreset(enteredName);
        }

        private void RebuildPresetNames()
        {
            var desired = new List<string>(EqualizerPresets.BuiltInNames.Count + _userPresets.Count + 1)
            {
                EqualizerPresets.CustomPresetName
            };
            desired.AddRange(EqualizerPresets.BuiltInNames);
            foreach (EqualizerPreset userPreset in _userPresets)
                desired.Add(userPreset.Name);

            _presetNames.Clear();
            foreach (string name in desired)
                _presetNames.Add(name);
        }

        private int FindUserPresetIndex(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return -1;

            string trimmed = name.Trim();
            for (int i = 0; i < _userPresets.Count; i++)
            {
                if (string.Equals(_userPresets[i].Name, trimmed, StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            return -1;
        }

        private bool TryFindUserPreset(string name, out EqualizerPreset preset)
        {
            int index = FindUserPresetIndex(name);
            if (index >= 0)
            {
                preset = _userPresets[index];
                return true;
            }

            preset = null;
            return false;
        }

        private void PushStateToAudioPlayer()
        {
            _audioPlayer.EqualizerEnabled = _isEnabled;
            _audioPlayer.SetEqualizerBandGains(_bands.Select(b => b.GainDb).ToArray());
        }
    }
}
