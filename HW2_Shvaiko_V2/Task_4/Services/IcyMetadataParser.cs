using System;
using System.IO;
using System.Text;

namespace Task_4.Services
{
    /// <summary>
    /// Разбор ICY-метаданных (Icecast / Shoutcast) и потоковый демультиплексор,
    /// вырезающий inline-блоки метаданных (icy-metaint) из HTTP-аудиопотока.
    /// </summary>
    public static class IcyMetadataParser
    {
        static IcyMetadataParser()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }

        public static string ParseStreamTitle(byte[] metadataBlock)
        {
            if (metadataBlock == null || metadataBlock.Length == 0)
                return string.Empty;

            int effectiveLength = metadataBlock.Length;
            while (effectiveLength > 0 && metadataBlock[effectiveLength - 1] == 0)
                effectiveLength--;

            if (effectiveLength <= 0)
                return string.Empty;

            string raw = DecodeMetadataText(metadataBlock, effectiveLength);
            return ExtractStreamTitle(raw);
        }

        public static string ExtractStreamTitle(string rawMetadata)
        {
            if (string.IsNullOrWhiteSpace(rawMetadata))
                return string.Empty;

            const string token = "StreamTitle='";
            int startIndex = rawMetadata.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (startIndex < 0)
                return string.Empty;

            int valueStart = startIndex + token.Length;
            int endIndex = rawMetadata.IndexOf("';", valueStart, StringComparison.Ordinal);
            if (endIndex < 0)
                endIndex = rawMetadata.LastIndexOf('\'');

            if (endIndex <= valueStart)
                return string.Empty;

            return rawMetadata.Substring(valueStart, endIndex - valueStart).Trim();
        }

        public static void SplitArtistAndTitle(string streamTitle, out string artist, out string title)
        {
            artist = string.Empty;
            title = (streamTitle ?? string.Empty).Trim();
            if (title.Length == 0)
                return;

            int separatorIndex = title.IndexOf(" - ", StringComparison.Ordinal);
            if (separatorIndex > 0 && separatorIndex + 3 < title.Length)
            {
                artist = title.Substring(0, separatorIndex).Trim();
                title = title.Substring(separatorIndex + 3).Trim();
            }
        }

        private static string DecodeMetadataText(byte[] buffer, int count)
        {
            try
            {
                var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
                return strictUtf8.GetString(buffer, 0, count);
            }
            catch (DecoderFallbackException)
            {
                try
                {
                    return Encoding.GetEncoding(1251).GetString(buffer, 0, count);
                }
                catch
                {
                    return Encoding.Latin1.GetString(buffer, 0, count);
                }
            }
        }
    }

    /// <summary>
    /// Поток-обёртка поверх HTTP-ответа Icecast/Shoutcast, вырезающий ICY-блоки каждые <c>metaInt</c> байт
    /// и возвращающий потребителю исключительно чистые аудиоданные.
    /// </summary>
    public sealed class IcyMetadataDemuxStream : Stream
    {
        private readonly Stream _inner;
        private readonly int _metaInt;
        private readonly Action<string> _onStreamTitle;
        private int _bytesUntilMeta;
        private string _lastStreamTitle = string.Empty;

        public IcyMetadataDemuxStream(Stream inner, int metaInt, Action<string> onStreamTitle)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _metaInt = metaInt > 0 ? metaInt : 0;
            _onStreamTitle = onStreamTitle;
            _bytesUntilMeta = _metaInt;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            if (count <= 0) return 0;

            if (_metaInt <= 0)
                return _inner.Read(buffer, offset, count);

            while (true)
            {
                if (_bytesUntilMeta == 0)
                {
                    if (!ReadMetadataBlock())
                        return 0;

                    _bytesUntilMeta = _metaInt;
                }

                int toRead = Math.Min(count, _bytesUntilMeta);
                int read = _inner.Read(buffer, offset, toRead);
                if (read <= 0)
                    return 0;

                _bytesUntilMeta -= read;
                return read;
            }
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _inner.Dispose();
            base.Dispose(disposing);
        }

        private bool ReadMetadataBlock()
        {
            int lengthByte = _inner.ReadByte();
            if (lengthByte < 0)
                return false;

            int metaLength = lengthByte * 16;
            if (metaLength == 0)
                return true;

            byte[] metaBuffer = new byte[metaLength];
            int totalRead = 0;
            while (totalRead < metaLength)
            {
                int read = _inner.Read(metaBuffer, totalRead, metaLength - totalRead);
                if (read <= 0)
                    return false;
                totalRead += read;
            }

            string streamTitle = IcyMetadataParser.ParseStreamTitle(metaBuffer);
            if (!string.IsNullOrWhiteSpace(streamTitle) &&
                !string.Equals(streamTitle, _lastStreamTitle, StringComparison.Ordinal))
            {
                _lastStreamTitle = streamTitle;
                _onStreamTitle?.Invoke(streamTitle);
            }

            return true;
        }
    }
}
