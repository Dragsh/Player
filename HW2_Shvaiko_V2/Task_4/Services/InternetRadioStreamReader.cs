using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Task_4.Models;

namespace Task_4.Services
{
    /// <summary>
    /// Потоковый аудиодекодер интернет-радио (Icecast / Shoutcast) поверх HttpClient + ICY-демультиплексора.
    /// Декодирует MP3, AAC/ADTS и Ogg Vorbis в единый формат 44.1 кГц стерео IEEE Float для конвейера NAudio (EQ + Soft Fade + FFT),
    /// поддерживает разбор ICY StreamTitle и автопереподключение (до 3 попыток) при обрыве сети.
    /// </summary>
    internal sealed class InternetRadioStreamReader : IAudioStreamReader
    {
        public const int MaxReconnectAttempts = 3;
        private const int OutputSampleRate = AudioFormatNormalizer.DefaultMixerSampleRate;
        private const int OutputChannels = 2;
        private static readonly WaveFormat TargetFloatFormat =
            WaveFormat.CreateIeeeFloatWaveFormat(OutputSampleRate, OutputChannels);

        private readonly string _streamUrl;
        private readonly HttpClient _httpClient;
        private readonly bool _ownsHttpClient;
        private readonly BufferedWaveProvider _bufferedProvider;
        private readonly ISampleProvider _sampleProvider;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly Stopwatch _elapsedStopwatch = new Stopwatch();
        private readonly object _stateLock = new object();

        private string _stationName = string.Empty;
        private string _genre = string.Empty;
        private int _bitRateKbps;
        private string _formatName = "STREAM";
        private string _currentStreamTitle = string.Empty;
        private volatile bool _failed;
        private volatile bool _disposed;

        public event EventHandler<StreamMetadataEventArgs> MetadataChanged;
        public event EventHandler<string> StreamFailed;

        public WaveFormat WaveFormat => TargetFloatFormat;

        public TimeSpan TotalTime => TimeSpan.Zero;

        public TimeSpan CurrentTime
        {
            get => _disposed ? TimeSpan.Zero : _elapsedStopwatch.Elapsed;
            set
            {
                // Живой радиопоток не поддерживает перемотку.
            }
        }

        public InternetRadioStreamReader(string streamUrl, HttpMessageHandler customHandler = null)
        {
            if (string.IsNullOrWhiteSpace(streamUrl) || !TrackItem.IsStreamUrl(streamUrl))
                throw new ArgumentException("Указан некорректный URL радиопотока (поддерживаются http:// и https://).", nameof(streamUrl));

            _streamUrl = streamUrl.Trim();
            if (customHandler != null)
            {
                _httpClient = new HttpClient(customHandler, disposeHandler: false);
                _ownsHttpClient = true;
            }
            else
            {
                var handler = new HttpClientHandler
                {
                    AllowAutoRedirect = true,
                    MaxAutomaticRedirections = 5
                };
                _httpClient = new HttpClient(handler, disposeHandler: true);
                _ownsHttpClient = true;
            }

            _httpClient.Timeout = Timeout.InfiniteTimeSpan;
            _httpClient.DefaultRequestHeaders.UserAgent.Clear();
            _httpClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SimpleWinamp", "0.20"));

            _bufferedProvider = new BufferedWaveProvider(TargetFloatFormat)
            {
                BufferDuration = TimeSpan.FromSeconds(12),
                DiscardOnBufferOverflow = true,
                ReadFully = true
            };
            _sampleProvider = _bufferedProvider.ToSampleProvider();

            _elapsedStopwatch.Start();
            _ = Task.Run(() => RunStreamingLoopAsync(_cts.Token));
        }

        public int Read(float[] buffer, int offset, int count)
        {
            if (_disposed || _failed)
                return 0;

            return _sampleProvider.Read(buffer, offset, count);
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _elapsedStopwatch.Stop();

            try
            {
                _cts.Cancel();
            }
            catch
            {
            }

            try
            {
                if (_ownsHttpClient)
                    _httpClient.Dispose();
            }
            catch
            {
            }

            try
            {
                _cts.Dispose();
            }
            catch
            {
            }
        }

        private async Task RunStreamingLoopAsync(CancellationToken ct)
        {
            int attempt = 0;
            string lastError = "Поток недоступен.";

            while (!ct.IsCancellationRequested && !_disposed)
            {
                try
                {
                    if (attempt > 0)
                    {
                        RaiseMetadataChanged(statusMessage: $"Переподключение радио ({attempt}/{MaxReconnectAttempts})...");
                        await Task.Delay(TimeSpan.FromSeconds(attempt), ct).ConfigureAwait(false);
                    }

                    bool receivedAnyAudio = await ConnectAndDecodeOnceAsync(ct).ConfigureAwait(false);
                    if (ct.IsCancellationRequested || _disposed)
                        return;

                    if (receivedAnyAudio)
                        attempt = 0;

                    attempt++;
                    lastError = "Соединение с радиостанцией прервано.";
                    if (attempt > MaxReconnectAttempts)
                        break;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested || _disposed)
                {
                    return;
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested || _disposed)
                        return;

                    lastError = ex.Message;
                    attempt++;
                    if (attempt > MaxReconnectAttempts)
                        break;
                }
            }

            if (!ct.IsCancellationRequested && !_disposed)
            {
                _failed = true;
                StreamFailed?.Invoke(this, $"Не удалось подключиться к радиопотоку: {lastError}");
            }
        }

        private async Task<bool> ConnectAndDecodeOnceAsync(CancellationToken ct)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, _streamUrl))
            {
                request.Headers.TryAddWithoutValidation("Icy-MetaData", "1");
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));

                using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    connectCts.CancelAfter(TimeSpan.FromSeconds(15));
                    using (HttpResponseMessage response = await _httpClient
                        .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, connectCts.Token)
                        .ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode)
                            throw new IOException($"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");

                        ParseIcyResponseHeaders(response, out int metaInt, out string contentType);
                        RaiseMetadataChanged();

                        using (Stream rawStream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                        using (var demuxStream = new IcyMetadataDemuxStream(rawStream, metaInt, OnIcyStreamTitle))
                        using (ct.Register(() =>
                        {
                            try { rawStream.Dispose(); } catch { }
                        }))
                        {
                            string format = ClassifyStreamFormat(contentType, _streamUrl);
                            if (string.Equals(format, "OGG", StringComparison.OrdinalIgnoreCase))
                                return DecodeOggStream(demuxStream, ct);

                            if (string.Equals(format, "AAC", StringComparison.OrdinalIgnoreCase))
                                return DecodeAacStream(demuxStream, ct);

                            return DecodeMp3Stream(demuxStream, ct);
                        }
                    }
                }
            }
        }

        private bool DecodeMp3Stream(Stream audioStream, CancellationToken ct)
        {
            var readFully = new ReadFullyStream(audioStream);
            IMp3FrameDecompressor decompressor = null;
            byte[] pcmBuffer = new byte[16384 * 4];
            bool decodedAny = false;

            try
            {
                while (!ct.IsCancellationRequested && !_disposed)
                {
                    Mp3Frame frame;
                    try
                    {
                        frame = Mp3Frame.LoadFromStream(readFully);
                    }
                    catch (EndOfStreamException)
                    {
                        break;
                    }

                    if (frame == null)
                        break;

                    if (decompressor == null)
                    {
                        var waveFormat = new Mp3WaveFormat(
                            frame.SampleRate,
                            frame.ChannelMode == ChannelMode.Mono ? 1 : 2,
                            frame.FrameLength,
                            frame.BitRate);
                        decompressor = new AcmMp3FrameDecompressor(waveFormat);

                        if (_bitRateKbps <= 0 && frame.BitRate > 0)
                        {
                            lock (_stateLock)
                            {
                                _bitRateKbps = frame.BitRate / 1000;
                                _formatName = "MP3";
                            }

                            RaiseMetadataChanged();
                        }
                    }

                    int decompressedBytes = decompressor.DecompressFrame(frame, pcmBuffer, 0);
                    if (decompressedBytes > 0)
                    {
                        decodedAny = true;
                        PushPcmToTargetBuffer(pcmBuffer, decompressedBytes, decompressor.OutputFormat);
                    }
                }
            }
            finally
            {
                decompressor?.Dispose();
            }

            return decodedAny;
        }

        private bool DecodeOggStream(Stream audioStream, CancellationToken ct)
        {
            // Для живых Ogg Vorbis потоков используем буферизацию в чанках, т.к. VorbisWaveReader требует seek для заголовков.
            bool decodedAny = false;
            var accumulator = new MemoryStream();
            byte[] readBuf = new byte[16384];
            const int initialChunkBytes = 65536;

            while (!ct.IsCancellationRequested && !_disposed)
            {
                int read = audioStream.Read(readBuf, 0, readBuf.Length);
                if (read <= 0)
                    break;

                accumulator.Write(readBuf, 0, read);
                if (accumulator.Length < initialChunkBytes)
                    continue;

                byte[] snapshot = accumulator.ToArray();
                try
                {
                    using (var ms = new MemoryStream(snapshot, writable: false))
                    using (var vorbis = new VorbisWaveReader(ms, closeOnDispose: false))
                    {
                        ISampleProvider normalized = AudioFormatNormalizer.NormalizeToStereoFloat(vorbis, OutputSampleRate);
                        float[] floatBuf = new float[4096];
                        int samples;
                        while (!ct.IsCancellationRequested && !_disposed && (samples = normalized.Read(floatBuf, 0, floatBuf.Length)) > 0)
                        {
                            decodedAny = true;
                            PushFloatsToTargetBuffer(floatBuf, samples);
                        }
                    }

                    accumulator.SetLength(0);
                }
                catch
                {
                    if (accumulator.Length > 512 * 1024)
                        break;
                }
            }

            return decodedAny;
        }

        private bool DecodeAacStream(Stream audioStream, CancellationToken ct)
        {
            // Для AAC/ADTS-потоков декодируем последовательные чанки ADTS через Windows Media Foundation.
            bool decodedAny = false;
            byte[] readBuf = new byte[16384];
            var chunkStream = new MemoryStream();
            const int chunkTargetBytes = 48 * 1024;

            while (!ct.IsCancellationRequested && !_disposed)
            {
                int read = audioStream.Read(readBuf, 0, readBuf.Length);
                if (read <= 0)
                    break;

                chunkStream.Write(readBuf, 0, read);
                if (chunkStream.Length < chunkTargetBytes)
                    continue;

                byte[] chunk = chunkStream.ToArray();
                chunkStream.SetLength(0);

                string tempAac = Path.Combine(Path.GetTempPath(), $"sw_aac_{Guid.NewGuid():N}.aac");
                try
                {
                    File.WriteAllBytes(tempAac, chunk);
                    using (var mfReader = new MediaFoundationReader(tempAac))
                    {
                        ISampleProvider normalized = AudioFormatNormalizer.NormalizeToStereoFloat(
                            mfReader.ToSampleProvider(),
                            OutputSampleRate);
                        float[] floatBuf = new float[4096];
                        int samples;
                        while (!ct.IsCancellationRequested && !_disposed && (samples = normalized.Read(floatBuf, 0, floatBuf.Length)) > 0)
                        {
                            decodedAny = true;
                            PushFloatsToTargetBuffer(floatBuf, samples);
                        }
                    }
                }
                finally
                {
                    try { if (File.Exists(tempAac)) File.Delete(tempAac); } catch { }
                }
            }

            return decodedAny;
        }

        private void PushPcmToTargetBuffer(byte[] pcmBytes, int byteCount, WaveFormat sourceFormat)
        {
            using (var rawStream = new RawSourceWaveStream(pcmBytes, 0, byteCount, sourceFormat))
            {
                ISampleProvider normalized = AudioFormatNormalizer.NormalizeToStereoFloat(
                    rawStream.ToSampleProvider(),
                    OutputSampleRate);

                float[] floatBuf = new float[4096];
                int samplesRead;
                while ((samplesRead = normalized.Read(floatBuf, 0, floatBuf.Length)) > 0)
                    PushFloatsToTargetBuffer(floatBuf, samplesRead);
            }
        }

        private void PushFloatsToTargetBuffer(float[] floatSamples, int sampleCount)
        {
            if (sampleCount <= 0 || _disposed)
                return;

            // Мягкое ограничение буфера, чтобы живой поток не опережал воспроизведение на десятки секунд.
            while (!_disposed && !_cts.IsCancellationRequested && _bufferedProvider.BufferedDuration > TimeSpan.FromSeconds(6))
                Thread.Sleep(25);

            byte[] bytes = new byte[sampleCount * sizeof(float)];
            Buffer.BlockCopy(floatSamples, 0, bytes, 0, bytes.Length);
            _bufferedProvider.AddSamples(bytes, 0, bytes.Length);
        }

        private void ParseIcyResponseHeaders(HttpResponseMessage response, out int metaInt, out string contentType)
        {
            metaInt = 0;
            contentType = response.Content?.Headers?.ContentType?.MediaType ?? string.Empty;

            string icyName = TryGetHeader(response, "icy-name");
            string icyGenre = TryGetHeader(response, "icy-genre");
            string icyBr = TryGetHeader(response, "icy-br");
            string icyMetaInt = TryGetHeader(response, "icy-metaint");

            int.TryParse(icyMetaInt, NumberStyles.Integer, CultureInfo.InvariantCulture, out metaInt);
            int.TryParse(icyBr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bitRate);

            lock (_stateLock)
            {
                if (!string.IsNullOrWhiteSpace(icyName))
                    _stationName = icyName.Trim();
                if (!string.IsNullOrWhiteSpace(icyGenre))
                    _genre = icyGenre.Trim();
                if (bitRate > 0)
                    _bitRateKbps = bitRate;
                _formatName = ClassifyStreamFormat(contentType, _streamUrl);
            }
        }

        private static string TryGetHeader(HttpResponseMessage response, string headerName)
        {
            if (response.Headers.TryGetValues(headerName, out var values))
                return values.FirstOrDefault() ?? string.Empty;

            if (response.Content?.Headers != null && response.Content.Headers.TryGetValues(headerName, out var contentValues))
                return contentValues.FirstOrDefault() ?? string.Empty;

            return string.Empty;
        }

        internal static string ClassifyStreamFormat(string contentType, string url)
        {
            string ct = (contentType ?? string.Empty).ToLowerInvariant();
            if (ct.Contains("ogg"))
                return "OGG";
            if (ct.Contains("aac") || ct.Contains("mp4"))
                return "AAC";
            if (ct.Contains("mpeg") || ct.Contains("mp3"))
                return "MP3";

            string lowerUrl = (url ?? string.Empty).ToLowerInvariant();
            if (lowerUrl.EndsWith(".ogg") || lowerUrl.Contains(".ogg?"))
                return "OGG";
            if (lowerUrl.EndsWith(".aac") || lowerUrl.EndsWith(".aacp") || lowerUrl.Contains(".aac?"))
                return "AAC";

            return "MP3";
        }

        private void OnIcyStreamTitle(string streamTitle)
        {
            lock (_stateLock)
            {
                _currentStreamTitle = streamTitle ?? string.Empty;
            }

            RaiseMetadataChanged();
        }

        private void RaiseMetadataChanged(string statusMessage = null)
        {
            string station;
            string streamTitle;
            string genre;
            int bitRate;
            string format;
            lock (_stateLock)
            {
                station = _stationName;
                streamTitle = _currentStreamTitle;
                genre = _genre;
                bitRate = _bitRateKbps;
                format = _formatName;
            }

            IcyMetadataParser.SplitArtistAndTitle(streamTitle, out string artist, out string title);
            MetadataChanged?.Invoke(this, new StreamMetadataEventArgs(
                stationName: station,
                streamTitle: streamTitle,
                artist: artist,
                title: title,
                genre: genre,
                bitRateKbps: bitRate,
                formatName: format,
                statusMessage: statusMessage));
        }

        /// <summary>
        /// Поток-помощник для Mp3Frame.LoadFromStream: гарантирует чтение запрошенного числа байт
        /// из сетевого потока и поддерживает минимальный буфер отката для синхронизации фреймов.
        /// </summary>
        private sealed class ReadFullyStream : Stream
        {
            private readonly Stream _source;
            private readonly byte[] _readAheadBuffer = new byte[4096];
            private int _readAheadLength;
            private int _readAheadOffset;
            private long _pos;

            public ReadFullyStream(Stream source)
            {
                _source = source;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => _pos;
            public override long Position
            {
                get => _pos;
                set => throw new NotSupportedException();
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                int bytesRead = 0;
                while (bytesRead < count)
                {
                    int readAheadAvailable = _readAheadLength - _readAheadOffset;
                    int bytesRequired = count - bytesRead;
                    if (readAheadAvailable > 0)
                    {
                        int toCopy = Math.Min(readAheadAvailable, bytesRequired);
                        Array.Copy(_readAheadBuffer, _readAheadOffset, buffer, offset + bytesRead, toCopy);
                        bytesRead += toCopy;
                        _readAheadOffset += toCopy;
                    }
                    else
                    {
                        _readAheadOffset = 0;
                        _readAheadLength = _source.Read(_readAheadBuffer, 0, _readAheadBuffer.Length);
                        if (_readAheadLength <= 0)
                            break;
                    }
                }

                _pos += bytesRead;
                return bytesRead;
            }

            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
