using NAudio.Dsp;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Riffamp.Core.Audio;

public enum PlayState { Stopped, Playing, Paused }

/// <summary>
/// Plays one file at a time: decoder → seek → 10-band EQ → visualizer tap → volume/balance → waveOut.
/// Everything after the decoder is always stereo float.
/// </summary>
public sealed class AudioEngine : IDisposable
{
    WaveOut? _out;
    SynchronizationContext? _sync;
    WaveStream? _reader;
    SeekableSource? _seek;
    SampleTap? _tap;
    VolumeBalance? _vb;
    bool _userStop;
    long _frameBase;              // tap frame count when the device position last restarted at 0
    float _volume = 0.8f, _balance;

    public EqState Eq { get; } = new();
    public PlayState State { get; private set; }
    public int SampleRate { get; private set; }
    public int Channels { get; private set; }        // of the file (1 = mono)
    public bool IsOpen => _out != null;

    /// <summary>waveOut device: -1 = Windows' default. Used from the next song on.</summary>
    public int DeviceNumber { get; set; } = -1;

    /// <summary>Total output buffer in milliseconds (split in 3). Used from the next song on.</summary>
    public int BufferMs { get; set; } = 240;

    float _gain = 1f;
    /// <summary>Extra volume factor for this song (ReplayGain).</summary>
    public float Gain
    {
        get => _gain;
        set { _gain = value; if (_vb != null) _vb.Gain = value; }
    }

    /// <summary>The output devices: (number, name); -1 is Windows' default.</summary>
    public static List<(int id, string name)> Devices()
    {
        var list = new List<(int, string)> { (-1, "Windows default device") };
        try
        {
            for (int i = 0; i < WaveOut.DeviceCount; i++) list.Add((i, WaveOut.GetCapabilities(i).ProductName));
        }
        catch { }
        return list;
    }

    /// <summary>Fades the sound out over <paramref name="ms"/>; FadeDone turns true at the end.</summary>
    public void StartFade(int ms) => _vb?.StartFade(Math.Max(1, ms * Math.Max(1, SampleRate) / 1000));

    public bool Fading => _vb is { Fading: true };
    public bool FadeDone => _vb is { FadeDone: true };

    /// <summary>The song played to its end (raised on the UI thread).</summary>
    public event Action? Ended;

    public float Volume
    {
        get => _volume;
        set { _volume = Math.Clamp(value, 0f, 1f); if (_vb != null) _vb.Volume = _volume; }
    }

    public float Balance
    {
        get => _balance;
        set { _balance = Math.Clamp(value, -1f, 1f); if (_vb != null) _vb.Balance = _balance; }
    }

    /// <summary>Opens a file (call on the UI thread: end-of-song events come back to it).</summary>
    public void Open(string path, WaveStream? opened = null)
    {
        Close();
        var reader = opened ?? CreateReader(path);
        try
        {
            ISampleProvider sp = reader as ISampleProvider ?? reader.ToSampleProvider();
            Channels = sp.WaveFormat.Channels;
            SampleRate = sp.WaveFormat.SampleRate;
            if (Channels == 1) sp = new MonoToStereoSampleProvider(sp);
            else if (Channels > 2)
            {
                var m = new MultiplexingSampleProvider(new[] { sp }, 2);
                m.ConnectInputToOutput(0, 0);
                m.ConnectInputToOutput(1, 1);
                sp = m;
            }
            _seek = new SeekableSource(reader, sp);
            _tap = new SampleTap(new EqualizerProvider(_seek, Eq));
            _vb = new VolumeBalance(_tap) { Volume = _volume, Balance = _balance, Gain = _gain };
            _sync = SynchronizationContext.Current;
            _out = new WaveOut { BufferMilliseconds = Math.Clamp(BufferMs, 60, 2000) / 3, NumberOfBuffers = 3, DeviceNumber = DeviceNumber };
            _out.Init(new SampleToWaveProvider16(_vb));
            _out.PlaybackStopped += OnPlaybackStopped;
            _reader = reader;
            _frameBase = 0;
            State = PlayState.Stopped;
        }
        catch
        {
            reader.Dispose();
            Close();
            throw;
        }
    }

    /// <summary>Opens a song's reader (on any thread: an internet station can take seconds to answer), for <see cref="Open"/>.</summary>
    public static WaveStream OpenReader(string path) => CreateReader(path);

    static WaveStream CreateReader(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var mf = new MediaFoundationReader.MediaFoundationReaderSettings { RequestFloatOutput = true };
        if (ext == ".ape") return new ApeReader(path);
        if (ext is ".ogg" or ".oga")
        {
            try { return new VorbisWaveReader(path); }
            catch { return new MediaFoundationReader(path, mf); }   // e.g. Opus in Ogg, if Windows can decode it
        }
        return new MediaFoundationReader(path, mf);
    }

    public void Play()
    {
        if (_out == null || _tap == null) return;
        if (State == PlayState.Paused) _out.Play();   // resumes from the same place
        else
        {
            _frameBase = _tap.TotalFrames;   // the device counter restarts at 0
            _out.Play();
        }
        State = PlayState.Playing;
    }

    public void Pause()
    {
        if (_out == null || State != PlayState.Playing) return;
        _out.Pause();
        State = PlayState.Paused;
    }

    public void Stop()
    {
        if (_out == null) return;
        if (State != PlayState.Stopped)
        {
            _userStop = true;
            _out.Stop();
        }
        _vb?.CancelFade();
        _seek?.RequestSeek(TimeSpan.Zero);
        State = PlayState.Stopped;
    }

    public TimeSpan Duration => _reader?.TotalTime ?? TimeSpan.Zero;

    /// <summary>What the listener hears now: the decoder's position minus the audio still in the buffers.</summary>
    public TimeSpan Position
    {
        get
        {
            if (_reader == null || _tap == null || _seek == null || State == PlayState.Stopped) return TimeSpan.Zero;
            if (_seek.PendingSeek is { } p) return p;
            long buffered = Math.Max(0, _tap.TotalFrames - PlayedFrames());
            var t = _reader.CurrentTime - TimeSpan.FromSeconds((double)buffered / Math.Max(1, SampleRate));
            if (t < TimeSpan.Zero) return TimeSpan.Zero;
            var d = Duration;
            return d > TimeSpan.Zero && t > d ? d : t;
        }
    }

    public void Seek(TimeSpan t)
    {
        if (_seek == null || State == PlayState.Stopped) return;
        var d = Duration;
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (d > TimeSpan.Zero && t > d) t = d - TimeSpan.FromMilliseconds(50);
        _seek.RequestSeek(t);
    }

    long PlayedFrames()
    {
        try { return _frameBase + (_out?.GetPosition() ?? 0) / 4; }   // 16-bit stereo = 4 bytes per frame
        catch { return _tap?.TotalFrames ?? 0; }
    }

    /// <summary>Fills <paramref name="dst"/> with the mono samples being heard now (for the visualizer).</summary>
    public bool GetVisSamples(Span<float> dst)
    {
        if (_tap == null || State != PlayState.Playing) return false;
        return _tap.CopyEnding(PlayedFrames(), dst);
    }

    void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        // come back to the UI thread, and ignore a device that was already replaced
        if (_sync != null && SynchronizationContext.Current != _sync) { _sync.Post(_ => OnPlaybackStopped(sender, e), null); return; }
        if (sender != _out) return;
        if (_userStop) { _userStop = false; return; }
        State = PlayState.Stopped;
        Ended?.Invoke();
    }

    public void Close()
    {
        if (_out != null)
        {
            _out.PlaybackStopped -= OnPlaybackStopped;
            try { _out.Dispose(); } catch { }
            _out = null;
        }
        try { _reader?.Dispose(); } catch { }
        _reader = null; _seek = null; _tap = null; _vb = null;
        _userStop = false;
        State = PlayState.Stopped;
    }

    public void Dispose() => Close();
}

/// <summary>The equalizer's settings, shared with the audio thread.</summary>
public sealed class EqState
{
    public static readonly float[] Frequencies = { 60, 170, 310, 600, 1000, 3000, 6000, 12000, 14000, 16000 };
    public const float MaxDb = 12f;

    readonly float[] _bands = new float[10];
    float _preamp;
    volatile bool _enabled;
    int _version;

    public bool Enabled { get => _enabled; set => _enabled = value; }
    public int Version => Volatile.Read(ref _version);
    public float Preamp { get => _preamp; set { _preamp = Math.Clamp(value, -MaxDb, MaxDb); Interlocked.Increment(ref _version); } }
    public float GetBand(int i) => _bands[i];
    public void SetBand(int i, float db) { _bands[i] = Math.Clamp(db, -MaxDb, MaxDb); Interlocked.Increment(ref _version); }
}

/// <summary>Seeks requested from the UI thread are done here, on the audio thread, between reads.</summary>
sealed class SeekableSource : ISampleProvider
{
    readonly WaveStream _reader;
    readonly ISampleProvider _src;
    long _pending = -1;

    public SeekableSource(WaveStream reader, ISampleProvider src) { _reader = reader; _src = src; }
    public WaveFormat WaveFormat => _src.WaveFormat;
    public void RequestSeek(TimeSpan t) => Interlocked.Exchange(ref _pending, t.Ticks);
    public TimeSpan? PendingSeek { get { long p = Interlocked.Read(ref _pending); return p >= 0 ? TimeSpan.FromTicks(p) : null; } }

    public int Read(Span<float> buffer)
    {
        long p = Interlocked.Exchange(ref _pending, -1);
        if (p >= 0) { try { _reader.CurrentTime = TimeSpan.FromTicks(p); } catch { } }
        return _src.Read(buffer);
    }
}

sealed class EqualizerProvider : ISampleProvider
{
    const float Q = 1.2f;
    readonly ISampleProvider _src;
    readonly EqState _st;
    readonly BiQuadFilter[,] _f;
    readonly int[] _active = new int[10];
    readonly int _ch;
    readonly float _sr;
    int _activeCount, _version = -1;
    float _pre = 1f;

    public EqualizerProvider(ISampleProvider src, EqState st)
    {
        _src = src; _st = st;
        _ch = src.WaveFormat.Channels;
        _sr = src.WaveFormat.SampleRate;
        _f = new BiQuadFilter[_ch, 10];
        for (int c = 0; c < _ch; c++)
            for (int b = 0; b < 10; b++)
                _f[c, b] = BiQuadFilter.PeakingEQ(_sr, Math.Min(EqState.Frequencies[b], _sr * 0.45f), Q, 0);
    }

    public WaveFormat WaveFormat => _src.WaveFormat;

    void Update()
    {
        _version = _st.Version;
        _pre = MathF.Pow(10f, _st.Preamp / 20f);
        _activeCount = 0;
        for (int b = 0; b < 10; b++)
        {
            float freq = EqState.Frequencies[b], g = _st.GetBand(b);
            if (freq >= _sr * 0.45f) continue;
            for (int c = 0; c < _ch; c++) _f[c, b].SetPeakingEq(_sr, freq, Q, g);
            if (MathF.Abs(g) > 0.01f) _active[_activeCount++] = b;
        }
    }

    public int Read(Span<float> buffer)
    {
        int n = _src.Read(buffer);
        if (n == 0 || !_st.Enabled) return n;
        if (_version != _st.Version) Update();
        float pre = _pre;
        for (int i = 0; i < n; i++)
        {
            int c = i % _ch;
            float s = buffer[i] * pre;
            for (int k = 0; k < _activeCount; k++) s = _f[c, _active[k]].Transform(s);
            buffer[i] = s;
        }
        return n;
    }
}

/// <summary>Keeps the last ~0.7 s of mono audio, indexed by frame number, for the visualizer.</summary>
sealed class SampleTap : ISampleProvider
{
    const int Size = 1 << 15, Mask = Size - 1;
    readonly ISampleProvider _src;
    readonly float[] _ring = new float[Size];
    long _total;

    public SampleTap(ISampleProvider src) => _src = src;
    public WaveFormat WaveFormat => _src.WaveFormat;
    public long TotalFrames => Volatile.Read(ref _total);

    public int Read(Span<float> buffer)
    {
        int n = _src.Read(buffer);
        int frames = n / 2;
        long t = _total;
        for (int f = 0; f < frames; f++) _ring[(t + f) & Mask] = (buffer[f * 2] + buffer[f * 2 + 1]) * 0.5f;
        Volatile.Write(ref _total, t + frames);
        return n;
    }

    public bool CopyEnding(long end, Span<float> dst)
    {
        long total = TotalFrames;
        if (total < dst.Length) return false;
        if (end > total) end = total;
        long start = end - dst.Length;
        if (start < 0 || total - start > Size - 4096) start = total - dst.Length;
        for (int i = 0; i < dst.Length; i++) dst[i] = _ring[(start + i) & Mask];
        return true;
    }
}

sealed class VolumeBalance : ISampleProvider
{
    readonly ISampleProvider _src;
    public VolumeBalance(ISampleProvider src) => _src = src;
    public WaveFormat WaveFormat => _src.WaveFormat;
    public volatile float Volume = 1f;
    public volatile float Balance;
    public volatile float Gain = 1f;
    int _fadeTotal, _fadeLeft;   // frames
    volatile bool _fading, _fadeDone;

    public bool Fading => _fading;
    public bool FadeDone => _fadeDone;

    public void CancelFade() { _fading = false; _fadeDone = false; }

    public void StartFade(int frames)
    {
        _fadeTotal = _fadeLeft = frames;
        _fadeDone = false;
        _fading = true;
    }

    public int Read(Span<float> buffer)
    {
        int n = _src.Read(buffer);
        float v = Volume * Volume * Gain;   // a curve that sounds even across the slider
        float b = Balance;
        float l = v * (b > 0 ? 1 - b : 1), r = v * (b < 0 ? 1 + b : 1);
        if (!_fading)
        {
            for (int i = 0; i + 1 < n; i += 2) { buffer[i] *= l; buffer[i + 1] *= r; }
            return n;
        }
        for (int i = 0; i + 1 < n; i += 2)
        {
            float f = _fadeLeft > 0 ? (float)_fadeLeft / _fadeTotal : 0f;
            f *= f;
            if (_fadeLeft > 0) _fadeLeft--;
            buffer[i] *= l * f; buffer[i + 1] *= r * f;
        }
        if (_fadeLeft == 0) _fadeDone = true;
        return n;
    }
}
