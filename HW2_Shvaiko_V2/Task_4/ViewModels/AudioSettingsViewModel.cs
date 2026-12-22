using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using Task_4.Models;
using Task_4.Services;

namespace Task_4.ViewModels
{
    /// <summary>
    /// Вариант выбора режима аудиовывода в UI.
    /// </summary>
    public sealed class AudioOutputApiOption
    {
        public AudioOutputApi Api { get; }
        public string DisplayName { get; }

        public AudioOutputApiOption(AudioOutputApi api, string displayName)
        {
            Api = api;
            DisplayName = displayName;
        }

        public override string ToString() => DisplayName;
    }

    /// <summary>
    /// Вариант выбора режима ReplayGain в UI.
    /// </summary>
    public sealed class ReplayGainModeOption
    {
        public ReplayGainMode Mode { get; }
        public string DisplayName { get; }

        public ReplayGainModeOption(ReplayGainMode mode, string displayName)
        {
            Mode = mode;
            DisplayName = displayName;
        }

        public override string ToString() => DisplayName;
    }

    /// <summary>
    /// ViewModel окна настроек звукового движка (выбор устройства/API WASAPI, Gapless, Crossfade 1–10 с, ReplayGain и Preamp).
    /// </summary>
    public sealed class AudioSettingsViewModel : ViewModelBase
    {
        private readonly IAudioDeviceEnumerator _deviceEnumerator;
        private readonly Action<AudioOutputApi, string> _applyOutputCallback;
        private readonly Action<bool> _setGaplessCallback;
        private readonly Action<int> _setCrossfadeSecondsCallback;
        private readonly Action<ReplayGainMode> _setReplayGainModeCallback;
        private readonly Action<double> _setPreampDbCallback;
        private readonly Func<AudioOutputBackendInfo> _getActiveBackendInfo;

        private AudioOutputApi _selectedApi;
        private AudioOutputDeviceInfo _selectedDevice;
        private string _selectedDeviceId;
        private bool _gaplessPlaybackEnabled;
        private bool _crossfadeEnabled;
        private int _crossfadeSeconds;
        private int _lastPositiveCrossfadeSeconds = CrossfadePresets.MediumSeconds;
        private ReplayGainMode _replayGainMode;
        private double _preampDb;
        private string _activeOutputSummary = string.Empty;
        private string _fallbackNotice = string.Empty;
        private bool _isInitializing;

        public event EventHandler CloseRequested;

        public ObservableCollection<AudioOutputApiOption> OutputApiOptions { get; } = new ObservableCollection<AudioOutputApiOption>
        {
            new AudioOutputApiOption(AudioOutputApi.WaveOut, "WaveOutEvent (макс. совместимость)"),
            new AudioOutputApiOption(AudioOutputApi.WasapiShared, "WASAPI Shared (системный микшер)"),
            new AudioOutputApiOption(AudioOutputApi.WasapiExclusive, "WASAPI Exclusive (прямой вывод, авто-откат)")
        };

        public ObservableCollection<ReplayGainModeOption> ReplayGainOptions { get; } = new ObservableCollection<ReplayGainModeOption>
        {
            new ReplayGainModeOption(ReplayGainMode.Off, "Выкл"),
            new ReplayGainModeOption(ReplayGainMode.Track, "По треку"),
            new ReplayGainModeOption(ReplayGainMode.Album, "По альбому (откат на трек)")
        };

        public ObservableCollection<AudioOutputDeviceInfo> OutputDevices { get; } = new ObservableCollection<AudioOutputDeviceInfo>();

        public AudioOutputApi SelectedApi
        {
            get => _selectedApi;
            set
            {
                if (!SetProperty(ref _selectedApi, value))
                    return;

                if (!_isInitializing)
                    ApplyOutputSelection();
            }
        }

        public AudioOutputDeviceInfo SelectedDevice
        {
            get => _selectedDevice;
            set
            {
                if (!SetProperty(ref _selectedDevice, value))
                    return;

                _selectedDeviceId = value?.Id ?? string.Empty;
                if (!_isInitializing)
                    ApplyOutputSelection();
            }
        }

        public bool GaplessPlaybackEnabled
        {
            get => _gaplessPlaybackEnabled;
            set
            {
                if (!SetProperty(ref _gaplessPlaybackEnabled, value))
                    return;

                OnPropertyChanged(nameof(GaplessHintText));
                if (!_isInitializing)
                    _setGaplessCallback?.Invoke(value);
            }
        }

        public bool CrossfadeEnabled
        {
            get => _crossfadeEnabled;
            set
            {
                if (!SetProperty(ref _crossfadeEnabled, value))
                    return;

                int targetSeconds = value ? Math.Max(CrossfadePresets.MinEnabledSeconds, _lastPositiveCrossfadeSeconds) : CrossfadePresets.OffSeconds;
                OnPropertyChanged(nameof(CrossfadeDisplayText));
                OnPropertyChanged(nameof(GaplessHintText));
                if (!_isInitializing)
                    _setCrossfadeSecondsCallback?.Invoke(targetSeconds);
            }
        }

        public int CrossfadeSeconds
        {
            get => _crossfadeSeconds;
            set
            {
                int clamped = Math.Max(CrossfadePresets.MinEnabledSeconds, Math.Min(CrossfadePresets.MaxDurationSeconds, value));
                if (!SetProperty(ref _crossfadeSeconds, clamped))
                    return;

                _lastPositiveCrossfadeSeconds = clamped;
                OnPropertyChanged(nameof(CrossfadeDisplayText));
                if (!_isInitializing && _crossfadeEnabled)
                    _setCrossfadeSecondsCallback?.Invoke(clamped);
            }
        }

        public string CrossfadeDisplayText => _crossfadeEnabled
            ? $"{_crossfadeSeconds} с"
            : "Выкл";

        public string GaplessHintText => _crossfadeEnabled
            ? "Пока включён Crossfade, приоритет у плавного перетекания треков."
            : (_gaplessPlaybackEnabled
                ? "Следующий трек предзагружается заранее и стыкуется без пауз."
                : "Обычный переход между треками через перезапуск потока.");

        public ReplayGainMode SelectedReplayGainMode
        {
            get => _replayGainMode;
            set
            {
                if (!SetProperty(ref _replayGainMode, value))
                    return;

                if (!_isInitializing)
                    _setReplayGainModeCallback?.Invoke(value);
            }
        }

        public double PreampDb
        {
            get => _preampDb;
            set
            {
                double clamped = ReplayGainDefaults.ClampPreampDb(value);
                if (!SetProperty(ref _preampDb, clamped))
                    return;

                OnPropertyChanged(nameof(PreampDisplayText));
                if (!_isInitializing)
                    _setPreampDbCallback?.Invoke(clamped);
            }
        }

        public string PreampDisplayText => _preampDb > 0.05
            ? $"+{_preampDb:0.0} дБ"
            : $"{_preampDb:0.0} дБ";

        public string ActiveOutputSummary
        {
            get => _activeOutputSummary;
            private set => SetProperty(ref _activeOutputSummary, value);
        }

        public string FallbackNotice
        {
            get => _fallbackNotice;
            private set
            {
                if (SetProperty(ref _fallbackNotice, value))
                    OnPropertyChanged(nameof(HasFallbackNotice));
            }
        }

        public bool HasFallbackNotice => !string.IsNullOrWhiteSpace(_fallbackNotice);

        public ICommand RefreshDevicesCommand { get; }
        public ICommand ResetPreampCommand { get; }
        public ICommand CloseCommand { get; }

        public AudioSettingsViewModel(
            IAudioDeviceEnumerator deviceEnumerator,
            AudioOutputApi initialApi,
            string initialDeviceId,
            bool initialGaplessEnabled,
            int initialCrossfadeSeconds,
            ReplayGainMode initialReplayGainMode,
            double initialPreampDb,
            Action<AudioOutputApi, string> applyOutputCallback,
            Action<bool> setGaplessCallback,
            Action<int> setCrossfadeSecondsCallback,
            Action<ReplayGainMode> setReplayGainModeCallback,
            Action<double> setPreampDbCallback,
            Func<AudioOutputBackendInfo> getActiveBackendInfo = null)
        {
            _deviceEnumerator = deviceEnumerator ?? new WasapiAudioDeviceEnumerator();
            _applyOutputCallback = applyOutputCallback;
            _setGaplessCallback = setGaplessCallback;
            _setCrossfadeSecondsCallback = setCrossfadeSecondsCallback;
            _setReplayGainModeCallback = setReplayGainModeCallback;
            _setPreampDbCallback = setPreampDbCallback;
            _getActiveBackendInfo = getActiveBackendInfo;

            _isInitializing = true;
            try
            {
                _selectedApi = Enum.IsDefined(typeof(AudioOutputApi), initialApi) ? initialApi : AudioOutputApi.WaveOut;
                _selectedDeviceId = (initialDeviceId ?? string.Empty).Trim();
                _gaplessPlaybackEnabled = initialGaplessEnabled;

                int normalizedCf = CrossfadePresets.NormalizeDurationSeconds(initialCrossfadeSeconds);
                _crossfadeEnabled = normalizedCf > 0;
                _crossfadeSeconds = normalizedCf > 0 ? normalizedCf : CrossfadePresets.MediumSeconds;
                _lastPositiveCrossfadeSeconds = _crossfadeSeconds;

                _replayGainMode = Enum.IsDefined(typeof(ReplayGainMode), initialReplayGainMode)
                    ? initialReplayGainMode
                    : ReplayGainMode.Off;
                _preampDb = ReplayGainDefaults.ClampPreampDb(initialPreampDb);

                RefreshDevices();
                UpdateActiveBackendSummary();
            }
            finally
            {
                _isInitializing = false;
            }

            RefreshDevicesCommand = new RelayCommand(RefreshDevices);
            ResetPreampCommand = new RelayCommand(() => PreampDb = ReplayGainDefaults.DefaultPreampDb);
            CloseCommand = new RelayCommand(() => CloseRequested?.Invoke(this, EventArgs.Empty));
        }

        public void RefreshDevices()
        {
            bool prevInit = _isInitializing;
            _isInitializing = true;
            try
            {
                var devices = _deviceEnumerator.GetOutputDevices() ?? Array.Empty<AudioOutputDeviceInfo>();
                OutputDevices.Clear();
                foreach (AudioOutputDeviceInfo d in devices)
                    OutputDevices.Add(d);

                if (OutputDevices.Count == 0)
                    OutputDevices.Add(AudioOutputDeviceInfo.SystemDefault);

                AudioOutputDeviceInfo match = OutputDevices.FirstOrDefault(d =>
                    string.Equals(d.Id, _selectedDeviceId, StringComparison.OrdinalIgnoreCase));
                _selectedDevice = match ?? OutputDevices[0];
                OnPropertyChanged(nameof(SelectedDevice));
            }
            finally
            {
                _isInitializing = prevInit;
            }
        }

        public void UpdateActiveBackendSummary()
        {
            AudioOutputBackendInfo info = _getActiveBackendInfo?.Invoke();
            if (info == null)
            {
                ActiveOutputSummary = $"{AudioOutputBackendInfo.GetApiDisplayName(_selectedApi)} · {_selectedDevice?.Name ?? AudioOutputDeviceInfo.SystemDefault.Name}";
                FallbackNotice = string.Empty;
                return;
            }

            ActiveOutputSummary = info.BuildShortSummary();
            FallbackNotice = info.IsFallback ? info.FallbackReason : string.Empty;
        }

        private void ApplyOutputSelection()
        {
            _applyOutputCallback?.Invoke(_selectedApi, _selectedDevice?.Id ?? string.Empty);
            UpdateActiveBackendSummary();
        }
    }
}
