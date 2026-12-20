using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Coreutils
{
    /// <summary>
    /// man 手册系统：全命令 NAME/SYNOPSIS/DESCRIPTION/OPTIONS；
    /// man [cmd]、man -k KEYWORD（apropos/whatis 同）。
    /// </summary>
    internal static class ManCommands
    {
        private sealed class Page
        {
            internal string Name;
            internal string Synopsis;
            internal string Desc;
            internal string[] Options;
            internal string[] SeeAlso;
        }

        private static readonly Dictionary<string, Page> Pages = new Dictionary<string, Page>(StringComparer.OrdinalIgnoreCase);

        internal static void Register()
        {
            Commands.Add("man", Man);
            Commands.Add("whatis", Whatis);
            Commands.Add("apropos", Whatis);
            Build();
        }

        private static void Add(string name, string synopsis, string desc, string[] options, string[] seeAlso = null)
        {
            Pages[name] = new Page { Name = name, Synopsis = synopsis, Desc = desc, Options = options ?? new string[0], SeeAlso = seeAlso };
        }

        private static int Man(Ctx c, string[] a)
        {
            if (a.Length == 0)
            {
                c.Err.WriteLine("What manual page do you want?");
                c.Err.WriteLine("Usage: man [COMMAND] | man -k KEYWORD");
                return 1;
            }
            if (a[0] == "-k" || a[0] == "--apropos")
            {
                if (a.Length < 2) { c.Err.WriteLine("man: -k needs a keyword"); return 1; }
                return Search(c, a[1]);
            }
            if (a[0] == "-f")
            {
                if (a.Length < 2) { c.Err.WriteLine("man: -f needs a name"); return 1; }
                foreach (var name in a.Skip(1))
                {
                    Page pg;
                    if (Pages.TryGetValue(name, out pg))
                        c.Out.WriteLine(name + " (1)  - " + pg.Desc.Split('\n')[0]);
                    else { c.Err.WriteLine("whatis: " + name + ": nothing appropriate"); }
                }
                return 0;
            }
            Page p;
            if (!Pages.TryGetValue(a[0], out p))
            {
                // 未知命令：游戏内建命令也生成一页占位
                c.Out.WriteLine("No manual entry for " + a[0]);
                c.Out.WriteLine("(Hint: built-in Hacknet programs have no man pages; try `help`)");
                return 1;
            }
            var sb = new StringBuilder();
            sb.Append(a[0].ToUpperInvariant()).Append("(1)\n\n");
            sb.Append("NAME\n    ").Append(p.Name).Append(" - ").Append(p.Desc.Split('\n')[0]).Append("\n\n");
            sb.Append("SYNOPSIS\n    ").Append(p.Synopsis).Append("\n\n");
            sb.Append("DESCRIPTION\n");
            var descLines = p.Desc.Split('\n');
            for (int i = 1; i < descLines.Length; i++)
                sb.Append("    ").Append(descLines[i]).Append('\n');
            if (descLines.Length == 1) sb.Append("    ").Append(p.Desc).Append('\n');
            sb.Append('\n');
            if (p.Options.Length > 0)
            {
                sb.Append("OPTIONS\n");
                foreach (var o in p.Options) sb.Append("    ").Append(o).Append('\n');
                sb.Append('\n');
            }
            if (p.SeeAlso != null && p.SeeAlso.Length > 0)
            {
                sb.Append("SEE ALSO\n    ").Append(string.Join(", ", p.SeeAlso)).Append('\n');
            }
            // 分页模拟：Hacknet 终端无分页，直接输出并提示
            c.Out.Write(sb.ToString());
            c.Out.WriteLine("");
            c.Out.WriteLine("(Manual page " + a[0] + "(1) — Hacknet edition)");
            return 0;
        }

        private static int Search(Ctx c, string keyword)
        {
            int n = 0;
            var keys = keyword.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var kv in Pages)
            {
                bool hit = false;
                foreach (var k in keys)
                {
                    if (kv.Key.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        kv.Value.Desc.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        kv.Value.Synopsis.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)
                    { hit = true; break; }
                }
                if (!hit) continue;
                c.Out.WriteLine(kv.Key + " (1)  - " + kv.Value.Desc.Split('\n')[0]);
                n++;
            }
            if (n == 0)
            {
                c.Err.WriteLine(keyword + ": nothing appropriate.");
                return 1;
            }
            return 0;
        }

        private static int Whatis(Ctx c, string[] a)
        {
            if (a.Length == 0)
            {
                c.Err.WriteLine("Usage: whatis COMMAND... (apropos: same, searches descriptions)");
                return 1;
            }
            if (a[0] == "-r" || a[0] == "-w")
            {
                if (a.Length < 2) return 1;
                return Search(c, string.Join(" ", a.Skip(1).ToArray()));
            }
            int rc = 0;
            foreach (var name in a)
            {
                Page p;
                if (Pages.TryGetValue(name, out p))
                    c.Out.WriteLine(name + " (1)  - " + p.Desc.Split('\n')[0]);
                else
                {
                    c.Err.WriteLine(name + ": nothing appropriate.");
                    rc = 1;
                }
            }
            return rc;
        }

        // ── 手册数据 ─────────────────────────────────────────────
        private static void Build()
        {
            // 文本
            Add("cat", "cat [OPTIONS] [FILE]...", "concatenate files and print on the standard output", new[] { "-n  number all output lines", "-E  show $ at end of each line", "-T  show tabs as ^I" });
            Add("head", "head [OPTIONS] [FILE]...", "output the first part of files", new[] { "-n N  print first N lines", "-c N  print first N bytes" });
            Add("tail", "tail [OPTIONS] [FILE]...", "output the last part of files", new[] { "-n N  print last N lines", "-f  follow (single-shot in Hacknet)" });
            Add("nl", "nl [FILE]...", "number lines of files", null);
            Add("tac", "tac [FILE]...", "concatenate and print files in reverse", null);
            Add("rev", "rev [FILE]...", "reverse lines of a file", null);
            Add("wc", "wc [OPTIONS] [FILE]...", "print newline, word and byte counts", new[] { "-l  lines", "-w  words", "-c  bytes" });
            Add("cut", "cut [OPTIONS] [FILE]...", "remove sections from each line", new[] { "-d C  delimiter", "-f LIST  field list" });
            Add("paste", "paste [FILES]...", "merge lines of files", new[] { "-d LIST  delimiters", "-s  serial" });
            Add("sort", "sort [OPTIONS] [FILE]...", "sort lines of text files", new[] { "-r  reverse", "-n  numeric", "-u  unique", "-k N  key column" });
            Add("uniq", "uniq [OPTIONS] [INPUT]", "report or omit repeated lines", new[] { "-c  count", "-d  only repeated", "-u  only unique" });
            Add("comm", "comm FILE1 FILE2", "compare two sorted files line by line", new[] { "-1/-2/-3  suppress columns" });
            Add("cmp", "cmp FILE1 FILE2", "compare two files byte by byte", null);
            Add("diff", "diff [OPTIONS] FILE1 FILE2", "compare files line by line", new[] { "-u  unified format", "-i  ignore case", "-w  ignore whitespace" });
            Add("grep", "grep [OPTIONS] PATTERN [FILE]...", "print lines matching a pattern", new[] { "-i  ignore case", "-v  invert", "-n  line numbers", "-c  count", "-E  extended regex", "-F  fixed strings", "-r  recursive" });
            Add("sed", "sed [OPTIONS] SCRIPT [FILE]...", "stream editor", new[] { "-n  suppress output", "-e  script" });
            Add("strings", "strings [FILE]...", "print printable strings in files", null);
            Add("tee", "tee [OPTIONS] FILE...", "read stdin and write to stdout and files", new[] { "-a  append" });
            Add("tr", "tr [OPTIONS] SET1 [SET2]", "translate or delete characters", new[] { "-d  delete", "-s  squeeze repeats" });
            Add("fold", "fold [OPTIONS] [FILE]...", "wrap input lines to width", new[] { "-w N  width", "-s  break at spaces" });
            Add("expand", "expand [FILE]...", "convert tabs to spaces", new[] { "-t N  tabstops" });
            Add("unexpand", "unexpand [FILE]...", "convert spaces to tabs", null);
            Add("fmt", "fmt [OPTIONS] [FILE]...", "simple text formatter", new[] { "-w N  width" });
            Add("split", "split [OPTIONS] [INPUT [PREFIX]]", "split a file into pieces", new[] { "-l N  lines per piece", "-b N  bytes per piece" });
            Add("shuf", "shuf [OPTIONS] [FILE]", "generate random permutations", new[] { "-n N  output N lines", "-e  treat args as lines" });
            Add("od", "od [OPTIONS] [FILE]...", "dump files in octal and other formats", new[] { "-c  chars", "-x  hex", "-d  decimal" });
            Add("xxd", "xxd [OPTIONS] [FILE]", "hexdump", new[] { "-r  reverse" });
            Add("dos2unix", "dos2unix [FILE]...", "convert CRLF to LF", null);
            Add("unix2dos", "unix2dos [FILE]...", "convert LF to CRLF", null);
            Add("count", "count [FILE]...", "count lines (Hacknet builtin style)", null);

            // 编码/哈希
            Add("base32", "base32 [OPTIONS] [FILE]", "encode/decode base32", new[] { "-d  decode", "-w N  wrap width" });
            Add("base64", "base64 [OPTIONS] [FILE]", "encode/decode base64", new[] { "-d  decode", "-w N  wrap width (0=no wrap)" });
            Add("md5sum", "md5sum [FILE]...", "compute MD5 checksums", new[] { "-c  check" });
            Add("sha1sum", "sha1sum [FILE]...", "compute SHA-1 checksums", null);
            Add("sha256sum", "sha256sum [FILE]...", "compute SHA-256 checksums", null);
            Add("sha512sum", "sha512sum [FILE]...", "compute SHA-512 checksums", null);
            Add("sha3sum", "sha3sum [FILE]...", "compute SHA-3 (Keccak) checksums", null);
            Add("cksum", "cksum [FILE]...", "POSIX CRC checksum and count", null);
            Add("crc32", "crc32 [FILE]...", "CRC-32 checksum", null);
            Add("uuencode", "uuencode [FILE] NAME", "uuencode a file", null);
            Add("uudecode", "uudecode [FILE]", "decode a uuencoded file", null);
            Add("iconv", "iconv -f FROM -t TO [FILE]", "convert character encodings", new[] { "-f  from", "-t  to" });

            // 文件
            Add("cd", "cd [DIR]", "change the working directory", null, new[] { "pwd" });
            Add("ls", "ls [OPTIONS] [FILE]...", "list directory contents", new[] { "-l  long format with permissions", "-a  hidden", "-R  recursive" }, new[] { "chmod", "stat" });
            Add("cp", "cp [-r] SRC... DST", "copy files and directories", new[] { "-r/-R  recursive" });
            Add("mv", "mv SRC... DST", "move (rename) files", null);
            Add("rm", "rm [-rf] FILE...", "remove files or directories", new[] { "-r  recursive", "-f  force" });
            Add("mkdir", "mkdir [-p] DIR...", "create directories", new[] { "-p  parents" });
            Add("rmdir", "rmdir DIR...", "remove empty directories", null);
            Add("touch", "touch FILE...", "create empty files / update timestamps", null);
            Add("find", "find [PATH] [-name] [-type] [-size]", "search for files in a directory hierarchy", new[] { "-name PAT  glob name", "-type f|d  type", "-size +N  size" });
            Add("file", "file FILE...", "determine file type", null);
            Add("stat", "stat FILE...", "display file status incl. permissions", null, new[] { "chmod", "ls" });
            Add("basename", "basename PATH [SUFFIX]", "strip directory and suffix", null);
            Add("dirname", "dirname PATH", "strip last component", null);
            Add("pwd", "pwd", "print working directory", null);
            Add("which", "which COMMAND...", "locate a command", null);
            Add("ascii", "ascii", "show ASCII table", null);
            Add("unicode", "unicode [CODE]", "show unicode codepoints", null);
            Add("readlink", "readlink [FILE]", "print symlink target (simulated)", null);
            Add("realpath", "realpath [FILE]", "print canonical path", null);
            Add("ln", "ln [-s] TARGET LINK", "make links (simulated)", new[] { "-s  symbolic" });
            Add("du", "du [-s|-h] [PATH]", "estimate file space usage", new[] { "-s  summary", "-h  human" });
            Add("df", "df [-h]", "report filesystem disk space", null);
            Add("truncate", "truncate -s SIZE FILE", "shrink or extend file size", new[] { "-s SIZE  target size" });
            Add("mktemp", "mktemp [-d] [TEMPLATE]", "create temp file/dir", new[] { "-d  directory" });
            Add("shred", "shred [FILE]...", "overwrite a file to hide its contents", new[] { "-n N  passes", "-u  remove after" });

            // 系统/进程
            Add("echo", "echo [-e] [ARG...]", "display a line of text", new[] { "-e  escapes", "-n  no newline" });
            Add("printf", "printf FORMAT [ARG...]", "format and print data", null);
            Add("seq", "seq [FIRST] LAST", "print a sequence of numbers", null);
            Add("yes", "yes [STRING]", "output a string repeatedly (capped 5000 lines)", null);
            Add("test", "test EXPR | [ EXPR ]", "evaluate conditional expression", null, new[] { "[[", "if" });
            Add("env", "env [VAR=VALUE...] [CMD]", "run in modified environment / list", null);
            Add("printenv", "printenv [VAR...]", "print environment variables", null);
            Add("id", "id [USER]", "print user identity", null);
            Add("whoami", "whoami", "print current user", null);
            Add("kill", "kill [-9] PID|%JOB", "send a signal to a process", new[] { "-9  force", "%N  job id" }, new[] { "jobs", "killall" });
            Add("killall", "killall [-q] NAME", "kill processes by name", null);
            Add("killall5", "killall5 [-o PID]", "kill all processes except shell and self", new[] { "-o PID  omit" });
            Add("pkill", "pkill [-f] PATTERN", "kill processes by pattern", new[] { "-f  full cmdline" });
            Add("pgrep", "pgrep [-f] PATTERN", "find processes by pattern", null);
            Add("pidof", "pidof NAME", "find PID of a program", null);
            Add("clear", "clear", "clear the terminal screen", null);
            Add("xargs", "xargs [CMD]", "build and execute command lines from stdin", null);
            Add("ps", "ps [-a|-e|-f|-p PID|-C NAME]", "report process status (NI column shows nice)", new[] { "-f  full format", "-p PID  specific" }, new[] { "top", "nice" });
            Add("top", "top [-b] [-o COL]", "display processes (RAM-sorted, shows unshare layers)", null, new[] { "ps" });
            Add("pstree", "pstree", "show process tree", null);
            Add("uname", "uname [-a|-s|-n|-r|-m]", "print system information", new[] { "-a  all" });
            Add("hostname", "hostname", "show the system hostname", null);
            Add("uptime", "uptime", "show uptime (game session time)", null);
            Add("date", "date [+FORMAT]", "print game-time date", null);
            Add("free", "free [-m|-k|-h]", "display RAM usage", null);
            Add("nproc", "nproc", "print processor count", null);
            Add("sync", "sync", "flush filesystem buffers (no-op)", null);
            Add("time", "time COMMAND", "time a command", null);
            Add("sleep", "sleep N", "delay for N seconds (game seconds)", null);
            Add("watch", "watch [-n SEC] CMD", "execute a program periodically (single pass in Hacknet)", null);
            Add("timeout", "timeout SEC CMD", "run a command with a time limit", null);
            Add("nohup", "nohup CMD", "run immune to hangups (runs once detached)", null);
            Add("nice", "nice [-n N] [CMD]", "run a program with modified nice value", new[] { "-n N  adjustment" }, new[] { "renice" });
            Add("renice", "renice PRIORITY [-p PID...]", "alter priority of running processes", null, new[] { "nice" });
            Add("taskset", "taskset MASK CMD", "set process CPU affinity (simulated)", null);
            Add("ionice", "ionice [-c C] [-n N] CMD", "set process I/O scheduling class (simulated)", null);
            Add("fuser", "fuser [-k] FILE...", "identify processes using files", new[] { "-k  kill them" }, new[] { "lsof" });
            Add("lsof", "lsof [-i] [NAME]", "list open files (nano holds; -i lists listening ports)", new[] { "-i  network" });
            Add("pmap", "pmap PID", "report memory map of a process", null);
            Add("pwdx", "pwdx PID", "report current working directory of a process", null);
            Add("bc", "bc [-dc] [EXPR]", "arbitrary-precision calculator", new[] { "-dc  decimal" });
            Add("dc", "dc [-e EXPR]", "reverse-polish calculator", null);
            Add("factor", "factor N", "prime factorization", null);
            Add("cal", "cal [MONTH YEAR]", "display a calendar", null);
            Add("dmesg", "dmesg [-c] [-h]", "print kernel ring buffer", new[] { "-c  clear after print", "-h  human" }, new[] { "lsmod" });
            Add("vmstat", "vmstat", "report virtual memory statistics (simulated)", null);
            Add("iostat", "iostat", "report CPU and I/O statistics (simulated)", null);
            Add("lscpu", "lscpu", "display CPU architecture information (simulated)", null);
            Add("lspci", "lspci [-k]", "list PCI devices (simulated)", new[] { "-k  kernel drivers" });
            Add("lsmod", "lsmod", "show loaded kernel modules (reflects unshare/proxy/firewall)", null, new[] { "dmesg" });

            // shell
            Add("sh", "sh", "start a new shell session (terminal reset)", null, new[] { "zsh", "exit" });
            Add("zsh", "zsh", "start a zsh-style session (reads /home/.zshrc, PS1 support)", null, new[] { "sh" });
            Add("exit", "exit", "leave current shell session / fallback to game exit", null);
            Add("export", "export VAR=VALUE", "set session environment variables", null);
            Add("unset", "unset VAR...", "remove variables/positionals", null);
            Add("set", "set ARGS...", "set positional parameters", null);
            Add("shift", "shift [N]", "shift positional parameters", null);
            Add("source", "source FILE | . FILE", "execute commands from a file in this session", null);
            Add("eval", "eval ARGS...", "construct command by concatenating args", null);
            Add("alias", "alias [NAME=VALUE]", "define or display command aliases", null);
            Add("type", "type CMD...", "display how a command would be interpreted", null, new[] { "hash" });
            Add("hash", "hash [-r] [CMD]", "remember command locations", null);
            Add("help", "help [BUILTIN]", "display help about shell builtins", null, new[] { "man" });
            Add("trap", "trap [HANDLER] [SIGNAL...]", "record trap handlers (EXIT supported)", null);
            Add("ulimit", "ulimit [-a]", "show resource limits", null);
            Add("umask", "umask [MODE]", "set file mode creation mask", null, new[] { "chmod" });
            Add("jobs", "jobs", "list background jobs", null, new[] { "fg", "bg" });
            Add("fg", "fg [%N]", "wait for a background job (bring to foreground)", null, new[] { "bg", "jobs" });
            Add("bg", "bg [%N]", "resume a job in background (no-op, jobs run continuously)", null, new[] { "fg" });
            Add("wait", "wait [%N]", "wait for background jobs to finish", null, new[] { "fg" });
            Add("stty", "stty [size|-g|-a]", "change and print terminal line settings (simulated)", new[] { "size  print rows cols" });
            Add("reset", "reset", "reset the terminal", null, new[] { "clear", "stty" });
            Add("tty", "tty", "print the terminal device name", null);
            Add("logname", "logname", "print login name", null, new[] { "whoami" });
            Add("su", "su [-] [USER [PASS]]", "switch user (password via stdin when remote non-admin)", null, new[] { "passwd", "whoami" });
            Add("passwd", "passwd [USER]", "change password (new password from stdin)", null, new[] { "su" });
            Add("groups", "groups [USER]", "print group memberships", null);
            Add("who", "who [-b]", "show logged-in users", null, new[] { "last" });
            Add("last", "last", "show login history (simulated)", null);
            Add("crontab", "crontab [-l | -e | -r | FILE]", "maintain crontab files (stored in /var/spool/cron/crontabs)", new[] { "-l  list", "-e  edit in nano", "-r  remove" }, new[] { "nano" });

            // 网络
            Add("ping", "ping [-c N] HOST", "send ICMP echo to a host (LAN via links, rest via internet)", new[] { "-c N  packet count" });
            Add("ping6", "ping6 [-c N] HOST", "send ICMPv6 echo (IPv6-mapped addresses)", null, new[] { "ping" });
            Add("traceroute", "traceroute HOST", "trace network path via BFS topology", null);
            Add("traceroute6", "traceroute6 HOST", "trace path with IPv6 addresses", null, new[] { "traceroute" });
            Add("tracepath", "tracepath HOST", "trace path (like traceroute, simplified)", null);
            Add("netstat", "netstat", "show open ports and services", null, new[] { "ss" });
            Add("ss", "ss", "another utility to investigate sockets", null, new[] { "netstat" });
            Add("nslookup", "nslookup HOST", "query host info (simulated DNS)", null);
            Add("host", "host HOST", "DNS lookup utility", null, new[] { "nslookup" });
            Add("ifconfig", "ifconfig", "configure/show network interfaces", null, new[] { "ip" });
            Add("route", "route", "show kernel IP routing table", null, new[] { "ip" });
            Add("arp", "arp [-a|-d]", "show/flush the ARP cache (LAN neighbors from links)", new[] { "-a  show all", "-d  flush" }, new[] { "arping", "ip" });
            Add("arping", "arping [-c N] HOST", "send ARP requests to LAN neighbors", new[] { "-c N  count", "-I IF  interface" }, new[] { "arp", "ping" });
            Add("ip", "ip {addr|link|route|neigh}", "show/manipulate routing, devices, tunnels", new[] { "addr  addresses", "link  interfaces", "route  routes", "neigh  ARP cache" }, new[] { "ifconfig", "route" });
            Add("ipcalc", "ipcalc CIDR", "calculate IP network information (network/broadcast/host range)", null);
            Add("telnet", "telnet HOST PORT", "connect to a port and show its banner", null, new[] { "nc" });
            Add("tftp", "tftp HOST {get|put} FILE", "trivial file transfer (requires port 69 on target)", new[] { "get REMOTE [LOCAL]", "put LOCAL [REMOTE]" }, new[] { "wget" });
            Add("whois", "whois DOMAIN", "query domain registry records (real or synthesized)", null, new[] { "host" });
            Add("nc", "nc [-z] HOST PORT", "arbitrary TCP connections and listens", new[] { "-z  scan" });
            Add("wget", "wget URL", "retrieve a file from a reachable host", null);
            Add("ftpget", "ftpget HOST FILE", "fetch a file from a reachable host", null);
            Add("ftpput", "ftpput HOST FILE", "upload a file to a reachable host", null);

            // 归档/unshare/编辑器
            Add("tar", "tar -c|-x|-t -f ARCHIVE [FILES]", "tape archiver (HGZ1 marker format)", new[] { "-c  create", "-x  extract", "-t  list" }, new[] { "gzip", "zip" });
            Add("gzip", "gzip [-k] FILE", "compress (HGZ1 format)", new[] { "-k  keep original" });
            Add("gunzip", "gunzip FILE", "decompress gzip", null);
            Add("bzip2", "bzip2 [-k] FILE", "compress (HBZ2)", null);
            Add("xz", "xz [-k] FILE", "compress (HXZ1)", null);
            Add("zip", "zip ARCHIVE FILES...", "package and compress (HZIP)", null, new[] { "unzip" });
            Add("unzip", "unzip ARCHIVE", "extract zip files", null);
            Add("unshare", "unshare [--display|--ram|--netmap|--all] [-- CMD]", "run command in new namespace layer (OverlayFS semantics; kill to revert)", new[] { "--display  Display layer", "--ram  RAM layer", "--netmap  netmap layer", "--all  all three" }, new[] { "nsenter" });
            Add("nsenter", "nsenter -t PID [-- CMD]", "enter the namespaces of a running unshare process", new[] { "-t PID  target" }, new[] { "unshare" });
            Add("nano", "nano [FILE]", "GNU nano style editor in the Display block", new[] { "^O write  ^X exit  ^W search  ^K cut" }, new[] { "less" });
            Add("pico", "pico [FILE]", "alias of nano", null);
            Add("vi", "vi [FILE]", "alias of nano (minimal vi emulation)", null);
            Add("less", "less [FILE]", "page through text in the Display block (j/k/space/b/g/G/q)", null, new[] { "more", "nano" });
            Add("more", "more [FILE]", "file perusal filter (simpler less)", null, new[] { "less" });
            Add("awk", "awk [-F C] [-v VAR=V] 'PROGRAM'", "pattern scanning and text processing language", new[] { "-F  field separator", "-v  variable" });
            Add("expr", "expr EXPR", "evaluate expressions", null);
            Add("man", "man [-k KEYWORD] [CMD]", "an interface to the command manuals", new[] { "-k  keyword search", "-f  short descriptions" }, new[] { "whatis", "help" });
            Add("whatis", "whatis CMD...", "display one-line manual descriptions", null, new[] { "man" });
            Add("apropos", "apropos KEYWORD...", "search manual descriptions", null, new[] { "man" });
            Add("chmod", "chmod [-R] MODE FILE...", "change file mode bits (simulated permission store)", new[] { "-R  recursive", "MODE  octal (644) or symbolic (u+x)" }, new[] { "chown", "ls" });
            Add("chmp", "chmp <mode> <target> [options]", "enhanced chmod: 10-char symbolic modes (rwsr-xr-t), octal, +append, -subtract, --copy, --create device nodes", new[] { "Symbolic  -rwxr-x--x / drwx--x--t / crw-rw-rw- (s/S suid, s/S sgid, t/T sticky)", "Octal  755 / 4755 / 1777", "+perms --append  OR-permissions onto existing", "-octal  per-group subtraction (floor 0)", "--copy DST  apply mode to target's perms, write to DST", "--create -c M,N  create char device node record", "--create -b M,N  create block device node record" }, new[] { "chmod", "chown" });
            Add("chown", "chown [-R] USER[:GROUP] FILE...", "change file owner and group (admin only)", new[] { "-R  recursive" }, new[] { "chgrp" });
            Add("chgrp", "chgrp [-R] GROUP FILE...", "change group ownership", new[] { "-R  recursive" }, new[] { "chown" });
            Add("md5", "md5 FILE", "MD5 hash (alias of md5sum)", null);
            // 别名与补充条目
            Add("egrep", "egrep [OPTIONS] PATTERN [FILE]...", "extended regex grep (alias of grep -E)", null, new[] { "grep", "fgrep" });
            Add("fgrep", "fgrep [OPTIONS] PATTERN [FILE]...", "fixed-string grep (alias of grep -F)", null, new[] { "grep" });
            Add("bunzip2", "bunzip2 FILE", "decompress bzip2 (HBZ2)", null, new[] { "bzip2", "bzcat" });
            Add("bzcat", "bzcat FILE", "decompress bzip2 to stdout", null, new[] { "bzip2" });
            Add("unxz", "unxz FILE", "decompress xz (HXZ1)", null, new[] { "xz" });
            Add("xzcat", "xzcat FILE", "decompress xz to stdout", null, new[] { "xz" });
            Add("zcat", "zcat FILE", "decompress gzip to stdout", null, new[] { "gzip" });
            Add("netcat", "netcat [-z] HOST PORT", "alias of nc", null, new[] { "nc" });
            Add("true", "true", "do nothing, successfully (exit 0)", null, new[] { "false" });
            Add("false", "false", "do nothing, unsuccessfully (exit 1)", null, new[] { "true" });
            Add("sum", "sum [FILE]...", "checksum and count blocks (BSD sum)", null, new[] { "cksum" });
            Add("local", "local VAR=VALUE...", "create a function-local variable", null, new[] { "export" });
            Add("return", "return [N]", "return from a shell function with exit code N", null, new[] { "function" });
            Add("read", "read VAR...", "read a line from stdin into variables", null, new[] { "local" });
            Add(".", ". FILE", "alias of source", null, new[] { "source" });
            Add("[", "[ EXPR ]", "alias of test (requires closing ])", null, new[] { "test", "[[" });
            Add("[[", "[[ EXPR ]]", "extended test (&&/|| safe inside)", null, new[] { "test" });
        }
    }
}
