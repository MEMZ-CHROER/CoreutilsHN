using System;
using System.Collections.Generic;
using System.Text;
using Hacknet;

namespace Coreutils
{
    /// <summary>
    /// 权限位子系统：Hacknet 文件没有 mode/owner/group，
    /// 用 (Computer, 文件名全路径) 键的外部表模拟，惰性默认 644/755 + admin:admin。
    /// chmod/chown/chgrp 写表，ls -l / stat 读表；执行位影响 cd/运行。
    ///
    /// 持久化：权限变更实时落盘到该机文件树的 /sys/csel-perms.db（隐藏于 ls，随存档序列化），
    /// 读档后 Store 为空时从该文件惰性重建。文件不存在 = 无自定义权限 = 全默认。
    /// </summary>
    internal static class PermStore
    {
        internal sealed class Perm
        {
            internal string Owner = "admin";
            internal string Group = "admin";
            internal int Mode = 0644;      // 八进制语义：owner/group/other 各 rwx（低 9 位）
            internal int DirMode = -1;     // 目录本身权限（仅目录条目用）
            internal int Special;          // 特殊位：04000 suid / 02000 sgid / 01000 sticky（八进制值）
            internal char DeviceType;      // '\0' 普通，'c' 字符设备，'b' 块设备（chmp --create）
            internal int Major = -1;
            internal int Minor = -1;
        }

        private const string DbPath = "/.csel-perms.db";
        private const string DbMagic = "CSLP1";

        // 文件/目录 → 权限；键为 Folder 对象（目录自身）或 (Folder 父, 文件名)
        private static readonly Dictionary<Computer, Dictionary<string, Perm>> Store =
            new Dictionary<Computer, Dictionary<string, Perm>>();
        private static readonly object Sync = new object();

        private static string Key(FileEntry fe)
        {
            return "#" + RuntimeHelpersHash(fe);
        }

        private static string KeyDir(Folder f)
        {
            return "#" + RuntimeHelpersHash(f);
        }

        private static string RuntimeHelpersHash(object o)
        {
            return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o).ToString();
        }

        private static Dictionary<string, Perm> Map(Computer comp, bool create)
        {
            lock (Sync)
            {
                Dictionary<string, Perm> d;
                if (!Store.TryGetValue(comp, out d))
                {
                    if (!create) return null;
                    d = new Dictionary<string, Perm>();
                    Store[comp] = d;
                }
                return d;
            }
        }

        // ── 持久化 ───────────────────────────────────────────────

        /// <summary>写一条权限记录到 /sys/csel-perms.db（幂等全量重写，记录数很小）。</summary>
        private static void Persist(Computer comp)
        {
            try
            {
                var d = Map(comp, false);
                if (d == null || d.Count == 0) return;
                var sb = new StringBuilder();
                sb.Append(DbMagic).Append('\n');
                foreach (var kv in d)
                {
                    var p = kv.Value;
                    // 路径形式的记录（"/home/x/f"）落盘；对象哈希记录（"#"开头）由 SaveAll 转换后落盘
                    sb.Append(kv.Key).Append('\t')
                      .Append(p.Owner).Append('\t').Append(p.Group).Append('\t')
                      .Append(Convert.ToString(p.Mode, 8)).Append('\t')
                      .Append(p.DirMode >= 0 ? Convert.ToString(p.DirMode, 8) : "-").Append('\t')
                      .Append(Convert.ToString(p.Special, 8)).Append('\t')
                      .Append(p.DeviceType == '\0' ? "-" : p.DeviceType.ToString()).Append('\t')
                      .Append(p.Major).Append('\t').Append(p.Minor).Append('\n');
                }
                string data = sb.ToString();
                FsHidden.WriteHidden(comp, DbPath, data);
            }
            catch { }
        }

        /// <summary>读档后惰性重建：db 文件存在且 Store 为空 → 解析回内存。</summary>
        private static void EnsureLoaded(Computer comp)
        {
            var d = Map(comp, false);
            if (d != null && d.Count > 0) return;
            try
            {
                string data = FsHidden.ReadHidden(comp, DbPath);
                if (string.IsNullOrEmpty(data)) return;
                var fresh = new Dictionary<string, Perm>();
                var lines = Fs.SplitLines(data);
                if (lines.Length == 0 || lines[0] != DbMagic) return;
                for (int i = 1; i < lines.Length; i++)
                {
                    var parts = lines[i].Split('\t');
                    if (parts.Length < 9) continue;
                    if (!parts[0].StartsWith("/")) continue; // 只恢复路径记录
                    var p = new Perm
                    {
                        Owner = parts[1],
                        Group = parts[2],
                        Mode = SafeOctal(parts[3], 0644),
                        DirMode = parts[4] == "-" ? -1 : SafeOctal(parts[4], -1),
                        Special = SafeOctal(parts[5], 0),
                        DeviceType = parts[6] == "-" ? '\0' : parts[6][0],
                        Major = SafeInt(parts[7], -1),
                        Minor = SafeInt(parts[8], -1)
                    };
                    fresh[parts[0]] = p;
                }
                lock (Sync)
                {
                    Dictionary<string, Perm> cur;
                    if (!Store.TryGetValue(comp, out cur) || cur.Count == 0)
                        Store[comp] = fresh;
                }
            }
            catch { }
        }

        private static int SafeOctal(string s, int fallback)
        {
            try { return Convert.ToInt32(s, 8); } catch { return fallback; }
        }

        private static int SafeInt(string s, int fallback)
        {
            int v; return int.TryParse(s, out v) ? v : fallback;
        }

        /// <summary>把内存中的对象哈希键解析为路径键（持久化与恢复都需要）。</summary>
        internal static string PathOf(Computer comp, FileEntry fe)
        {
            // 在全树找该文件的父目录 → 绝对路径
            var root = comp.files.root;
            var acc = new List<string>();
            if (FindFilePath(root, fe, acc))
                return "/" + string.Join("/", acc.ToArray());
            return null;
        }

        internal static string PathOfDir(Computer comp, Folder f)
        {
            if (ReferenceEquals(f, comp.files.root)) return "/";
            var acc = new List<string>();
            if (FindDirPath(comp.files.root, f, acc))
                return "/" + string.Join("/", acc.ToArray());
            return null;
        }

        private static bool FindFilePath(Folder cur, FileEntry fe, List<string> acc)
        {
            for (int i = 0; i < cur.files.Count; i++)
            {
                if (ReferenceEquals(cur.files[i], fe))
                {
                    acc.Add(fe.name);
                    return true;
                }
            }
            for (int i = 0; i < cur.folders.Count; i++)
            {
                var sub = cur.folders[i];
                acc.Add(sub.name);
                if (FindFilePath(sub, fe, acc)) return true;
                acc.RemoveAt(acc.Count - 1);
            }
            return false;
        }

        private static bool FindDirPath(Folder cur, Folder target, List<string> acc)
        {
            for (int i = 0; i < cur.folders.Count; i++)
            {
                var sub = cur.folders[i];
                acc.Add(sub.name);
                if (ReferenceEquals(sub, target)) return true;
                if (FindDirPath(sub, target, acc)) return true;
                acc.RemoveAt(acc.Count - 1);
            }
            acc.RemoveAt(acc.Count - 1);
            return false;
        }

        /// <summary>取文件权限；不存在返回惰性默认（不写表）。读取前先尝试从 db 恢复。</summary>
        internal static Perm Get(Computer comp, FileEntry fe)
        {
            if (comp == null) return DefaultFor(fe);
            EnsureLoaded(comp);
            var d = Map(comp, false);
            if (d != null)
            {
                Perm p;
                lock (Sync) { if (d.TryGetValue(Key(fe), out p)) return p; }
            }
            return DefaultFor(fe);
        }

        internal static Perm GetDir(Computer comp, Folder f)
        {
            if (comp == null) return DefaultDir();
            EnsureLoaded(comp);
            var d = Map(comp, false);
            if (d != null)
            {
                Perm p;
                lock (Sync) { if (d.TryGetValue(KeyDir(f), out p)) return p; }
            }
            return DefaultDir();
        }

        internal static Perm Writable(Computer comp, FileEntry fe)
        {
            if (comp == null) return DefaultFor(fe);
            EnsureLoaded(comp);
            var d = Map(comp, true);
            Perm p;
            string key = Key(fe);
            lock (Sync)
            {
                if (!d.TryGetValue(key, out p)) { p = DefaultFor(fe); d[key] = p; }
            }
            return p;
        }

        internal static Perm WritableDir(Computer comp, Folder f)
        {
            if (comp == null) return DefaultDir();
            EnsureLoaded(comp);
            var d = Map(comp, true);
            Perm p;
            string key = KeyDir(f);
            lock (Sync)
            {
                if (!d.TryGetValue(key, out p)) { p = DefaultDir(); d[key] = p; }
            }
            return p;
        }

        /// <summary>权限值被外部修改后调用：转路径键 + 落盘。</summary>
        internal static void Commit(Computer comp, FileEntry fe, Perm p)
        {
            try
            {
                string path = PathOf(comp, fe);
                if (path == null) return;
                var d = Map(comp, true);
                lock (Sync) { d[path] = p; d.Remove(Key(fe)); }
                Persist(comp);
            }
            catch { }
        }

        internal static void CommitDir(Computer comp, Folder f, Perm p)
        {
            try
            {
                string path = PathOfDir(comp, f);
                if (path == null) return;
                var d = Map(comp, true);
                lock (Sync) { d[path] = p; d.Remove(KeyDir(f)); }
                Persist(comp);
            }
            catch { }
        }

        private static Perm DefaultFor(FileEntry fe)
        {
            var p = new Perm();
            return p;
        }

        private static Perm DefaultDir()
        {
            return new Perm { Mode = 0755, DirMode = 0755 };
        }

        internal static void RemoveFile(Computer comp, FileEntry fe)
        {
            try
            {
                string path = PathOf(comp, fe);
                if (path == null) return;
                var d = Map(comp, false);
                if (d == null) return;
                lock (Sync) { d.Remove(Key(fe)); d.Remove(path); }
                Persist(comp);
            }
            catch { }
        }

        internal static void RemoveDir(Computer comp, Folder f)
        {
            try
            {
                string path = PathOfDir(comp, f);
                if (path == null) return;
                var d = Map(comp, false);
                if (d == null) return;
                lock (Sync) { d.Remove(KeyDir(f)); d.Remove(path); }
                Persist(comp);
            }
            catch { }
        }

        /// <summary>FormatMode：0644 → "rw-r--r--"；含特殊位时输出 s/S/t/T（chmp 语义）。</summary>
        internal static string FormatMode(int mode, int special = 0)
        {
            var sb = new StringBuilder(9);
            for (int shift = 6; shift >= 0; shift -= 3)
            {
                int bits = (mode >> shift) & 7;
                sb.Append((bits & 4) != 0 ? 'r' : '-');
                sb.Append((bits & 2) != 0 ? 'w' : '-');
                if (shift == 6)
                {
                    if ((special & 04000) != 0) sb.Append((bits & 1) != 0 ? 's' : 'S');
                    else sb.Append((bits & 1) != 0 ? 'x' : '-');
                }
                else if (shift == 3)
                {
                    if ((special & 02000) != 0) sb.Append((bits & 1) != 0 ? 's' : 'S');
                    else sb.Append((bits & 1) != 0 ? 'x' : '-');
                }
                else
                {
                    if ((special & 01000) != 0) sb.Append((bits & 1) != 0 ? 't' : 'T');
                    else sb.Append((bits & 1) != 0 ? 'x' : '-');
                }
            }
            return sb.ToString();
        }

        /// <summary>符号模式解析："u+x,g-w,o=r" → 应用到 mode；返回是否成功。</summary>
        internal static bool ApplySymbolic(string spec, ref int mode)
        {
            int i = 0;
            while (i < spec.Length)
            {
                int who = 0; // 1=u 2=g 4=o
                bool anyWho = false;
                while (i < spec.Length && "ugo".IndexOf(spec[i]) >= 0)
                {
                    if (spec[i] == 'u') who |= 1;
                    else if (spec[i] == 'g') who |= 2;
                    else who |= 4;
                    i++; anyWho = true;
                }
                if (!anyWho) who = 7;
                while (i < spec.Length && "+-=".IndexOf(spec[i]) >= 0)
                {
                    char op = spec[i]; i++;
                    int bits = 0;
                    while (i < spec.Length && "rwx".IndexOf(spec[i]) >= 0)
                    {
                        if (spec[i] == 'r') bits |= 4;
                        else if (spec[i] == 'w') bits |= 2;
                        else bits |= 1;
                        i++;
                    }
                    for (int sh = 0; sh < 3; sh++)
                    {
                        if ((who & (1 << (2 - sh))) == 0) continue;
                        int mask = bits << ((2 - sh) * 3);
                        int baseM = mode & (7 << ((2 - sh) * 3));
                        if (op == '+') mode = (mode & ~(7 << ((2 - sh) * 3))) | baseM | mask;
                        else if (op == '-') mode = mode & ~mask;
                        else mode = (mode & ~(7 << ((2 - sh) * 3))) | mask;
                    }
                }
                if (i < spec.Length && spec[i] == ',') { i++; continue; }
                if (i < spec.Length && "+-=".IndexOf(spec[i]) < 0 && "ugo".IndexOf(spec[i]) < 0) return false;
                if (i >= spec.Length) break;
                if (i < spec.Length && spec[i] == ',') continue;
                // 防御：无法前进则失败
                if (i < spec.Length && "+-=".IndexOf(spec[i]) < 0 && "ugo".IndexOf(spec[i]) < 0) return false;
            }
            return true;
        }

        // ── 会话 umask（per OS）───────────────────────────────────
        private static readonly Dictionary<OS, int> Umask = new Dictionary<OS, int>();
        private static readonly object UmaskSync = new object();

        internal static int GetUmask(OS os)
        {
            lock (UmaskSync)
            {
                int v;
                return Umask.TryGetValue(os, out v) ? v : 022;
            }
        }

        internal static void SetUmask(OS os, int value)
        {
            lock (UmaskSync) { Umask[os] = value & 0777; }
        }

        /// <summary>新建文件/目录时应用 umask 的默认模式。</summary>
        internal static int ApplyUmask(int mode, OS os)
        {
            int um = GetUmask(os);
            return mode & ~um;
        }

        // ── 权限检查 ─────────────────────────────────────────────
        private static int BitsFor(int mode, string user, Perm p)
        {
            if (user == p.Owner) return (mode >> 6) & 7;
            if (user == p.Group) return (mode >> 3) & 7;
            return mode & 7;
        }

        /// <summary>当前用户对文件是否有指定权限（r=4 w=2 x=1）。</summary>
        internal static bool Can(Computer comp, FileEntry fe, string who, int bit)
        {
            var p = Get(comp, fe);
            return (BitsFor(p.Mode, who, p) & bit) != 0;
        }

        internal static bool CanDir(Computer comp, Folder f, string who, int bit)
        {
            var p = GetDir(comp, f);
            int mode = p.DirMode >= 0 ? p.DirMode : p.Mode;
            return (BitsFor(mode, who, p) & bit) != 0;
        }
    }

    /// <summary>
    /// 隐藏文件读写：写 /.csel-perms.db 这类"元数据文件"。
    /// 位于目标机文件树根（随存档持久化、联机存档共享），但被 ls/find/du/glob 全部过滤，
    /// rm 也拒绝删除 —— 对没装 CoreutilsHN 的玩家完全不可见，游戏原貌零污染（不新增任何文件夹）。
    /// </summary>
    internal static class FsHidden
    {
        /// <summary>带隐藏标记的元数据文件名（以 .csel- 开头）。</summary>
        internal static bool IsHidden(FileEntry fe)
        {
            return fe != null && fe.name != null && fe.name.StartsWith(".csel-", StringComparison.Ordinal);
        }

        internal static FileEntry EnsureFile(Computer comp, string path, out Folder dir)
        {
            dir = null;
            if (comp == null) return null;
            string name = Fs.BaseName(path);
            string d = Fs.DirName(path);
            var parent = Fs.ResolveDirOn(comp, d == "." || d == "/" ? "/" : d);
            if (parent == null)
            {
                // 逐级创建缺失目录（当前约定路径全在根，正常不会走到）
                var parts = d.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
                Folder cur = comp.files.root;
                foreach (var part in parts)
                {
                    var sub = cur.searchForFolder(part);
                    if (sub == null) { sub = new Folder(part); cur.folders.Add(sub); }
                    cur = sub;
                }
                parent = cur;
            }
            dir = parent;
            var exist = parent.searchForFile(name);
            if (exist != null) return exist;
            var fe = new FileEntry("", name);
            parent.files.Add(fe);
            return fe;
        }

        internal static void WriteHidden(Computer comp, string path, string data)
        {
            Folder dir;
            var fe = EnsureFile(comp, path, out dir);
            if (fe != null) fe.data = data;
        }

        internal static string ReadHidden(Computer comp, string path)
        {
            if (comp == null) return null;
            string name = Fs.BaseName(path);
            string d = Fs.DirName(path);
            var parent = Fs.ResolveDirOn(comp, d == "." || d == "/" ? "/" : d);
            if (parent == null) return null;
            var fe = parent.searchForFile(name);
            return fe != null ? fe.data : null;
        }
    }
}
