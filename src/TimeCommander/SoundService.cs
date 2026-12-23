using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TimeCommander
{
    public sealed record SoundChoice(string Id, string DisplayName, string? FileName = null);

    public static class SoundCatalog
    {
        public const string AlarmId = "alarm";
        public const string CustomId = "custom";
        public const string DefaultId = AlarmId;

        public static readonly IReadOnlyList<SoundChoice> Choices = new List<SoundChoice>
        {
            new(AlarmId, "Alarm Tone"),
            new("triple", "Triple Beep"),
            new("chime", "Chime"),
            new("siren", "Siren"),
            new("exclamation", "Exclamation"),
            new("asterisk", "Asterisk"),
            new("beep", "Beep"),
            new("hand", "Hand"),
            new("question", "Question")
        };

        public static bool IsTone(string? id)
        {
            return id is AlarmId or "triple" or "chime" or "siren";
        }

        public static string GetDisplayName(string? id, string? customPath)
        {
            if (id == CustomId)
            {
                return string.IsNullOrWhiteSpace(customPath)
                    ? "Custom audio"
                    : Path.GetFileName(customPath);
            }

            foreach (SoundChoice choice in Choices)
            {
                if (choice.Id == id)
                {
                    return choice.DisplayName;
                }
            }

            return "Alarm Tone";
        }
    }

    public static class SoundService
    {
        private static readonly string[] SupportedExtensions = { ".mp3", ".wav", ".wma", ".m4a" };

        private static System.Media.SoundPlayer? _player;
        private static MemoryStream? _toneStream;
        private static System.Windows.Media.MediaPlayer? _mediaPlayer;
        private static System.Threading.Timer? _repeatTimer;
        private static string? _repeatSoundId;

        public static int VolumePercent { get; set; } = 100;

        public static string AlarmsDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "Alarms");

        public static void EnsureAlarmsFolder()
        {
            try
            {
                Directory.CreateDirectory(AlarmsDirectory);
                string readmePath = Path.Combine(AlarmsDirectory, "README.txt");
                if (!File.Exists(readmePath))
                {
                    File.WriteAllText(readmePath,
                        "TIME COMMANDER - CUSTOM ALARM SOUNDS\r\n" +
                        "========================================\r\n\r\n" +
                        "Place audio files in this folder, then choose them in the alarm sound picker.\r\n" +
                        "Supported formats: .mp3, .wav, .wma, .m4a\r\n\r\n" +
                        "The picker lists this folder's files. Use Refresh after adding new files.\r\n");
                }
            }
            catch
            {
            }
        }

        public static List<string> GetAlarmFiles()
        {
            try
            {
                EnsureAlarmsFolder();
                return Directory.EnumerateFiles(AlarmsDirectory)
                    .Where(path => SupportedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                    .Select(Path.GetFileName)
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Select(name => name!)
                    .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }
            catch
            {
                return new List<string>();
            }
        }

        public static string? ResolveCustomPath(string? customPath)
        {
            if (string.IsNullOrWhiteSpace(customPath))
            {
                return null;
            }

            if (Path.IsPathRooted(customPath))
            {
                return File.Exists(customPath) ? customPath : null;
            }

            string candidate = Path.Combine(AlarmsDirectory, customPath);
            return File.Exists(candidate) ? candidate : null;
        }

        public static void Play(string? soundId, string? customPath, bool loop = false)
        {
            Stop();

            if (soundId == SoundCatalog.CustomId)
            {
                string? filePath = ResolveCustomPath(customPath);
                if (filePath != null && PlayMediaFile(filePath, loop))
                {
                    return;
                }

                if (PlayTone(SoundCatalog.AlarmId, loop))
                {
                    return;
                }

                PlaySystem("exclamation");
                return;
            }

            if (string.IsNullOrWhiteSpace(soundId) || SoundCatalog.IsTone(soundId))
            {
                if (PlayTone(soundId ?? SoundCatalog.AlarmId, loop))
                {
                    return;
                }

                PlaySystem("exclamation");
                return;
            }

            PlaySystem(soundId);

            if (loop)
            {
                _repeatSoundId = soundId;
                _repeatTimer = new System.Threading.Timer(
                    _ => PlaySystem(_repeatSoundId),
                    null,
                    1400,
                    1400);
            }
        }

        public static void Stop()
        {
            if (_repeatTimer != null)
            {
                _repeatTimer.Dispose();
                _repeatTimer = null;
                _repeatSoundId = null;
            }

            if (_player != null)
            {
                try
                {
                    _player.Stop();
                }
                catch
                {
                }

                _player.Dispose();
                _player = null;
            }

            if (_toneStream != null)
            {
                _toneStream.Dispose();
                _toneStream = null;
            }

            if (_mediaPlayer != null)
            {
                var player = _mediaPlayer;
                _mediaPlayer = null;
                try
                {
                    player.Stop();
                    player.Close();
                }
                catch
                {
                }
            }
        }

        private static bool PlayTone(string soundId, bool loop)
        {
            try
            {
                _toneStream = BuildToneWav(soundId, VolumePercent);
                _player = new System.Media.SoundPlayer(_toneStream);
                _player.Load();

                if (loop)
                {
                    _player.PlayLooping();
                }
                else
                {
                    _player.Play();
                }

                return true;
            }
            catch
            {
                Stop();
                return false;
            }
        }

        private static bool PlayMediaFile(string filePath, bool loop)
        {
            try
            {
                var player = new System.Windows.Media.MediaPlayer
                {
                    Volume = Math.Clamp(VolumePercent / 100.0, 0.0, 1.0)
                };

                _mediaPlayer = player;

                player.MediaEnded += (_, _) =>
                {
                    if (!ReferenceEquals(_mediaPlayer, player) || !loop)
                    {
                        return;
                    }

                    try
                    {
                        player.Position = TimeSpan.Zero;
                        player.Play();
                    }
                    catch
                    {
                    }
                };

                player.MediaFailed += (_, _) =>
                {
                    if (!ReferenceEquals(_mediaPlayer, player))
                    {
                        return;
                    }

                    _mediaPlayer = null;
                    try
                    {
                        player.Close();
                    }
                    catch
                    {
                    }

                    if (loop)
                    {
                        PlayTone(SoundCatalog.AlarmId, true);
                    }
                    else
                    {
                        PlaySystem("exclamation");
                    }
                };

                player.Open(new Uri(filePath));
                player.Play();
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void PlaySystem(string? soundId)
        {
            try
            {
                switch (soundId)
                {
                    case "asterisk":
                        System.Media.SystemSounds.Asterisk.Play();
                        break;
                    case "beep":
                        System.Media.SystemSounds.Beep.Play();
                        break;
                    case "hand":
                        System.Media.SystemSounds.Hand.Play();
                        break;
                    case "question":
                        System.Media.SystemSounds.Question.Play();
                        break;
                    default:
                        System.Media.SystemSounds.Exclamation.Play();
                        break;
                }
            }
            catch
            {
            }
        }

        private static MemoryStream BuildToneWav(string soundId, int volumePercent)
        {
            const int sampleRate = 44100;
            double amplitude = 0.60 * Math.Clamp(volumePercent / 100.0, 0.0, 1.0);

            (double Frequency, double Seconds)[] segments = soundId switch
            {
                "triple" => new[]
                {
                    (1000.0, 0.12), (0.0, 0.07), (1000.0, 0.12), (0.0, 0.07),
                    (1000.0, 0.12), (0.0, 0.16)
                },
                "chime" => new[]
                {
                    (523.25, 0.15), (659.25, 0.15), (783.99, 0.15),
                    (1046.50, 0.30), (0.0, 0.18)
                },
                "siren" => new[]
                {
                    (600.0, 0.14), (800.0, 0.14), (1000.0, 0.14), (1200.0, 0.14),
                    (1000.0, 0.14), (800.0, 0.14), (600.0, 0.14), (0.0, 0.08)
                },
                _ => new[]
                {
                    (880.0, 0.20), (0.0, 0.07), (1175.0, 0.20), (0.0, 0.07),
                    (880.0, 0.20), (0.0, 0.07), (1175.0, 0.20), (0.0, 0.14)
                }
            };

            var samples = new List<short>(sampleRate * 2);
            foreach ((double frequency, double seconds) in segments)
            {
                int count = (int)(seconds * sampleRate);
                for (int i = 0; i < count; i++)
                {
                    if (frequency <= 0.0)
                    {
                        samples.Add(0);
                        continue;
                    }

                    double t = i / (double)sampleRate;
                    double fade = Math.Min(1.0, Math.Min(i / (0.005 * sampleRate), (count - i) / (0.005 * sampleRate)));
                    double wave = Math.Sin(2.0 * Math.PI * frequency * t) +
                                  0.25 * Math.Sin(4.0 * Math.PI * frequency * t);
                    double value = wave / 1.25 * amplitude * fade;
                    samples.Add((short)Math.Clamp((int)(value * short.MaxValue), short.MinValue, short.MaxValue));
                }
            }

            var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
            {
                int dataSize = samples.Count * 2;
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(36 + dataSize);
                writer.Write(Encoding.ASCII.GetBytes("WAVE"));
                writer.Write(Encoding.ASCII.GetBytes("fmt "));
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)1);
                writer.Write(sampleRate);
                writer.Write(sampleRate * 2);
                writer.Write((short)2);
                writer.Write((short)16);
                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write(dataSize);
                foreach (short sample in samples)
                {
                    writer.Write(sample);
                }
            }

            stream.Position = 0;
            return stream;
        }
    }
}
