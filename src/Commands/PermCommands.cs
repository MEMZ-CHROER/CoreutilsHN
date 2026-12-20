using System;
using System.Collections.Generic;
using Hacknet;

namespace Coreutils
{
    /// <summary>
    /// chmod / chown / chgrp / umask：写 PermStore；
    /// 权限位在 ls -l / stat 中展示，写检查在 Shell.WriteRedirect / Fs.CanWrite 之上叠加。
    /// </summary>
    internal static class PermCommands
    {
        internal static void Register()
        {
            Commands.Add("chmod", Chmod);
            Commands.Add("chown", Chown);
            Commands.Add("chgrp", Chgrp);
            Commands.Add("umask", UmaskCmd);
        }

        private static string CurrentUser(Ctx c)
        {
            return c.Target.currentUser.name ?? "admin";
        }

        private static bool GameCanWrite(Ctx c)
        {
            return Fs.CanWrite(c.Os);
        }

        private static List<string> RestArgs(string[] a)
        {
            var rest = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x.Length > 1 && x[0] == '-' && x[1] != '-') continue;
                if (x == "--") continue;
                rest.Add(x);
            }
            return rest;
        }

        private static bool ParseModeSpec(string spec, out bool isOctal, out int octal)
        {
            isOctal = false; octal = 0;
            string digits = spec;
            if (digits.Length > 0 && digits[0] == '0' && digits.Length > 1) digits = digits.Substring(1);
            if (digits.Length > 0 && digits.Length <= 3)
            {
                bool ok = true;
                foreach (var ch in digits)
                    if (ch < '0' || ch > '7') { ok = false; break; }
                if (ok)
                {
                    isOctal = true;
                    octal = Convert.ToInt32(digits, 8);
                    return true;
                }
            }
            return spec.IndexOfAny(new[] { '+', '-', '=' }) >= 0;
        }

        private static int Chmod(Ctx c, string[] a)
        {
            bool recursive = Fs.ShortFlag(a, 'R');
            var rest = RestArgs(a);
            if (rest.Count < 2)
            {
                c.Err.WriteLine("Usage: chmod [-R] MODE FILE...");
                return 1;
            }
            string modeSpec = rest[0];
            bool isOctal; int octal;
            if (!ParseModeSpec(modeSpec, out isOctal, out octal))
            {
                c.Err.WriteLine("chmod: invalid mode: '" + modeSpec + "'");
                return 1;
            }
            var comp = c.Target;
            int rc = 0;
            for (int i = 1; i < rest.Count; i++)
            {
                string path = rest[i];
                Folder dir;
                var fe = Fs.ResolveFile(c.Os, path, out dir);
                if (fe != null)
                {
                    var p = PermStore.Writable(comp, fe);
                    ChmodEntry(c, () => p.Mode, m => p.Mode = m, modeSpec, isOctal, octal, path, ref rc);
                    PermStore.Commit(comp, fe, p);
                }
                else
                {
                    var fo = Fs.ResolveDir(c.Os, path);
                    if (fo != null)
                    {
                        var p = PermStore.WritableDir(comp, fo);
                        ChmodEntry(c, () => p.DirMode >= 0 ? p.DirMode : p.Mode, m => p.DirMode = m,
                            modeSpec, isOctal, octal, path, ref rc);
                        PermStore.CommitDir(comp, fo, p);
                        if (recursive) ChmodTree(c, comp, fo, modeSpec, isOctal, octal, ref rc);
                    }
                    else
                    {
                        c.Err.WriteLine("chmod: cannot access '" + path + "': No such file or directory");
                        rc = 1;
                    }
                }
            }
            return rc;
        }

        private static void ChmodEntry(Ctx c, Func<int> getMode, Action<int> setMode,
            string spec, bool isOctal, int octal, string path, ref int rc)
        {
            if (!GameCanWrite(c))
            {
                c.Err.WriteLine("chmod: changing permissions of '" + path + "': Operation not permitted");
                Dmesg.LogDeny(c.Os, "chmod", path);
                rc = 1;
                return;
            }
            if (isOctal) { setMode(octal); return; }
            int mode = getMode();
            if (PermStore.ApplySymbolic(spec, ref mode)) setMode(mode);
            else
            {
                c.Err.WriteLine("chmod: invalid mode: '" + spec + "'");
                rc = 1;
            }
        }

        private static void ChmodTree(Ctx c, Computer comp, Folder root, string spec, bool isOctal, int octal, ref int rc)
        {
            foreach (var f in root.files)
            {
                var p = PermStore.Writable(comp, f);
                ChmodEntry(c, () => p.Mode, m => p.Mode = m, spec, isOctal, octal, f.name, ref rc);
                PermStore.Commit(comp, f, p);
            }
            foreach (var sub in root.folders)
            {
                var p = PermStore.WritableDir(comp, sub);
                ChmodEntry(c, () => p.DirMode >= 0 ? p.DirMode : p.Mode, m => p.DirMode = m,
                    spec, isOctal, octal, sub.name, ref rc);
                PermStore.CommitDir(comp, sub, p);
                ChmodTree(c, comp, sub, spec, isOctal, octal, ref rc);
            }
        }

        private static int Chown(Ctx c, string[] a)
        {
            var rest = RestArgs(a);
            if (rest.Count < 2)
            {
                c.Err.WriteLine("Usage: chown [-R] USER[:GROUP] FILE...");
                return 1;
            }
            string spec = rest[0];
            string owner = spec, group = null;
            int colon = spec.IndexOf(':');
            if (colon >= 0) { owner = spec.Substring(0, colon); group = spec.Substring(colon + 1); }
            var comp = c.Target;
            bool recursive = Fs.ShortFlag(a, 'R');
            int rc = 0;
            for (int i = 1; i < rest.Count; i++)
            {
                string path = rest[i];
                Folder dir;
                var fe = Fs.ResolveFile(c.Os, path, out dir);
                if (fe != null)
                {
                    var p = PermStore.Writable(comp, fe);
                    ApplyOwner(c, p, owner, group, path, ref rc);
                    PermStore.Commit(comp, fe, p);
                }
                else
                {
                    var fo = Fs.ResolveDir(c.Os, path);
                    if (fo != null)
                    {
                        var p = PermStore.WritableDir(comp, fo);
                        ApplyOwner(c, p, owner, group, path, ref rc);
                        PermStore.CommitDir(comp, fo, p);
                        if (recursive) ChownTree(c, comp, fo, owner, group, ref rc);
                    }
                    else
                    {
                        c.Err.WriteLine("chown: cannot access '" + path + "': No such file or directory");
                        rc = 1;
                    }
                }
            }
            return rc;
        }

        private static void ChownTree(Ctx c, Computer comp, Folder root, string owner, string group, ref int rc)
        {
            foreach (var f in root.files)
            {
                var p = PermStore.Writable(comp, f);
                ApplyOwner(c, p, owner, group, f.name, ref rc);
                PermStore.Commit(comp, f, p);
            }
            foreach (var sub in root.folders)
            {
                var p = PermStore.WritableDir(comp, sub);
                ApplyOwner(c, p, owner, group, sub.name, ref rc);
                PermStore.CommitDir(comp, sub, p);
                ChownTree(c, comp, sub, owner, group, ref rc);
            }
        }

        private static void ApplyOwner(Ctx c, PermStore.Perm p, string owner, string group, string path, ref int rc)
        {
            var comp = c.Target;
            // 只有本机或 adminIP 直连能改属主
            bool isAdmin = ReferenceEquals(comp, c.Os.thisComputer) || comp.adminIP == c.Os.thisComputer.ip;
            if (!isAdmin)
            {
                c.Err.WriteLine("chown: changing ownership of '" + path + "': Operation not permitted");
                Dmesg.LogDeny(c.Os, "chown", path);
                rc = 1;
                return;
            }
            if (!string.IsNullOrEmpty(owner)) p.Owner = owner;
            if (group != null && group.Length > 0) p.Group = group;
        }

        private static int Chgrp(Ctx c, string[] a)
        {
            var rest = RestArgs(a);
            if (rest.Count < 2)
            {
                c.Err.WriteLine("Usage: chgrp [-R] GROUP FILE...");
                return 1;
            }
            // GROUP 替换为 ":GROUP" 后走 chown 逻辑（保留 -R 等标志）
            var chownArgs = new List<string>(a.Length);
            bool replaced = false;
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (!replaced && x == rest[0]) { chownArgs.Add(":" + x); replaced = true; }
                else chownArgs.Add(x);
            }
            return Chown(c, chownArgs.ToArray());
        }

        private static int UmaskCmd(Ctx c, string[] a)
        {
            if (a.Length == 0)
            {
                int um = PermStore.GetUmask(c.Os);
                string oct = Convert.ToString(um, 8).PadLeft(3, '0');
                c.Out.WriteLine("000" + oct);
                return 0;
            }
            if (a[0] == "-S")
            {
                int um = PermStore.GetUmask(c.Os);
                char R(int bits) { return (bits & 4) != 0 ? 'r' : '-'; }
                char W(int bits) { return (bits & 2) != 0 ? 'w' : '-'; }
                char X(int bits) { return (bits & 1) != 0 ? 'x' : '-'; }
                int u = (um >> 6) & 7, g = (um >> 3) & 7, o = um & 7;
                // umask 是屏蔽位：显示的是允许位 = ~um
                c.Out.WriteLine("u=" + R(~u & 7) + "" + W(~u & 7) + "" + X(~u & 7) +
                    ",g=" + R(~g & 7) + "" + W(~g & 7) + "" + X(~g & 7) +
                    ",o=" + R(~o & 7) + "" + W(~o & 7) + "" + X(~o & 7));
                return 0;
            }
            int val;
            try { val = Convert.ToInt32(a[0], 8); }
            catch
            {
                c.Err.WriteLine("umask: invalid mode: '" + a[0] + "'");
                return 1;
            }
            PermStore.SetUmask(c.Os, val);
            return 0;
        }
    }
}
