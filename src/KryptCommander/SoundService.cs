using System;
using System.IO;
using System.Runtime.InteropServices;

namespace KryptCommander
{
    /// <summary>
    /// Synthesized "Necron-flavoured" cues: harsh metallic gauss ticks, low tomb drones
    /// and a glitching power-down when dirty data is discarded. No external audio files.
    /// </summary>
    internal static class SoundService
    {
        private const uint SndAsync = 0x0001;
        private const uint SndNoDefault = 0x0002;
        private const uint SndMemory = 0x0004;

        private static readonly object Sync = new object();
        private static byte[]? _beepWav;
        private static byte[]? _discardWav;
        private static GCHandle _beepHandle;
        private static GCHandle _discardHandle;
        private static bool _initialized;

        [DllImport("winmm.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PlaySound(IntPtr pszSound, IntPtr hmod, uint fdwSound);

        private static void EnsureInitialized()
        {
            if (_initialized)
            {
                return;
            }

            lock (Sync)
            {
                if (_initialized)
                {
                    return;
                }

                _beepWav = BuildWav(BeepSample, 0.24);
                _discardWav = BuildWav(DiscardSample, 0.55);
                _beepHandle = GCHandle.Alloc(_beepWav, GCHandleType.Pinned);
                _discardHandle = GCHandle.Alloc(_discardWav, GCHandleType.Pinned);
                _initialized = true;
            }
        }

        public static void PlayBeep()
        {
            try
            {
                EnsureInitialized();
                PlaySound(_beepHandle.AddrOfPinnedObject(), IntPtr.Zero, SndMemory | SndAsync | SndNoDefault);
            }
            catch
            {
            }
        }

        public static void PlayDirtyDiscard()
        {
            try
            {
                EnsureInitialized();
                PlaySound(_discardHandle.AddrOfPinnedObject(), IntPtr.Zero, SndMemory | SndAsync | SndNoDefault);
            }
            catch
            {
            }
        }

        public static void Stop()
        {
            try
            {
                PlaySound(IntPtr.Zero, IntPtr.Zero, 0);
            }
            catch
            {
            }
        }

        private static double BeepSample(double t)
        {
            // Harsh metallic gauss-pulse: low tomb drone + dissonant saw ring + fast tremolo.
            const double duration = 0.24;
            double attack = Math.Min(1.0, t / 0.012);
            double decay = Math.Exp(-t * 9.5);
            double env = attack * decay;
            double tremolo = 0.65 + 0.35 * Math.Sin(2 * Math.PI * 46 * t);
            double drone = Math.Sign(Math.Sin(2 * Math.PI * 98 * t)) * 0.35;
            double sawPhase = (t * 147.0) % 1.0;
            double saw = (sawPhase * 2.0 - 1.0) * 0.35;
            double ring = Math.Sin(2 * Math.PI * 659 * t + 2.5 * Math.Sin(2 * Math.PI * 31 * t)) * 0.30;
            double grit = Math.Sin(2 * Math.PI * 1379 * t) * Math.Sin(2 * Math.PI * 83 * t) * 0.15;
            double endFade = t > duration - 0.02 ? (duration - t) / 0.02 : 1.0;
            return (drone + saw + ring + grit) * env * tremolo * endFade * 0.85;
        }

        private static double DiscardSample(double t)
        {
            // Glitching power-down: descending pitch, gated pulses, low tomb thud.
            const double duration = 0.55;
            double u = Math.Clamp(t / duration, 0, 1);
            double freq = 420.0 * Math.Pow(0.16, u); // 420 Hz -> ~67 Hz
            double phase = 2 * Math.PI * (420.0 * (Math.Pow(0.16, u) - 1.0) / Math.Log(0.16)) * 1.0;
            double square = Math.Sign(Math.Sin(phase)) * 0.42;
            double saw = (((phase / (2 * Math.PI)) % 1.0) * 2.0 - 1.0) * 0.25;
            double gate = Math.Sin(2 * Math.PI * 17 * t) > -0.15 ? 1.0 : 0.15;
            double thud = Math.Sin(2 * Math.PI * (55.0 * Math.Pow(0.4, u)) * t) * 0.45 * Math.Exp(-t * 4.0);
            double attack = Math.Min(1.0, t / 0.008);
            double fade = t > duration - 0.04 ? (duration - t) / 0.04 : 1.0;
            _ = freq;
            return (square + saw) * gate * attack * fade * 0.8 + thud * 0.55;
        }

        private static byte[] BuildWav(Func<double, double> sample, double seconds, int sampleRate = 22050)
        {
            int count = (int)(seconds * sampleRate);
            int dataBytes = count * 2;
            using var ms = new MemoryStream(44 + dataBytes);
            using var bw = new BinaryWriter(ms);
            bw.Write(new[] { 'R', 'I', 'F', 'F' });
            bw.Write(36 + dataBytes);
            bw.Write(new[] { 'W', 'A', 'V', 'E' });
            bw.Write(new[] { 'f', 'm', 't', ' ' });
            bw.Write(16);
            bw.Write((short)1); // PCM
            bw.Write((short)1); // mono
            bw.Write(sampleRate);
            bw.Write(sampleRate * 2);
            bw.Write((short)2);
            bw.Write((short)16);
            bw.Write(new[] { 'd', 'a', 't', 'a' });
            bw.Write(dataBytes);
            for (int i = 0; i < count; i++)
            {
                double t = i / (double)sampleRate;
                double value = Math.Clamp(sample(t), -1.0, 1.0);
                bw.Write((short)(value * short.MaxValue));
            }

            bw.Flush();
            return ms.ToArray();
        }
    }
}
