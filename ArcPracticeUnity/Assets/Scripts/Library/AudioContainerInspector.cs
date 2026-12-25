using System;
using System.IO;

namespace ArcPractice.Library
{
    public enum AudioContainerFormat
    {
        Unknown,
        OggVorbis,
        Wav,
        M4a,
        Mp3,
        Caf,
        Aiff
    }

    public readonly struct OggVorbisHeaderInfo
    {
        public uint VorbisVersion { get; }
        public int Channels { get; }
        public int SampleRate { get; }
        public int NominalBitrate { get; }

        public OggVorbisHeaderInfo(uint vorbisVersion, int channels, int sampleRate, int nominalBitrate)
        {
            VorbisVersion = vorbisVersion;
            Channels = channels;
            SampleRate = sampleRate;
            NominalBitrate = nominalBitrate;
        }
    }

    /// <summary>
    /// Pure C# audio container detector and Ogg Vorbis identification header parser
    /// (validates "OggS" page framing and "\x01vorbis" packet metadata without requiring native plugins).
    /// </summary>
    public static class AudioContainerInspector
    {
        public static AudioContainerFormat DetectFormat(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return AudioContainerFormat.Unknown;
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            switch (ext)
            {
                case ".ogg": return AudioContainerFormat.OggVorbis;
                case ".wav": return AudioContainerFormat.Wav;
                case ".m4a": return AudioContainerFormat.M4a;
                case ".mp3": return AudioContainerFormat.Mp3;
                case ".caf": return AudioContainerFormat.Caf;
                case ".aif":
                case ".aiff": return AudioContainerFormat.Aiff;
                default: return AudioContainerFormat.Unknown;
            }
        }

        public static OggVorbisHeaderInfo InspectOggVorbisHeader(string filePath)
        {
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] buf = new byte[Math.Min(4096, Math.Max(64, (int)Math.Min(fs.Length, 4096)))];
                int read = fs.Read(buf, 0, buf.Length);
                return ParseOggVorbisHeader(buf, read);
            }
        }

        public static OggVorbisHeaderInfo ParseOggVorbisHeader(byte[] data, int length)
        {
            if (data == null || length < 58)
                throw new InvalidDataException("Ogg Vorbis file is truncated.");

            // Page capture pattern "OggS"
            if (data[0] != (byte)'O' || data[1] != (byte)'g' || data[2] != (byte)'g' || data[3] != (byte)'S')
                throw new InvalidDataException("Missing 'OggS' page capture pattern.");

            int numSegments = data[26];
            int payloadOffset = 27 + numSegments;
            if (payloadOffset + 30 > length)
                throw new InvalidDataException("Ogg Vorbis identification header is incomplete.");

            // Vorbis identification packet header: 0x01 + "vorbis"
            if (data[payloadOffset] != 0x01
                || data[payloadOffset + 1] != (byte)'v'
                || data[payloadOffset + 2] != (byte)'o'
                || data[payloadOffset + 3] != (byte)'r'
                || data[payloadOffset + 4] != (byte)'b'
                || data[payloadOffset + 5] != (byte)'i'
                || data[payloadOffset + 6] != (byte)'s')
            {
                throw new InvalidDataException("First Ogg packet is not a Vorbis identification header.");
            }

            uint vorbisVersion = BitConverter.ToUInt32(data, payloadOffset + 7);
            int channels = data[payloadOffset + 11];
            int sampleRate = BitConverter.ToInt32(data, payloadOffset + 12);
            int nominalBitrate = BitConverter.ToInt32(data, payloadOffset + 20);

            if (vorbisVersion != 0 || channels <= 0 || sampleRate <= 0)
                throw new InvalidDataException($"Invalid Vorbis stream parameters (version={vorbisVersion}, channels={channels}, sampleRate={sampleRate}).");

            return new OggVorbisHeaderInfo(vorbisVersion, channels, sampleRate, nominalBitrate);
        }

        public static bool IsValidJpegOrPng(string filePath)
        {
            try
            {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    byte[] h = new byte[8];
                    int read = fs.Read(h, 0, 8);
                    if (read < 4) return false;
                    bool isJpeg = h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF;
                    bool isPng = read >= 8
                                 && h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47
                                 && h[4] == 0x0D && h[5] == 0x0A && h[6] == 0x1A && h[7] == 0x0A;
                    return isJpeg || isPng;
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
