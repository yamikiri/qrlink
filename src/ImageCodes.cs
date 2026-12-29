using System;
using System.Collections.Generic;
using System.Text;

namespace QrLink
{
    /// <summary>
    /// Splits data over several QR codes. Each code holds "QLI1:" and then, as base 45 text (RFC 9285),
    /// the CRC-32 of all the data (4 bytes), the number of this code from 0 and the number of codes
    /// (2 bytes each, high byte first), and its part of the data. Text rather than raw bytes lets
    /// every QR reader return it unchanged.
    /// </summary>
    internal static class ImageCodes
    {
        public const string Prefix = "QLI1:";
        private const int Header = 8;
        private const string Digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";

        public static List<string> Split(byte[] data, int qrVersion)
        {
            int room = (QrCode.AlphanumericCapacity(qrVersion) - Prefix.Length) / 3 * 2 - Header;
            int total = Math.Max(1, (data.Length + room - 1) / room);
            if (total > 65535) throw new InvalidOperationException("The image is too large.");
            uint id = Crc32(data);
            List<string> result = new List<string>(total);
            for (int n = 0; n < total; n++)
            {
                int length = Math.Min(room, data.Length - n * room);
                byte[] part = new byte[Header + length];
                part[0] = (byte)(id >> 24); part[1] = (byte)(id >> 16); part[2] = (byte)(id >> 8); part[3] = (byte)id;
                part[4] = (byte)(n >> 8); part[5] = (byte)n;
                part[6] = (byte)(total >> 8); part[7] = (byte)total;
                Array.Copy(data, n * room, part, Header, length);
                result.Add(Prefix + Base45(part));
            }
            return result;
        }

        private static string Base45(byte[] data)
        {
            StringBuilder sb = new StringBuilder(data.Length * 3 / 2 + 2);
            for (int i = 0; i < data.Length; i += 2)
            {
                bool pair = i + 1 < data.Length;
                int v = pair ? data[i] * 256 + data[i + 1] : data[i];
                sb.Append(Digits[v % 45]).Append(Digits[v / 45 % 45]);
                if (pair) sb.Append(Digits[v / 2025]);
            }
            return sb.ToString();
        }

        private static uint Crc32(byte[] data)
        {
            uint crc = 0xFFFFFFFF;
            foreach (byte b in data)
            {
                crc ^= b;
                for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
            }
            return ~crc;
        }
    }
}
