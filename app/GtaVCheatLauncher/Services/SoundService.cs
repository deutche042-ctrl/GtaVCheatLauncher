using System;
using System.IO;
using System.Media;

namespace GtaVCheatLauncher.Services
{
    public sealed class SoundService : IDisposable
    {
        private readonly byte[] _activationWav;
        private readonly byte[] _expirationWav;
        private readonly SoundPlayer _activationPlayer;
        private readonly SoundPlayer _expirationPlayer;

        public bool IsMuted { get; set; }

        public SoundService(bool isMuted)
        {
            IsMuted = isMuted;
            _activationWav = BuildActivationTickWav();
            _expirationWav = BuildExpirationChimeWav();

            _activationPlayer = new SoundPlayer(new MemoryStream(_activationWav, writable: false));
            _activationPlayer.Load();

            _expirationPlayer = new SoundPlayer(new MemoryStream(_expirationWav, writable: false));
            _expirationPlayer.Load();
        }

        public void PlayActivationTick()
        {
            if (IsMuted) return;
            try
            {
                _activationPlayer.Play();
            }
            catch
            {
                // Ignore audio device unavailability
            }
        }

        public void PlayExpirationTick()
        {
            if (IsMuted) return;
            try
            {
                _expirationPlayer.Play();
            }
            catch
            {
                // Ignore audio device unavailability
            }
        }

        private static short ClampToShort(double value)
        {
            if (value > short.MaxValue) return short.MaxValue;
            if (value < short.MinValue) return short.MinValue;
            return (short)value;
        }

        private static byte[] BuildActivationTickWav()
        {
            const int sampleRate = 44100;
            const int durationMs = 40;
            int sampleCount = sampleRate * durationMs / 1000;
            short[] samples = new short[sampleCount];

            for (int i = 0; i < sampleCount; i++)
            {
                double t = (double)i / sampleRate;
                double attack = Math.Min(1.0, t / 0.002);
                double decay = Math.Exp(-t * 110.0);
                double wave = Math.Sin(2.0 * Math.PI * 1350.0 * t) * 0.7 +
                              Math.Sin(2.0 * Math.PI * 2700.0 * t) * 0.3;
                double sample = wave * attack * decay * 0.16;
                samples[i] = ClampToShort(sample * short.MaxValue);
            }

            return EncodePcm16MonoWav(samples, sampleRate);
        }

        private static byte[] BuildExpirationChimeWav()
        {
            const int sampleRate = 44100;
            const int durationMs = 120;
            int sampleCount = sampleRate * durationMs / 1000;
            short[] samples = new short[sampleCount];

            int half = sampleCount / 2;
            for (int i = 0; i < sampleCount; i++)
            {
                bool firstTone = i < half;
                int localIndex = firstTone ? i : i - half;
                double t = (double)localIndex / sampleRate;
                double freq = firstTone ? 880.0 : 660.0;
                double attack = Math.Min(1.0, t / 0.003);
                double decay = Math.Exp(-t * 48.0);
                double wave = Math.Sin(2.0 * Math.PI * freq * t);
                double sample = wave * attack * decay * 0.18;
                samples[i] = ClampToShort(sample * short.MaxValue);
            }

            return EncodePcm16MonoWav(samples, sampleRate);
        }

        private static byte[] EncodePcm16MonoWav(short[] samples, int sampleRate)
        {
            int dataSize = samples.Length * 2;
            using (var ms = new MemoryStream(44 + dataSize))
            using (var bw = new BinaryWriter(ms))
            {
                // RIFF header
                bw.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
                bw.Write(36 + dataSize);
                bw.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E' });

                // fmt chunk
                bw.Write(new[] { (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
                bw.Write(16); // PCM chunk size
                bw.Write((short)1); // PCM format
                bw.Write((short)1); // Mono
                bw.Write(sampleRate);
                bw.Write(sampleRate * 2); // Byte rate
                bw.Write((short)2); // Block align
                bw.Write((short)16); // Bits per sample

                // data chunk
                bw.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
                bw.Write(dataSize);
                for (int i = 0; i < samples.Length; i++)
                {
                    bw.Write(samples[i]);
                }

                return ms.ToArray();
            }
        }

        public void Dispose()
        {
            _activationPlayer.Dispose();
            _expirationPlayer.Dispose();
        }
    }
}
