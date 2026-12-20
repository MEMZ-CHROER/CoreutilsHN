using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Hacknet;

namespace Coreutils
{
    internal static class FileCommands
    {
        internal static void Register()
        {
            Commands.Add("cd", Cd);
            Commands.Add("ls", Ls);
            Commands.Add("cp", Cp);
            Commands.Add("mv", Mv);
            Commands.Add("rm", Rm);
            Commands.Add("rmdir", Rmdir);
            Commands.Add("mkdir", Mkdir);
            Commands.Add("touch", Touch);
            Commands.Add("find", Find);
            Commands.Add("file", FileCmd);
            Commands.Add("stat", Stat);
            Commands.Add("basename", Basename);
            Commands.Add("dirname", Dirname);
            Commands.Add("pwd", Pwd);
            Commands.Add("which", Which);
            Commands.Add("ascii", Ascii);
            Commands.Add("unicode", Unicode);
        }

        private static bool Flag(string[] a, string n) { foreach (var x in a) if (x == n) return true; return false; }

        internal static int Cd(Ctx c, string[] a)
        {
            string path = a.Length > 0 ? a[0] : "/";
            var target = Fs.ResolveDir(c.Os, path);
            if (target == null) { c.Err.WriteLine("cd: " + path + ": No such file or directory"); return 1; }
            var idx = Fs.IndexPath(c.Os, target);
            if (idx == null) { c.Err.WriteLine("cd: " + path + ": invalid path"); return 1; }
            c.Os.navigationPath.Clear();
            c.Os.navigationPath.AddRange(idx);
            Fs.UpdatePrompt(c.Os);
            return 0;
        }

        private static int Ls(Ctx c, string[] a)
        {
            bool showAll = Fs.ShortFlag(a, 'a');
            bool longFmt = Fs.ShortFlag(a, 'l');
            bool rec = Fs.ShortFlag(a, 'R') || Fs.LongFlag(a, "--recursive");
            bool classify = Fs.ShortFlag(a, 'F') || Fs.LongFlag(a, "--classify");
            var paths = new List<string>();
            foreach (var x in a) if (x.Length > 0 && x[0] != '-') paths.Add(x);
            if (paths.Count == 0) paths.Add(".");
            int code = 0;
            foreach (var p in paths)
            {
                var dir = Fs.ResolveDir(c.Os, p);
                if (dir == null)
                {
                    Folder d; var fe = Fs.ResolveFile(c.Os, p, out d);
                    if (fe != null) { c.Out.WriteLine(fe.name); continue; }
                    c.Err.WriteLine("ls: " + p + ": No such file or directory");
                    code = 2;
                    continue;
                }
                if (paths.Count > 1) c.Out.WriteLine(p + ":");
                LsDir(c, dir, longFmt, showAll, rec, "", classify);
                if (paths.Count > 1) c.Out.WriteLine("");
            }
            return code;
        }

        private static void LsDir(Ctx c, Folder dir, bool longFmt, bool showAll, bool rec, string prefix, bool classify = false)
        {
            var names = new List<string>();
            foreach (var f in dir.folders) names.Add(f.name + "/");
            foreach (var f in dir.files)
            {
                // 隐藏元数据文件（.csel-*）永远不可见，保持游戏原貌
                if (FsHidden.IsHidden(f)) continue;
                if (classify)
                {
                    var p = PermStore.Get(c.Target, f);
                    char t = p.DeviceType != '\0' ? p.DeviceType : '-';
                    if (t == 'c' || t == 'b') names.Add(f.name + "=");
                    else if ((p.Mode & 0111) != 0) names.Add(f.name + "*");
                    else names.Add(f.name);
                }
                else names.Add(f.name);
            }
            if (showAll) { names.Add("./"); names.Add("../"); }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (var n in names)
            {
                if (!longFmt) { c.Out.WriteLine(n); continue; }
                bool isDir = n.EndsWith("/");
                string bare = n.TrimEnd('/');
                string size = "";
                string mode;
                string owner;
                string group;
                if (isDir)
                {
                    var sub = dir.searchForFolder(bare);
                    if (bare == "." || bare == ".." || sub == null) { mode = "drwxr-xr-x"; owner = "admin"; group = "admin"; }
                    else
                    {
                        var p = PermStore.GetDir(c.Target, sub);
                        int dm = p.DirMode >= 0 ? p.DirMode : p.Mode;
                        mode = "d" + PermStore.FormatMode(dm, p.Special);
                        owner = p.Owner; group = p.Group;
                    }
                    size = "4096";
                }
                else
                {
                    var fe = dir.searchForFile(bare);
                    if (fe != null)
                    {
                        var p = PermStore.Get(c.Target, fe);
                        char t = p.DeviceType != '\0' ? p.DeviceType : '-';
                        mode = t + PermStore.FormatMode(p.Mode, p.Special);
                        owner = p.Owner; group = p.Group;
                        size = fe.data.Length.ToString();
                    }
                    else { mode = "-rw-r--r--"; owner = "admin"; group = "admin"; }
                }
                c.Out.WriteLine(mode + "  1 " + owner.PadRight(8) + group.PadRight(8) + (size.Length > 0 ? size.PadLeft(8) : "       -") + " " + n);
            }
            if (!rec) return;
            foreach (var sub in dir.folders)
            {
                c.Out.WriteLine("");
                c.Out.WriteLine(Fs.JoinPath(prefix, sub.name) + ":");
                LsDir(c, sub, longFmt, showAll, true, Fs.JoinPath(prefix, sub.name));
            }
        }

        private static int CopyFile(Ctx c, Folder srcDir, FileEntry fe, Folder dstDir, string dstName)
        {
            var exist = dstDir.searchForFile(dstName);
            if (exist != null) exist.data = fe.data;
            else dstDir.files.Add(new FileEntry(fe.data, dstName));
            return 0;
        }

        private static int CopyDir(Ctx c, Folder src, Folder dstParent, string name)
        {
            var newDir = dstParent.searchForFolder(name);
            if (newDir == null) { newDir = new Folder(name); dstParent.folders.Add(newDir); }
            foreach (var f in src.files) CopyFile(c, src, f, newDir, f.name);
            foreach (var sub in src.folders) CopyDir(c, sub, newDir, sub.name);
            return 0;
        }

        private static int Cp(Ctx c, string[] a)
        {
            bool rec = Fs.ShortFlag(a, 'r') || Fs.ShortFlag(a, 'R') || Fs.LongFlag(a, "--recursive");
            var args = new List<string>();
            foreach (var x in a) if (x.Length > 0 && x[0] != '-') args.Add(x);
            if (args.Count < 2) { c.Err.WriteLine("cp: missing destination file operand"); return 1; }
            if (!Fs.CanWrite(c.Os)) { c.Err.WriteLine("cp: Permission denied"); return 1; }
            var dstDir = Fs.ResolveDir(c.Os, args[args.Count - 1]);
            Folder dstParent;
            string dstName;
            if (dstDir != null) { dstParent = dstDir; dstName = null; }
            else
            {
                string dp = args[args.Count - 1];
                dstParent = Fs.ResolveDir(c.Os, Fs.DirName(dp) == "." ? "" : Fs.DirName(dp));
                dstName = Fs.BaseName(dp);
                if (dstParent == null) { c.Err.WriteLine("cp: " + dp + ": No such file or directory"); return 1; }
            }
            for (int i = 0; i < args.Count - 1; i++)
            {
                string src = args[i];
                Folder sd = Fs.ResolveDir(c.Os, Fs.DirName(src) == "." ? "" : Fs.DirName(src));
                string sname = Fs.BaseName(src);
                if (sd == null) { c.Err.WriteLine("cp: " + src + ": No such file or directory"); continue; }
                var fe = sd.searchForFile(sname);
                if (fe != null)
                {
                    CopyFile(c, sd, fe, dstDir ?? dstParent, dstName ?? sname);
                    continue;
                }
                var sub = sd.searchForFolder(sname);
                if (sub != null)
                {
                    if (!rec) { c.Err.WriteLine("cp: omitting directory '" + src + "'"); continue; }
                    CopyDir(c, sub, dstDir ?? dstParent, dstName ?? sname);
                    continue;
                }
                c.Err.WriteLine("cp: " + src + ": No such file or directory");
            }
            return 0;
        }

        private static int Mv(Ctx c, string[] a)
        {
            var args = new List<string>();
            foreach (var x in a) if (x.Length > 0 && x[0] != '-') args.Add(x);
            if (args.Count < 2) { c.Err.WriteLine("mv: missing destination file operand"); return 1; }
            if (!Fs.CanWrite(c.Os)) { c.Err.WriteLine("mv: Permission denied"); return 1; }
            var dstDir = Fs.ResolveDir(c.Os, args[args.Count - 1]);
            Folder dstParent; string dstName;
            if (dstDir != null) { dstParent = dstDir; dstName = null; }
            else
            {
                string dp = args[args.Count - 1];
                dstParent = Fs.ResolveDir(c.Os, Fs.DirName(dp) == "." ? "" : Fs.DirName(dp));
                dstName = Fs.BaseName(dp);
                if (dstParent == null) { c.Err.WriteLine("mv: " + dp + ": No such file or directory"); return 1; }
            }
            for (int i = 0; i < args.Count - 1; i++)
            {
                string src = args[i];
                Folder sd = Fs.ResolveDir(c.Os, Fs.DirName(src) == "." ? "" : Fs.DirName(src));
                string sname = Fs.BaseName(src);
                if (sd == null) { c.Err.WriteLine("mv: " + src + ": No such file or directory"); continue; }
                var comp = c.Os.connectedComp ?? c.Os.thisComputer;
                var fe = sd.searchForFile(sname);
                if (fe != null)
                {
                    string name = dstName ?? sname;
                    sd.files.Remove(fe);
                    var exist = (dstDir ?? dstParent).searchForFile(name);
                    if (exist != null) exist.data = fe.data;
                    else { fe.name = name; (dstDir ?? dstParent).files.Add(fe); }
                    // 权限记录迁移：旧路径删除 + 新路径提交
                    PermStore.RemoveFile(comp, fe);
                    var mp = PermStore.Writable(comp, fe);
                    PermStore.Commit(comp, fe, mp);
                    continue;
                }
                var sub = sd.searchForFolder(sname);
                if (sub != null)
                {
                    string name = dstName ?? sname;
                    sd.folders.Remove(sub);
                    if ((dstDir ?? dstParent).searchForFolder(name) == null)
                    {
                        sub.name = name;
                        (dstDir ?? dstParent).folders.Add(sub);
                        PermStore.RemoveDir(comp, sub);
                        var mp = PermStore.WritableDir(comp, sub);
                        PermStore.CommitDir(comp, sub, mp);
                    }
                    continue;
                }
                c.Err.WriteLine("mv: " + src + ": No such file or directory");
            }
            return 0;
        }

        private static int Rm(Ctx c, string[] a)
        {
            bool rec = Fs.ShortFlag(a, 'r') || Fs.ShortFlag(a, 'R') || Fs.LongFlag(a, "--recursive");
            bool force = Fs.ShortFlag(a, 'f') || Fs.LongFlag(a, "--force");
            var args = new List<string>();
            foreach (var x in a) if (x.Length > 0 && x[0] != '-') args.Add(x);
            if (args.Count == 0) { c.Err.WriteLine("rm: missing operand"); return 1; }
            if (!Fs.CanWrite(c.Os)) { c.Err.WriteLine("rm: Permission denied"); return 1; }
            int code = 0;
            var comp = c.Os.connectedComp ?? c.Os.thisComputer;
            foreach (var p in args)
            {
                var dir = Fs.ResolveDir(c.Os, Fs.DirName(p) == "." ? "" : Fs.DirName(p));
                string name = Fs.BaseName(p);
                if (dir == null) { if (!force) { c.Err.WriteLine("rm: " + p + ": No such file or directory"); code = 1; } continue; }
                // 元数据文件（.csel-*）不可通过 rm 暴力删除（避免权限库/定时任务被误清）
                if (name.StartsWith(".csel-", StringComparison.Ordinal) || name == "csel-perms.db")
                {
                    c.Err.WriteLine("rm: cannot remove '" + p + "': Operation not permitted");
                    code = 1;
                    continue;
                }
                bool any = false;
                foreach (var fe in Fs.MatchFiles(dir, name))
                {
                    dir.files.Remove(fe);
                    PermStore.RemoveFile(comp, fe);
                    any = true;
                }
                foreach (var f in Fs.MatchFolders(dir, name))
                {
                    if (!rec) { c.Err.WriteLine("rm: cannot remove '" + p + "': Is a directory"); code = 1; continue; }
                    RemovePermTree(comp, f);
                    dir.folders.Remove(f); any = true;
                }
                if (!any && !force) { c.Err.WriteLine("rm: " + p + ": No such file or directory"); code = 1; }
            }
            return code;
        }

        /// <summary>递归清理目录树内所有条目的权限记录。</summary>
        private static void RemovePermTree(Computer comp, Folder root)
        {
            foreach (var fe in root.files) PermStore.RemoveFile(comp, fe);
            foreach (var sub in root.folders) RemovePermTree(comp, sub);
            PermStore.RemoveDir(comp, root);
        }

        private static int Rmdir(Ctx c, string[] a)
        {
            var dirs = a.Where(x => x.Length > 0 && x[0] != '-').ToList();
            if (dirs.Count == 0) { c.Err.WriteLine("rmdir: missing operand"); return 1; }
            if (!Fs.CanWrite(c.Os)) { c.Err.WriteLine("rmdir: Permission denied"); return 1; }
            int code = 0;
            foreach (var p in dirs)
            {
                var parent = Fs.ResolveDir(c.Os, Fs.DirName(p) == "." ? "" : Fs.DirName(p));
                string name = Fs.BaseName(p);
                var f = parent != null ? parent.searchForFolder(name) : null;
                if (f == null) { c.Err.WriteLine("rmdir: " + p + ": No such file or directory"); code = 1; continue; }
                if (f.files.Count > 0 || f.folders.Count > 0) { c.Err.WriteLine("rmdir: " + p + ": Directory not empty"); code = 1; continue; }
                parent.folders.Remove(f);
            }
            return code;
        }

        private static int Mkdir(Ctx c, string[] a)
        {
            bool parents = Fs.ShortFlag(a, 'p') || Fs.LongFlag(a, "--parents");
            var dirs = a.Where(x => x.Length > 0 && x[0] != '-').ToList();
            if (dirs.Count == 0) { c.Err.WriteLine("mkdir: missing operand"); return 1; }
            if (!Fs.CanWrite(c.Os)) { c.Err.WriteLine("mkdir: Permission denied"); return 1; }
            int code = 0;
            foreach (var p in dirs)
            {
                Folder cur;
                var parts = p.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;
                var comp = c.Os.connectedComp ?? c.Os.thisComputer;
                cur = Fs.IsAbs(p) ? comp.files.root : Fs.Current(c.Os);
                foreach (var part in parts)
                {
                    if (part == ".") continue;
                    if (part == "..") { var par = Fs.ParentOf(comp.files.root, cur); if (par != null) cur = par; continue; }
                    var next = cur.searchForFolder(part);
                    if (next == null)
                    {
                        if (!parents && cur == Fs.Current(c.Os) && part != parts[parts.Length - 1])
                        { c.Err.WriteLine("mkdir: cannot create directory '" + p + "': No such file or directory"); code = 1; break; }
                        next = new Folder(part);
                        cur.folders.Add(next);
                    }
                    cur = next;
                }
            }
            return code;
        }

        private static int Touch(Ctx c, string[] a)
        {
            var files = a.Where(x => x.Length > 0 && x[0] != '-').ToList();
            if (files.Count == 0) { c.Err.WriteLine("touch: missing file operand"); return 1; }
            if (!Fs.CanWrite(c.Os)) { c.Err.WriteLine("touch: Permission denied"); return 1; }
            int code = 0;
            foreach (var p in files)
            {
                var dir = Fs.ResolveDir(c.Os, Fs.DirName(p) == "." ? "" : Fs.DirName(p));
                string name = Fs.BaseName(p);
                if (dir == null) { c.Err.WriteLine("touch: cannot touch '" + p + "': No such file or directory"); code = 1; continue; }
                if (dir.searchForFile(name) == null) dir.files.Add(new FileEntry("", name));
            }
            return code;
        }

        private static int Find(Ctx c, string[] a)
        {
            var paths = new List<string>();
            string namePat = null, type = null;
            bool ignoreCase = false;
            int maxDepth = int.MaxValue;
            for (int i = 0; i < a.Length; i++)
            {
                switch (a[i])
                {
                    case "-name": if (i + 1 < a.Length) namePat = a[++i]; break;
                    case "-iname": if (i + 1 < a.Length) { namePat = a[++i]; ignoreCase = true; } break;
                    case "-type": if (i + 1 < a.Length) type = a[++i]; break;
                    case "-maxdepth": if (i + 1 < a.Length) int.TryParse(a[++i], out maxDepth); break;
                    default: if (a[i].Length > 0 && a[i][0] != '-') paths.Add(a[i]); break;
                }
            }
            if (paths.Count == 0) paths.Add(".");
            int code = 0;
            foreach (var p in paths)
            {
                var dir = Fs.ResolveDir(c.Os, p);
                if (dir == null) { c.Err.WriteLine("find: '" + p + "': No such file or directory"); code = 1; continue; }
                string basePath = Fs.AbsPath(c.Os, dir).TrimEnd('/');
                if (type == null || type == "d") c.Out.WriteLine(basePath.Length == 0 ? "/" : basePath);
                if (maxDepth > 0) FindWalk(c, dir, basePath, namePat, type, ignoreCase, maxDepth);
            }
            return code;
        }

        private static void FindWalk(Ctx c, Folder dir, string path, string namePat, string type, bool ic, int remaining)
        {
            foreach (var f in dir.folders)
            {
                string p = Fs.JoinPath(path, f.name);
                bool match = namePat == null || Fs.Wild(namePat, f.name, ic);
                if ((type == null || type == "d") && match) c.Out.WriteLine(p);
                if (remaining > 1) FindWalk(c, f, p, namePat, type, ic, remaining - 1);
            }
            foreach (var f in dir.files)
            {
                if (type == "d") continue;
                if (FsHidden.IsHidden(f)) continue; // 元数据文件对 find 不可见
                if (namePat == null || Fs.Wild(namePat, f.name, ic)) c.Out.WriteLine(Fs.JoinPath(path, f.name));
            }
        }

        private static int FileCmd(Ctx c, string[] a)
        {
            var files = a.Where(x => x.Length > 0 && x[0] != '-').ToList();
            if (files.Count == 0) { c.Err.WriteLine("file: missing operand"); return 1; }
            foreach (var p in files)
            {
                Folder d; var fe = Fs.ResolveFile(c.Os, p, out d);
                if (fe == null)
                {
                    var dir = Fs.ResolveDir(c.Os, p);
                    if (dir != null) { c.Out.WriteLine(p + ": directory"); continue; }
                    c.Out.WriteLine(p + ": cannot open (No such file or directory)");
                    continue;
                }
                c.Out.WriteLine(p + ": " + Describe(fe));
            }
            return 0;
        }

        private static string Describe(FileEntry fe)
        {
            if (fe.data.Length == 0) return "empty";
            string n = fe.name.ToLowerInvariant();
            if (n.EndsWith(".sys") || n.EndsWith(".dll") || n.EndsWith(".exe")) return "data (binary executable)";
            int printable = 0, total = Math.Min(fe.data.Length, 4096);
            for (int i = 0; i < total; i++)
            {
                char ch = fe.data[i];
                if (ch == '\n' || ch == '\r' || ch == '\t' || (ch >= 32 && ch < 127)) printable++;
            }
            if (printable * 100 / Math.Max(1, total) > 90) return "ASCII text";
            return "data";
        }

        private static int Stat(Ctx c, string[] a)
        {
            var files = a.Where(x => x.Length > 0 && x[0] != '-').ToList();
            if (files.Count == 0) { c.Err.WriteLine("stat: missing operand"); return 1; }
            int code = 0;
            foreach (var p in files)
            {
                Folder d; var fe = Fs.ResolveFile(c.Os, p, out d);
                if (fe == null)
                {
                    var dir = Fs.ResolveDir(c.Os, p);
                    if (dir != null)
                    {
                        var dp = PermStore.GetDir(c.Target, dir);
                        int dm = dp.DirMode >= 0 ? dp.DirMode : dp.Mode;
                        c.Out.WriteLine("  File: " + p);
                        c.Out.WriteLine("  Size: 4096 bytes");
                        c.Out.WriteLine("  Mode: " + PermStore.FormatMode(dm, dp.Special) + "  Octal: " + Convert.ToString(dm | dp.Special, 8));
                        c.Out.WriteLine(" Owner: " + dp.Owner + ":" + dp.Group);
                        c.Out.WriteLine("  Type: directory");
                        c.Out.WriteLine("Entries: " + (dir.files.Count + dir.folders.Count));
                        continue;
                    }
                    c.Err.WriteLine("stat: cannot stat '" + p + "': No such file or directory");
                    code = 1;
                    continue;
                }
                var fp = PermStore.Get(c.Target, fe);
                c.Out.WriteLine("  File: " + p);
                c.Out.WriteLine("  Size: " + fe.data.Length + " bytes");
                c.Out.WriteLine("  Mode: " + PermStore.FormatMode(fp.Mode, fp.Special) + "  Octal: " + Convert.ToString(fp.Mode | fp.Special, 8));
                c.Out.WriteLine(" Owner: " + fp.Owner + ":" + fp.Group);
                if (fp.DeviceType != '\0')
                    c.Out.WriteLine("  Dev:  " + (fp.DeviceType == 'b' ? "block" : "char") + " " + fp.Major + "," + fp.Minor);
                c.Out.WriteLine(" Lines: " + Fs.SplitLines(fe.data).Length);
                c.Out.WriteLine("  Type: " + Describe(fe));
                c.Out.WriteLine(" Birth: T+" + fe.secondCreatedAt + "s");
            }
            return code;
        }

        private static int Basename(Ctx c, string[] a)
        {
            if (a.Length == 0) { c.Err.WriteLine("basename: missing operand"); return 1; }
            string name = Fs.BaseName(a[0]);
            if (a.Length > 1 && name.EndsWith(a[1])) name = name.Substring(0, name.Length - a[1].Length);
            c.Out.WriteLine(name);
            return 0;
        }

        private static int Dirname(Ctx c, string[] a)
        {
            if (a.Length == 0) { c.Err.WriteLine("dirname: missing operand"); return 1; }
            c.Out.WriteLine(Fs.DirName(a[0]));
            return 0;
        }

        private static int Pwd(Ctx c, string[] a)
        {
            c.Out.WriteLine(Fs.DisplayPath(c.Os));
            return 0;
        }

        private static int Which(Ctx c, string[] a)
        {
            if (a.Length == 0) { c.Err.WriteLine("which: missing operand"); return 1; }
            int code = 0;
            foreach (var p in a)
            {
                if (Commands.Map.ContainsKey(p) || IsGameCommand(p)) c.Out.WriteLine("/bin/" + p);
                else { code = 1; }
            }
            return code;
        }

        private static readonly string[] GameCmds =
        {
            "connect","disconnect","dc","ls","dir","cd","cat","more","less","exe",
            "probe","nmap","scp","scan","rm","del","mv","ps","kill","pkill","reboot",
            "opencdtray","closecdtray","replace","analyze","solve","clear","upload","up",
            "login","addnote","append","remline","help","man"
        };

        private static bool IsGameCommand(string p)
        {
            foreach (var g in GameCmds) if (string.Equals(g, p, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static int Ascii(Ctx c, string[] a)
        {
            c.Out.WriteLine("Dec Hex Chr | Dec Hex Chr | Dec Hex Chr | Dec Hex Chr");
            for (int i = 32; i < 127; i += 4)
            {
                var sb = new StringBuilder();
                for (int j = 0; j < 4 && i + j < 127; j++)
                {
                    int v = i + j;
                    if (j > 0) sb.Append(" | ");
                    sb.Append(v.ToString().PadLeft(3) + " " + v.ToString("x2") + "  " + (char)v);
                }
                c.Out.WriteLine(sb.ToString());
            }
            return 0;
        }

        private static int Unicode(Ctx c, string[] a)
        {
            c.Out.WriteLine("U+     Chr  U+     Chr  U+     Chr  U+     Chr");
            for (int i = 0x20; i < 0x100; i += 4)
            {
                var sb = new StringBuilder();
                for (int j = 0; j < 4; j++)
                {
                    int v = i + j;
                    if (j > 0) sb.Append("  ");
                    char ch = (char)v;
                    sb.Append("U+" + v.ToString("x4") + " " + (char.IsControl(ch) ? "." : ch.ToString()));
                }
                c.Out.WriteLine(sb.ToString());
            }
            return 0;
        }
    }
}
