using System;
using System.IO;
using System.Text;
using Concentus;
using Concentus.Oggfile;
using NAudio.Vorbis;
using NAudio.Wave;

namespace Task_4.Services
{
    /// <summary>
    /// Внутренняя унифицированная абстракция аудиодекодера поверх NAudio ISampleProvider
    /// с поддержкой позиции, длительности и освобождения файловых ресурсов.
    /// </summary>
    internal interface IAudioStreamReader : ISampleProvider, IDisposable
    {
        TimeSpan CurrentTime { get; set; }
        TimeSpan TotalTime { get; }
    }

    /// <summary>
    /// Фабрика аудиодекодеров для всех поддерживаемых форматов:
    /// MP3, WAV, FLAC, M4A (AAC/ALAC), AIFF/AIF (AudioFileReader),
    /// OGG Vorbis (NAudio.Vorbis) и Ogg Opus (Concentus + Concentus.Oggfile).
    /// </summary>
    internal static class AudioStreamReaderFactory
    {
        private static readonly byte[] OggCapturePattern = Encoding.ASCII.GetBytes("OggS");
        private static readonly byte[] OpusHeadMagic = Encoding.ASCII.GetBytes("OpusHead");
        private static readonly byte[] VorbisHeadMagic = { 0x01, (byte)'v', (byte)'o', (byte)'r', (byte)'b', (byte)'i', (byte)'s' };

        public static IAudioStreamReader Open(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("Путь к аудиофайлу не указан.", nameof(filePath));

            string extension = Path.GetExtension(filePath) ?? string.Empty;

            if (string.Equals(extension, ".opus", StringComparison.OrdinalIgnoreCase))
                return new OggOpusAudioStreamReader(filePath);

            if (string.Equals(extension, ".ogg", StringComparison.OrdinalIgnoreCase))
            {
                OggCodecKind codec = DetectOggCodec(filePath);
                if (codec == OggCodecKind.Opus)
                    return new OggOpusAudioStreamReader(filePath);

                return new VorbisAudioStreamReader(filePath);
            }

            return new StandardAudioStreamReader(filePath);
        }

        internal static OggCodecKind DetectOggCodec(string filePath)
        {
            try
            {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    return DetectOggCodec(fs);
                }
            }
            catch
            {
                return OggCodecKind.Unknown;
            }
        }

        internal static OggCodecKind DetectOggCodec(Stream stream)
        {
            if (stream == null || !stream.CanRead)
                return OggCodecKind.Unknown;

            byte[] header = new byte[512];
            int read = ReadUpTo(stream, header, 0, header.Length);
            if (read < 35)
                return OggCodecKind.Unknown;

            if (!MatchesAt(header, 0, OggCapturePattern))
                return OggCodecKind.Unknown;

            int segmentCount = header[26];
            int payloadOffset = 27 + segmentCount;
            if (payloadOffset + 8 > read)
                return OggCodecKind.Unknown;

            if (MatchesAt(header, payloadOffset, OpusHeadMagic))
                return OggCodecKind.Opus;

            if (MatchesAt(header, payloadOffset, VorbisHeadMagic))
                return OggCodecKind.Vorbis;

            return OggCodecKind.Unknown;
        }

        internal static bool TryParseOpusHead(string filePath, out int channels, out int preSkip)
        {
            channels = 2;
            preSkip = 0;

            try
            {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    byte[] header = new byte[512];
                    int read = ReadUpTo(fs, header, 0, header.Length);
                    if (read < 39 || !MatchesAt(header, 0, OggCapturePattern))
                        return false;

                    int segmentCount = header[26];
                    int payloadOffset = 27 + segmentCount;
                    if (payloadOffset + 12 > read || !MatchesAt(header, payloadOffset, OpusHeadMagic))
                        return false;

                    int rawChannels = header[payloadOffset + 9];
                    channels = rawChannels == 1 ? 1 : 2;
                    preSkip = header[payloadOffset + 10] | (header[payloadOffset + 11] << 8);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        internal static TimeSpan EstimateOggOpusTotalTime(string filePath, int preSkip)
        {
            try
            {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (!fs.CanSeek || fs.Length < 28)
                        return TimeSpan.Zero;

                    int tailSize = (int)Math.Min(fs.Length, 65536);
                    byte[] tail = new byte[tailSize];
                    fs.Seek(-tailSize, SeekOrigin.End);
                    int read = ReadUpTo(fs, tail, 0, tailSize);

                    for (int i = read - 14; i >= 0; i--)
                    {
                        if (tail[i] == (byte)'O' &&
                            tail[i + 1] == (byte)'g' &&
                            tail[i + 2] == (byte)'g' &&
                            tail[i + 3] == (byte)'S')
                        {
                            long granule = BitConverter.ToInt64(tail, i + 6);
                            if (granule > 0)
                            {
                                long effectiveSamples = Math.Max(0, granule - preSkip);
                                return TimeSpan.FromSeconds(effectiveSamples / 48000.0);
                            }
                        }
                    }
                }
            }
            catch
            {
            }

            return TimeSpan.Zero;
        }

        private static int ReadUpTo(Stream stream, byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int read = stream.Read(buffer, offset + total, count - total);
                if (read <= 0)
                    break;
                total += read;
            }

            return total;
        }

        private static bool MatchesAt(byte[] buffer, int offset, byte[] pattern)
        {
            if (offset < 0 || offset + pattern.Length > buffer.Length)
                return false;

            for (int i = 0; i < pattern.Length; i++)
            {
                if (buffer[offset + i] != pattern[i])
                    return false;
            }

            return true;
        }

        internal enum OggCodecKind
        {
            Unknown = 0,
            Vorbis = 1,
            Opus = 2
        }

        private sealed class StandardAudioStreamReader : IAudioStreamReader
        {
            private readonly AudioFileReader _reader;
            private bool _disposed;

            public StandardAudioStreamReader(string filePath)
            {
                _reader = new AudioFileReader(filePath);
            }

            public WaveFormat WaveFormat => _reader.WaveFormat;

            public TimeSpan CurrentTime
            {
                get => _disposed ? TimeSpan.Zero : _reader.CurrentTime;
                set
                {
                    if (_disposed)
                        return;

                    _reader.CurrentTime = ClampTime(value, _reader.TotalTime);
                }
            }

            public TimeSpan TotalTime => _disposed ? TimeSpan.Zero : _reader.TotalTime;

            public int Read(float[] buffer, int offset, int count) =>
                _disposed ? 0 : _reader.Read(buffer, offset, count);

            public void Dispose()
            {
                if (_disposed)
                    return;

                _disposed = true;
                _reader.Dispose();
            }
        }

        private sealed class VorbisAudioStreamReader : IAudioStreamReader
        {
            private readonly FileStream _fileStream;
            private readonly VorbisWaveReader _reader;
            private bool _disposed;

            public VorbisAudioStreamReader(string filePath)
            {
                var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                try
                {
                    _reader = new VorbisWaveReader(fs, closeOnDispose: false);
                    _fileStream = fs;
                }
                catch
                {
                    fs.Dispose();
                    throw;
                }
            }

            public WaveFormat WaveFormat => _reader.WaveFormat;

            public TimeSpan CurrentTime
            {
                get => _disposed ? TimeSpan.Zero : _reader.CurrentTime;
                set
                {
                    if (_disposed)
                        return;

                    _reader.CurrentTime = ClampTime(value, _reader.TotalTime);
                }
            }

            public TimeSpan TotalTime => _disposed ? TimeSpan.Zero : _reader.TotalTime;

            public int Read(float[] buffer, int offset, int count) =>
                _disposed ? 0 : _reader.Read(buffer, offset, count);

            public void Dispose()
            {
                if (_disposed)
                    return;

                _disposed = true;
                try
                {
                    _reader?.Dispose();
                }
                finally
                {
                    _fileStream?.Dispose();
                }
            }
        }

        private sealed class OggOpusAudioStreamReader : IAudioStreamReader
        {
            private const int OpusSampleRate = 48000;
            private const float Int16ToFloatScale = 1.0f / 32768.0f;

            private readonly string _filePath;
            private readonly int _channels;
            private readonly int _preSkip;
            private readonly TimeSpan _totalTime;

            private FileStream _fileStream;
            private IOpusDecoder _decoder;
            private OpusOggReadStream _oggStream;
            private short[] _currentPacket;
            private int _currentPacketOffset;
            private long _currentFramePosition;
            private bool _disposed;

            static OggOpusAudioStreamReader()
            {
                OpusCodecFactory.AttemptToUseNativeLibrary = false;
            }

            public OggOpusAudioStreamReader(string filePath)
            {
                _filePath = filePath;
                if (!TryParseOpusHead(filePath, out _channels, out _preSkip))
                    throw new InvalidDataException($"Файл \"{Path.GetFileName(filePath)}\" не является корректным аудиопотоком Ogg Opus.");

                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(OpusSampleRate, _channels);
                OpenStreamAtStart();

                TimeSpan oggTotal = TimeSpan.Zero;
                try
                {
                    oggTotal = _oggStream.TotalTime;
                }
                catch
                {
                }

                _totalTime = oggTotal > TimeSpan.Zero
                    ? oggTotal
                    : EstimateOggOpusTotalTime(filePath, _preSkip);
            }

            public WaveFormat WaveFormat { get; }

            public TimeSpan TotalTime => _disposed ? TimeSpan.Zero : _totalTime;

            public TimeSpan CurrentTime
            {
                get
                {
                    if (_disposed)
                        return TimeSpan.Zero;

                    TimeSpan current = TimeSpan.FromSeconds((double)_currentFramePosition / OpusSampleRate);
                    return _totalTime > TimeSpan.Zero && current > _totalTime ? _totalTime : current;
                }
                set
                {
                    if (_disposed)
                        return;

                    TimeSpan target = ClampTime(value, _totalTime);
                    _currentPacket = null;
                    _currentPacketOffset = 0;

                    if (target <= TimeSpan.Zero)
                    {
                        ReopenStreamAtStart();
                        return;
                    }

                    try
                    {
                        if (_oggStream != null && _oggStream.CanSeek)
                        {
                            _oggStream.SeekTo(target);
                            _decoder?.ResetState();
                            TimeSpan actual = _oggStream.CurrentTime;
                            TimeSpan effective = actual > TimeSpan.Zero && (_totalTime <= TimeSpan.Zero || actual <= _totalTime)
                                ? actual
                                : target;
                            _currentFramePosition = (long)(effective.TotalSeconds * OpusSampleRate);
                            return;
                        }
                    }
                    catch
                    {
                        // Если точный seek в Concentus.Oggfile не удался — переоткрываем и декодируем до целевой позиции.
                    }

                    ReopenStreamAtStart();
                    SkipToFrame((long)(target.TotalSeconds * OpusSampleRate));
                }
            }

            public int Read(float[] buffer, int offset, int count)
            {
                if (_disposed || _oggStream == null || count <= 0)
                    return 0;

                int samplesWritten = 0;
                while (samplesWritten < count)
                {
                    if (_currentPacket == null || _currentPacketOffset >= _currentPacket.Length)
                    {
                        if (!_oggStream.HasNextPacket)
                            break;

                        short[] next = _oggStream.DecodeNextPacket();
                        if (next == null || next.Length == 0)
                            continue;

                        _currentPacket = next;
                        _currentPacketOffset = 0;
                    }

                    int available = _currentPacket.Length - _currentPacketOffset;
                    int toCopy = Math.Min(available, count - samplesWritten);

                    for (int i = 0; i < toCopy; i++)
                        buffer[offset + samplesWritten + i] = _currentPacket[_currentPacketOffset + i] * Int16ToFloatScale;

                    _currentPacketOffset += toCopy;
                    samplesWritten += toCopy;
                }

                if (samplesWritten > 0)
                    _currentFramePosition += samplesWritten / _channels;

                return samplesWritten;
            }

            public void Dispose()
            {
                if (_disposed)
                    return;

                _disposed = true;
                CloseUnderlyingStreams();
            }

            private void OpenStreamAtStart()
            {
                var fs = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                try
                {
                    IOpusDecoder decoder = OpusCodecFactory.CreateDecoder(OpusSampleRate, _channels);
                    var ogg = new OpusOggReadStream(decoder, fs);
                    _fileStream = fs;
                    _decoder = decoder;
                    _oggStream = ogg;
                    _currentPacket = null;
                    _currentPacketOffset = 0;
                    _currentFramePosition = 0;
                }
                catch
                {
                    fs.Dispose();
                    throw;
                }
            }

            private void ReopenStreamAtStart()
            {
                CloseUnderlyingStreams();
                OpenStreamAtStart();
            }

            private void SkipToFrame(long targetFrame)
            {
                if (targetFrame <= 0 || _oggStream == null)
                    return;

                while (_currentFramePosition < targetFrame && _oggStream.HasNextPacket)
                {
                    short[] packet = _oggStream.DecodeNextPacket();
                    if (packet == null || packet.Length == 0)
                        continue;

                    long packetFrames = packet.Length / _channels;
                    if (_currentFramePosition + packetFrames <= targetFrame)
                    {
                        _currentFramePosition += packetFrames;
                    }
                    else
                    {
                        int framesToSkip = (int)(targetFrame - _currentFramePosition);
                        _currentPacket = packet;
                        _currentPacketOffset = Math.Min(packet.Length, framesToSkip * _channels);
                        _currentFramePosition = targetFrame;
                        break;
                    }
                }
            }

            private void CloseUnderlyingStreams()
            {
                OpusOggReadStream ogg = _oggStream;
                FileStream fs = _fileStream;
                _oggStream = null;
                _fileStream = null;
                _decoder = null;
                _currentPacket = null;
                _currentPacketOffset = 0;

                try
                {
                    ogg?.Close();
                }
                catch
                {
                }

                try
                {
                    fs?.Dispose();
                }
                catch
                {
                }
            }
        }

        private static TimeSpan ClampTime(TimeSpan value, TimeSpan total)
        {
            if (value < TimeSpan.Zero)
                return TimeSpan.Zero;

            if (total > TimeSpan.Zero && value > total)
                return total;

            return value;
        }
    }
}
