using NAudio.Dsp;
using Riffamp.Core.Audio;

namespace Riffamp.UI;

/// <summary>The small analyzer in the main window: 19 bars, an oscilloscope, or off.</summary>
public sealed class Visualizer
{
    public const int W = 76, H = 16, MaxBars = 75;
    const int FftBits = 10, FftSize = 1 << FftBits;

    public int Mode { get; set; }   // 0 spectrum, 1 oscilloscope, 2 off
    public int Style { get; set; }  // 0 normal, 1 fire, 2 line
    public bool Thin { get; set; }  // 75 one-pixel bands instead of 19 wide ones
    public bool Peaks { get; set; } = true;
    public int Falloff { get; set; } = 2;      // 0 slowest .. 4 fastest
    public int PeakFalloff { get; set; } = 2;
    public int OscStyle { get; set; } = 1;     // 0 dots, 1 lines, 2 solid

    static readonly float[] FalloffSpeed = { 0.35f, 0.7f, 1.2f, 2.0f, 3.2f };
    static readonly float[] PeakGravity = { 0.015f, 0.03f, 0.06f, 0.1f, 0.16f };

    int BarCount => Thin ? 75 : 19;

    readonly float[] _samples = new float[FftSize];
    readonly Complex[] _fft = new Complex[FftSize];
    readonly float[] _window = new float[FftSize];
    readonly float[] _bars = new float[MaxBars];
    readonly float[] _peaks = new float[MaxBars];
    readonly float[] _peakSpeed = new float[MaxBars];
    readonly float[] _osc = new float[W];
    readonly int[] _binLo = new int[MaxBars + 1];
    int _binBars;
    bool _hasOsc;
    int _binRate;
    Skin? _brushSkin;
    SolidBrush[] _brushes = Array.Empty<SolidBrush>();

    public Visualizer()
    {
        for (int i = 0; i < FftSize; i++) _window[i] = (float)FastFourierTransform.HannWindow(i, FftSize);
    }

    public void NextMode() => Mode = (Mode + 1) % 3;

    void BuildBins(int sampleRate)
    {
        _binRate = sampleRate;
        _binBars = BarCount;
        int Bars = _binBars;
        // bars spaced evenly on a log scale from 40 Hz to 16 kHz
        double lo = Math.Log(40), hi = Math.Log(Math.Min(16000, sampleRate / 2.0));
        for (int b = 0; b <= Bars; b++)
        {
            double f = Math.Exp(lo + (hi - lo) * b / Bars);
            _binLo[b] = Math.Clamp((int)(f * FftSize / sampleRate), 1, FftSize / 2 - 1);
        }
        for (int b = 1; b <= Bars; b++) if (_binLo[b] <= _binLo[b - 1]) _binLo[b] = Math.Min(_binLo[b - 1] + 1, FftSize / 2);
    }

    /// <summary>Called ~30 times a second while playing. Returns false when nothing moves any more.</summary>
    public bool Update(AudioEngine engine)
    {
        bool live = Mode != 2 && engine.GetVisSamples(_samples);
        if (live && Mode == 1)
        {
            int step = FftSize / 2 / W;
            for (int i = 0; i < W; i++) _osc[i] = _samples[FftSize / 2 + i * step];
            _hasOsc = true;
        }
        else _hasOsc = false;

        if (live && Mode == 0)
        {
            if (_binRate != engine.SampleRate || _binBars != BarCount) BuildBins(engine.SampleRate);
            int Bars = BarCount;
            float fall = FalloffSpeed[Math.Clamp(Falloff, 0, 4)];
            for (int i = 0; i < FftSize; i++) { _fft[i].X = _samples[i] * _window[i]; _fft[i].Y = 0; }
            FastFourierTransform.FFT(true, FftBits, _fft);
            for (int b = 0; b < Bars; b++)
            {
                float max = 0;
                for (int k = _binLo[b]; k < Math.Max(_binLo[b] + 1, _binLo[b + 1]); k++)
                {
                    float m = MathF.Sqrt(_fft[k].X * _fft[k].X + _fft[k].Y * _fft[k].Y);
                    if (m > max) max = m;
                }
                // tilt up the highs a little (music has less energy there), then dB → 0..16
                float db = 20f * MathF.Log10(max * (1f + b * 0.35f * 19 / Bars) + 1e-9f);
                float h = Math.Clamp((db + 62f) / 54f * H, 0, H);
                _bars[b] = h > _bars[b] ? h : Math.Max(h, _bars[b] - fall);
            }
        }
        else
        {
            float fall = FalloffSpeed[Math.Clamp(Falloff, 0, 4)];
            for (int b = 0; b < MaxBars; b++) _bars[b] = Math.Max(0, _bars[b] - fall);
        }

        bool moving = live;
        float grav = PeakGravity[Math.Clamp(PeakFalloff, 0, 4)];
        for (int b = 0; b < MaxBars; b++)
        {
            if (_bars[b] >= _peaks[b]) { _peaks[b] = _bars[b]; _peakSpeed[b] = 0; }
            else { _peakSpeed[b] += grav; _peaks[b] = Math.Max(0, _peaks[b] - _peakSpeed[b]); }
            if (_bars[b] > 0 || _peaks[b] > 0) moving = true;
        }
        return moving;
    }

    public void Draw(Graphics g, Skin skin, int x, int y)
    {
        if (_brushSkin != skin)
        {
            foreach (var br in _brushes) br.Dispose();
            _brushes = skin.VisColors.Select(c => new SolidBrush(c)).ToArray();
            _brushSkin = skin;
        }
        var bs = _brushes;
        g.FillRectangle(bs[0], x, y, W, H);
        for (int yy = 1; yy < H; yy += 2)
            for (int xx = 1; xx < W; xx += 2) g.FillRectangle(bs[1], x + xx, y + yy, 1, 1);

        if (Mode == 0)
        {
            int bars = BarCount, stride = Thin ? 1 : 4, bw = Thin ? 1 : 3;
            for (int b = 0; b < bars; b++)
            {
                int h = (int)_bars[b], top = H - h;
                for (int r = top; r < H; r++)
                {
                    int ci = Style switch { 1 => r - top, 2 => top, _ => r };   // fire: from the bar's top; line: one colour per height
                    g.FillRectangle(bs[2 + Math.Clamp(ci, 0, 15)], x + b * stride, y + r, bw, 1);
                }
                int p = (int)_peaks[b];
                if (Peaks && p > 0) g.FillRectangle(bs[23], x + b * stride, y + Math.Clamp(H - 1 - p, 0, H - 1), bw, 1);
            }
        }
        else if (Mode == 1 && _hasOsc)
        {
            int prev = -1;
            for (int i = 0; i < W; i++)
            {
                int r = Math.Clamp((int)(H / 2 - _osc[i] * H / 2 * 1.6f), 0, H - 1);
                int from, to;
                if (OscStyle == 0) from = to = r;                                          // dots
                else if (OscStyle == 2) { from = Math.Min(r, H / 2); to = Math.Max(r, H / 2); }  // solid
                else { from = prev < 0 ? r : Math.Min(prev, r); to = prev < 0 ? r : Math.Max(prev, r); }
                for (int yy = from; yy <= to; yy++)
                    g.FillRectangle(bs[18 + Math.Min(4, Math.Abs(yy - H / 2) / 2)], x + i, y + yy, 1, 1);
                prev = r;
            }
        }
    }
}
