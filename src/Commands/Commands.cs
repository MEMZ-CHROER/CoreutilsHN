using System;
using System.Collections.Generic;
using System.Reflection;
using Hacknet;

namespace Coreutils
{
    internal static class Commands
    {
        internal static readonly Dictionary<string, Func<Ctx, string[], int>> Map =
            new Dictionary<string, Func<Ctx, string[], int>>(StringComparer.OrdinalIgnoreCase);

        private static bool _init;

        // 0 none, 1 read file contents (admin), 2 list names (logged in), 3 write
        private static readonly Dictionary<string, int> Need =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        internal static void Add(string name, Func<Ctx, string[], int> fn)
        {
            Map[name] = fn;
        }

        internal static int Level(string cmd)
        {
            int v;
            return Need.TryGetValue(cmd, out v) ? v : 0;
        }

        internal static void RegisterAll()
        {
            if (_init) return;
            _init = true;
            TextCommands.Register();
            EncodeHashCommands.Register();
            FileCommands.Register();
            SystemCommands.Register();
            NetCommands.Register();
            UnshareCommand.Register();
            NsenterCommand.Register();
            ShellCommands.Register();
            AwkCommands.Register();
            ExtraTextCommands.Register();
            SysInfoCommands.Register();
            NetInfoCommands.Register();
            MiscCommands.Register();
            ArchiveCommands.Register();
            ProcCommands.Register();
            NanoCommand.Register();
            SysDiagCommands.Register();
            PermCommands.Register();
            ChmpCommands.Register();
            UserCommands.Register();
            LessCommand.Register();
            JobCommands.Register();
            IntrospectCommands.Register();
            ProcCtlCommands.Register();
            NetExtraCommands.Register();
            CrontabCommands.Register();
            ManCommands.Register();

            foreach (var n in new[] { "ls", "find", "stat" }) Need[n] = 2;
            foreach (var n in new[] { "cat", "head", "tail", "nl", "tac", "rev", "wc", "cut", "paste",
                "sort", "uniq", "comm", "cmp", "grep", "egrep", "fgrep", "sed", "strings", "count",
                "od", "xxd", "file", "base32", "base64", "md5sum", "sha1sum", "sha224sum", "sha256sum",
                "sha384sum", "sha512sum", "sha3sum", "cksum", "crc32", "uuencode", "uudecode", "iconv" })
                Need[n] = 1;
            foreach (var n in new[] { "cp", "mv", "rm", "rmdir", "mkdir", "touch", "tee" }) Need[n] = 3;
        }

        internal static void RegisterCompletions()
        {
            try
            {
                var t = typeof(OS).Assembly.GetType("Hacknet.ProgramList");
                if (t == null) return;
                var f = t.GetField("programs", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                var list = f != null ? f.GetValue(null) as List<string> : null;
                if (list == null) return;
                foreach (var k in Map.Keys)
                    if (!list.Contains(k)) list.Add(k);
            }
            catch { }
        }
    }
}
