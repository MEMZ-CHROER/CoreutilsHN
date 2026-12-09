using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Hacknet;

namespace Coreutils
{
    internal static class EncodeHashCommands
    {
        internal static void Register()
        {
            Commands.Add("base32", Base32);
            Commands.Add("base64", Base64);
            Commands.Add("md5sum", delegate(Ctx c, string[] a) { return HashCmd(c, a, "md5"); });
            Commands.Add("sha1sum", delegate(Ctx c, string[] a) { return HashCmd(c, a, "sha1"); });
            Commands.Add("sha224sum", delegate(Ctx c, string[] a) { return HashCmd(c, a, "sha224"); });
            Commands.Add("sha256sum", delegate(Ctx c, string[] a) { return HashCmd(c, a, "sha256"); });
            Commands.Add("sha384sum", delegate(Ctx c, string[] a) { return HashCmd(c, a, "sha384"); });
            Commands.Add("sha512sum", delegate(Ctx c, string[] a) { return HashCmd(c, a, "sha512"); });
            Commands.Add("sha3sum", Sha3);
            Commands.Add("cksum", Cksum);
            Commands.Add("crc32", Crc32Cmd);
            Commands.Add("uuencode", Uuencode);
            Commands.Add("uudecode", Uudecode);
            Commands.Add("iconv", Iconv);
        }

        private static bool Flag(string[] a, string name)
        {
            foreach (var x in a) if (x == name) return true;
            return false;
        }

        private static List<string> Files(string[] a)
        {
            var f = new List<string>();
            foreach (var x in a) if (x.Length > 0 && x[0] != '-') f.Add(x);
            return f;
        }

        private static bool ReadAll(Ctx c, string cmd, string[] a, out List<KeyValuePair<string, string>> items, out int code)
        {
            items = new List<KeyValuePair<string, string>>();
            code = 0;
            var files = Files(a);
            if (files.Count == 0) { items.Add(new KeyValuePair<string, string>("-", Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(c.Stdin)))); return true; }
            foreach (var p in files)
            {
                Folder d; var fe = Fs.ResolveFile(c.Os, p, out d);
                if (fe == null) { c.Err.WriteLine(cmd + ": " + p + ": No such file or directory"); code = 1; continue; }
                items.Add(new KeyValuePair<string, string>(p, fe.data));
            }
            return code == 0;
        }

        private static string Hex(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 2);
            foreach (var x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        private static int HashCmd(Ctx c, string[] a, string algo)
        {
            List<KeyValuePair<string, string>> items; int code;
            if (!ReadAll(c, algo + "sum", a, out items, out code)) return code;
            foreach (var kv in items)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(kv.Value);
                byte[] h;
                switch (algo)
                {
                    case "md5": h = System.Security.Cryptography.MD5.Create().ComputeHash(bytes); break;
                    case "sha1": h = System.Security.Cryptography.SHA1.Create().ComputeHash(bytes); break;
                    case "sha224": h = Sha224(bytes); break;
                    case "sha256": h = System.Security.Cryptography.SHA256.Create().ComputeHash(bytes); break;
                    case "sha384": h = System.Security.Cryptography.SHA384.Create().ComputeHash(bytes); break;
                    default: h = System.Security.Cryptography.SHA512.Create().ComputeHash(bytes); break;
                }
                c.Out.WriteLine(Hex(h) + "  " + kv.Key);
            }
            return 0;
        }

        private static int Sha3(Ctx c, string[] a)
        {
            int bits = 256;
            var files = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                if ((a[i] == "-a" || a[i] == "-l") && i + 1 < a.Length) { int.TryParse(a[++i], out bits); }
                else if (a[i] == "-256") bits = 256;
                else if (a[i] == "-512") bits = 512;
                else if (a[i].Length > 0 && a[i][0] != '-') files.Add(a[i]);
            }
            if (bits != 256 && bits != 512) { c.Err.WriteLine("sha3sum: only 256 and 512 are supported"); return 2; }
            int rate = bits == 256 ? 136 : 72;
            int outLen = bits / 8;
            List<KeyValuePair<string, string>> items; int code;
            if (!ReadAll(c, "sha3sum", files.ToArray(), out items, out code)) return code;
            foreach (var kv in items)
            {
                var h = Keccak.Hash(Encoding.UTF8.GetBytes(kv.Value), rate, outLen);
                c.Out.WriteLine(Hex(h) + "  " + kv.Key);
            }
            return 0;
        }

        // --- SHA-224 (SHA-256 core with different IV) ---
        private static readonly uint[] K256 =
        {
            0x428a2f98,0x71374491,0xb5c0fbcf,0xe9b5dba5,0x3956c25b,0x59f111f1,0x923f82a4,0xab1c5ed5,
            0xd807aa98,0x12835b01,0x243185be,0x550c7dc3,0x72be5d74,0x80deb1fe,0x9bdc06a7,0xc19bf174,
            0xe49b69c1,0xefbe4786,0x0fc19dc6,0x240ca1cc,0x2de92c6f,0x4a7484aa,0x5cb0a9dc,0x76f988da,
            0x983e5152,0xa831c66d,0xb00327c8,0xbf597fc7,0xc6e00bf3,0xd5a79147,0x06ca6351,0x14292967,
            0x27b70a85,0x2e1b2138,0x4d2c6dfc,0x53380d13,0x650a7354,0x766a0abb,0x81c2c92e,0x92722c85,
            0xa2bfe8a1,0xa81a664b,0xc24b8b70,0xc76c51a3,0xd192e819,0xd6990624,0xf40e3585,0x106aa070,
            0x19a4c116,0x1e376c08,0x2748774c,0x34b0bcb5,0x391c0cb3,0x4ed8aa4a,0x5b9cca4f,0x682e6ff3,
            0x748f82ee,0x78a5636f,0x84c87814,0x8cc70208,0x90befffa,0xa4506ceb,0xbef9a3f7,0xc67178f2
        };

        private static byte[] Sha224(byte[] data)
        {
            uint[] h =
            {
                0xc1059ed8,0x367cd507,0x3070dd17,0xf70e5939,0xffc00b31,0x68581511,0x64f98fa7,0xbefa4fa4
            };
            int len = data.Length;
            int bitLen = len * 8;
            int pad = (len + 9 + 63) / 64 * 64;
            var m = new byte[pad];
            Array.Copy(data, m, len);
            m[len] = 0x80;
            m[pad - 4] = (byte)(bitLen >> 24); m[pad - 3] = (byte)(bitLen >> 16);
            m[pad - 2] = (byte)(bitLen >> 8); m[pad - 1] = (byte)bitLen;
            var w = new uint[64];
            for (int off = 0; off < pad; off += 64)
            {
                for (int i = 0; i < 16; i++)
                    w[i] = ((uint)m[off + i * 4] << 24) | ((uint)m[off + i * 4 + 1] << 16) |
                           ((uint)m[off + i * 4 + 2] << 8) | m[off + i * 4 + 3];
                for (int i = 16; i < 64; i++)
                {
                    uint s0 = Ror(w[i - 15], 7) ^ Ror(w[i - 15], 18) ^ (w[i - 15] >> 3);
                    uint s1 = Ror(w[i - 2], 17) ^ Ror(w[i - 2], 19) ^ (w[i - 2] >> 10);
                    w[i] = w[i - 16] + s0 + w[i - 7] + s1;
                }
                uint a = h[0], b = h[1], cc = h[2], d = h[3], e = h[4], f = h[5], g = h[6], hh = h[7];
                for (int i = 0; i < 64; i++)
                {
                    uint S1 = Ror(e, 6) ^ Ror(e, 11) ^ Ror(e, 25);
                    uint ch = (e & f) ^ (~e & g);
                    uint t1 = hh + S1 + ch + K256[i] + w[i];
                    uint S0 = Ror(a, 2) ^ Ror(a, 13) ^ Ror(a, 22);
                    uint maj = (a & b) ^ (a & cc) ^ (b & cc);
                    uint t2 = S0 + maj;
                    hh = g; g = f; f = e; e = d + t1; d = cc; cc = b; b = a; a = t1 + t2;
                }
                h[0] += a; h[1] += b; h[2] += cc; h[3] += d; h[4] += e; h[5] += f; h[6] += g; h[7] += hh;
            }
            var outp = new byte[28];
            for (int i = 0; i < 7; i++)
            {
                outp[i * 4] = (byte)(h[i] >> 24); outp[i * 4 + 1] = (byte)(h[i] >> 16);
                outp[i * 4 + 2] = (byte)(h[i] >> 8); outp[i * 4 + 3] = (byte)h[i];
            }
            return outp;
        }

        private static uint Ror(uint x, int n) { return (x >> n) | (x << (32 - n)); }

        // --- POSIX cksum ---
        private static readonly uint[] CrcTable = BuildCrcTable();
        private static uint[] BuildCrcTable()
        {
            var t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i << 24;
                for (int j = 0; j < 8; j++) c = (c & 0x80000000) != 0 ? (c << 1) ^ 0x04C11DB7 : c << 1;
                t[i] = c;
            }
            return t;
        }

        private static int Cksum(Ctx c, string[] a)
        {
            List<KeyValuePair<string, string>> items; int code;
            if (!ReadAll(c, "cksum", a, out items, out code)) return code;
            foreach (var kv in items)
            {
                var bytes = Encoding.UTF8.GetBytes(kv.Value);
                uint crc = 0;
                foreach (var b in bytes) crc = (crc << 8) ^ CrcTable[((crc >> 24) ^ b) & 0xFF];
                int len = bytes.Length; int tmp = len;
                while (tmp != 0) { crc = (crc << 8) ^ CrcTable[((crc >> 24) ^ (uint)(tmp & 0xFF)) & 0xFF]; tmp >>= 8; }
                crc = ~crc;
                c.Out.WriteLine(crc + " " + len + (kv.Key == "-" ? "" : " " + kv.Key));
            }
            return 0;
        }

        private static int Crc32Cmd(Ctx c, string[] a)
        {
            List<KeyValuePair<string, string>> items; int code;
            if (!ReadAll(c, "crc32", a, out items, out code)) return code;
            foreach (var kv in items)
            {
                var bytes = Encoding.UTF8.GetBytes(kv.Value);
                uint crc = 0xFFFFFFFF;
                foreach (var b in bytes) crc = (crc >> 8) ^ CrcTable32[(crc ^ b) & 0xFF];
                crc = ~crc;
                c.Out.WriteLine(crc.ToString("x8") + "  " + kv.Key);
            }
            return 0;
        }

        private static readonly uint[] CrcTable32 = BuildCrc32Table();
        private static uint[] BuildCrc32Table()
        {
            var t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int j = 0; j < 8; j++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
                t[i] = c;
            }
            return t;
        }

        // --- base32 / base64 ---
        private const string B32 = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

        private static int Base32(Ctx c, string[] a)
        {
            bool dec = Flag(a, "-d");
            var files = Files(a);
            string data; int code;
            if (!Fs.ReadInputs(c, "base32", files, out data, out code)) return code;
            if (dec)
            {
                var clean = new string(data.Where(x => !char.IsWhiteSpace(x) && x != '=').ToArray()).ToUpperInvariant();
                var bits = new List<int>();
                foreach (var ch in clean)
                {
                    int v = B32.IndexOf(ch);
                    if (v < 0) { c.Err.WriteLine("base32: invalid input"); return 1; }
                    for (int i = 4; i >= 0; i--) bits.Add((v >> i) & 1);
                }
                var bytes = new List<byte>();
                for (int i = 0; i + 8 <= bits.Count; i += 8)
                {
                    int b = 0; for (int j = 0; j < 8; j++) b = (b << 1) | bits[i + j];
                    bytes.Add((byte)b);
                }
                c.Out.Write(Encoding.UTF8.GetString(bytes.ToArray()));
                c.Out.WriteLine("");
                return 0;
            }
            var raw = Encoding.UTF8.GetBytes(data);
            var sb = new StringBuilder();
            int idx = 0;
            while (idx < raw.Length)
            {
                int chunk = Math.Min(5, raw.Length - idx);
                ulong buf = 0; int count = 0;
                for (int i = 0; i < 5; i++)
                {
                    buf <<= 8;
                    if (i < chunk) { buf |= raw[idx + i]; count += 8; }
                }
                int chars = (count + 4) / 5;
                for (int i = 0; i < 8; i++)
                {
                    if (i < chars) sb.Append(B32[(int)((buf >> (35 - i * 5)) & 31)]);
                    else sb.Append('=');
                }
                idx += chunk;
            }
            c.Out.WriteLine(sb.ToString());
            return 0;
        }

        private static int Base64(Ctx c, string[] a)
        {
            bool dec = Flag(a, "-d");
            var files = Files(a);
            string data; int code;
            if (!Fs.ReadInputs(c, "base64", files, out data, out code)) return code;
            if (dec)
            {
                try
                {
                    var clean = new string(data.Where(x => !char.IsWhiteSpace(x)).ToArray());
                    var bytes = Convert.FromBase64String(clean);
                    c.Out.Write(Encoding.UTF8.GetString(bytes));
                    c.Out.WriteLine("");
                }
                catch (Exception e) { c.Err.WriteLine("base64: " + e.Message); return 1; }
            }
            else c.Out.WriteLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(data)));
            return 0;
        }

        // --- uuencode / uudecode ---
        private static char Uu(int b) { b &= 0x3F; return (char)(b == 0 ? 96 : b + 32); }

        private static int Uuencode(Ctx c, string[] a)
        {
            var files = Files(a);
            string data; int code;
            if (!Fs.ReadInputs(c, "uuencode", files, out data, out code)) return code;
            string name = files.Count > 0 ? Fs.BaseName(files[0]) : "stdin";
            var raw = Encoding.UTF8.GetBytes(data);
            c.Out.WriteLine("begin 644 " + name);
            for (int off = 0; off < raw.Length; off += 45)
            {
                int n = Math.Min(45, raw.Length - off);
                var sb = new StringBuilder();
                sb.Append(Uu(n));
                for (int i = 0; i < n; i += 3)
                {
                    int b0 = raw[off + i];
                    int b1 = i + 1 < n ? raw[off + i + 1] : 0;
                    int b2 = i + 2 < n ? raw[off + i + 2] : 0;
                    sb.Append(Uu(b0 >> 2));
                    sb.Append(Uu(((b0 & 3) << 4) | (b1 >> 4)));
                    sb.Append(Uu(((b1 & 15) << 2) | (b2 >> 6)));
                    sb.Append(Uu(b2 & 63));
                }
                c.Out.WriteLine(sb.ToString());
            }
            c.Out.WriteLine("`");
            c.Out.WriteLine("end");
            return 0;
        }

        private static int Uudecode(Ctx c, string[] a)
        {
            var files = Files(a);
            string data; int code;
            if (!Fs.ReadInputs(c, "uudecode", files, out data, out code)) return code;
            var lines = Fs.SplitLines(data);
            var outBytes = new List<byte>();
            bool inBody = false;
            foreach (var line in lines)
            {
                if (line.StartsWith("begin ")) { inBody = true; continue; }
                if (!inBody) continue;
                if (line == "end" || line == "`" || line.Length == 0) { if (line == "end") break; continue; }
                int n = (line[0] - 32) & 0x3F;
                if (n == 0) continue;
                int produced = 0;
                for (int i = 1; i + 3 < line.Length && produced < n; i += 4)
                {
                    int v0 = (line[i] - 32) & 0x3F, v1 = (line[i + 1] - 32) & 0x3F;
                    int v2 = (line[i + 2] - 32) & 0x3F, v3 = (line[i + 3] - 32) & 0x3F;
                    outBytes.Add((byte)((v0 << 2) | (v1 >> 4))); produced++;
                    if (produced < n) { outBytes.Add((byte)(((v1 & 15) << 4) | (v2 >> 2))); produced++; }
                    if (produced < n) { outBytes.Add((byte)(((v2 & 3) << 6) | v3)); produced++; }
                }
            }
            c.Out.Write(Encoding.UTF8.GetString(outBytes.ToArray()));
            c.Out.WriteLine("");
            return 0;
        }

        private static int Iconv(Ctx c, string[] a)
        {
            string from = "UTF-8", to = "UTF-8";
            var files = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "-f" && i + 1 < a.Length) { from = a[++i]; continue; }
                if (a[i] == "-t" && i + 1 < a.Length) { to = a[++i]; continue; }
                if (a[i] == "-l") { c.Out.WriteLine("UTF-8 UTF-16 ASCII GBK ISO-8859-1"); return 0; }
                if (a[i].Length > 0 && a[i][0] != '-') files.Add(a[i]);
            }
            string data; int code;
            if (!Fs.ReadInputs(c, "iconv", files, out data, out code)) return code;
            try
            {
                Encoding src, dst;
                try { src = Encoding.GetEncoding(from); } catch { src = Encoding.UTF8; }
                try { dst = Encoding.GetEncoding(to); } catch { dst = Encoding.UTF8; }
                var bytes = src.GetBytes(data);
                c.Out.Write(dst.GetString(bytes));
                c.Out.WriteLine("");
            }
            catch (Exception e) { c.Err.WriteLine("iconv: " + e.Message); return 1; }
            return 0;
        }
    }

    internal static class Keccak
    {
        private static readonly ulong[] RC =
        {
            0x0000000000000001UL,0x0000000000008082UL,0x800000000000808AUL,0x8000000080008000UL,
            0x000000000000808BUL,0x0000000080000001UL,0x8000000080008081UL,0x8000000000008009UL,
            0x000000000000008AUL,0x0000000000000088UL,0x0000000080008009UL,0x000000008000000AUL,
            0x000000008000808BUL,0x800000000000008BUL,0x8000000000008089UL,0x8000000000008003UL,
            0x8000000000008002UL,0x8000000000000080UL,0x000000000000800AUL,0x800000008000000AUL,
            0x8000000080008081UL,0x8000000000008080UL,0x0000000080000001UL,0x8000000080008008UL
        };
        private static readonly int[] R =
        {
            0,1,62,28,27, 36,44,6,55,20, 3,10,43,25,39, 41,45,15,21,8, 18,2,61,56,14
        };

        private static ulong Rol(ulong x, int n) { return n == 0 ? x : (x << n) | (x >> (64 - n)); }

        private static void Permute(ulong[] a)
        {
            var b = new ulong[25];
            var cc = new ulong[5];
            for (int round = 0; round < 24; round++)
            {
                for (int x = 0; x < 5; x++) cc[x] = a[x] ^ a[x + 5] ^ a[x + 10] ^ a[x + 15] ^ a[x + 20];
                for (int x = 0; x < 5; x++)
                {
                    ulong d = cc[(x + 4) % 5] ^ Rol(cc[(x + 1) % 5], 1);
                    for (int y = 0; y < 5; y++) a[x + 5 * y] ^= d;
                }
                for (int x = 0; x < 5; x++)
                    for (int y = 0; y < 5; y++)
                        b[y + 5 * ((2 * x + 3 * y) % 5)] = Rol(a[x + 5 * y], R[x + 5 * y]);
                for (int x = 0; x < 5; x++)
                    for (int y = 0; y < 5; y++)
                        a[x + 5 * y] = b[x + 5 * y] ^ ((~b[(x + 1) % 5 + 5 * y]) & b[(x + 2) % 5 + 5 * y]);
                a[0] ^= RC[round];
            }
        }

        internal static byte[] Hash(byte[] msg, int rate, int outLen)
        {
            int pad = rate - (msg.Length % rate);
            var m = new byte[msg.Length + pad];
            Array.Copy(msg, m, msg.Length);
            m[msg.Length] ^= 0x06;
            m[m.Length - 1] ^= 0x80;
            var a = new ulong[25];
            for (int off = 0; off < m.Length; off += rate)
            {
                for (int i = 0; i < rate / 8; i++)
                {
                    ulong v = 0;
                    for (int j = 0; j < 8; j++) v |= (ulong)m[off + i * 8 + j] << (8 * j);
                    a[i] ^= v;
                }
                Permute(a);
            }
            var outp = new byte[outLen];
            for (int i = 0; i < outLen; i++) outp[i] = (byte)(a[i / 8] >> (8 * (i % 8)));
            return outp;
        }
    }
}
