using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FxePet.Native;

public readonly record struct BeatSnapshot(
    bool IsAudioActive,
    bool IsBeatLocked,
    double RawBpm,
    double EffectiveBpm,
    double Confidence,
    double TotalBeats,
    double BeatPhase);

/// <summary>
/// Zero-dependency real-time WASAPI Loopback audio capture + Spectral Flux onset detector +
/// multi-harmonic autocorrelation BPM estimator + Phase-Locked Loop (PLL) beat phase tracker.
/// </summary>
public sealed class BeatSyncEngine : IDisposable
{
    private const int ERender = 0;
    private const int EMultimedia = 1;
    private const uint ClsCtxAll = 0x17;
    private const int AudClntShareModeShared = 0;
    private const uint AudClntStreamFlagsLoopback = 0x00020000;
    private const uint AudClntBufferFlagsSilent = 0x2;

    private static readonly Guid ClsidMMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidIAudioClient = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    private static readonly Guid IidIAudioCaptureClient = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
    private static readonly Guid KsDataFormatSubtypeIeeeFloat = new("00000003-0000-0010-8000-00aa00389b71");
    private static readonly Guid KsDataFormatSubtypePcm = new("00000001-0000-0010-8000-00aa00389b71");

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort CbSize;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormatExtensible
    {
        public WaveFormatEx Format;
        public ushort Samples;
        public uint ChannelMask;
        public Guid SubFormat;
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [ComImport]
    [Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        int Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);
        int GetBufferSize(out uint pNumBufferFrames);
        int GetStreamLatency(out long phnsLatency);
        int GetCurrentPadding(out uint pNumPaddingFrames);
        int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
        int GetMixFormat(out IntPtr ppDeviceFormat);
        int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
        int Start();
        int Stop();
        int Reset();
        int SetEventHandle(IntPtr eventHandle);
        int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    }

    [ComImport]
    [Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
        int ReleaseBuffer(uint numFramesRead);
        int GetNextPacketSize(out uint pNumFramesInNextPacket);
    }

    // FFT & Onset Detection constants
    private const int FftSize = 1024;
    private const int HopSize = 512;
    private const int OdfHistoryLen = 560; // ~6.0 seconds at 48kHz / 512 = 93.75 Hz

    private readonly float[] _hannWindow = new float[FftSize];
    private readonly float[] _sampleRing = new float[FftSize];
    private int _sampleRingPos;
    private int _samplesSinceHop;

    private readonly double[] _fftReal = new double[FftSize];
    private readonly double[] _fftImag = new double[FftSize];
    private readonly double[] _prevMag = new double[FftSize / 2];

    private readonly double[] _rawFluxRing = new double[OdfHistoryLen];
    private readonly double[] _odfRing = new double[OdfHistoryLen];
    private int _odfWritePos;
    private int _odfValidCount;
    private int _hopsSinceEstimate;

    // Synchronized shared state between capture thread and UI thread
    private readonly object _sync = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private double _sampleRate = 48000.0;
    private double _lastAudioActiveSec = -100;
    private double _continuousAudioStartSec = -1;
    private bool _isAudioActive;

    private double _estimatedBpm = 120.0;
    private double _candidateBpm = 120.0;
    private int _candidateStableCount;
    private double _confidence;
    private bool _isBeatLocked;

    // PLL continuous beat clock
    private double _pllTotalBeats;
    private double _pllLastUpdateSec;

    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _workerThread;
    private volatile bool _resetOdfPending;
    private bool _disposed;

    public BeatSyncEngine()
    {
        for (int i = 0; i < FftSize; i++)
        {
            _hannWindow[i] = 0.5f * (1.0f - MathF.Cos(2.0f * MathF.PI * i / (FftSize - 1)));
        }

        _pllLastUpdateSec = _clock.Elapsed.TotalSeconds;

        _workerThread = new Thread(CaptureLoop)
        {
            IsBackground = true,
            Name = "WasapiBeatSyncThread",
            Priority = ThreadPriority.BelowNormal
        };
        _workerThread.Start();
    }

    public BeatSnapshot GetSnapshot()
    {
        double now = _clock.Elapsed.TotalSeconds;
        lock (_sync)
        {
            // Advance continuous beat clock smoothly up to 'now'
            double dt = Math.Clamp(now - _pllLastUpdateSec, 0.0, 0.25);
            _pllLastUpdateSec = now;

            double effectiveBpm = FoldBpmToComfortRange(_estimatedBpm);
            if (_isAudioActive)
            {
                _pllTotalBeats += dt * (effectiveBpm / 60.0);
            }

            // Detect silence timeout if loopback stops sending packets
            if (_isAudioActive && (now - _lastAudioActiveSec) > 2.6)
            {
                _isAudioActive = false;
                _isBeatLocked = false;
                _confidence = 0;
                _continuousAudioStartSec = -1;
                _resetOdfPending = true;
            }

            double phase = _pllTotalBeats - Math.Floor(_pllTotalBeats);
            return new BeatSnapshot(
                IsAudioActive: _isAudioActive,
                IsBeatLocked: _isAudioActive && _isBeatLocked,
                RawBpm: _estimatedBpm,
                EffectiveBpm: effectiveBpm,
                Confidence: _confidence,
                TotalBeats: _pllTotalBeats,
                BeatPhase: phase);
        }
    }

    private static double FoldBpmToComfortRange(double bpm)
    {
        if (bpm <= 1e-3) return 120.0;
        double eff = bpm;
        while (eff > 152.0) eff *= 0.5;
        while (eff < 76.0) eff *= 2.0;
        return eff;
    }

    private void CaptureLoop()
    {
        var token = _cts.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                RunSingleDeviceSession(token);
            }
            catch
            {
                // Device unplugged/switched or no audio endpoint available; retry gently
            }

            if (!token.IsCancellationRequested)
            {
                Thread.Sleep(1000);
            }
        }
    }

    private void RunSingleDeviceSession(CancellationToken token)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioClient? audioClient = null;
        IAudioCaptureClient? captureClient = null;
        IntPtr formatPtr = IntPtr.Zero;

        try
        {
            var enumType = Type.GetTypeFromCLSID(ClsidMMDeviceEnumerator);
            if (enumType == null) return;
            enumerator = Activator.CreateInstance(enumType) as IMMDeviceEnumerator;
            if (enumerator == null) return;

            if (enumerator.GetDefaultAudioEndpoint(ERender, EMultimedia, out device) != 0 || device == null)
                return;

            var iidClient = IidIAudioClient;
            if (device.Activate(ref iidClient, ClsCtxAll, IntPtr.Zero, out var clientObj) != 0)
                return;
            audioClient = clientObj as IAudioClient;
            if (audioClient == null) return;

            if (audioClient.GetMixFormat(out formatPtr) != 0 || formatPtr == IntPtr.Zero)
                return;

            var wf = Marshal.PtrToStructure<WaveFormatEx>(formatPtr);
            bool isFloat = wf.FormatTag == 3; // WAVE_FORMAT_IEEE_FLOAT
            bool isPcm16 = wf.FormatTag == 1 && wf.BitsPerSample == 16;

            if (wf.FormatTag == 0xFFFE) // WAVE_FORMAT_EXTENSIBLE
            {
                var wfx = Marshal.PtrToStructure<WaveFormatExtensible>(formatPtr);
                isFloat = wfx.SubFormat == KsDataFormatSubtypeIeeeFloat && wf.BitsPerSample == 32;
                isPcm16 = wfx.SubFormat == KsDataFormatSubtypePcm && wf.BitsPerSample == 16;
            }

            if (!isFloat && !isPcm16)
                return;

            int channels = Math.Max(1, (int)wf.Channels);
            uint sampleRate = Math.Max(8000u, wf.SamplesPerSec);
            lock (_sync) { _sampleRate = sampleRate; }

            // 100ms shared-mode loopback buffer (1,000,000 in 100-ns units)
            const long bufferDuration = 1_000_000;
            int hrInit = audioClient.Initialize(
                AudClntShareModeShared,
                AudClntStreamFlagsLoopback,
                bufferDuration,
                0,
                formatPtr,
                IntPtr.Zero);
            if (hrInit != 0) return;

            var iidCapture = IidIAudioCaptureClient;
            if (audioClient.GetService(ref iidCapture, out var capObj) != 0)
                return;
            captureClient = capObj as IAudioCaptureClient;
            if (captureClient == null) return;

            if (audioClient.Start() != 0)
                return;

            var tempMono = new float[4096];
            double sessionStartSec = _clock.Elapsed.TotalSeconds;

            while (!token.IsCancellationRequested)
            {
                // Periodically re-check if default audio device changed (every 12s when idle or silent)
                double nowSec = _clock.Elapsed.TotalSeconds;
                if (nowSec - sessionStartSec > 12.0 && (nowSec - _lastAudioActiveSec) > 3.0)
                    break;

                int hrNext = captureClient.GetNextPacketSize(out uint packetFrames);
                if (hrNext != 0) break;

                if (packetFrames == 0)
                {
                    Thread.Sleep(10);
                    continue;
                }

                while (packetFrames > 0 && !token.IsCancellationRequested)
                {
                    int hrBuf = captureClient.GetBuffer(
                        out IntPtr dataPtr,
                        out uint framesAvailable,
                        out uint flags,
                        out _,
                        out _);
                    if (hrBuf != 0) return;

                    try
                    {
                        bool silent = (flags & AudClntBufferFlagsSilent) != 0 || dataPtr == IntPtr.Zero;
                        if (!silent && framesAvailable > 0)
                        {
                            if (tempMono.Length < framesAvailable)
                                tempMono = new float[framesAvailable];

                            float peak = ExtractMono(dataPtr, (int)framesAvailable, channels, isFloat, tempMono);
                            ProcessAudioBlock(tempMono, (int)framesAvailable, peak, _clock.Elapsed.TotalSeconds);
                        }
                    }
                    finally
                    {
                        captureClient.ReleaseBuffer(framesAvailable);
                    }

                    if (captureClient.GetNextPacketSize(out packetFrames) != 0)
                        return;
                }
            }

            audioClient.Stop();
        }
        finally
        {
            if (formatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(formatPtr);
            if (captureClient != null) try { Marshal.ReleaseComObject(captureClient); } catch { }
            if (audioClient != null) try { Marshal.ReleaseComObject(audioClient); } catch { }
            if (device != null) try { Marshal.ReleaseComObject(device); } catch { }
            if (enumerator != null) try { Marshal.ReleaseComObject(enumerator); } catch { }
        }
    }

    private static unsafe float ExtractMono(IntPtr ptr, int frames, int channels, bool isFloat, float[] monoOut)
    {
        float peak = 0f;
        float invCh = 1.0f / channels;

        if (isFloat)
        {
            float* src = (float*)ptr;
            for (int i = 0; i < frames; i++)
            {
                float sum = 0f;
                int baseIdx = i * channels;
                for (int c = 0; c < channels; c++)
                    sum += src[baseIdx + c];
                float m = sum * invCh;
                monoOut[i] = m;
                float a = MathF.Abs(m);
                if (a > peak) peak = a;
            }
        }
        else
        {
            short* src = (short*)ptr;
            const float inv16 = 1.0f / 32768f;
            for (int i = 0; i < frames; i++)
            {
                float sum = 0f;
                int baseIdx = i * channels;
                for (int c = 0; c < channels; c++)
                    sum += src[baseIdx + c] * inv16;
                float m = sum * invCh;
                monoOut[i] = m;
                float a = MathF.Abs(m);
                if (a > peak) peak = a;
            }
        }

        return peak;
    }

    private void ProcessAudioBlock(float[] mono, int count, float peak, double nowSec)
    {
        const float activeThreshold = 0.003f;

        lock (_sync)
        {
            if (peak >= activeThreshold)
            {
                _lastAudioActiveSec = nowSec;
                if (_continuousAudioStartSec < 0)
                    _continuousAudioStartSec = nowSec;

                if (!_isAudioActive && (nowSec - _continuousAudioStartSec) >= 1.4)
                {
                    _isAudioActive = true;
                }
            }
            else if ((nowSec - _lastAudioActiveSec) > 0.6 && !_isAudioActive)
            {
                _continuousAudioStartSec = -1;
            }
        }

        // Feed ring buffer and trigger FFT onset hop every HopSize samples
        for (int i = 0; i < count; i++)
        {
            _sampleRing[_sampleRingPos] = mono[i];
            _sampleRingPos = (_sampleRingPos + 1) & (FftSize - 1);
            _samplesSinceHop++;

            if (_samplesSinceHop >= HopSize)
            {
                _samplesSinceHop = 0;
                ComputeSpectralFluxHop(nowSec);
            }
        }
    }

    private void ComputeSpectralFluxHop(double nowSec)
    {
        if (_resetOdfPending)
        {
            _resetOdfPending = false;
            _odfValidCount = 0;
            _odfWritePos = 0;
            _hopsSinceEstimate = 0;
            Array.Clear(_prevMag);
        }

        // Copy windowed samples into FFT buffer
        int pos = _sampleRingPos;
        for (int i = 0; i < FftSize; i++)
        {
            _fftReal[i] = _sampleRing[(pos + i) & (FftSize - 1)] * _hannWindow[i];
            _fftImag[i] = 0.0;
        }

        FftInPlace(_fftReal, _fftImag);

        double sr;
        lock (_sync) { sr = _sampleRate; }
        double binHz = sr / FftSize;

        // Weighted log-magnitude spectral flux emphasizing kick drums (45..180Hz) and snare/bass (180..500Hz)
        int maxBin = Math.Min(FftSize / 2 - 1, (int)(7500.0 / binHz));
        double flux = 0.0;

        for (int k = 1; k <= maxBin; k++)
        {
            double re = _fftReal[k];
            double im = _fftImag[k];
            double mag = Math.Log(1.0 + 12.0 * Math.Sqrt(re * re + im * im));
            double diff = mag - _prevMag[k];
            _prevMag[k] = mag;

            if (diff > 0)
            {
                double freq = k * binHz;
                double weight = freq <= 180.0 ? 2.8 : (freq <= 500.0 ? 1.4 : (freq >= 1800.0 ? 0.55 : 0.4));
                flux += diff * weight;
            }
        }

        _rawFluxRing[_odfWritePos] = flux;

        // Adaptive local mean subtraction (~30 frames ≈ 0.32s) -> clean onset spikes
        const int meanWin = 28;
        double mean = 0;
        int avail = Math.Min(_odfValidCount + 1, meanWin);
        for (int j = 0; j < avail; j++)
        {
            int idx = (_odfWritePos - j + OdfHistoryLen) % OdfHistoryLen;
            mean += _rawFluxRing[idx];
        }
        mean /= Math.Max(1, avail);

        double odfVal = Math.Max(0.0, flux - mean * 1.15);
        _odfRing[_odfWritePos] = odfVal;

        _odfWritePos = (_odfWritePos + 1) % OdfHistoryLen;
        if (_odfValidCount < OdfHistoryLen)
            _odfValidCount++;

        _hopsSinceHopEstimateAndUpdate(nowSec);
    }

    private void _hopsSinceHopEstimateAndUpdate(double nowSec)
    {
        _hopsSinceEstimate++;
        // Run tempo & phase estimation roughly every ~0.35s (~32 hops at 93.75Hz)
        if (_hopsSinceEstimate < 30 || _odfValidCount < 220)
            return;

        _hopsSinceEstimate = 0;

        double sr;
        bool active;
        lock (_sync)
        {
            sr = _sampleRate;
            active = _isAudioActive;
        }
        if (!active) return;

        double odfRate = sr / HopSize; // ~93.75 Hz at 48kHz, ~86.13 Hz at 44.1kHz

        // Linearize most recent N samples of ODF (index 0 = oldest, N-1 = newest = now)
        int n = _odfValidCount;
        Span<double> odf = stackalloc double[n];
        double energySum = 0;
        for (int i = 0; i < n; i++)
        {
            int idx = (_odfWritePos - n + i + OdfHistoryLen) % OdfHistoryLen;
            double v = _odfRing[idx];
            odf[i] = v;
            energySum += v * v;
        }

        if (energySum < 1e-4)
            return;

        // 1. Multi-harmonic autocorrelation across 76..158 BPM (0.5 BPM resolution)
        double bestScore = 0;
        double bestBpm = 120.0;
        double scoreSum = 0;
        int scoreCount = 0;

        for (double bpm = 76.0; bpm <= 158.0; bpm += 0.5)
        {
            double lagF = odfRate * 60.0 / bpm;
            int lag1 = (int)Math.Round(lagF);
            int lag2 = (int)Math.Round(lagF * 2.0);
            int lag3 = (int)Math.Round(lagF * 3.0);

            if (lag1 <= 1 || lag1 >= n - 20) continue;

            double ac1 = AutocorrAt(odf, n, lag1);
            double ac2 = lag2 < n - 20 ? AutocorrAt(odf, n, lag2) : 0;
            double ac3 = lag3 < n - 20 ? AutocorrAt(odf, n, lag3) : 0;

            // Gentle perceptual prior centered near 118 BPM (avoids spurious harmonic jumps)
            double logRatio = Math.Log(bpm / 118.0);
            double prior = Math.Exp(-0.5 * (logRatio / 0.48) * (logRatio / 0.48));

            double score = (ac1 * 1.0 + ac2 * 0.72 + ac3 * 0.45) * (0.75 + 0.25 * prior);
            scoreSum += score;
            scoreCount++;

            if (score > bestScore)
            {
                bestScore = score;
                bestBpm = bpm;
            }
        }

        double avgScore = scoreCount > 0 ? scoreSum / scoreCount : 1e-6;
        // Peak-to-average ratio measures true musical periodicity vs non-rhythmic speech
        double ratio = avgScore > 1e-9 ? bestScore / avgScore : 0.0;
        double confidence = Math.Clamp((ratio - 1.35) / 1.45, 0.0, 1.0);

        // 2. Measure beat phase via comb filter at the winning BPM
        double periodHops = odfRate * 60.0 / bestBpm;
        int periodInt = Math.Max(8, (int)Math.Round(periodHops));
        double bestPhaseScore = -1;
        int bestPhaseOffset = 0;

        for (int p = 0; p < periodInt; p++)
        {
            double sum = 0;
            double weight = 1.0;
            for (int m = 0; m < 8; m++)
            {
                int idx = n - 1 - p - (int)Math.Round(m * periodHops);
                if (idx < 0) break;
                // Small 3-tap blur around idx handles slight human drummer micro-timing
                double v = odf[idx];
                if (idx > 0) v += 0.35 * odf[idx - 1];
                if (idx + 1 < n) v += 0.35 * odf[idx + 1];
                sum += v * weight;
                weight *= 0.84;
            }
            if (sum > bestPhaseScore)
            {
                bestPhaseScore = sum;
                bestPhaseOffset = p;
            }
        }

        // p = hops elapsed since the most recent beat -> measuredPhase in [0, 1)
        double measuredPhase = (bestPhaseOffset / periodHops) % 1.0;

        // 3. Update locked BPM & gently nudge PLL phase
        lock (_sync)
        {
            _confidence = _confidence * 0.55 + confidence * 0.45;

            if (_confidence >= 0.30)
            {
                // Check if close to current BPM (or half/double harmonic) -> smooth EMA tracking
                double diffCurrent = Math.Abs(bestBpm - _estimatedBpm);
                if (!_isBeatLocked)
                {
                    if (Math.Abs(bestBpm - _candidateBpm) <= 3.0)
                    {
                        _candidateStableCount++;
                        _candidateBpm = _candidateBpm * 0.5 + bestBpm * 0.5;
                    }
                    else
                    {
                        _candidateBpm = bestBpm;
                        _candidateStableCount = 1;
                    }

                    if (_candidateStableCount >= 2)
                    {
                        _estimatedBpm = _candidateBpm;
                        _isBeatLocked = true;
                        // Align initial phase immediately upon lock
                        double baseInt = Math.Floor(_pllTotalBeats);
                        _pllTotalBeats = baseInt + measuredPhase;
                        _pllLastUpdateSec = nowSec;
                    }
                }
                else if (diffCurrent <= 4.5)
                {
                    _estimatedBpm = _estimatedBpm * 0.80 + bestBpm * 0.20;
                    _candidateStableCount = 0;
                }
                else
                {
                    // Song changed or tempo shifted -> require 3 consistent readings before switching
                    if (Math.Abs(bestBpm - _candidateBpm) <= 3.0)
                    {
                        _candidateStableCount++;
                        _candidateBpm = _candidateBpm * 0.5 + bestBpm * 0.5;
                        if (_candidateStableCount >= 3)
                        {
                            _estimatedBpm = _candidateBpm;
                            _candidateStableCount = 0;
                        }
                    }
                    else
                    {
                        _candidateBpm = bestBpm;
                        _candidateStableCount = 1;
                    }
                }

                // Gentle Phase-Locked Loop correction (only when effective BPM matches raw BPM, or folded)
                if (_isBeatLocked)
                {
                    double dt = Math.Clamp(nowSec - _pllLastUpdateSec, 0.0, 0.25);
                    _pllLastUpdateSec = nowSec;
                    double effBpm = FoldBpmToComfortRange(_estimatedBpm);
                    _pllTotalBeats += dt * (effBpm / 60.0);

                    double currentPhase = _pllTotalBeats - Math.Floor(_pllTotalBeats);
                    double err = measuredPhase - currentPhase;
                    if (err > 0.5) err -= 1.0;
                    if (err < -0.5) err += 1.0;

                    // Nudge smoothly by 26% of phase error (never visibly snaps backward)
                    _pllTotalBeats += err * 0.26;
                }
            }
            else if (_confidence < 0.16)
            {
                _isBeatLocked = false;
                _candidateStableCount = 0;
            }
        }
    }

    private static double AutocorrAt(ReadOnlySpan<double> odf, int n, int lag)
    {
        double sum = 0;
        int len = n - lag;
        for (int i = 0; i < len; i++)
            sum += odf[i] * odf[i + lag];
        return sum / len;
    }

    private static void FftInPlace(double[] real, double[] imag)
    {
        int n = real.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
                j ^= bit;
            j ^= bit;

            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imag[i], imag[j]) = (imag[j], imag[i]);
            }
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2.0 * Math.PI / len;
            double wLenR = Math.Cos(ang);
            double wLenI = Math.Sin(ang);
            int half = len >> 1;

            for (int i = 0; i < n; i += len)
            {
                double wR = 1.0;
                double wI = 0.0;
                for (int j = 0; j < half; j++)
                {
                    int u = i + j;
                    int v = u + half;
                    double tR = real[v] * wR - imag[v] * wI;
                    double tI = real[v] * wI + imag[v] * wR;

                    real[v] = real[u] - tR;
                    imag[v] = imag[u] - tI;
                    real[u] += tR;
                    imag[u] += tI;

                    double nextWR = wR * wLenR - wI * wLenI;
                    wI = wR * wLenI + wI * wLenR;
                    wR = nextWR;
                }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        try { _workerThread.Join(500); } catch { }
        _cts.Dispose();
    }
}
