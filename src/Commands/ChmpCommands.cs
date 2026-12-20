using System;
using System.Collections.Generic;
using System.Text;
using Hacknet;

namespace Coreutils
{
    /// <summary>
    /// chmp —— chmod 增强工具（移植自 main.c）：
    ///   符号模式（十字符，含类型前缀）：-rwxr-x--x / drwx--x--t / crw-rw-rw-
    ///   八进制模式：755 / 777 / 644 / 1777（含特殊位 4xxx/2xxx/1xxx）
    ///   追加模式：+rwx-------（按位或，--append 显式开启）
    ///   减法模式：-7133（逐组八进制减法，负数归零）
    ///   --copy DST：把模式应用到 TARGET 的现有权限后写到 DST（TARGET 本身不变）
    ///   --create -c "M,N" / -b "M,N"：模拟 mknod 创建设备节点记录
    /// 特殊位：s/S（suid/sgid）、t/T（sticky），存储在 PermStore.Perm.Special。
    /// </summary>
    internal static class ChmpCommands
    {
        internal static void Register()
        {
            Commands.Add("chmp", Chmp);
        }

        private const string Usage =
            "Usage: chmp <mode> <target> [options]\n" +
            "\n" +
            "Mode formats:\n" +
            "  Symbolic:  <type><perms>  e.g. -rwxr-x--x  drwx--x--t  crw-rw-rw-\n" +
            "  Octal:     <number>       e.g. 755  777  644  1777\n" +
            "  Append:    <+perms>        e.g. +rw-------  (use --append flag)\n" +
            "  Remove:    <-perms>        e.g. -7133  (octal subtraction)\n" +
            "\n" +
            "Options:\n" +
            "  --append       Add permissions to existing (symbolic mode only)\n" +
            "  --copy <src>   Copy permissions from <src> to <target>\n" +
            "  --create       Create device node (requires -c or -b and dev numbers)\n" +
            "  -c '<major>,<minor>'   Character device number (with --create)\n" +
            "  -b '<major>,<minor>'   Block device number (with --create)\n";

        private enum ModeType { Symbolic, Octal, Append, Remove }

        private sealed class PermConfig
        {
            internal ModeType Mtype;
            internal bool HasType;
            internal char Ftype;
            internal int Perm;      // 低 9 位
            internal int Special;   // 04000/02000/01000
            internal int Clear;     // 符号模式中 S/T 显式关闭的位
            internal string RawOctal; // 八进制原始串（判断减法是否带第 4 位）
        }

        private static bool IsPermChar(char ch)
        {
            return ch == 'r' || ch == 'w' || ch == 'x' || ch == 's' || ch == 't';
        }

        private static bool IsTypeChar(char ch)
        {
            return ch == 'd' || ch == 'c' || ch == 'b' || ch == 'l' || ch == '-';
        }

        /// <summary>解析 9 字符权限核心（rwxrwxrwx，含 s/S/t/T）。</summary>
        private static bool ParseSymbolicCore(string s, int start, PermConfig cfg, out string err)
        {
            err = null;
            if (s.Length - start != 9)
            {
                err = "symbolic mode must have exactly 9 permission chars";
                return false;
            }
            int[] shifts = { 6, 3, 0 };
            for (int i = 0; i < 3; i++)
            {
                char c0 = s[start + i * 3], c1 = s[start + i * 3 + 1], c2 = s[start + i * 3 + 2];
                if (!(c0 == 'r' || c0 == 'w' || c0 == 'x' || c0 == 's' || c0 == 't' || c0 == '-'))
                { err = "invalid permission char '" + c0 + "'"; return false; }
                if (!(c1 == 'r' || c1 == 'w' || c1 == 'x' || c1 == 's' || c1 == 't' || c1 == '-'))
                { err = "invalid permission char '" + c1 + "'"; return false; }
                cfg.Perm |= (Rw(c0) ? 4 : 0) << shifts[i];
                cfg.Perm |= (Rw(c1) ? 2 : 0) << shifts[i];
                bool isExec = c2 == 'x' || c2 == 's' || c2 == 't';
                if (isExec) cfg.Perm |= 1 << shifts[i];
                if (i == 0)
                {
                    if (c2 == 's') cfg.Special |= 04000;
                    else if (c2 == 'S') cfg.Clear |= 04000; // S = 显式关闭 suid
                }
                else if (i == 1)
                {
                    if (c2 == 's') cfg.Special |= 02000;
                    else if (c2 == 'S') cfg.Clear |= 02000; // S = 显式关闭 sgid
                }
                else
                {
                    if (c2 == 't') cfg.Special |= 01000;
                    else if (c2 == 'T') cfg.Clear |= 01000; // T = 显式关闭 sticky
                }
            }
            return true;
        }

        private static bool Rw(char ch)
        {
            return ch == 'r' || ch == 'w';
        }

        private static bool ParseMode(string s, PermConfig cfg, out string err)
        {
            err = null;
            if (string.IsNullOrEmpty(s)) { err = "empty mode string"; return false; }

            if (s[0] == '+')
            {
                cfg.Mtype = ModeType.Append;
                int p = 1;
                if (p < s.Length && IsTypeChar(s[p]) && s[p] != '-')
                {
                    cfg.Ftype = s[p]; cfg.HasType = true; p++;
                }
                return ParseSymbolicCore(s, p, cfg, out err);
            }

            if (s[0] == '-')
            {
                bool restDigits = s.Length >= 2;
                for (int i = 1; i < s.Length; i++)
                {
                    if (s[i] < '0' || s[i] > '7') { restDigits = false; break; }
                }
                if (restDigits)
                {
                    cfg.Mtype = ModeType.Remove;
                    cfg.RawOctal = s.Substring(1);
                    try { cfg.Perm = Convert.ToInt32(s.Substring(1), 8) & 0777; }
                    catch { err = "invalid octal mode '" + s + "'"; return false; }
                    // 八进制减法带第 4 位时也减特殊位（-7777 全清）
                    cfg.Special = ParseSpecialOctal(s.Substring(1));
                    return true;
                }
                // 十字符符号模式（类型为 '-'）
                cfg.Mtype = ModeType.Symbolic;
                cfg.Ftype = '-';
                cfg.HasType = true;
                if (s.Length != 10) { err = "symbolic mode must be 10 chars"; return false; }
                return ParseSymbolicCore(s, 1, cfg, out err);
            }

            if (s[0] >= '0' && s[0] <= '7')
            {
                cfg.Mtype = ModeType.Octal;
                for (int i = 0; i < s.Length; i++)
                    if (s[i] < '0' || s[i] > '7') { err = "invalid octal mode '" + s + "'"; return false; }
                if (s.Length > 4) { err = "invalid octal mode '" + s + "'"; return false; }
                cfg.RawOctal = s;
                try { cfg.Perm = Convert.ToInt32(s, 8) & 0777; }
                catch { err = "invalid octal mode '" + s + "'"; return false; }
                cfg.Special = ParseSpecialOctal(s);
                return true;
            }

            if (IsTypeChar(s[0]) && s[0] != '-')
            {
                cfg.Mtype = ModeType.Symbolic;
                cfg.Ftype = s[0];
                cfg.HasType = true;
                if (s.Length != 10) { err = "symbolic mode must be 10 chars"; return false; }
                return ParseSymbolicCore(s, 1, cfg, out err);
            }

            err = "unknown mode format '" + s + "'";
            return false;
        }

        /// <summary>从最多 4 位八进制串取特殊位（最高位：4=suid 2=sgid 1=sticky）。</summary>
        private static int ParseSpecialOctal(string oct)
        {
            if (oct.Length < 4) return 0;
            char top = oct[0];
            switch (top)
            {
                case '4': return 04000;
                case '2': return 02000;
                case '1': return 01000;
                case '7': return 04000 | 02000 | 01000;
                case '6': return 04000 | 02000;
                case '5': return 04000 | 01000;
                case '3': return 02000 | 01000;
                default: return 0;
            }
        }

        /// <summary>输出 "-rwxr-x--x" 形式（含类型字符）。</summary>
        private static string FormatFull(char type, int mode, int special)
        {
            char t = type == '\0' ? '-' : type;
            return t + PermStore.FormatMode(mode, special);
        }

        private static int Chmp(Ctx c, string[] a)
        {
            if (a.Length < 2)
            {
                c.Err.Write(Usage);
                return 1;
            }
            string modeStr = a[0];
            string target = a[1];
            bool append = false, create = false;
            string copyDst = null;
            int major = -1, minor = -1;
            char devKind = '\0';
            for (int i = 2; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "--append") append = true;
                else if (x == "--copy")
                {
                    if (i + 1 >= a.Length) { c.Err.WriteLine("Error: --copy requires a destination path"); return 1; }
                    copyDst = a[++i];
                }
                else if (x == "--create") create = true;
                else if (x == "-c" || x == "-b")
                {
                    if (i + 1 >= a.Length) { c.Err.WriteLine("Error: " + x + " requires device number argument"); return 1; }
                    devKind = x[1];
                    var parts = a[++i].Split(',');
                    if (parts.Length != 2 || !int.TryParse(parts[0], out major) || !int.TryParse(parts[1], out minor))
                    {
                        c.Err.WriteLine("Error: invalid device number '" + a[i] + "'");
                        return 1;
                    }
                }
                else if (x == "--help" || x == "-h") { c.Out.Write(Usage); return 0; }
                else
                {
                    c.Err.WriteLine("Error: unknown option '" + x + "'");
                    c.Err.Write(Usage);
                    return 1;
                }
            }

            var cfg = new PermConfig();
            string perr;
            if (!ParseMode(modeStr, cfg, out perr))
            {
                c.Err.WriteLine("Error: " + perr);
                return 1;
            }

            var comp = c.Target;
            string user = comp.currentUser.name ?? "admin";
            var osRef = c.Os;

            // --create：模拟 mknod（Hacknet 无真实设备节点，记录类型与主次设备号）
            if (create)
            {
                if (major < 0 || minor < 0)
                {
                    c.Err.WriteLine("Error: --create requires -c or -b with major,minor");
                    return 1;
                }
                if (!Fs.CanWrite(c.Os))
                {
                    c.Err.WriteLine("Error: mknod('" + target + "') failed: Permission denied");
                    Dmesg.LogDeny(c.Os, "mknod", target);
                    return 1;
                }
                Folder dir;
                var fe = Fs.ResolveFile(c.Os, target, out dir);
                if (fe == null)
                {
                    string dname = Fs.DirName(target);
                    var parent = Fs.ResolveDir(c.Os, dname == "." ? "" : dname);
                    if (parent == null)
                    {
                        c.Err.WriteLine("Error: mknod('" + target + "') failed: No such file or directory");
                        return 1;
                    }
                    fe = new FileEntry("", Fs.BaseName(target));
                    parent.files.Add(fe);
                }
                var p = PermStore.Writable(comp, fe);
                p.Mode = cfg.Perm;
                p.Special = cfg.Special;
                p.DeviceType = devKind;
                p.Major = major;
                p.Minor = minor;
                PermStore.Commit(comp, fe, p);
                Dmesg.Log(c.Os, "chmp: created device node " + (devKind == 'b' ? "block" : "char") +
                    " " + major + ":" + minor + " at " + target);
                c.Out.WriteLine("Created " + target + " with mode " +
                    FormatFull(devKind, cfg.Perm, cfg.Special));
                return 0;
            }

            // 普通模式：TARGET 必须存在
            Folder tdir;
            var tfe = Fs.ResolveFile(c.Os, target, out tdir);
            Folder tfo = null;
            PermStore.Perm perm;
            bool isDir = false;
            FileEntry writeFe = null;
            Folder writeFo = null;
            if (tfe != null)
            {
                perm = PermStore.Get(comp, tfe);
                writeFe = tfe;
            }
            else
            {
                tfo = Fs.ResolveDir(c.Os, target);
                if (tfo == null)
                {
                    c.Err.WriteLine("Error: cannot stat '" + target + "': No such file or directory");
                    return 1;
                }
                isDir = true;
                perm = PermStore.GetDir(comp, tfo);
                if (perm.DirMode < 0) perm.DirMode = perm.Mode;
                writeFo = tfo;
            }

            // 当前值
            int cur = isDir ? perm.DirMode : perm.Mode;
            int curSpecial = perm.Special;
            char curType = isDir ? 'd' : (perm.DeviceType != '\0' ? perm.DeviceType : '-');

            int newPerm;
            int newSpecial;
            char newType = curType;
            string writeTarget = target;
            PermStore.Perm writePerm = perm;
            bool writeIsDir = isDir;

            if (copyDst != null)
            {
                // --copy：读取 TARGET（源）现有权限 → 应用 cfg → 写到 copyDst（目标）
                Folder ddir;
                var dfe = Fs.ResolveFile(c.Os, copyDst, out ddir);
                PermStore.Perm dstPerm;
                if (dfe != null) { dstPerm = PermStore.Get(comp, dfe); writeIsDir = false; writeFe = dfe; writeFo = null; }
                else
                {
                    var dfo = Fs.ResolveDir(c.Os, copyDst);
                    if (dfo == null)
                    {
                        c.Err.WriteLine("Error: cannot stat '" + copyDst + "': No such file or directory");
                        return 1;
                    }
                    writeIsDir = true;
                    dstPerm = PermStore.GetDir(comp, dfo);
                    if (dstPerm.DirMode < 0) dstPerm.DirMode = dstPerm.Mode;
                    writeFe = null;
                    writeFo = dfo;
                }
                int srcPerm = writeIsDir ? dstPerm.DirMode : dstPerm.Mode;
                int srcSpecial = dstPerm.Special;
                ApplyConfig(cfg, srcPerm, srcSpecial, out newPerm, out newSpecial);
                newType = writeIsDir ? 'd' : (dstPerm.DeviceType != '\0' ? dstPerm.DeviceType : '-');
                writeTarget = copyDst;
                writePerm = dstPerm;
                c.Out.WriteLine("Copied from '" + target + "': " +
                    FormatFull(curType, srcPerm, srcSpecial) +
                    " → '" + copyDst + "'");
            }
            else
            {
                ApplyConfig(cfg, cur, curSpecial, out newPerm, out newSpecial);
            }

            // 写回
            if (!Fs.CanWrite(c.Os))
            {
                c.Err.WriteLine("Error: chmod('" + writeTarget + "', ...) failed: Permission denied");
                Dmesg.LogDeny(c.Os, "chmp", writeTarget);
                return 1;
            }
            if (writePerm == null)
            {
                c.Err.WriteLine("Error: chmod('" + writeTarget + "', ...) failed: Unknown error");
                return 1;
            }
            if (writeIsDir)
            {
                if (writePerm.DirMode < 0) writePerm.DirMode = writePerm.Mode;
                writePerm.DirMode = newPerm;
            }
            else
            {
                writePerm.Mode = newPerm;
            }
            writePerm.Special = newSpecial;
            // 持久化
            if (writeFe != null) PermStore.Commit(comp, writeFe, writePerm);
            else if (writeFo != null) PermStore.CommitDir(comp, writeFo, writePerm);

            // Sticky/suid 等特殊位变化记入日志
            if (newSpecial != 0 || curSpecial != 0)
                Dmesg.Log(c.Os, "chmp: special bits on '" + writeTarget + "' → " +
                    (newSpecial != 0 ? Convert.ToString(newSpecial, 8) : "0"));

            c.Out.WriteLine("Set '" + writeTarget + "' to " +
                FormatFull(newType, newPerm, newSpecial));
            return 0;
        }

        /// <summary>按 cfg.Mtype 把模式应用到 (perm, special) 上，输出新值。</summary>
        private static void ApplyConfig(PermConfig cfg, int cur, int curSpecial, out int newPerm, out int newSpecial)
        {
            switch (cfg.Mtype)
            {
                case ModeType.Append:
                    newPerm = cur | cfg.Perm;
                    newSpecial = (curSpecial | cfg.Special) & ~cfg.Clear;
                    break;
                case ModeType.Remove:
                    // 逐组八进制减法，负数归零（与 main.c 一致）
                    int cO = (cur >> 6) & 7, cG = (cur >> 3) & 7, cO2 = cur & 7;
                    int rO = (cfg.Perm >> 6) & 7, rG = (cfg.Perm >> 3) & 7, rO2 = cfg.Perm & 7;
                    int nO = Math.Max(0, cO - rO), nG = Math.Max(0, cG - rG), nO2 = Math.Max(0, cO2 - rO2);
                    newPerm = (nO << 6) | (nG << 3) | nO2;
                    // 特殊位：模式串只在高 4 位出现时才减（-7777 全清；-7133 不动特殊位）
                    if (cfg.RawOctal != null && cfg.RawOctal.Length >= 4)
                    {
                        int cs = (curSpecial >> 12) & 7, rs = (cfg.Special >> 12) & 7;
                        newSpecial = (Math.Max(0, cs - rs) << 12) & 07000;
                    }
                    else newSpecial = curSpecial;
                    break;
                default: // Symbolic / Octal：直接设置（S/T 位为显式关闭）
                    newPerm = cfg.Perm;
                    newSpecial = cfg.Special & ~cfg.Clear;
                    break;
            }
        }
    }
}
