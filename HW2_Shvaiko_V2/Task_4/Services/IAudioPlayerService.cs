using System;
using System.Collections.Generic;
using Task_4.Models;

namespace Task_4.Services
{
    public sealed class PlaybackPositionEventArgs : EventArgs
    {
        public TimeSpan Position { get; }
        public TimeSpan Duration { get; }

        public PlaybackPositionEventArgs(TimeSpan position, TimeSpan duration)
        {
            Position = position;
            Duration = duration;
        }
    }

    public sealed class MediaErrorEventArgs : EventArgs
    {
        public string Message { get; }

        public MediaErrorEventArgs(string message)
        {
            Message = message;
        }
    }

    /// <summary>
    /// Абстракция аудиодвижка, изолирующая WPF MediaPlayer и таймер прогресса.
    /// </summary>
    public interface IAudioPlayerService : IDisposable
    {
        event EventHandler MediaOpened;
        event EventHandler MediaEnded;
        event EventHandler<MediaErrorEventArgs> MediaFailed;
        event EventHandler<PlaybackPositionEventArgs> PositionChanged;
        event EventHandler<StreamMetadataEventArgs> StreamMetadataChanged;

        /// <summary>
        /// Громкость в диапазоне от 0 до 100.
        /// </summary>
        double Volume { get; set; }

        /// <summary>
        /// Баланс каналов в диапазоне от -100 до 100.
        /// </summary>
        double Balance { get; set; }

        /// <summary>
        /// Включает или переводит эквалайзер в режим обхода (Bypass).
        /// </summary>
        bool EqualizerEnabled { get; set; }

        /// <summary>
        /// Текущие значения усиления полос эквалайзера в dB (от -12 до +12).
        /// </summary>
        IReadOnlyList<double> EqualizerBandGains { get; }

        /// <summary>
        /// Длительность плавного нарастания/затухания звука (Soft Fade) в миллисекундах (0 — выключено).
        /// </summary>
        int FadeDurationMs { get; set; }

        /// <summary>
        /// Показывает, поддерживает ли данный аудиодвижок наложение двух потоков (Dual-Deck Crossfade).
        /// </summary>
        bool SupportsCrossfade { get; }

        TimeSpan Position { get; set; }
        TimeSpan Duration { get; }
        bool HasMedia { get; }
        bool IsLiveStream { get; }

        void SetEqualizerBandGain(int bandIndex, double gainDb);
        void SetEqualizerBandGains(IReadOnlyList<double> gainsDb);

        /// <summary>
        /// Запускает плавное затухание текущего воспроизведения за указанную длительность (например, перед срабатыванием таймера сна).
        /// </summary>
        void FadeOut(int durationMs);

        /// <summary>
        /// Отменяет активное плавное затухание звука и возвращает громкость к 100% за указанную длительность.
        /// </summary>
        void CancelFadeOut(int restoreDurationMs = 150);

        /// <summary>
        /// Синхронно освобождает неактивные файловые дескрипторы (уходящую деку кроссфейда и хвосты fade-out),
        /// не прерывая текущее воспроизведение активного трека.
        /// </summary>
        void ReleaseInactiveFileLocks();

        /// <summary>
        /// Возвращает актуальный снимок спектра FFT и стереоуровней L/R по запросу UI.
        /// </summary>
        AudioSpectrumSnapshot GetSpectrumSnapshot();

        /// <summary>
        /// Выполняет плавный Dual-Deck Crossfade на новый аудиофайл без остановки текущего вывода.
        /// При ошибке открытия нового файла текущее воспроизведение не прерывается и возвращается false.
        /// </summary>
        bool TryCrossfadeTo(string filePath, int durationMs, out string errorMessage);

        void Load(string filePath);
        void Play();
        void Pause();
        void Stop();
        void Unload();
    }
}
