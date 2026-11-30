using System;
using System.IO;

namespace LatigoCursor.Audio;

/// <summary>
/// Generates realistic procedural bullwhip crack WAV files (whoosh + supersonic N-wave crack + room tail).
/// </summary>
public static class WhipSoundGenerator
{
    private const int SampleRate = 44100;

    public static string[] EnsureSoundFiles(string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);

        double[] pitchVariations = { 0.93, 1.00, 1.08 };
        string[] paths = new string[pitchVariations.Length];

        for (int i = 0; i < pitchVariations.Length; i++)
        {
            string filePath = Path.Combine(outputDirectory, $"whip_crack_{i + 1}.wav");
            if (!File.Exists(filePath))
            {
                short[] samples = SynthesizeWhipCrack(pitchVariations[i], seed: 1337 + i * 97);
                WriteWav(filePath, samples, SampleRate);
            }
            paths[i] = filePath;
        }

        return paths;
    }

    private static short[] SynthesizeWhipCrack(double pitchScale, int seed)
    {
        const double durationSeconds = 0.36;
        int totalSamples = (int)(SampleRate * durationSeconds);
        double[] buffer = new double[totalSamples];
        var rng = new Random(seed);

        double crackTime = 0.082 / Math.Sqrt(pitchScale);

        // State-variable filter state for the air whoosh
        double low = 0, band = 0;
        // High-pass filter state for the crack transient
        double hpPrevIn = 0, hpPrevOut = 0;

        for (int i = 0; i < totalSamples; i++)
        {
            double t = (double)i / SampleRate;
            double white = rng.NextDouble() * 2.0 - 1.0;

            double sample = 0.0;

            // 1. Air Whoosh (0 -> crackTime + 0.015s): rising bandpass-filtered noise
            if (t < crackTime + 0.02)
            {
                double u = Math.Clamp(t / crackTime, 0.0, 1.0);
                double centerFreq = (320.0 + 2300.0 * Math.Pow(u, 2.2)) * pitchScale;
                double f = 2.0 * Math.Sin(Math.PI * Math.Min(centerFreq, 12000.0) / SampleRate);
                double q = 0.32; // resonant swoosh

                double high = white - low - q * band;
                band += f * high;
                low += f * band;

                double whooshEnv = Math.Pow(u, 1.7) * (t < crackTime ? 1.0 : Math.Exp(-(t - crackTime) / 0.006));
                sample += band * whooshEnv * 0.48;
            }

            // 2. Supersonic Sonic-Boom Crack (starts sharply at crackTime)
            if (t >= crackTime)
            {
                double dt = t - crackTime;

                // N-wave shock impulse (classic whip sonic boom signature)
                double nWaveDuration = 0.0014 / pitchScale;
                double nWave = 0.0;
                if (dt < nWaveDuration)
                {
                    double p = dt / nWaveDuration; // 0..1
                    nWave = (1.0 - 2.0 * p) * Math.Sin(Math.PI * Math.Pow(p, 0.35));
                }

                // Crisp high-frequency snap noise burst
                double hp = 0.86 * (hpPrevOut + white - hpPrevIn);
                hpPrevIn = white;
                hpPrevOut = hp;

                double snapAttack = Math.Min(1.0, dt / 0.0005);
                double fastDecay = Math.Exp(-dt / (0.014 / pitchScale));
                double bodyDecay = Math.Exp(-dt / (0.042 / pitchScale));

                // Leather resonance punch (~950 Hz damped sine)
                double leatherPop = Math.Sin(2.0 * Math.PI * 920.0 * pitchScale * dt) * Math.Exp(-dt / 0.0055);

                double crack = nWave * 1.45
                             + hp * snapAttack * fastDecay * 1.35
                             + white * snapAttack * bodyDecay * 0.42
                             + leatherPop * 0.55;

                sample += crack;
            }

            buffer[i] = sample;
        }

        // 3. Add short natural slapback reflections for realism
        int delay1 = (int)(0.032 * SampleRate);
        int delay2 = (int)(0.071 * SampleRate);
        double lp = 0;
        for (int i = delay1; i < totalSamples; i++)
        {
            double ref1 = buffer[i - delay1] * 0.16;
            double ref2 = (i >= delay2) ? buffer[i - delay2] * 0.07 : 0.0;
            lp += 0.25 * ((ref1 + ref2) - lp);
            buffer[i] += lp;
        }

        // 4. Soft-clip saturation & normalize to 95% full scale
        double maxAbs = 0.0001;
        for (int i = 0; i < totalSamples; i++)
        {
            buffer[i] = Math.Tanh(buffer[i] * 1.25);
            double a = Math.Abs(buffer[i]);
            if (a > maxAbs) maxAbs = a;
        }

        double gain = 0.95 / maxAbs;
        short[] pcm = new short[totalSamples];
        for (int i = 0; i < totalSamples; i++)
        {
            // Fade out the last 10ms cleanly to avoid any click
            double fade = 1.0;
            int tailSamples = SampleRate / 100;
            if (i > totalSamples - tailSamples)
            {
                fade = (double)(totalSamples - i) / tailSamples;
            }

            double val = Math.Clamp(buffer[i] * gain * fade, -1.0, 1.0);
            pcm[i] = (short)(val * short.MaxValue);
        }

        return pcm;
    }

    private static void WriteWav(string path, short[] samples, int sampleRate)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var bw = new BinaryWriter(fs);

        int byteRate = sampleRate * 2;
        int dataSize = samples.Length * 2;

        // RIFF header
        bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + dataSize);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));

        // fmt subchunk
        bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
        bw.Write(16);           // PCM
        bw.Write((short)1);     // AudioFormat = 1 (PCM)
        bw.Write((short)1);     // NumChannels = 1 (Mono)
        bw.Write(sampleRate);   // SampleRate
        bw.Write(byteRate);     // ByteRate
        bw.Write((short)2);     // BlockAlign
        bw.Write((short)16);    // BitsPerSample

        // data subchunk
        bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
        bw.Write(dataSize);

        foreach (short s in samples)
        {
            bw.Write(s);
        }
    }
}

