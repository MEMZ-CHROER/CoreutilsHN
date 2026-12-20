using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Hacknet;

namespace Coreutils
{
    /// <summary>
    /// 定时任务系统：
    /// crontab -l / -e(nano 打开) / -r / 文件安装（参数或 stdin）；
    /// 条目持久化在目标机 /var/spool/cron/crontabs/&lt;user&gt;；
    /// Crond.Tick 由 OS.Update postfix 每帧调用（游戏线程），按 os.timer 秒触发匹配作业。
    /// </summary>
    internal static class CrontabCommands
    {
        private const string SpoolDir = "/var/spool/cron/crontabs";

        internal static void Register()
        {
            Commands.Add("crontab", Crontab);
        }

        private static string SpoolPath(string user)
        {
            return SpoolDir + "/" + user;
        }

        private static string LoadSpool(OS os)
        {
            var comp = os.connectedComp ?? os.thisComputer;
            string user = comp.currentUser.name ?? "admin";
            Folder dir;
            var fe = Fs.ResolveFile(os, SpoolPath(user), out dir);
            return fe != null ? fe.data : "";
        }

        private static bool SaveSpool(OS os, string content)
        {
            var comp = os.connectedComp ?? os.thisComputer;
            string user = comp.currentUser.name ?? "admin";
            if (!Fs.CanWrite(os)) return false;
            // 保证 spool 目录存在
            Folder root = comp.files.root;
            Folder var = root.searchForFolder("var");
            if (var == null) { var = new Folder("var"); root.folders.Add(var); }
            Folder spool = var.searchForFolder("spool");
            if (spool == null) { spool = new Folder("spool"); var.folders.Add(spool); }
            Folder cron = spool.searchForFolder("cron");
            if (cron == null) { cron = new Folder("cron"); spool.folders.Add(cron); }
            Folder tabs = cron.searchForFolder("crontabs");
            if (tabs == null) { tabs = new Folder("crontabs"); cron.folders.Add(tabs); }
            var exist = tabs.searchForFile(user);
            if (exist != null) exist.data = content;
            else tabs.files.Add(new FileEntry(content, user));
            return true;
        }

        private static int Crontab(Ctx c, string[] a)
        {
            var os = c.Os;
            bool list = false, edit = false, remove = false, help = false;
            string file = null;
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-l" || x == "--list") list = true;
                else if (x == "-e" || x == "--edit") edit = true;
                else if (x == "-r" || x == "--remove") remove = true;
                else if (x == "-h" || x == "--help") help = true;
                else if (x == "-u" && i + 1 < a.Length) { i++; } // 其他用户暂不支持
                else if (x.Length > 0 && x[0] != '-') file = x;
            }
            if (help)
            {
                c.Out.WriteLine("Usage: crontab [-l | -e | -r | FILE]");
                c.Out.WriteLine("  -l  list current crontab");
                c.Out.WriteLine("  -e  edit in nano");
                c.Out.WriteLine("  -r  remove crontab");
                c.Out.WriteLine("  FILE / stdin: install new crontab (5 fields: min hour dom mon dow + command)");
                return 0;
            }
            if (edit)
            {
                // nano 直接编辑 spool 文件（不存在则创建空）
                if (LoadSpool(os).Length == 0)
                {
                    if (!SaveSpool(os, "# m h dom mon dow command\n"))
                    {
                        c.Err.WriteLine("crontab: Permission denied");
                        return 1;
                    }
                }
                return Shell.ExecArgv(os, new[] { "nano", SpoolPath((os.connectedComp ?? os.thisComputer).currentUser.name ?? "admin") }, c.Out, c.Err);
            }
            if (remove)
            {
                if (LoadSpool(os).Length == 0)
                {
                    c.Err.WriteLine("crontab: no crontab for " + ((os.connectedComp ?? os.thisComputer).currentUser.name ?? "admin"));
                    return 1;
                }
                // 清空（保留文件结构以便 -e 再次打开）
                SaveSpool(os, "");
                Crond.Invalidate(os);
                c.Out.WriteLine("crontab: removed");
                return 0;
            }
            if (list)
            {
                string data = LoadSpool(os);
                if (data.Length == 0)
                {
                    c.Err.WriteLine("crontab: no crontab for " + ((os.connectedComp ?? os.thisComputer).currentUser.name ?? "admin"));
                    return 1;
                }
                c.Out.Write(data);
                if (!data.EndsWith("\n")) c.Out.WriteLine("");
                return 0;
            }
            // 安装：文件参数或 stdin
            string content = null;
            if (file != null)
            {
                Folder dir;
                var fe = Fs.ResolveFile(os, file, out dir);
                if (fe == null)
                {
                    c.Err.WriteLine("crontab: " + file + ": No such file or directory");
                    return 1;
                }
                content = fe.data;
            }
            else if (c.Stdin.Length > 0)
            {
                content = c.Stdin;
            }
            if (content == null)
            {
                c.Err.WriteLine("crontab: usage error (need -l | -e | -r | FILE | stdin)");
                return 1;
            }
            // 校验
            int lineNo = 0;
            foreach (var raw in Fs.SplitLines(content))
            {
                lineNo++;
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                if (!Crond.ValidLine(line))
                {
                    c.Err.WriteLine("crontab: parse error at line " + lineNo + ": " + line);
                    return 1;
                }
            }
            if (!SaveSpool(os, content))
            {
                c.Err.WriteLine("crontab: Permission denied");
                return 1;
            }
            Crond.Invalidate(os);
            c.Out.WriteLine("crontab: installing new crontab");
            return 0;
        }
    }

    /// <summary>调度器：UpdatePostfix 每帧调用；按游戏时间秒触发（不依赖真实时钟）。</summary>
    internal static class Crond
    {
        private sealed class Entry
        {
            internal int Min = -1;    // -1 = *
            internal int Hour = -1;
            internal int Dom = -1;
            internal int Mon = -1;
            internal int Dow = -1;
            internal string Command;
            internal string Line;
        }

        private sealed class Cache
        {
            internal List<Entry> Entries = new List<Entry>();
            internal int LastSecond = -1;
            internal bool LastDay = false;
        }

        private static readonly Dictionary<OS, Cache> Caches = new Dictionary<OS, Cache>();
        private static readonly object Sync = new object();

        /// <summary>crontab 变更后丢弃缓存。</summary>
        internal static void Invalidate(OS os)
        {
            lock (Sync) Caches.Remove(os);
        }

        internal static void Tick(OS os)
        {
            if (os == null || os.terminal == null) return;
            Cache cache;
            lock (Sync)
            {
                if (!Caches.TryGetValue(os, out cache))
                {
                    var data = ReadSpoolFor(os);
                    if (data == null) return; // 无 crontab
                    cache = new Cache();
                    ParseAll(data, cache.Entries);
                    Caches[os] = cache;
                }
            }
            if (cache.Entries.Count == 0) return;
            int sec = (int)os.timer;
            // 同一游戏秒只检查一次
            if (sec == cache.LastSecond) return;
            cache.LastSecond = sec;
            // 游戏时间 → 分钟值（1 现实秒 = 1 游戏分）
            int gameMinute = sec / 60;
            if (gameMinute == cacheLastMinute(os, cache)) return;
            SetLastMinute(os, cache, gameMinute);
            var comp = os.connectedComp ?? os.thisComputer;
            string user = comp.currentUser.name ?? "admin";
            // 从 os.timer 派生日历（与 SysInfoCommands.date 一致）
            int totalMin = sec / 60;
            int minute = totalMin % 60;
            int hour = (totalMin / 60) % 24;
            int days = totalMin / 1440;
            int dom = (days % 30) + 1;
            int mon = ((days % 365) / 30) + 1;
            int dow = days % 7; // 0=Sunday
            foreach (var e in cache.Entries)
            {
                if (!Match(e.Min, minute)) continue;
                if (!Match(e.Hour, hour)) continue;
                if (!Match(e.Dom, dom)) continue;
                if (!Match(e.Mon, mon)) continue;
                if (!Match(e.Dow, dow)) continue;
                Dmesg.Log(os, "cron: run job for user " + user + ": " + e.Command);
                var cmd = e.Command;
                var th = new System.Threading.Thread(delegate()
                {
                    try
                    {
                        CultureInfo culture = null;
                        try { culture = Game1.culture; } catch { }
                        if (culture != null)
                        {
                            System.Threading.Thread.CurrentThread.CurrentCulture = culture;
                            System.Threading.Thread.CurrentThread.CurrentUICulture = culture;
                        }
                        Shell.Run(cmd, os);
                    }
                    catch { }
                });
                th.IsBackground = true;
                th.Name = "crond-" + e.GetHashCode();
                th.Start();
            }
        }

        private static readonly Dictionary<Cache, int> LastMinuteMap = new Dictionary<Cache, int>();
        private static int cacheLastMinute(OS os, Cache cache)
        {
            lock (Sync) { int v; return LastMinuteMap.TryGetValue(cache, out v) ? v : -999; }
        }
        private static void SetLastMinute(OS os, Cache cache, int minute)
        {
            lock (Sync) { LastMinuteMap[cache] = minute; }
        }

        private static string ReadSpoolFor(OS os)
        {
            try
            {
                var comp = os.connectedComp ?? os.thisComputer;
                string user = comp.currentUser.name ?? "admin";
                Folder dir;
                var fe = Fs.ResolveFile(os, "/var/spool/cron/crontabs/" + user, out dir);
                return fe != null && fe.data.Trim().Length > 0 ? fe.data : null;
            }
            catch { return null; }
        }

        private static void ParseAll(string data, List<Entry> outList)
        {
            foreach (var raw in Fs.SplitLines(data))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                Entry e;
                if (!ParseLine(line, out e)) continue;
                outList.Add(e);
            }
        }

        internal static bool ValidLine(string line)
        {
            Entry e;
            return ParseLine(line, out e);
        }

        private static bool ParseLine(string line, out Entry e)
        {
            e = null;
            var toks = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (toks.Length < 6) return false;
            var entry = new Entry();
            if (!ParseField(toks[0], 0, 59, out entry.Min)) return false;
            if (!ParseField(toks[1], 0, 23, out entry.Hour)) return false;
            if (!ParseField(toks[2], 1, 31, out entry.Dom)) return false;
            if (!ParseField(toks[3], 1, 12, out entry.Mon)) return false;
            if (!ParseField(toks[4], 0, 6, out entry.Dow)) return false;
            var rest = new List<string>(toks);
            rest.RemoveRange(0, 5);
            entry.Command = string.Join(" ", rest.ToArray());
            entry.Line = line;
            e = entry;
            return true;
        }

        /// <summary>解析 cron 字段：* / 数字 / 数字-数字 / 逗号列表 / */n。</summary>
        private static bool ParseField(string spec, int lo, int hi, out int value)
        {
            value = -1;
            if (spec == "*") return true;
            if (spec.StartsWith("*/"))
            {
                int step;
                if (!int.TryParse(spec.Substring(2), out step) || step <= 0) return false;
                // 步进展开为位掩码：用 -1 之外的特殊值不可行——简化为支持一个步进值存负数
                value = -(1000 + step); // 负 1000+step 表示 */step
                return true;
            }
            // 列表/范围：存为第一位匹配即可（扩展：逗号分隔取第一个范围段）
            var first = spec.Split(',')[0];
            int dash = first.IndexOf('-');
            if (dash > 0)
            {
                int a, b;
                if (!int.TryParse(first.Substring(0, dash), out a)) return false;
                if (!int.TryParse(first.Substring(dash + 1), out b)) return false;
                value = -(2000 + a * 100 + Math.Min(b, 99)); // 负 2000+范围
                return true;
            }
            int v;
            if (!int.TryParse(first, out v)) return false;
            if (v < lo || v > hi) return false;
            value = v;
            return true;
        }

        private static bool Match(int field, int now)
        {
            if (field == -1) return true;
            if (field >= 0) return field == now;
            if (field <= -2000)
            {
                int packed = -field - 2000;
                int a = packed / 100, b = packed % 100;
                return now >= a && now <= b;
            }
            int step = -field - 1000;
            return now % Math.Max(1, step) == 0;
        }
    }
}
