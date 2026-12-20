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
    /// 键用"从根的索引链"定位（文件夹改名/移动后依然有效）。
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

        /// <summary>取文件权限；不存在返回惰性默认（不写表）。</summary>
        internal static Perm Get(Computer comp, FileEntry fe)
        {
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
            var d = Map(comp, true);
            Perm p;
            lock (Sync)
            {
                if (!d.TryGetValue(Key(fe), out p)) { p = DefaultFor(fe); d[Key(fe)] = p; }
            }
            return p;
        }

        internal static Perm WritableDir(Computer comp, Folder f)
        {
            var d = Map(comp, true);
            Perm p;
            lock (Sync)
            {
                if (!d.TryGetValue(KeyDir(f), out p)) { p = DefaultDir(); d[KeyDir(f)] = p; }
            }
            return p;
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

        internal static void RemoveFile(FileEntry fe)
        {
            RemoveKey(Key(fe));
        }

        internal static void RemoveDir(Folder f)
        {
            RemoveKey(KeyDir(f));
        }

        private static void RemoveKey(string key)
        {
            lock (Sync)
            {
                foreach (var kv in Store)
                    kv.Value.Remove(key);
            }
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
        {            int i = 0;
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
}
