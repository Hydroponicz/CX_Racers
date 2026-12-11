using System;
using System.Collections.Generic;

namespace CXRacers.Audio;

/// <summary>
/// Makes every built-in sound effect from scratch (oscillators, noise, envelopes), so the game
/// ships with no third-party audio and nothing to license. Godot-free: returns mono samples in
/// -1..1 at <see cref="SampleRate"/>. Drop a file into art/audio/sfx/ to replace any of them.
/// </summary>
public static class SfxSynth
{
    public const int SampleRate = 22050;

    /// <summary>Every sound name, and whether it loops.</summary>
    public static readonly IReadOnlyDictionary<string, bool> Sounds = new Dictionary<string, bool>
    {
        ["engine"] = true, ["drift"] = true,
        ["item_box"] = false, ["roulette"] = false, ["item_get"] = false,
        ["boost"] = false, ["rocket"] = false, ["explosion"] = false, ["spin"] = false,
        ["shield"] = false, ["shield_break"] = false, ["oil"] = false, ["hammer"] = false,
        ["lag"] = false, ["donation"] = false, ["jump"] = false, ["land"] = false, ["trick"] = false,
        ["ad_break"] = false, ["throw"] = false, ["emote"] = false,
        ["count"] = false, ["go"] = false, ["finish"] = false, ["level_up"] = false, ["click"] = false,
        ["drift_spark"] = false, ["mini_turbo"] = false,
        ["crossing_bell"] = false, ["train_horn"] = false, ["train"] = true, ["rumble"] = false,
        ["geyser"] = false, ["whoosh"] = false,
    };

    public static float[] Make(string name)
    {
        var samples = Raw(name);
        for (int i = 0; i < samples.Length; i++) samples[i] = Clip(samples[i]);
        return samples;
    }

    private static float[] Raw(string name) => name switch
    {
        "engine" => Engine(),
        "drift" => Drift(),
        "item_box" => Arpeggio([659, 880, 1175, 1568], 0.05f, Square, 0.35f),
        "roulette" => Tone(1400, 0.035f, Square, 0.25f),
        "item_get" => Arpeggio([784, 988, 1319], 0.07f, Triangle, 0.45f, tail: 0.15f),
        "boost" => Whoosh(0.7f, 300, 3200, 0.7f),
        "drift_spark" => Arpeggio([1568, 2349], 0.035f, Triangle, 0.35f, tail: 0.12f), // pitched up per tier
        "mini_turbo" => Whoosh(0.45f, 500, 4800, 0.8f),
        "crossing_bell" => Bell(),
        "train_horn" => Horn(),
        "train" => Train(),
        "rumble" => Rumble(1.6f),
        "geyser" => Hiss(1.7f),
        "whoosh" => Whoosh(0.5f, 200, 1400, 0.7f),
        "rocket" => Rocket(),
        "explosion" => Explosion(),
        "spin" => Slide(900, 250, 0.5f, Square, 0.25f, vibrato: 18),
        "shield" => Shimmer(0.6f),
        "shield_break" => Glass(),
        "oil" => Splat(),
        "hammer" => Hammer(),
        "lag" => Lag(),
        "donation" => Arpeggio([1319, 1568, 2093, 2637, 2093, 2637], 0.06f, Square, 0.3f, tail: 0.2f),
        "jump" => Slide(220, 660, 0.22f, Square, 0.3f),
        "land" => Thud(0.18f, 90, 0.7f),
        "trick" => Arpeggio([1047, 1319, 1568, 2093], 0.045f, Triangle, 0.4f, tail: 0.1f),
        "ad_break" => Arpeggio([523, 659, 784, 659, 523], 0.12f, Sine, 0.45f, tail: 0.3f), // a cheesy jingle
        "throw" => Slide(300, 900, 0.25f, Triangle, 0.4f),
        "emote" => Arpeggio([880, 660], 0.06f, Square, 0.25f),
        "count" => Tone(660, 0.25f, Square, 0.35f),
        "go" => Tone(1320, 0.5f, Square, 0.35f),
        "finish" => Arpeggio([523, 659, 784, 1047, 784, 1047], 0.11f, Square, 0.32f, tail: 0.4f),
        "level_up" => Arpeggio([523, 659, 784, 1047, 1319, 1568], 0.07f, Triangle, 0.45f, tail: 0.3f),
        "click" => Tone(900, 0.03f, Square, 0.2f),
        _ => new float[1],
    };

    // ------------------------------------------------------------------ oscillators

    private delegate float Osc(double phase);
    private static float Square(double p) => p % 1 < 0.5 ? 1f : -1f;
    private static float Triangle(double p) { double x = p % 1; return (float)(x < 0.5 ? 4 * x - 1 : 3 - 4 * x); }
    private static float Saw(double p) => (float)(2 * (p % 1) - 1);
    private static float Sine(double p) => (float)Math.Sin(2 * Math.PI * p);

    private static float[] Buffer(float seconds) => new float[Math.Max(1, (int)(seconds * SampleRate))];

    /// <summary>Quick attack, exponential-ish release: sounds punchy rather than clicky.</summary>
    private static float Env(int i, int n, float attack = 0.005f)
    {
        float t = i / (float)SampleRate;
        float a = Math.Min(1f, t / attack);
        float r = 1f - i / (float)n;
        return a * r * r;
    }

    private static float[] Tone(float freq, float seconds, Osc osc, float volume)
    {
        var s = Buffer(seconds);
        double phase = 0;
        for (int i = 0; i < s.Length; i++)
        {
            phase += freq / SampleRate;
            s[i] = osc(phase) * Env(i, s.Length) * volume;
        }
        return s;
    }

    private static float[] Slide(float from, float to, float seconds, Osc osc, float volume, float vibrato = 0)
    {
        var s = Buffer(seconds);
        double phase = 0;
        for (int i = 0; i < s.Length; i++)
        {
            float t = i / (float)s.Length;
            float f = from * (float)Math.Pow(to / from, t) * (1 + 0.06f * Sine(i * vibrato / (double)SampleRate));
            phase += f / SampleRate;
            s[i] = osc(phase) * Env(i, s.Length) * volume;
        }
        return s;
    }

    private static float[] Arpeggio(float[] notes, float step, Osc osc, float volume, float tail = 0.05f)
    {
        int stepN = (int)(step * SampleRate);
        var s = Buffer(step * notes.Length + tail);
        double phase = 0;
        for (int i = 0; i < s.Length; i++)
        {
            int idx = Math.Min(notes.Length - 1, i / stepN);
            phase += notes[idx] / SampleRate;
            int local = i - idx * stepN;
            float noteEnv = Math.Min(1f, local / 60f) * (idx == notes.Length - 1 ? 1f : 0.85f + 0.15f * (1 - local / (float)stepN));
            s[i] = osc(phase) * noteEnv * (1f - i / (float)s.Length) * volume;
        }
        return s;
    }

    // ------------------------------------------------------------------ noise-based

    private static float[] Whoosh(float seconds, float fromCutoff, float toCutoff, float volume)
    {
        var rng = new Random(3);
        var s = Buffer(seconds);
        float lp = 0, lp2 = 0;
        for (int i = 0; i < s.Length; i++)
        {
            float t = i / (float)s.Length;
            float cutoff = fromCutoff + (toCutoff - fromCutoff) * (float)Math.Sin(t * Math.PI * 0.8);
            float k = Math.Min(1f, 2f * (float)Math.PI * cutoff / SampleRate);
            lp += k * ((float)rng.NextDouble() * 2 - 1 - lp);
            lp2 += k * (lp - lp2);
            float env = (float)Math.Sin(Math.PI * t) * (1 - t * 0.5f);
            s[i] = lp2 * env * volume * 2.2f;
        }
        return s;
    }

    private static float[] Explosion()
    {
        var rng = new Random(7);
        var s = Buffer(1.3f);
        float lp = 0, lp2 = 0;
        double phase = 0;
        for (int i = 0; i < s.Length; i++)
        {
            float t = i / (float)SampleRate;
            float decay = (float)Math.Exp(-t * 3.2);
            float cutoff = 200 + 2400 * (float)Math.Exp(-t * 6);
            float k = Math.Min(1f, 2f * (float)Math.PI * cutoff / SampleRate);
            // Crackle: occasional loud noise grains.
            float n = (float)rng.NextDouble() * 2 - 1;
            if (rng.NextDouble() < 0.002) n *= 4;
            lp += k * (n - lp);
            lp2 += k * (lp - lp2);
            phase += (55 * (1 + 2 * (float)Math.Exp(-t * 12))) / SampleRate;
            float thump = Sine(phase) * (float)Math.Exp(-t * 7) * 0.9f;
            float attack = Math.Min(1f, t / 0.004f);
            s[i] = Clip((lp2 * 2.4f * decay + thump) * attack);
        }
        return s;
    }

    private static float[] Rocket()
    {
        var w = Whoosh(0.9f, 600, 2500, 0.55f);
        double phase = 0;
        for (int i = 0; i < w.Length; i++)
        {
            float t = i / (float)w.Length;
            phase += (180 + 260 * t) / SampleRate;
            w[i] = Clip(w[i] + Saw(phase) * 0.12f * (1 - t));
        }
        return w;
    }

    private static float[] Thud(float seconds, float freq, float volume)
    {
        var rng = new Random(11);
        var s = Buffer(seconds);
        double phase = 0;
        float lp = 0;
        for (int i = 0; i < s.Length; i++)
        {
            float t = i / (float)SampleRate;
            phase += freq * (1 + (float)Math.Exp(-t * 30)) / SampleRate;
            lp += 0.08f * ((float)rng.NextDouble() * 2 - 1 - lp);
            s[i] = (Sine(phase) + lp * 1.5f) * (float)Math.Exp(-t * 18) * volume;
        }
        return s;
    }

    private static float[] Splat()
    {
        var rng = new Random(5);
        var s = Buffer(0.4f);
        float lp = 0;
        for (int i = 0; i < s.Length; i++)
        {
            float t = i / (float)SampleRate;
            float k = 0.05f + 0.3f * (float)Math.Exp(-t * 20);
            lp += k * ((float)rng.NextDouble() * 2 - 1 - lp);
            float wobble = 0.6f + 0.4f * Sine(t * 28);
            s[i] = lp * 2.5f * (float)Math.Exp(-t * 9) * wobble;
        }
        return s;
    }

    private static float[] Hammer()
    {
        var s = Thud(0.9f, 70, 0.8f);
        // Metallic ring: inharmonic partials.
        float[] partials = [523, 1307, 2140, 3011];
        for (int i = 0; i < s.Length; i++)
        {
            float t = i / (float)SampleRate;
            float ring = 0;
            for (int p = 0; p < partials.Length; p++)
                ring += Sine(partials[p] * t) * (float)Math.Exp(-t * (4 + p * 3)) / (p + 1);
            s[i] = Clip(s[i] + ring * 0.45f);
        }
        return s;
    }

    private static float[] Shimmer(float seconds)
    {
        var s = Buffer(seconds);
        for (int i = 0; i < s.Length; i++)
        {
            float t = i / (float)SampleRate;
            float f = 880 + 440 * (i / (float)s.Length);
            float v = Sine(f * t) + 0.5f * Sine(f * 1.5f * t) + 0.25f * Sine(f * 2.01f * t);
            float trem = 0.6f + 0.4f * Sine(t * 22);
            s[i] = v * trem * Env(i, s.Length, 0.04f) * 0.25f;
        }
        return s;
    }

    private static float[] Glass()
    {
        var rng = new Random(13);
        var s = Buffer(0.5f);
        float hp = 0, prev = 0;
        for (int i = 0; i < s.Length; i++)
        {
            float t = i / (float)SampleRate;
            float n = (float)rng.NextDouble() * 2 - 1;
            hp = 0.9f * (hp + n - prev);
            prev = n;
            float ping = Sine(2600 * t) * 0.3f + Sine(3900 * t) * 0.2f;
            s[i] = (hp * 0.6f + ping) * (float)Math.Exp(-t * 9);
        }
        return s;
    }

    private static float[] Lag()
    {
        // Stuttering, bit-crushed bleeps: the sound of a dropped stream.
        var rng = new Random(17);
        var s = Buffer(0.9f);
        double phase = 0;
        float freq = 400;
        int hold = 0;
        float held = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (i % 1600 == 0) freq = 200 + (float)rng.NextDouble() * 900;
            phase += freq / SampleRate;
            bool gap = (i / 1100) % 3 == 2;
            if (hold-- <= 0) { held = Square(phase); hold = 6; } // sample-and-hold crunch
            s[i] = gap ? 0 : held * 0.25f * (1 - i / (float)s.Length * 0.6f);
        }
        return s;
    }

    // ------------------------------------------------------------------ loops

    /// <summary>
    /// A buzzy little two-stroke idle at 60 Hz: exactly 30 cycles so it loops seamlessly.
    /// The kart raises its pitch with speed.
    /// </summary>
    private static float[] Engine()
    {
        var rng = new Random(19);
        int n = SampleRate / 2;
        var s = new float[n];
        float lp = 0;
        const float f = 60f;
        for (int i = 0; i < n; i++)
        {
            double p = i * f / SampleRate;
            float pulse = (p % 1) < 0.18 ? 1f : -0.22f;           // narrow pulse = "putt"
            float body = Saw(p * 2) * 0.35f + Sine(p) * 0.5f;
            lp += 0.25f * (pulse + body - lp);                      // soften the edges
            float grit = ((float)rng.NextDouble() * 2 - 1) * 0.06f;
            s[i] = Clip((lp + grit) * 0.55f);
        }
        return s;
    }

    /// <summary>Tyre squeal: band-limited noise around a wavering tone. Loops.</summary>
    private static float[] Drift()
    {
        var rng = new Random(23);
        int n = SampleRate / 2;
        var s = new float[n];
        float lp = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            lp += 0.35f * ((float)rng.NextDouble() * 2 - 1 - lp);
            float tone = Sine(t * 1100 + 0.002f * Sine(t * 14)) * 0.35f + Sine(t * 1650) * 0.15f;
            s[i] = (tone + lp * 0.5f) * 0.45f;
        }
        // Cross-fade the ends so the loop has no click.
        int fade = 600;
        for (int i = 0; i < fade; i++)
        {
            float w = i / (float)fade;
            s[i] = s[i] * w + s[n - fade + i] * (1 - w);
        }
        Array.Resize(ref s, n - fade);
        return s;
    }

    // ------------------------------------------------------------------ track hazards

    /// <summary>One "ding" of a level-crossing bell: a struck metal tone with inharmonic partials.</summary>
    private static float[] Bell()
    {
        var s = Buffer(0.5f);
        for (int i = 0; i < s.Length; i++)
        {
            float t = i / (float)SampleRate;
            float v = Sine(t * 1250) + 0.5f * Sine(t * 1250 * 2.76) + 0.25f * Sine(t * 1250 * 5.4);
            s[i] = v * (float)Math.Exp(-t * 7) * Math.Min(1f, t / 0.002f) * 0.32f;
        }
        return s;
    }

    /// <summary>A two-note air horn chord with a slow swell, like a diesel locomotive.</summary>
    private static float[] Horn()
    {
        var s = Buffer(1.5f);
        float lp = 0;
        for (int i = 0; i < s.Length; i++)
        {
            float t = i / (float)SampleRate;
            float v = Saw(t * 311) + Saw(t * 370) + 0.6f * Saw(t * 466);
            lp += 0.18f * (v - lp);
            float env = Math.Min(1f, t / 0.08f) * Math.Min(1f, (1.5f - t) / 0.25f);
            s[i] = lp * env * 0.22f;
        }
        return s;
    }

    /// <summary>Freight-train rumble with the clack of wheels over rail joints. Loops.</summary>
    private static float[] Train()
    {
        var rng = new Random(31);
        int n = SampleRate; // one second: two pairs of clacks
        var s = new float[n];
        float lp = 0, lp2 = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            lp += 0.04f * ((float)rng.NextDouble() * 2 - 1 - lp);
            lp2 += 0.04f * (lp - lp2);
            float clack = 0;
            foreach (float at in new[] { 0.1f, 0.22f, 0.6f, 0.72f })
            {
                float d = t - at;
                if (d >= 0 && d < 0.05f) clack += (float)Math.Exp(-d * 90) * Sine(d * 180) * 0.8f;
            }
            s[i] = lp2 * 9f + clack + Sine(t * 55) * 0.12f;
        }
        // Cross-fade the ends so the loop has no click.
        int fade = 1200;
        for (int i = 0; i < fade; i++)
        {
            float w = i / (float)fade;
            s[i] = s[i] * w + s[n - fade + i] * (1 - w);
        }
        Array.Resize(ref s, n - fade);
        return s;
    }

    /// <summary>Low, grinding rumble (rocks about to come down).</summary>
    private static float[] Rumble(float seconds)
    {
        var rng = new Random(37);
        var s = Buffer(seconds);
        float lp = 0, lp2 = 0;
        for (int i = 0; i < s.Length; i++)
        {
            float t = i / (float)s.Length;
            lp += 0.03f * ((float)rng.NextDouble() * 2 - 1 - lp);
            lp2 += 0.03f * (lp - lp2);
            float wobble = 0.7f + 0.3f * Sine(i * 7.0 / SampleRate);
            s[i] = lp2 * 14f * wobble * (float)Math.Sin(Math.PI * t);
        }
        return s;
    }

    /// <summary>Steam hiss: bright noise that swells and fades.</summary>
    private static float[] Hiss(float seconds)
    {
        var rng = new Random(41);
        var s = Buffer(seconds);
        float lp = 0, prev = 0;
        for (int i = 0; i < s.Length; i++)
        {
            float t = i / (float)s.Length;
            float noise = (float)rng.NextDouble() * 2 - 1;
            float hp = noise - prev; // crude high-pass: steam is all top end
            prev = noise;
            lp += 0.5f * (hp - lp);
            float env = Math.Min(1f, t * 12f) * (1 - t) * (1 - t);
            s[i] = lp * env * 0.6f;
        }
        return s;
    }

    private static float Clip(float x) => x > 1 ? 1 : x < -1 ? -1 : x;
}
