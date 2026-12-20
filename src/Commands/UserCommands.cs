using System;
using System.Collections.Generic;
using System.Text;
using Hacknet;

namespace Coreutils
{
    /// <summary>
    /// 用户组命令：su / passwd / tty / logname / groups / who / last。
    /// su 切换 Target.currentUser（密码校验走 Computer.users；adminIP 直连或本机免密）。
    /// </summary>
    internal static class UserCommands
    {
        internal static void Register()
        {
            Commands.Add("su", Su);
            Commands.Add("passwd", Passwd);
            Commands.Add("tty", Tty);
            Commands.Add("logname", Logname);
            Commands.Add("groups", Groups);
            Commands.Add("who", Who);
            Commands.Add("last", Last);
        }

        private static int Su(Ctx c, string[] a)
        {
            var comp = c.Target;
            bool login = false;
            string user = null;
            var args = new List<string>(a);
            for (int i = 0; i < args.Count; i++)
            {
                if (args[i] == "-" || args[i] == "-l" || args[i] == "--login") login = true;
                else if (args[i].Length > 1 && args[i][0] == '-' && args[i][1] != '-') { }
                else { user = args[i]; break; }
            }
            if (user == null) user = "root";
            if (login) { }
            var os = c.Os;
            if (string.Equals(comp.currentUser.name, user, StringComparison.OrdinalIgnoreCase))
            {
                c.Err.WriteLine("su: already user '" + user + "'");
                return 0;
            }
            UserDetail target = default(UserDetail);
            bool found = false;
            for (int i = 0; i < comp.users.Count; i++)
            {
                if (string.Equals(comp.users[i].name, user, StringComparison.OrdinalIgnoreCase))
                {
                    target = comp.users[i];
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                c.Err.WriteLine("su: user " + user + " does not exist");
                return 1;
            }
            bool isLocal = ReferenceEquals(comp, os.thisComputer);
            bool adminPath = comp.adminIP == os.thisComputer.ip;
            if (!isLocal && !adminPath)
            {
                // 远程且非 admin：需要密码（从参数余项或 stdin 拿）
                string pass = null;
                var rest = new List<string>();
                for (int i = 0; i < a.Length; i++)
                {
                    if (a[i] == user && i + 1 < a.Length) { pass = a[i + 1]; }
                }
                if (pass == null && c.Stdin.Length > 0)
                {
                    var lines = Fs.SplitLines(c.Stdin);
                    if (lines.Length > 0) pass = lines[0].Trim();
                }
                if (pass == null || !pass.Equals(target.pass, StringComparison.Ordinal))
                {
                    c.Err.WriteLine("su: Authentication failure");
                    Dmesg.Log(os, "su: FAILED authentication for user " + user + " on " + comp.ip);
                    return 1;
                }
            }
            // 切换 currentUser（UserDetail 是 struct，直接赋值即可）
            comp.currentUser = target;
            Dmesg.Log(os, "su: session opened for user " + user + " by (uid=" + (comp.currentUser.type == 0 ? "0" : "1000") + ")");
            c.Out.WriteLine("");
            return 0;
        }

        private static int Passwd(Ctx c, string[] a)
        {
            var comp = c.Target;
            var os = c.Os;
            string user = comp.currentUser.name ?? "admin";
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i].Length > 1 && a[i][0] != '-') { user = a[i]; }
                else if (a[i] == "--help") { c.Out.WriteLine("Usage: passwd [USER]  (new password read from stdin)"); return 0; }
            }
            UserDetail target = default(UserDetail);
            int idx = -1;
            for (int i = 0; i < comp.users.Count; i++)
            {
                if (string.Equals(comp.users[i].name, user, StringComparison.OrdinalIgnoreCase)) { target = comp.users[i]; idx = i; break; }
            }
            if (idx < 0)
            {
                c.Err.WriteLine("passwd: user '" + user + "' does not exist");
                return 1;
            }
            bool isLocal = ReferenceEquals(comp, os.thisComputer);
            bool adminPath = comp.adminIP == os.thisComputer.ip;
            bool self = string.Equals(comp.currentUser.name, user, StringComparison.OrdinalIgnoreCase);
            // 改别人密码需要 admin 直连/本机；改自己需要本机或 admin
            if (!isLocal && !adminPath && !self)
            {
                c.Err.WriteLine("passwd: Only root can change another user's password");
                Dmesg.LogDeny(os, "passwd " + user, comp.ip);
                return 1;
            }
            string newPass = null;
            if (c.Stdin.Length > 0)
            {
                var lines = Fs.SplitLines(c.Stdin);
                for (int i = 0; i < lines.Length; i++)
                    if (lines[i].Trim().Length > 0) { newPass = lines[i].Trim(); break; }
            }
            if (newPass == null)
            {
                c.Err.WriteLine("passwd: new password required (pipe it: echo \"new\" | passwd)");
                return 1;
            }
            target.pass = newPass;
            comp.users[idx] = target; // struct 写回
            Dmesg.Log(os, "passwd: password updated for " + user);
            c.Out.WriteLine("passwd: password updated successfully");
            return 0;
        }

        private static int Tty(Ctx c, string[] a)
        {
            if (a.Length > 0 && (a[0] == "--help")) { c.Out.WriteLine("Usage: tty"); return 0; }
            c.Out.WriteLine("/dev/pts/0");
            return 0;
        }

        private static int Logname(Ctx c, string[] a)
        {
            var u = c.Target.currentUser.name;
            if (string.IsNullOrEmpty(u)) return 1;
            c.Out.WriteLine(u);
            return 0;
        }

        private static int Groups(Ctx c, string[] a)
        {
            string user = a.Length > 0 && a[0].Length > 0 && a[0][0] != '-' ? a[0] : (c.Target.currentUser.name ?? "admin");
            var comp = c.Target;
            bool isReal = false;
            for (int i = 0; i < comp.users.Count; i++)
                if (string.Equals(comp.users[i].name, user, StringComparison.OrdinalIgnoreCase)) { isReal = true; break; }
            string primary = user == "root" || (isReal && comp.users[FindUser(comp, user)].type == 0) ? "root" : "users";
            c.Out.WriteLine(primary + (user == "root" ? "" : " " + user));
            return 0;
        }

        private static int FindUser(Computer comp, string name)
        {
            for (int i = 0; i < comp.users.Count; i++)
                if (string.Equals(comp.users[i].name, name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private static int Who(Ctx c, string[] a)
        {
            var comp = c.Target;
            var os = c.Os;
            string user = comp.currentUser.name ?? "admin";
            var host = comp.idName ?? comp.ip;
            c.Out.WriteLine(user + "    pts/0        " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm") + " (" + (os.thisComputer.ip ?? "?") + ")");
            if (comp.users.Count > 1)
            {
                // 其他账号视为已登录会话（游戏模型里它们都"在系统上"）
                for (int i = 0; i < comp.users.Count; i++)
                {
                    var u = comp.users[i].name;
                    if (string.IsNullOrEmpty(u) || u == user) continue;
                    c.Out.WriteLine(u + "    pts/" + (1 + i) + "      " + DateTime.UtcNow.AddMinutes(-(10 + i * 7)).ToString("yyyy-MM-dd HH:mm") + " (" + host + ")");
                }
            }
            if (a.Length > 0 && a[0] == "-b")
                c.Out.WriteLine("         boot  " + DateTime.UtcNow.AddHours(-2).ToString("yyyy-MM-dd HH:mm"));
            return 0;
        }

        private static int Last(Ctx c, string[] a)
        {
            var comp = c.Target;
            var rnd = new Random(comp.ip != null ? comp.ip.GetHashCode() : 7);
            var names = new List<string>();
            for (int i = 0; i < comp.users.Count; i++)
                if (!string.IsNullOrEmpty(comp.users[i].name)) names.Add(comp.users[i].name);
            if (names.Count == 0) names.Add("admin");
            c.Out.WriteLine("wtmp begins " + DateTime.UtcNow.AddDays(-3).ToString("ddd MMM d HH:mm"));
            for (int i = 0; i < Math.Min(5, names.Count * 2); i++)
            {
                string u = names[rnd.Next(names.Count)];
                int mins = 30 + rnd.Next(4000);
                var t = DateTime.UtcNow.AddMinutes(-mins);
                int dur = 5 + rnd.Next(120);
                c.Out.WriteLine(string.Format("{0,-8} pts/{1}        {2}   still logged in",
                    u, rnd.Next(3), t.ToString("ddd MMM d HH:mm")));
                if (i == 2) break;
            }
            return 0;
        }
    }
}
