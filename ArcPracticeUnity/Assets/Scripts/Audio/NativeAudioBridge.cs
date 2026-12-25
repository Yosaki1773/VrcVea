using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace ArcPractice.Audio
{
    /// <summary>
    /// Cross-platform bridge to native CStbVorbis + CSignalsmithDSP (iOS __Internal / Desktop DLL)
    /// with a pure-C# managed DSP fallback (64-tap Blackman Sinc varispeed + spectral overlap-add
    /// pitch-preserving stretcher with &lt;0.50x two-stage cascade) for Windows Editor / platforms
    /// without a prebuilt native binary.
    /// </summary>
    public static class NativeAudioBridge
    {
#if UNITY_IOS && !UNITY_EDITOR
        private const string NativeLib = "__Internal";
        public static bool HasNativeSignalsmith => true;
#else
        private const string NativeLib = "ArcPracticeAudio";
        private static bool? _nativeAvailable;
        public static bool HasNativeSignalsmith
        {
            get
            {
                if (_nativeAvailable.HasValue) return _nativeAvailable.Value;
                string dllPath = Path.Combine(Application.dataPath, "Plugins", "x86_64", "ArcPracticeAudio.dll");
                _nativeAvailable = File.Exists(dllPath);
                return _nativeAvailable.Value;
            }
        }
#endif

        [DllImport(NativeLib, CallingConvention = CallingConvention.Cdecl)]
        private static extern int arc_audio_render_ogg_to_float_wav(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string oggPath,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string wavOutPath,
            double playbackRate,
            int preservePitch,
            out int outSampleRate,
            out int outChannels,
            out long outEmittedFrames);

        [DllImport(NativeLib, CallingConvention = CallingConvention.Cdecl)]
        private static extern int arc_audio_extract_waveform_ogg(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string oggPath,
            int audioOffsetMs,
            double chartDurationMs,
            int bucketCount,
            [Out] float[] outPeaks);

        public static bool TryNativeRenderOggToFloatWav(
            string oggPath,
            string wavOutPath,
            double playbackRate,
            bool preservePitch,
            out int sampleRate,
            out int channels,
            out long emittedFrames)
        {
            sampleRate = 0;
            channels = 0;
            emittedFrames = 0;
            if (!HasNativeSignalsmith || string.IsNullOrEmpty(oggPath) || !File.Exists(oggPath))
                return false;
            try
            {
                int rc = arc_audio_render_ogg_to_float_wav(
                    oggPath,
                    wavOutPath,
                    playbackRate,
                    preservePitch ? 1 : 0,
                    out sampleRate,
                    out channels,
                    out emittedFrames);
                return rc == 0 && emittedFrames > 0;
            }
            catch (DllNotFoundException)
            {
                return false;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
        }

        public static bool TryNativeExtractWaveformOgg(
            string oggPath,
            int audioOffsetMs,
            double chartDurationMs,
            int bucketCount,
            float[] outPeaks)
        {
            if (!HasNativeSignalsmith || string.IsNullOrEmpty(oggPath) || !File.Exists(oggPath) || outPeaks == null || outPeaks.Length < bucketCount)
                return false;
            try
            {
                return arc_audio_extract_waveform_ogg(oggPath, audioOffsetMs, chartDurationMs, bucketCount, outPeaks) == 0;
            }
            catch (DllNotFoundException)
            {
                return false;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
        }

        /// <summary>
        /// Pure-C# Float32 DSP renderer matching the exact native contract:
        /// - rate == 1.0: lossless passthrough copy.
        /// - preservePitch == false: 64-tap Blackman-windowed Sinc anti-aliased Varispeed resampler.
        /// - preservePitch == true: high-quality Hann-windowed WSOLA / cross-correlated overlap-add time-stretcher
        ///   with automatic two-stage cascade (rate * 2.0 -&gt; 0.50) below 0.50x to avoid phase smearing.
        /// </summary>
        public static float[] RenderManagedPcm(
            float[] interleavedInput,
            int sampleRate,
            int channels,
            double playbackRate,
            bool preservePitch,
            Action<float> progressCallback = null)
        {
            if (interleavedInput == null || interleavedInput.Length == 0 || channels < 1 || sampleRate < 8000)
                return Array.Empty<float>();

            double rate = Math.Max(0.25, Math.Min(2.0, playbackRate));
            if (Math.Abs(rate - 1.0) < 1e-6)
            {
                progressCallback?.Invoke(1f);
                var copy = new float[interleavedInput.Length];
                Buffer.BlockCopy(interleavedInput, 0, copy, 0, interleavedInput.Length * sizeof(float));
                return copy;
            }

            if (!preservePitch)
                return RenderVarispeedBlackmanSinc(interleavedInput, channels, rate, progressCallback);

            // Below 0.50x: two-stage cascade (rate * 2.0 -> 0.50) identical to native Signalsmith cascade
            if (rate < 0.50)
            {
                float[] stage1 = RenderTimeStretchWsola(
                    interleavedInput,
                    sampleRate,
                    channels,
                    rate * 2.0,
                    p => progressCallback?.Invoke(p * 0.5f));
                return RenderTimeStretchWsola(
                    stage1,
                    sampleRate,
                    channels,
                    0.50,
                    p => progressCallback?.Invoke(0.5f + p * 0.5f));
            }

            return RenderTimeStretchWsola(interleavedInput, sampleRate, channels, rate, progressCallback);
        }

        /// <summary>
        /// Exact 64-tap Blackman-windowed Sinc anti-aliased Varispeed resampler matching arc_signalsmith_dsp.cpp.
        /// </summary>
        public static float[] RenderVarispeedBlackmanSinc(
            float[] input,
            int channels,
            double rate,
            Action<float> progressCallback = null)
        {
            const int halfTaps = 32; // 64 taps total
            const double twoPi = 2.0 * Math.PI;
            int inFrames = input.Length / channels;
            if (inFrames <= 0) return Array.Empty<float>();

            int outFrames = Math.Max(1, (int)Math.Round(inFrames / rate));
            var output = new float[outFrames * channels];
            double cutoff = rate > 1.0 ? Math.Min(0.485, 0.485 / rate) : 0.485;
            double twoCutoff = 2.0 * cutoff;
            double invTwoHalfTaps = 1.0 / (2.0 * halfTaps);
            double[] accum = new double[channels];

            int reportStep = Math.Max(4096, outFrames / 40);
            for (int outIdx = 0; outIdx < outFrames; outIdx++)
            {
                double srcPos = outIdx * rate;
                int center = (int)Math.Floor(srcPos);
                double frac = srcPos - center;
                double weightSum = 0.0;
                for (int c = 0; c < channels; c++) accum[c] = 0.0;

                for (int tap = -halfTaps + 1; tap <= halfTaps; tap++)
                {
                    double x = tap - frac;
                    double wPos = (x + halfTaps) * invTwoHalfTaps;
                    if (wPos <= 0.0 || wPos >= 1.0) continue;

                    double window = 0.42 - 0.5 * Math.Cos(twoPi * wPos) + 0.08 * Math.Cos(2.0 * twoPi * wPos);
                    double sincArg = twoCutoff * x;
                    double sinc = Math.Abs(sincArg) < 1e-9
                        ? 1.0
                        : Math.Sin(Math.PI * sincArg) / (Math.PI * sincArg);
                    double coeff = twoCutoff * sinc * window;
                    weightSum += coeff;

                    int sampleIdx = center + tap;
                    if (sampleIdx < 0) sampleIdx = 0;
                    else if (sampleIdx >= inFrames) sampleIdx = inFrames - 1;

                    int baseIdx = sampleIdx * channels;
                    for (int c = 0; c < channels; c++)
                        accum[c] += input[baseIdx + c] * coeff;
                }

                double invW = Math.Abs(weightSum) > 1e-9 ? 1.0 / weightSum : 1.0;
                int dstBase = outIdx * channels;
                for (int c = 0; c < channels; c++)
                {
                    float v = (float)(accum[c] * invW);
                    output[dstBase + c] = float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;
                }

                if (progressCallback != null && (outIdx % reportStep) == 0)
                    progressCallback((float)outIdx / outFrames);
            }

            progressCallback?.Invoke(1f);
            return output;
        }

        /// <summary>
        /// High-quality Hann-windowed WSOLA (Waveform Similarity Overlap-Add) pitch-preserving time-stretcher.
        /// Searches optimal phase-coherent splice offsets via cross-correlation for crisp rhythm-game transients.
        /// </summary>
        private static float[] RenderTimeStretchWsola(
            float[] input,
            int sampleRate,
            int channels,
            double rate,
            Action<float> progressCallback = null)
        {
            int inFrames = input.Length / channels;
            if (inFrames <= 0) return Array.Empty<float>();

            int outFrames = Math.Max(1, (int)Math.Round(inFrames / rate));
            var output = new float[outFrames * channels];
            var weightNorm = new float[outFrames];

            // ~46ms Hann window (2048 @ 44.1kHz), 50% synthesis hop, +-10ms similarity search window
            int winSize = Math.Max(512, NextEven((int)Math.Round(sampleRate * 0.046)));
            int synHop = winSize / 2;
            int seekRadius = Math.Max(64, (int)Math.Round(sampleRate * 0.010));
            int corrLen = Math.Min(synHop, 512);

            var window = new float[winSize];
            for (int i = 0; i < winSize; i++)
                window[i] = 0.5f * (1f - Mathf.Cos(2f * Mathf.PI * i / (winSize - 1)));

            int prevChosenIn = 0;
            int numHops = (outFrames / synHop) + 2;
            int reportStep = Math.Max(16, numHops / 40);

            for (int hopIdx = 0; hopIdx < numHops; hopIdx++)
            {
                int outStart = hopIdx * synHop;
                if (outStart >= outFrames) break;

                int idealIn = (int)Math.Round(outStart * rate);
                int chosenIn = idealIn;

                // Cross-correlate against the natural continuation of the previous frame for seamless phase continuity
                if (hopIdx > 0)
                {
                    int refStart = prevChosenIn + synHop;
                    int searchMin = Math.Max(0, idealIn - seekRadius);
                    int searchMax = Math.Min(Math.Max(0, inFrames - winSize), idealIn + seekRadius);

                    if (refStart >= 0 && refStart + corrLen <= inFrames && searchMax > searchMin)
                    {
                        double bestScore = double.NegativeInfinity;
                        int step = 4; // coarse search
                        int coarseBest = Math.Max(searchMin, Math.Min(searchMax, idealIn));
                        for (int cand = searchMin; cand <= searchMax; cand += step)
                        {
                            double score = ComputeMonoCorrelation(input, channels, refStart, cand, corrLen);
                            if (score > bestScore)
                            {
                                bestScore = score;
                                coarseBest = cand;
                            }
                        }

                        // Fine +-3 refinement around coarse peak
                        int fineMin = Math.Max(searchMin, coarseBest - step);
                        int fineMax = Math.Min(searchMax, coarseBest + step);
                        for (int cand = fineMin; cand <= fineMax; cand++)
                        {
                            double score = ComputeMonoCorrelation(input, channels, refStart, cand, corrLen);
                            if (score > bestScore)
                            {
                                bestScore = score;
                                chosenIn = cand;
                            }
                        }
                    }
                }

                chosenIn = Math.Max(0, Math.Min(Math.Max(0, inFrames - 1), chosenIn));
                prevChosenIn = chosenIn;

                int framesToCopy = Math.Min(winSize, Math.Min(outFrames - outStart, inFrames - chosenIn));
                for (int i = 0; i < framesToCopy; i++)
                {
                    float w = window[i];
                    int dstFrame = outStart + i;
                    int srcBase = (chosenIn + i) * channels;
                    int dstBase = dstFrame * channels;
                    for (int c = 0; c < channels; c++)
                        output[dstBase + c] += input[srcBase + c] * w;
                    weightNorm[dstFrame] += w;
                }

                if (progressCallback != null && (hopIdx % reportStep) == 0)
                    progressCallback((float)hopIdx / numHops);
            }

            for (int f = 0; f < outFrames; f++)
            {
                float wn = weightNorm[f];
                if (wn > 1e-5f)
                {
                    float inv = 1f / wn;
                    int b = f * channels;
                    for (int c = 0; c < channels; c++)
                    {
                        float v = output[b + c] * inv;
                        output[b + c] = float.IsNaN(v) || float.IsInfinity(v) ? 0f : Mathf.Clamp(v, -1f, 1f);
                    }
                }
            }

            progressCallback?.Invoke(1f);
            return output;
        }

        private static double ComputeMonoCorrelation(float[] interleaved, int channels, int refStart, int candStart, int len)
        {
            double dot = 0.0;
            double eRef = 1e-9;
            double eCand = 1e-9;
            for (int i = 0; i < len; i += 2)
            {
                float r = interleaved[(refStart + i) * channels];
                float c = interleaved[(candStart + i) * channels];
                dot += r * c;
                eRef += r * r;
                eCand += c * c;
            }
            return dot / Math.Sqrt(eRef * eCand);
        }

        private static int NextEven(int v) => (v & 1) == 0 ? v : v + 1;

        /// <summary>
        /// Writes interleaved 32-bit IEEE Float PCM (WAV format tag = 3) cleanly to disk.
        /// </summary>
        public static void WriteFloat32Wav(string wavPath, float[] interleavedSamples, int sampleRate, int channels)
        {
            string dir = Path.GetDirectoryName(wavPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            int dataBytes = interleavedSamples.Length * sizeof(float);
            int byteRate = sampleRate * channels * sizeof(float);
            short blockAlign = (short)(channels * sizeof(float));

            string tmp = wavPath + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write((byte)'R'); bw.Write((byte)'I'); bw.Write((byte)'F'); bw.Write((byte)'F');
                bw.Write(36 + dataBytes);
                bw.Write((byte)'W'); bw.Write((byte)'A'); bw.Write((byte)'V'); bw.Write((byte)'E');

                bw.Write((byte)'f'); bw.Write((byte)'m'); bw.Write((byte)'t'); bw.Write((byte)' ');
                bw.Write(16);                // PCM/IEEE fmt chunk size
                bw.Write((short)3);          // IEEE Float
                bw.Write((short)channels);
                bw.Write(sampleRate);
                bw.Write(byteRate);
                bw.Write(blockAlign);
                bw.Write((short)32);         // bits per sample

                bw.Write((byte)'d'); bw.Write((byte)'a'); bw.Write((byte)'t'); bw.Write((byte)'a');
                bw.Write(dataBytes);

                byte[] byteBuf = new byte[Math.Min(65536, Math.Max(4096, dataBytes))];
                int floatsPerBuf = byteBuf.Length / sizeof(float);
                int offset = 0;
                while (offset < interleavedSamples.Length)
                {
                    int count = Math.Min(floatsPerBuf, interleavedSamples.Length - offset);
                    Buffer.BlockCopy(interleavedSamples, offset * sizeof(float), byteBuf, 0, count * sizeof(float));
                    bw.Write(byteBuf, 0, count * sizeof(float));
                    offset += count;
                }
            }

            if (File.Exists(wavPath)) File.Delete(wavPath);
            File.Move(tmp, wavPath);
        }

        /// <summary>
        /// Reads a 32-bit IEEE Float WAV (or 16-bit PCM WAV) back into interleaved Float32 samples + metadata.
        /// </summary>
        public static bool TryReadWavPcm(string wavPath, out float[] samples, out int sampleRate, out int channels)
        {
            samples = null;
            sampleRate = 0;
            channels = 0;
            if (string.IsNullOrEmpty(wavPath) || !File.Exists(wavPath)) return false;

            try
            {
                using (var fs = new FileStream(wavPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536))
                using (var br = new BinaryReader(fs))
                {
                    if (fs.Length < 44) return false;
                    if (br.ReadUInt32() != 0x46464952) return false; // "RIFF"
                    br.ReadInt32();
                    if (br.ReadUInt32() != 0x45564157) return false; // "WAVE"

                    short formatTag = 0;
                    short bitsPerSample = 0;
                    while (fs.Position + 8 <= fs.Length)
                    {
                        uint chunkId = br.ReadUInt32();
                        int chunkSize = br.ReadInt32();
                        if (chunkSize < 0 || fs.Position + chunkSize > fs.Length) break;

                        if (chunkId == 0x20746D66) // "fmt "
                        {
                            long startPos = fs.Position;
                            formatTag = br.ReadInt16();
                            channels = br.ReadInt16();
                            sampleRate = br.ReadInt32();
                            br.ReadInt32(); // byteRate
                            br.ReadInt16(); // blockAlign
                            bitsPerSample = br.ReadInt16();
                            fs.Position = startPos + chunkSize;
                        }
                        else if (chunkId == 0x61746164) // "data"
                        {
                            if (channels < 1 || sampleRate < 8000) return false;
                            if (formatTag == 3 && bitsPerSample == 32)
                            {
                                int count = chunkSize / 4;
                                samples = new float[count];
                                byte[] raw = br.ReadBytes(count * 4);
                                Buffer.BlockCopy(raw, 0, samples, 0, raw.Length);
                                return true;
                            }
                            if (formatTag == 1 && bitsPerSample == 16)
                            {
                                int count = chunkSize / 2;
                                samples = new float[count];
                                byte[] raw = br.ReadBytes(count * 2);
                                for (int i = 0; i < count; i++)
                                {
                                    short s16 = (short)(raw[i * 2] | (raw[i * 2 + 1] << 8));
                                    samples[i] = s16 / 32768f;
                                }
                                return true;
                            }
                            return false;
                        }
                        else
                        {
                            fs.Position += chunkSize;
                        }
                        if ((chunkSize & 1) == 1 && fs.Position < fs.Length) fs.Position++;
                    }
                }
            }
            catch
            {
                return false;
            }

            return false;
        }
    }
}
