using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace OQSDrug
{
    internal static class AuthenticationCrypto
    {
        internal const int MinimumPasswordLength = 4;
        internal const int Iterations = 210000;
        internal static byte[] Random(int length)
        {
            var value = new byte[length];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(value);
            return value;
        }

        // Separate verifier and encryption keys: the stored verifier cannot decrypt TOTP.
        internal static byte[] Derive(string password, byte[] salt, int iterations = Iterations)
        {
            using (var kdf = new Rfc2898DeriveBytes(password, salt, iterations, HashAlgorithmName.SHA512))
                return kdf.GetBytes(64);
        }
        internal static bool Equal(byte[] left, byte[] right)
        {
            if (left == null || right == null || left.Length != right.Length) return false;
            int difference = 0;
            for (int i = 0; i < left.Length; i++) difference |= left[i] ^ right[i];
            return difference == 0;
        }
        internal static void ValidatePassword(string password)
        {
            if (password == null || password.Length < MinimumPasswordLength || password.Length > 256)
                throw new InvalidOperationException($"パスワードは{MinimumPasswordLength}～256文字で入力してください。");
        }
        internal static string EncryptSecret(byte[] secret, byte[] material)
        {
            byte[] key = material.Skip(32).Take(32).ToArray();
            try
            {
                using (var aes = Aes.Create())
                {
                    aes.Key = key;
                    aes.GenerateIV();
                    byte[] encrypted;
                    using (var transform = aes.CreateEncryptor()) encrypted = transform.TransformFinalBlock(secret, 0, secret.Length);
                    byte[] payload = new byte[] { 1 }.Concat(aes.IV).Concat(encrypted).ToArray();
                    using (var mac = new HMACSHA256(MacKey(key)))
                        return Convert.ToBase64String(payload.Concat(mac.ComputeHash(payload)).ToArray());
                }
            }
            finally { Array.Clear(key, 0, key.Length); }
        }
        internal static byte[] DecryptSecret(string value, byte[] material)
        {
            byte[] key = material.Skip(32).Take(32).ToArray();
            try
            {
                byte[] all = Convert.FromBase64String(value);
                if (all.Length < 65 || all[0] != 1) throw new CryptographicException("TOTP情報が破損しています。");
                byte[] payload = all.Take(all.Length - 32).ToArray();
                using (var mac = new HMACSHA256(MacKey(key)))
                    if (!Equal(mac.ComputeHash(payload), all.Skip(payload.Length).ToArray()))
                        throw new CryptographicException("TOTP情報を検証できません。");
                using (var aes = Aes.Create())
                {
                    aes.Key = key;
                    aes.IV = payload.Skip(1).Take(16).ToArray();
                    using (var transform = aes.CreateDecryptor())
                        return transform.TransformFinalBlock(payload, 17, payload.Length - 17);
                }
            }
            finally { Array.Clear(key, 0, key.Length); }
        }
        private static byte[] MacKey(byte[] key)
        {
            using (var hmac = new HMACSHA256(key)) return hmac.ComputeHash(Encoding.ASCII.GetBytes("OQSDrug/TOTP/MAC/v1"));
        }
        internal static string Base32(byte[] value)
        {
            const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
            var result = new StringBuilder();
            int buffer = 0, bits = 0;
            foreach (byte b in value)
            {
                buffer = (buffer << 8) | b;
                bits += 8;
                while (bits >= 5) { bits -= 5; result.Append(alphabet[(buffer >> bits) & 31]); }
            }
            if (bits > 0) result.Append(alphabet[(buffer << (5 - bits)) & 31]);
            return result.ToString();
        }
        internal static string Totp(byte[] secret, long step, int digits = 6)
        {
            byte[] counter = BitConverter.GetBytes(step);
            if (BitConverter.IsLittleEndian) Array.Reverse(counter);
            using (var hmac = new HMACSHA1(secret))
            {
                byte[] hash = hmac.ComputeHash(counter);
                int offset = hash[hash.Length - 1] & 15;
                int number = ((hash[offset] & 127) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
                int modulus = digits == 8 ? 100000000 : 1000000;
                return (number % modulus).ToString(digits == 8 ? "D8" : "D6", System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        internal static long MatchTotp(byte[] secret, string code, DateTime utc, long lastStep)
        {
            if (code == null || code.Length != 6 || code.Any(c => c < '0' || c > '9')) return -1;
            long step = (long)(utc.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds / 30;
            for (long candidate = step - 1; candidate <= step + 1; candidate++)
                if (candidate > lastStep && Equal(Encoding.ASCII.GetBytes(Totp(secret, candidate)), Encoding.ASCII.GetBytes(code))) return candidate;
            return -1;
        }
    }
}
