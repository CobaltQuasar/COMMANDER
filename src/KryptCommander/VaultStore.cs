using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace KryptCommander
{
    public static class Tiers
    {
        public const string Open = "open";
        public const string Key = "key";
        public const string Master = "master";
        public const string Unique = "unique";

        public static readonly string[] All = { Open, Key, Master, Unique };

        public static string DisplayName(string? tier)
        {
            switch (tier)
            {
                case Key:
                    return "KEY";
                case Master:
                    return "MASTER";
                case Unique:
                    return "UNIQUE";
                default:
                    return "OPEN";
            }
        }

        public static bool IsSecured(string? tier) => !string.Equals(tier, Open, StringComparison.OrdinalIgnoreCase);

        public static string Normalize(string? tier)
        {
            if (string.Equals(tier, Key, StringComparison.OrdinalIgnoreCase))
            {
                return Key;
            }

            if (string.Equals(tier, Master, StringComparison.OrdinalIgnoreCase))
            {
                return Master;
            }

            if (string.Equals(tier, Unique, StringComparison.OrdinalIgnoreCase))
            {
                return Unique;
            }

            return Open;
        }
    }

    public sealed class TierHeader
    {
        public bool Configured { get; set; }
        public string Salt { get; set; } = string.Empty;
        public int Iterations { get; set; }
        public string Nonce { get; set; } = string.Empty;
        public string Cipher { get; set; } = string.Empty;
        public string Tag { get; set; } = string.Empty;

        public string RecoverySalt { get; set; } = string.Empty;
        public int RecoveryIterations { get; set; }
        public string RecoveryNonce { get; set; } = string.Empty;
        public string RecoveryCipher { get; set; } = string.Empty;
        public string RecoveryTag { get; set; } = string.Empty;
    }

    public sealed class NoteRecord
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = string.Empty;
        public string Tier { get; set; } = Tiers.Open;

        // Plaintext fields, used only for OPEN notes.
        public string Url { get; set; } = string.Empty;
        public string Notes { get; set; } = string.Empty;

        // Encrypted payload, used for KEY / MASTER / UNIQUE notes.
        public string Salt { get; set; } = string.Empty;
        public int Iterations { get; set; }
        public string Nonce { get; set; } = string.Empty;
        public string Cipher { get; set; } = string.Empty;
        public string Tag { get; set; } = string.Empty;

        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class NotePayload
    {
        public string Url { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public string Notes { get; set; } = string.Empty;
    }

    public sealed class VaultData
    {
        public int Version { get; set; } = 1;
        public TierHeader KeyTier { get; set; } = new TierHeader();
        public TierHeader MasterTier { get; set; } = new TierHeader();
        public List<NoteRecord> Notes { get; set; } = new List<NoteRecord>();
    }

    public sealed class VaultStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions { WriteIndented = true };

        public VaultData Data { get; private set; } = new VaultData();

        public static string VaultPath => Path.Combine(SettingsStore.DataFolder, "vault.json");

        public void Load()
        {
            try
            {
                if (File.Exists(VaultPath))
                {
                    VaultData? loaded = JsonSerializer.Deserialize<VaultData>(File.ReadAllText(VaultPath));
                    if (loaded != null)
                    {
                        Data = loaded;
                    }
                }
            }
            catch
            {
                Data = new VaultData();
            }

            Data.KeyTier ??= new TierHeader();
            Data.MasterTier ??= new TierHeader();
            Data.Notes ??= new List<NoteRecord>();
            Data.Notes.RemoveAll(n => n == null);
            foreach (NoteRecord note in Data.Notes)
            {
                if (string.IsNullOrEmpty(note.Id))
                {
                    note.Id = Guid.NewGuid().ToString("N");
                }

                note.Tier = Tiers.Normalize(note.Tier);
                note.Name ??= string.Empty;
                note.Url ??= string.Empty;
                note.Notes ??= string.Empty;
                note.Salt ??= string.Empty;
                note.Nonce ??= string.Empty;
                note.Cipher ??= string.Empty;
                note.Tag ??= string.Empty;
            }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(SettingsStore.DataFolder);
                string temp = VaultPath + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(Data, JsonOptions));
                File.Move(temp, VaultPath, true);
            }
            catch
            {
            }
        }
    }
}
