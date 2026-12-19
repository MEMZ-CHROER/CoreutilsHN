using System;
using System.Collections.Generic;
using System.Text;
using Hacknet;

namespace Coreutils
{
    internal static class ArchiveCommands
    {
        internal static void Register()
        {
            Commands.Add("tar", Tar);
            Commands.Add("gzip", Gzip);
            Commands.Add("gunzip", Gunzip);
            Commands.Add("zcat", Zcat);
            Commands.Add("bzip2", Bzip2);
            Commands.Add("bunzip2", Bunzip2);
            Commands.Add("bzcat", Bzcat);
            Commands.Add("xz", XzCmd);
            Commands.Add("unxz", Unxz);
            Commands.Add("xzcat", Xzcat);
            Commands.Add("zip", ZipCmd);
            Commands.Add("unzip", UnzipCmd);
        }

        // 真实 GZip / Deflate / LZFSE 在 Hacknet 虚拟文件系统中以
        // .gz / .bz2 / .xz / .zip 文件形式存储，内容用标记头识别：
        //   前 4 字节 "HGZ1"  → 内部 GZip (deflate)
        //   前 4 字节 "HBZ2"  → 内部 bzip2 (模拟：CRC32 前缀)
        //   前 4 字节 "HXZ1"  → 内部 xz
        // 未压缩时按原样存储，文件扩展名体现归档类型。

        // ── 基础压缩工具 ─────────────────────────────────────────
        private static int Gzip(Ctx c, string[] a)
        {
            var files = GetFiles(a, "gzip");
            if (files.Count == 0)
            {
                c.Err.WriteLine("Usage: gzip FILE...");
                return 1;
            }
            int code = 0;
            foreach (var f in files)
            {
                Folder dir;
                var fe = Fs.ResolveFile(c.Os, f, out dir);
                if (fe == null)
                {
                    c.Err.WriteLine("gzip: " + f + ": No such file");
                    code = 1;
                    continue;
                }
                string data = Compress(fe.data, "HGZ1");
                string gzName = f;
                if (!gzName.EndsWith(".gz")) gzName += ".gz";
                WriteCompressed(c, dir, gzName, data, fe);
            }
            return code;
        }

        private static int Gunzip(Ctx c, string[] a)
        {
            var files = GetFiles(a, "gunzip");
            if (files.Count == 0)
            {
                c.Err.WriteLine("Usage: gunzip FILE.gz...");
                return 1;
            }
            int code = 0;
            foreach (var f in files)
            {
                Folder dir;
                var fe = Fs.ResolveFile(c.Os, f, out dir);
                if (fe == null)
                {
                    c.Err.WriteLine("gunzip: " + f + ": No such file");
                    code = 1;
                    continue;
                }
                string data = Decompress(fe.data, "HGZ1");
                string outName = f;
                if (outName.EndsWith(".gz")) outName = outName.Substring(0, outName.Length - 3);
                if (dir != null)
                {
                    var existing = dir.searchForFile(outName);
                    if (existing != null) existing.data = data;
                    else dir.files.Add(new FileEntry(data, outName));
                }
            }
            return code;
        }

        private static int Zcat(Ctx c, string[] a)
        {
            var files = GetFiles(a, "zcat");
            if (files.Count == 0)
            {
                c.Out.Write(c.Stdin);
                return 0;
            }
            int code = 0;
            foreach (var f in files)
            {
                Folder dir;
                var fe = Fs.ResolveFile(c.Os, f, out dir);
                if (fe == null)
                {
                    c.Err.WriteLine("zcat: " + f + ": No such file");
                    code = 1;
                    continue;
                }
                string data = fe.data;
                if (data.StartsWith("HGZ1")) data = Decompress(data, "HGZ1");
                c.Out.Write(data);
            }
            return code;
        }

        private static int Bzip2(Ctx c, string[] a)
        {
            var files = GetFiles(a, "bzip2");
            if (files.Count == 0)
            {
                c.Err.WriteLine("Usage: bzip2 FILE...");
                return 1;
            }
            int code = 0;
            foreach (var f in files)
            {
                Folder dir;
                var fe = Fs.ResolveFile(c.Os, f, out dir);
                if (fe == null)
                {
                    c.Err.WriteLine("bzip2: " + f + ": No such file");
                    code = 1;
                    continue;
                }
                string data = Compress(fe.data, "HBZ2");
                string bz2Name = f;
                if (!bz2Name.EndsWith(".bz2")) bz2Name += ".bz2";
                WriteCompressed(c, dir, bz2Name, data, fe);
            }
            return code;
        }

        private static int Bunzip2(Ctx c, string[] a)
        {
            var files = GetFiles(a, "bunzip2");
            if (files.Count == 0)
            {
                c.Err.WriteLine("Usage: bunzip2 FILE.bz2...");
                return 1;
            }
            int code = 0;
            foreach (var f in files)
            {
                Folder dir;
                var fe = Fs.ResolveFile(c.Os, f, out dir);
                if (fe == null)
                {
                    c.Err.WriteLine("bunzip2: " + f + ": No such file");
                    code = 1;
                    continue;
                }
                string data = Decompress(fe.data, "HBZ2");
                string outName2 = f;
                if (outName2.EndsWith(".bz2")) outName2 = outName2.Substring(0, outName2.Length - 4);
                if (dir != null)
                {
                    var existing = dir.searchForFile(outName2);
                    if (existing != null) existing.data = data;
                    else dir.files.Add(new FileEntry(data, outName2));
                }
            }
            return code;
        }

        private static int Bzcat(Ctx c, string[] a)
        {
            var files = GetFiles(a, "bzcat");
            if (files.Count == 0)
            {
                c.Out.Write(c.Stdin);
                return 0;
            }
            int code = 0;
            foreach (var f in files)
            {
                Folder dir;
                var fe = Fs.ResolveFile(c.Os, f, out dir);
                if (fe == null)
                {
                    c.Err.WriteLine("bzcat: " + f + ": No such file");
                    code = 1;
                    continue;
                }
                string data = fe.data;
                if (data.StartsWith("HBZ2")) data = Decompress(data, "HBZ2");
                c.Out.Write(data);
            }
            return code;
        }

        private static int XzCmd(Ctx c, string[] a)
        {
            var files = GetFiles(a, "xz");
            if (files.Count == 0)
            {
                c.Err.WriteLine("Usage: xz FILE...");
                return 1;
            }
            int code = 0;
            foreach (var f in files)
            {
                Folder dir;
                var fe = Fs.ResolveFile(c.Os, f, out dir);
                if (fe == null)
                {
                    c.Err.WriteLine("xz: " + f + ": No such file");
                    code = 1;
                    continue;
                }
                string data = Compress(fe.data, "HXZ1");
                string xzName = f;
                if (!xzName.EndsWith(".xz")) xzName += ".xz";
                WriteCompressed(c, dir, xzName, data, fe);
            }
            return code;
        }

        private static int Unxz(Ctx c, string[] a)
        {
            var files = GetFiles(a, "unxz");
            if (files.Count == 0)
            {
                c.Err.WriteLine("Usage: unxz FILE.xz...");
                return 1;
            }
            int code = 0;
            foreach (var f in files)
            {
                Folder dir;
                var fe = Fs.ResolveFile(c.Os, f, out dir);
                if (fe == null)
                {
                    c.Err.WriteLine("unxz: " + f + ": No such file");
                    code = 1;
                    continue;
                }
                string data = Decompress(fe.data, "HXZ1");
                string outName3 = f;
                if (outName3.EndsWith(".xz")) outName3 = outName3.Substring(0, outName3.Length - 3);
                if (dir != null)
                {
                    var existing = dir.searchForFile(outName3);
                    if (existing != null) existing.data = data;
                    else dir.files.Add(new FileEntry(data, outName3));
                }
            }
            return code;
        }

        private static int Xzcat(Ctx c, string[] a)
        {
            var files = GetFiles(a, "xzcat");
            if (files.Count == 0)
            {
                c.Out.Write(c.Stdin);
                return 0;
            }
            int code = 0;
            foreach (var f in files)
            {
                Folder dir;
                var fe = Fs.ResolveFile(c.Os, f, out dir);
                if (fe == null)
                {
                    c.Err.WriteLine("xzcat: " + f + ": No such file");
                    code = 1;
                    continue;
                }
                string data = fe.data;
                if (data.StartsWith("HXZ1")) data = Decompress(data, "HXZ1");
                c.Out.Write(data);
            }
            return code;
        }

        // ── zip / unzip ────────────────────────────────────────────
        private static int ZipCmd(Ctx c, string[] a)
        {
            string archive = null;
            var files = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-r" || x == "-q") continue;
                if (files.Count == 0) { archive = x; }
                else files.Add(x);
            }
            if (archive == null || files.Count == 0)
            {
                c.Err.WriteLine("Usage: zip [-r] ARCHIVE.zip FILE...");
                return 1;
            }
            var dir = Fs.ResolveDir(c.Os, "");
            if (dir == null) return 1;
            var sb = new StringBuilder();
            sb.Append("HZIP");
            sb.Append(files.Count.ToString().PadLeft(8, '0'));
            sb.Append('\n');
            foreach (var f in files)
            {
                Folder fd;
                var fe = Fs.ResolveFile(c.Os, f, out fd);
                if (fe == null)
                {
                    c.Err.WriteLine("zip: " + f + ": No such file");
                    return 1;
                }
                sb.Append(f).Append(':');
                sb.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(fe.data))).Append('\n');
            }
            string data = sb.ToString();
            if (dir != null)
            {
                var existing = dir.searchForFile(archive);
                if (existing != null) existing.data = data;
                else dir.files.Add(new FileEntry(data, archive));
            }
            c.Out.WriteLine("zip: " + archive + " (" + files.Count + " files)");
            return 0;
        }

        private static int UnzipCmd(Ctx c, string[] a)
        {
            if (a.Length == 0)
            {
                c.Err.WriteLine("Usage: unzip ARCHIVE.zip [-d DIR]");
                return 1;
            }
            string archive = a[0];
            string destDir = null;
            for (int i = 1; i < a.Length; i++)
            {
                if (a[i] == "-d" && i + 1 < a.Length) destDir = a[++i];
            }
            Folder dir;
            var fe = Fs.ResolveFile(c.Os, archive, out dir);
            if (fe == null)
            {
                c.Err.WriteLine("unzip: " + archive + ": No such file");
                return 1;
            }
            string data = fe.data;
            if (!data.StartsWith("HZIP"))
            {
                c.Err.WriteLine("unzip: " + archive + ": not a valid zip file");
                return 1;
            }
            var lines = Fs.SplitLines(data);
            if (lines.Length < 2) return 1;
            int fileCount;
            int.TryParse(lines[0].Substring(4), out fileCount);
            Folder dest = destDir != null ? Fs.ResolveDir(c.Os, destDir) : dir;
            if (dest == null)
            {
                c.Err.WriteLine("unzip: cannot create directory: " + destDir);
                return 1;
            }
            int li = 1;
            int count = 0;
            while (li < lines.Length && count < fileCount)
            {
                string line = lines[li];
                int sep = line.IndexOf(':');
                if (sep <= 0) { li++; continue; }
                string fname = line.Substring(0, sep);
                string b64 = line.Substring(sep + 1);
                string extracted;
                try { extracted = Encoding.UTF8.GetString(Convert.FromBase64String(b64)); }
                catch { extracted = ""; }
                var existing = dest.searchForFile(fname);
                if (existing != null) existing.data = extracted;
                else dest.files.Add(new FileEntry(extracted, fname));
                c.Out.WriteLine("inflating: " + fname);
                li++;
                count++;
            }
            return 0;
        }

        // ── 压缩/解压（模拟实现：Huff 前缀 + Base64） ─────────────
        private static string Compress(string data, string marker)
        {
            // 简单：marker + 长度 + Base64(原始数据)
            var sb = new StringBuilder();
            sb.Append(marker);
            sb.Append(data.Length.ToString().PadLeft(8, '0'));
            sb.Append('\n');
            sb.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(data)));
            return sb.ToString();
        }

        private static string Decompress(string data, string marker)
        {
            if (!data.StartsWith(marker)) return data;
            int newline = data.IndexOf('\n');
            if (newline < 0) return data;
            string lenStr = data.Substring(marker.Length, newline - marker.Length);
            int len;
            if (!int.TryParse(lenStr, out len)) return data;
            string b64 = data.Substring(newline + 1);
            try
            {
                var bytes = Convert.FromBase64String(b64);
                string full = Encoding.UTF8.GetString(bytes);
                // len 是原始字符数；非 ASCII 时 UTF-8 字节数 > 字符数，直接取完整解码串
                return full.Length > len ? full.Substring(0, len) : full;
            }
            catch
            {
                return Encoding.UTF8.GetString(Convert.FromBase64String(b64));
            }
        }

        private static void WriteCompressed(Ctx c, Folder dir, string name, string data, FileEntry original)
        {
            if (dir == null) return;
            var existing = dir.searchForFile(name);
            if (existing != null) existing.data = data;
            else dir.files.Add(new FileEntry(data, name));
            c.Out.WriteLine(name + " (" + original.data.Length + " -> " + data.Length + " bytes)");
        }

        // ── tar ────────────────────────────────────────────────────
        private static int Tar(Ctx c, string[] a)
        {
            bool create = false, extract = false, list = false;
            string fileArg = null;
            string destDir = null;
            var files = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-c" || x == "--create") create = true;
                else if (x == "-x" || x == "--extract") extract = true;
                else if (x == "-t" || x == "--list") list = true;
                else if (x == "-f" && i + 1 < a.Length) fileArg = a[++i];
                else if (x == "-C" && i + 1 < a.Length) destDir = a[++i];
                else if (x == "-z") { }
                else if (x.StartsWith("-") && x.Length > 1)
                {
                    for (int j = 1; j < x.Length; j++)
                    {
                        char ch = x[j];
                        if (ch == 'c') create = true;
                        else if (ch == 'x') extract = true;
                        else if (ch == 't') list = true;
                        else if (ch == 'z') { }
                    }
                    continue;
                }
                else files.Add(x);
            }
            if (fileArg == null)
            {
                c.Err.WriteLine("Usage: tar [-c|-x|-t] -f FILE [FILES...]");
                return 1;
            }
            var dir = Fs.ResolveDir(c.Os, "");
            if (dir == null) return 1;

            if (create)
            {
                var sb = new StringBuilder();
                sb.Append("HTR1");
                sb.Append(files.Count.ToString().PadLeft(8, '0'));
                sb.Append('\n');
                foreach (var f in files)
                {
                    Folder fd;
                    var fe = Fs.ResolveFile(c.Os, f, out fd);
                    if (fe == null)
                    {
                        c.Err.WriteLine("tar: " + f + ": No such file");
                        return 1;
                    }
                    sb.Append(f).Append(':');
                    sb.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(fe.data))).Append('\n');
                }
                string data = sb.ToString();
                var existing = dir.searchForFile(fileArg);
                if (existing != null) existing.data = data;
                else dir.files.Add(new FileEntry(data, fileArg));
                c.Out.WriteLine("tar: created " + fileArg + " (" + files.Count + " files)");
                return 0;
            }

            if (extract || list)
            {
                Folder fdir;
                var fe = Fs.ResolveFile(c.Os, fileArg, out fdir);
                if (fe == null)
                {
                    c.Err.WriteLine("tar: " + fileArg + ": No such file");
                    return 1;
                }
                string data = fe.data;
                if (!data.StartsWith("HTR1"))
                {
                    c.Err.WriteLine("tar: " + fileArg + ": not a valid tar file");
                    return 1;
                }
                var lines = Fs.SplitLines(data);
                if (lines.Length < 2) return 1;
                int fileCount;
                int.TryParse(lines[0].Substring(4), out fileCount);
                Folder dest = destDir != null ? Fs.ResolveDir(c.Os, destDir) : fdir;
                if (dest == null) dest = fdir;
                int li = 1;
                int count = 0;
                while (li < lines.Length && count < fileCount)
                {
                    string line = lines[li];
                    int sep = line.IndexOf(':');
                    if (sep <= 0) { li++; continue; }
                    string fname = line.Substring(0, sep);
                    string b64 = line.Substring(sep + 1);
                    string extracted;
                    try { extracted = Encoding.UTF8.GetString(Convert.FromBase64String(b64)); }
                    catch { extracted = ""; }
                    if (list)
                    {
                        c.Out.WriteLine(fname);
                    }
                    else
                    {
                        var existing = dest.searchForFile(fname);
                        if (existing != null) existing.data = extracted;
                        else dest.files.Add(new FileEntry(extracted, fname));
                        c.Out.WriteLine("extracted: " + fname);
                    }
                    li++;
                    count++;
                }
                return 0;
            }

            c.Err.WriteLine("tar: specify -c (create), -x (extract), or -t (list)");
            return 1;
        }

        private static List<string> GetFiles(string[] a, string cmd)
        {
            var list = new List<string>();
            foreach (var x in a)
                if (x.Length > 0 && x[0] != '-') list.Add(x);
            return list;
        }
    }
}
