using System;
using System.Globalization;
using System.Windows.Input;
using Task_3.Models;

namespace Task_3.ViewModels
{
    /// <summary>
    /// ViewModel одной частотной полосы эквалайзера.
    /// </summary>
    public sealed class EqualizerBandViewModel : ViewModelBase
    {
        private readonly Action<int, double> _onGainChanged;
        private double _gainDb;

        public int Index { get; }
        public float FrequencyHz { get; }
        public string Label { get; }
        public string ToolTipText { get; }

        public double GainDb
        {
            get => _gainDb;
            set
            {
                double clamped = Math.Round(EqualizerBands.ClampGain(value), 1);
                if (Math.Abs(_gainDb - clamped) < 0.001)
                    return;

                _gainDb = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(FormattedGain));
                _onGainChanged?.Invoke(Index, _gainDb);
            }
        }

        public string FormattedGain
        {
            get
            {
                double rounded = Math.Abs(_gainDb) < 0.05 ? 0.0 : _gainDb;
                string sign = rounded > 0 ? "+" : string.Empty;
                return $"{sign}{rounded.ToString("0.#", CultureInfo.InvariantCulture)} dB";
            }
        }

        public ICommand ResetBandCommand { get; }

        public EqualizerBandViewModel(EqualizerBandDefinition definition, Action<int, double> onGainChanged)
        {
            if (definition == null)
                throw new ArgumentNullException(nameof(definition));

            Index = definition.Index;
            FrequencyHz = definition.FrequencyHz;
            Label = definition.Label;
            ToolTipText = FormatFrequencyToolTip(definition.FrequencyHz);
            _onGainChanged = onGainChanged;

            ResetBandCommand = new RelayCommand(() => GainDb = 0.0);
        }

        internal void SetGainSilently(double gainDb)
        {
            double clamped = Math.Round(EqualizerBands.ClampGain(gainDb), 1);
            if (Math.Abs(_gainDb - clamped) < 0.001)
                return;

            _gainDb = clamped;
            OnPropertyChanged(nameof(GainDb));
            OnPropertyChanged(nameof(FormattedGain));
        }

        private static string FormatFrequencyToolTip(float frequencyHz)
        {
            string freqText = frequencyHz >= 1000f
                ? $"{(frequencyHz / 1000f).ToString("0.#", CultureInfo.InvariantCulture)} кГц"
                : $"{frequencyHz.ToString("0", CultureInfo.InvariantCulture)} Гц";

            return $"{freqText} (двойной клик — сброс в 0 dB)";
        }
    }
}
