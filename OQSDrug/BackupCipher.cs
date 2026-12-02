using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace OQSDrug
{
    internal static class BackupCipher
    {
        private const int MinimumPassphraseLength = 8;
        private const int MaximumPassphraseLength = 256;

        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("OQSBK001");
        internal static string NewKey()
        {
            using (var rsa = new RSACng(3072)) return rsa.ToXmlString(true);
        }
        internal static string PublicKey(string key)
        {
            using (var rsa = new RSACng())
            {
                rsa.FromXmlString(key);
                if (rsa.KeySize != 3072) throw new InvalidDataException("施設の復旧用秘密鍵を指定してください。");
                // Verify that the imported key can actually unwrap this archive format.
                var challenge = AuthenticationCrypto.Random(32);
                var wrapped = rsa.Encrypt(challenge, RSAEncryptionPadding.OaepSHA256);
                if (!AuthenticationCrypto.Equal(challenge, rsa.Decrypt(wrapped, RSAEncryptionPadding.OaepSHA256)))
                    throw new InvalidDataException("復旧用秘密鍵を検証できません。");
                return rsa.ToXmlString(false);
            }
        }
        internal static void ValidatePassphrase(string phrase)
        {
            if (phrase == null || phrase.Length < MinimumPassphraseLength || phrase.Length > MaximumPassphraseLength)
                throw new InvalidOperationException($"復旧用パスフレーズは{MinimumPassphraseLength}～{MaximumPassphraseLength}文字で入力してください。");
        }

        internal static string ProtectKey(string key, string phrase)
        {
            ValidatePassphrase(phrase);
            byte[] salt = AuthenticationCrypto.Random(32);
            var material = AuthenticationCrypto.Derive(phrase, salt);
            try { return "OQSK1." + Convert.ToBase64String(salt) + "." + AuthenticationCrypto.EncryptSecret(Encoding.UTF8.GetBytes(key), material); }
            finally { Array.Clear(material, 0, material.Length); }
        }
        internal static string Unlock(string envelope, string phrase)
        {
            if (envelope.Length > 16384) throw new InvalidDataException();
            var parts = envelope.Trim().Split('.');
            if (parts.Length != 3 || parts[0] != "OQSK1") throw new InvalidDataException();
            var material = AuthenticationCrypto.Derive(phrase, Convert.FromBase64String(parts[1]));
            try { return Encoding.UTF8.GetString(AuthenticationCrypto.DecryptSecret(parts[2], material)); }
            finally { Array.Clear(material, 0, material.Length); }
        }
        internal static void Encrypt(Stream source, Stream output, string publicKey)
        {
            var keys = AuthenticationCrypto.Random(64);
            try
            {
                using (var rsa = new RSACng())
                using (var aes = Aes.Create())
                using (var mac = new HMACSHA256(keys.Skip(32).ToArray()))
                {
                    rsa.FromXmlString(publicKey);
                    aes.Key = keys.Take(32).ToArray();
                    var header = Magic.Concat(rsa.Encrypt(keys, RSAEncryptionPadding.OaepSHA256)).Concat(aes.IV).ToArray();
                    using (var authenticated = new CryptoStream(output, mac, CryptoStreamMode.Write, true))
                    {
                        authenticated.Write(header, 0, header.Length);
                        using (var enc = aes.CreateEncryptor())
                        using (var cipher = new CryptoStream(authenticated, enc, CryptoStreamMode.Write, true)) source.CopyTo(cipher);
                    }
                    output.Write(mac.Hash, 0, mac.Hash.Length);
                }
            }
            finally { Array.Clear(keys, 0, keys.Length); }
        }

        // Keep this handle open (FileShare.Read) from verification through restore.
        internal static void Decrypt(FileStream input, string privateKey, Func<Stream> destination)
        {
            input.Position = 0;
            using (var reader = new BinaryReader(input, Encoding.UTF8, true))
            using (var rsa = new RSACng())
            using (var aes = Aes.Create())
            {
                if (!reader.ReadBytes(8).SequenceEqual(Magic)) throw new InvalidDataException("バックアップ形式が違います。");
                rsa.FromXmlString(privateKey);
                var keys = rsa.Decrypt(reader.ReadBytes(rsa.KeySize / 8), RSAEncryptionPadding.OaepSHA256);
                try
                {
                    if (keys.Length != 64) throw new InvalidDataException();
                    aes.Key = keys.Take(32).ToArray();
                    aes.IV = reader.ReadBytes(16);
                    long start = input.Position, end = input.Length - 32;
                    if (end <= start || (end - start) % 16 != 0) throw new InvalidDataException();
                    byte[] buffer = new byte[81920];
                    using (var mac = new HMACSHA256(keys.Skip(32).ToArray()))
                    {
                        input.Position = 0;
                        while (input.Position < end)
                        {
                            int n = ReadChunk(input, buffer, end);
                            mac.TransformBlock(buffer, 0, n, buffer, 0);
                        }
                        mac.TransformFinalBlock(buffer, 0, 0);
                        if (!AuthenticationCrypto.Equal(reader.ReadBytes(32), mac.Hash)) throw new InvalidDataException("バックアップの完全性を確認できません。");
                    }
                    input.Position = start;
                    using (var plain = destination())
                    using (var transform = aes.CreateDecryptor())
                    using (var cipher = new CryptoStream(plain, transform, CryptoStreamMode.Write))
                        while (input.Position < end) { int n = ReadChunk(input, buffer, end); cipher.Write(buffer, 0, n); }
                }
                finally { Array.Clear(keys, 0, keys.Length); }
            }
        }
        private static int ReadChunk(Stream input, byte[] buffer, long end)
        {
            int n = input.Read(buffer, 0, (int)Math.Min(buffer.Length, end - input.Position));
            if (n == 0) throw new EndOfStreamException();
            return n;
        }
    }
}
