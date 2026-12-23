using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KryptCommander
{
    public enum PasswordPolicy
    {
        KeyPin,
        Strong
    }

    public static class CryptoService
    {
        public const int KdfIterations = 600000;
        public const int SaltSize = 16;
        public const int NonceSize = 12;
        public const int TagSize = 16;
        public const int KeySize = 32;

        private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

        public static string? ValidatePassword(string? password, PasswordPolicy policy)
        {
            password ??= string.Empty;
            if (policy == PasswordPolicy.KeyPin)
            {
                if (password.Length != 4)
                {
                    return "KEY code must be exactly 4 digits.";
                }

                foreach (char c in password)
                {
                    if (c < '0' || c > '9')
                    {
                        return "KEY code must contain digits only.";
                    }
                }

                return null;
            }

            var missing = new System.Collections.Generic.List<string>();
            if (password.Length < 8)
            {
                missing.Add("at least 8 characters");
            }

            bool upper = false, lower = false, digit = false, symbol = false;
            foreach (char c in password)
            {
                if (char.IsUpper(c)) upper = true;
                else if (char.IsLower(c)) lower = true;
                else if (char.IsDigit(c)) digit = true;
                else if (!char.IsWhiteSpace(c)) symbol = true;
            }

            if (!upper) missing.Add("an uppercase letter");
            if (!lower) missing.Add("a lowercase letter");
            if (!digit) missing.Add("a digit");
            if (!symbol) missing.Add("a symbol");
            return missing.Count == 0 ? null : "Password needs " + string.Join(", ", missing) + ".";
        }

        public static byte[] RandomBytes(int count) => RandomNumberGenerator.GetBytes(count);

        public static byte[] DeriveKey(string password, byte[] salt, int iterations)
        {
            byte[] passwordBytes = Encoding.UTF8.GetBytes(password ?? string.Empty);
            try
            {
                return Rfc2898DeriveBytes.Pbkdf2(passwordBytes, salt, iterations, HashAlgorithmName.SHA256, KeySize);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(passwordBytes);
            }
        }

        public static (string Nonce, string Cipher, string Tag) EncryptBytes(byte[] key, byte[] plaintext, string aad)
        {
            byte[] nonce = RandomBytes(NonceSize);
            byte[] cipher = new byte[plaintext.Length];
            byte[] tag = new byte[TagSize];
            byte[] aadBytes = Encoding.UTF8.GetBytes(aad);
            using (var gcm = new AesGcm(key, TagSize))
            {
                gcm.Encrypt(nonce, plaintext, cipher, tag, aadBytes);
            }

            return (Convert.ToBase64String(nonce), Convert.ToBase64String(cipher), Convert.ToBase64String(tag));
        }

        public static byte[]? DecryptBytes(byte[] key, string nonceB64, string cipherB64, string tagB64, string aad)
        {
            try
            {
                byte[] nonce = Convert.FromBase64String(nonceB64);
                byte[] cipher = Convert.FromBase64String(cipherB64);
                byte[] tag = Convert.FromBase64String(tagB64);
                if (nonce.Length != NonceSize || tag.Length != TagSize)
                {
                    return null;
                }

                byte[] plain = new byte[cipher.Length];
                byte[] aadBytes = Encoding.UTF8.GetBytes(aad);
                using (var gcm = new AesGcm(key, TagSize))
                {
                    gcm.Decrypt(nonce, cipher, tag, plain, aadBytes);
                }

                return plain;
            }
            catch
            {
                return null;
            }
        }

        public static string WrapAad(string tier) => "krypt-vault|" + tier + "|v1";

        public static string RecoveryAad => "krypt-vault|master-recovery|v1";

        public static string NoteAad(string tier, string noteId) => "krypt-note|" + tier + "|" + noteId + "|v1";

        public static TierHeader CreateTierKey(string password, string tier, out byte[] dek)
        {
            dek = RandomBytes(KeySize);
            byte[] salt = RandomBytes(SaltSize);
            byte[] kek = DeriveKey(password, salt, KdfIterations);
            try
            {
                var enc = EncryptBytes(kek, dek, WrapAad(tier));
                return new TierHeader
                {
                    Configured = true,
                    Salt = Convert.ToBase64String(salt),
                    Iterations = KdfIterations,
                    Nonce = enc.Nonce,
                    Cipher = enc.Cipher,
                    Tag = enc.Tag
                };
            }
            finally
            {
                CryptographicOperations.ZeroMemory(kek);
            }
        }

        public static byte[]? UnwrapTierKey(TierHeader header, string password, string tier)
        {
            if (header == null || !header.Configured)
            {
                return null;
            }

            try
            {
                byte[] salt = Convert.FromBase64String(header.Salt);
                byte[] kek = DeriveKey(password, salt, header.Iterations > 0 ? header.Iterations : KdfIterations);
                try
                {
                    byte[]? dek = DecryptBytes(kek, header.Nonce, header.Cipher, header.Tag, WrapAad(tier));
                    if (dek == null || dek.Length != KeySize)
                    {
                        if (dek != null)
                        {
                            CryptographicOperations.ZeroMemory(dek);
                        }

                        return null;
                    }

                    return dek;
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(kek);
                }
            }
            catch
            {
                return null;
            }
        }

        public static void RewrapTierKey(TierHeader header, byte[] dek, string newPassword, string tier)
        {
            byte[] salt = RandomBytes(SaltSize);
            byte[] kek = DeriveKey(newPassword, salt, KdfIterations);
            try
            {
                var enc = EncryptBytes(kek, dek, WrapAad(tier));
                header.Configured = true;
                header.Salt = Convert.ToBase64String(salt);
                header.Iterations = KdfIterations;
                header.Nonce = enc.Nonce;
                header.Cipher = enc.Cipher;
                header.Tag = enc.Tag;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(kek);
            }
        }

        public static string GenerateRecoveryKey()
        {
            byte[] raw = RandomBytes(20);
            string encoded = Base32Encode(raw);
            var sb = new StringBuilder();
            for (int i = 0; i < encoded.Length; i++)
            {
                if (i > 0 && i % 4 == 0)
                {
                    sb.Append('-');
                }

                sb.Append(encoded[i]);
            }

            return sb.ToString();
        }

        public static string? NormalizeRecoveryKey(string? input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return null;
            }

            var sb = new StringBuilder(32);
            foreach (char c in input.ToUpperInvariant())
            {
                if (c == '-' || char.IsWhiteSpace(c))
                {
                    continue;
                }

                if (Base32Alphabet.IndexOf(c) < 0)
                {
                    return null;
                }

                sb.Append(c);
            }

            return sb.Length == 32 ? sb.ToString() : null;
        }

        public static void AttachRecovery(TierHeader header, byte[] dek, string recoveryKey)
        {
            string? normalized = NormalizeRecoveryKey(recoveryKey);
            if (normalized == null)
            {
                throw new ArgumentException("Invalid recovery key", nameof(recoveryKey));
            }

            byte[] salt = RandomBytes(SaltSize);
            byte[] kek = DeriveKey(normalized, salt, KdfIterations);
            try
            {
                var enc = EncryptBytes(kek, dek, RecoveryAad);
                header.RecoverySalt = Convert.ToBase64String(salt);
                header.RecoveryIterations = KdfIterations;
                header.RecoveryNonce = enc.Nonce;
                header.RecoveryCipher = enc.Cipher;
                header.RecoveryTag = enc.Tag;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(kek);
            }
        }

        public static byte[]? UnwrapWithRecoveryKey(TierHeader header, string recoveryKeyInput)
        {
            if (header == null || string.IsNullOrEmpty(header.RecoverySalt) || string.IsNullOrEmpty(header.RecoveryCipher))
            {
                return null;
            }

            string? normalized = NormalizeRecoveryKey(recoveryKeyInput);
            if (normalized == null)
            {
                return null;
            }

            try
            {
                byte[] salt = Convert.FromBase64String(header.RecoverySalt);
                byte[] kek = DeriveKey(normalized, salt, header.RecoveryIterations > 0 ? header.RecoveryIterations : KdfIterations);
                try
                {
                    byte[]? dek = DecryptBytes(kek, header.RecoveryNonce, header.RecoveryCipher, header.RecoveryTag, RecoveryAad);
                    if (dek == null || dek.Length != KeySize)
                    {
                        if (dek != null)
                        {
                            CryptographicOperations.ZeroMemory(dek);
                        }

                        return null;
                    }

                    return dek;
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(kek);
                }
            }
            catch
            {
                return null;
            }
        }

        public static (string Nonce, string Cipher, string Tag) EncryptPayload(byte[] key, NotePayload payload, string tier, string noteId)
        {
            byte[] plain = JsonSerializer.SerializeToUtf8Bytes(payload);
            try
            {
                return EncryptBytes(key, plain, NoteAad(tier, noteId));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }

        public static NotePayload? DecryptPayload(byte[] key, NoteRecord note)
        {
            byte[]? plain = DecryptBytes(key, note.Nonce, note.Cipher, note.Tag, NoteAad(note.Tier, note.Id));
            if (plain == null)
            {
                return null;
            }

            try
            {
                return JsonSerializer.Deserialize<NotePayload>(plain);
            }
            catch
            {
                return null;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }

        private static string Base32Encode(byte[] data)
        {
            var sb = new StringBuilder();
            int buffer = 0;
            int bits = 0;
            foreach (byte b in data)
            {
                buffer = (buffer << 8) | b;
                bits += 8;
                while (bits >= 5)
                {
                    bits -= 5;
                    sb.Append(Base32Alphabet[(buffer >> bits) & 31]);
                }
            }

            if (bits > 0)
            {
                sb.Append(Base32Alphabet[(buffer << (5 - bits)) & 31]);
            }

            return sb.ToString();
        }
    }
}
