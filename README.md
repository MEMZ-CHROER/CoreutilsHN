# CoreutilsHN-CSEL

Hacknet 终端 coreutils 扩展 —— CSEL 的独立附属 mod（独立 csproj / 独立程序集 / 独立 GUID）。
软依赖 CSEL：CSEL 存在时主菜单在 `+CSEL v1.8.0` 正下方用品红绘制 `+ Coreutils v1.2.0`，并可与 CSEL 命令在同一条管道中混用；CSEL 缺失时独立工作。

## 构建

```bat
cd CSEL\COREUTILS
dotnet build CoreutilsHN-CSEL.csproj -p:OpenHacknet=true   :: OpenHacknet（AnyCPU）
dotnet build CoreutilsHN-CSEL.csproj -p:OpenHacknet=false  :: 原版 Steam HN（x86）
```

构建后自动部署：
- OpenHacknet 版 → `OpenHacknet-main\bin\Debug\net472\BepInEx\plugins\CoreutilsHN.dll` 与 `OpenHacknet-main\BepInEx5\plugins\`（防止重建游戏时被覆盖）
- 原版 → `CSEL\COREUTILS\CoreutilsHN.dll`

## Shell 能力

- 管道 `|`，并列 `&&`、`||`、`;`
- 重定向 `>`、`>>`（写入游戏内当前目录的文件）
- 引号 `'...'`、`"..."` 与反斜杠转义
- `$VAR` / `${VAR}` 变量展开，`$1..$9` / `$@` / `$*` / `$#` 位置参数展开
- 通配符 glob 展开：`*`、`?`、`[abc]`、`[a-z]`、`[^abc]`（作用于目标机当前目录）
- **控制流**：`if … then … else … fi`、`for VAR in … do … done`、`while … do … done`，支持嵌套
- Shell 内建：`export` `unset` `set` `shift` `source`（`.`）`eval` `alias` `[` / `[[`
- **`$(...)` 命令替换**：在参数位置直接执行子命令，结果作为参数传入。支持嵌套（`echo $(base64 -d $(cat file))`）。
  - `analyze` 在 `$(...)` 中会同步刷新 delayer 动画，保证输出被捕获。
  - 结果若含空格/换行会被包裹为单个参数 token；若为单个词则原样插入。
- **`$(( EXPR ))` 算术展开**：`+ - * / %`、`**` 幂、括号、变量名直接引用（`echo $((x*2+1))`）。
- **函数**：`function name() { ... }` / `name() { ... }` / `function name { ... }` 三种写法；`name args...` 调用（位置参数 `$1..$n` 自动绑定，调用后恢复）；`local VAR=值` 函数局部变量；`return N` 从函数返回退出码。
- **`case VAR in pat|pat) ... ;; esac`**：glob 模式匹配分支（`*` 兜底）。
- **here-doc**：`CMD <<TAG TEXT TAG` 单行变体（TEXT 作为 CMD 的 stdin），`echo $'\\n'` 转义换行。
- **`read VAR...`**：从 stdin 读一行赋值给变量（`echo "a b" | read x y`）。
- **`sh` / `zsh` 会话**：`sh` 重新起一个终端（清空历史，提示符 `> `）；`zsh` 等同 `sh` 但启动时读取并逐行执行 `/home/<user>/.zshrc`（`KEY=value` 视为 export、`alias x=y`、`#` 注释）；`exit` 退出当前会话并恢复上一层终端状态。
- 管道中间段输出完全静默；只有最后一段显示到终端
- 管道/组合中的非 coreutils 命令会委托给游戏原版（含 CSEL 的 `cxxx` 命令），输出被捕获后送入管道

## 命令（208 条，含别名）

| 分类 | 命令 |
|---|---|
| 文本处理 | cat head tail nl tac rev wc cut paste sort uniq comm cmp grep egrep fgrep sed strings tee count od xxd tr fold expand unexpand fmt |
| 文本/对比/拆分 | awk diff split shuf expr sum dos2unix unix2dos |
| 编码/哈希 | base32 base64 md5sum sha1sum sha224sum sha256sum sha384sum sha512sum sha3sum cksum crc32 uuencode uudecode iconv |
| 文件 | cd ls cp mv rm rmdir mkdir touch find file stat basename dirname pwd which ascii unicode readlink realpath ln du df truncate mktemp shred |
| 归档/压缩 | tar gzip gunzip zcat bzip2 bunzip2 bzcat xz unxz xzcat zip unzip |
| 系统/进程 | echo printf seq yes true false test env printenv id whoami kill killall pkill pgrep pidof clear xargs top ps pstree bc dc factor cal watch timeout nohup sleep time sync nproc uname hostname uptime date free |
| Shell 会话/内建 | sh zsh exit export unset set shift source . eval alias [ [[ jobs fg bg wait type hash help trap ulimit |
| 用户/权限 | su passwd tty logname groups who last chmod chmp chown chgrp umask |
| 查看/终端 | less more stty reset tty man whatis apropos |
| 进程调度/资源 | nice renice taskset ionice fuser lsof pmap pwdx killall5 |
| 网络 | ping nc netcat wget ftpget ftpput traceroute tracepath netstat ss nslookup host ifconfig route arp arping ip ipcalc telnet tftp whois ping6 traceroute6 |
| 系统诊断 | dmesg vmstat iostat lscpu lspci lsmod |
| 定时任务 | crontab |
| 容器 | unshare nsenter |

## 语义说明

- 命令作用于“当前连接的机器”（`connectedComp ?? thisComputer`），与游戏内置命令一致。
- 读文件内容需要管理员权限（与 `cat` 一致）；列目录需要已登录（与 `ls` 一致）；写操作需要管理员/本机（与 `rm/mv` 一致）。
- `find`、`mkdir`、`cat`、`ls`、`cp`、`mv`、`rm`、`kill`、`clear` 等裸命令由本 mod 接管（Linux 语义与参数）；CSEL 的 `cfind`、`cmkdir` 等 `c` 前缀命令不受影响。
- 网络模型：`Computer.links` 连通分量视为 LAN（ping 低延迟），其余 `netMap.nodes` 视为互联网可达。`wget/ftpget/ftpput` 直接操作游戏内主机的文件树。
- 游戏剧情/Daemon 通过 `os.execute(...)` 发起的命令不会被拦截（只处理玩家在终端输入的原始行）。
- `unshare [--display|-d] [--ram|-r] [--netmap|-n] [--all|-a] [-- command...]`：OverlayFS 式容器层（进程占 34 RAM，在 `ps` 中可见）。`--display` 快照并回滚 Display 状态与 `displayCache`；`--ram` 为新进程提供独立 RAM 层（容量等于总 RAM，本层占满按正常 RAM 报 Insufficient Memory），层内新建进程在该层退出时全部销毁；`--netmap` 记录并回滚 `visibleNodes`，新 scan/connect 的节点在叠加层上高亮标记。支持嵌套（`unshare --ram -- unshare --ram -- unshare --ram` 为三层，按 L1/L2/L3 显示），子层退出只移除自身，父层退出级联移除子层；杀掉进程（`kill <PID>` / `pkill unshare` / `killall unshare`）即回滚到创建该层时的状态。
- `unshare <flags> -- <command>`：在前台 Upperdir 中运行命令；例如 `unshare --ram -- Decypher file.enc` 让 Decypher 进程运行在该 RAM 层内，执行完毕立刻销毁 Upperdir；`unshare --display -- sh` 在该 Display 层内启动新终端，终端产生的所有 Display 结果都体现在 Display Upperdir 中，退出 sh 或杀掉 unshare 时 Upperdir 销毁并回滚。
- `sh` / `exit`：`sh` 重新起一个终端（清空终端历史与命令历史，默认提示符 `> `），`exit` 退出当前终端层并恢复上一层终端状态。
- `nsenter -t <PID> [--display|-d] [--ram|-r] [--netmap|-n] [--all|-a] [-- command...]`：进入目标 `unshare` 进程已有的命名空间层（不新建层、不改变目标生命周期）。默认进入目标拥有的全部命名空间，也可只进入指定层（目标没有该层时报错）；运行期间在 `ps` 中显示为可 kill 的 `nsenter` 临时进程（占 24 RAM），进入的进程/终端会话共享目标层状态，退出或 kill nsenter 会终止其会话/子进程但不影响目标层；无子命令时默认启动 `sh` 新终端。在目标 RAM 层内启动的进程会归属该层，目标层销毁时 nsenter 及其会话一并终止。
- `nano` / `pico` / `vi`：GNU nano 风格交互式编辑器，以 Display 块可点击程序形式运行——在 Display 模块内渲染编辑器（文件头、行号、可移动光标、`^`帮助栏、`Ctrl-X` 关闭按钮）；键盘可编辑（增删、光标移动、分页、`^W` 查找、`^A/^K` 标记剪切、`^C/^V` 复制粘贴），`^O` 保存到目标机文件、`^X` 退出；支持 `nano [文件]` 打开现有文件或直接编辑目标机文件树。
- **`less` / `more`**：分页查看器，以 Display 块可点击程序形式运行（复用 nano 的焦点机制：点击 Display 获焦、点击终端还焦）。支持 `j/k` 逐行、`Space/b` 翻页、`g/G` 跳头尾、`q` 退出、右下角百分比；`less FILE` 打开文件、管道数据进入分页（`ls | less`）；`more` 为简化百分比模式。
- **作业控制**：`CMD &` 把 pipeline 放入后台作业（Hacknet 中真实并发运行），`jobs` 列出、`fg [%N]` 等待并取回退出码、`bg`/`wait [%N]` 等待全部或指定作业；`kill %N` 终止后台作业。
- **权限位**：`chmod`（八进制 `644` 与符号 `u+x,g-w,o=r`，`-R` 递归）、`chown user:group`（需本机/adminIP）、`chgrp`、`umask`（会话掩码，影响新文件默认权限）；`ls -l` 与 `stat` 显示真实权限列与属主；管道重定向 `>` 在写入前检查文件/父目录的 w 位，读类命令检查 r 位。
- **`chmp`**（chmod 增强，移植自 chmp 1.0）：十字符符号模式 `-rwxr-x--x` / `drwx--x--t` / `crw-rw-rw-`（`s`/`S` suid 开/关、`s`/`S` sgid、`t`/`T` sticky，类型字符仅校验不改变目标类型）；八进制 `755`/`4755`/`1777`（第 4 位为特殊位）；`+rwx------ --append` 按位或追加；`-7133` 逐组八进制减法（负数归零，`-7777` 连特殊位一起清）；`chmp ---------- SRC --copy DST` 把模式应用到 SRC 现有权限后写到 DST（SRC 本身不变）；`chmp 666 /dev/null --create -c "1,3"` 模拟 mknod 创建设备节点记录（`stat` 显示 char/block major,minor）。
- **用户**：`su [-] [USER]` 切换目标机 `currentUser`（本机/adminIP 免密，远程需密码校验 `Computer.users`）；`passwd` 从 stdin 读新密码改写 `UserDetail`（struct 写回）；`tty/logname/groups/who/last` 输出会话信息。
- **进程调度**：每个进程有模拟的 nice/affinity/io 元数据（`ProcMeta`，addExe 时自动盖章）；`nice -n N CMD` 前缀注入、`renice N PID` 改运行中进程、`taskset/ionice` 同理；`ps -f` 与 `top` 显示 NI 列。
- **`crontab`**：`-l` 列出 / `-e` 在 nano 中编辑 / `-r` 移除 / 文件或 stdin 安装（5 字段 cron 格式，`*`、数字、`*/n`、`a-b`、逗号列表均支持）；条目存 `/sys/.csel-crontab.<user>`（隐藏元数据文件）；`crond` 调度器随游戏主循环每帧检查，按游戏时间（os.timer，1 现实秒 = 1 游戏分钟）触发匹配任务，后台线程执行。
- **`man`**：全部命令的 NAME/SYNOPSIS/DESCRIPTION/OPTIONS/SEE ALSO 手册页；`man -k KEYWORD` 关键字搜索（`whatis`/`apropos` 同义）。
- **`dmesg`**：内核环形日志（每机 256 条）；启动时写入按计算机指纹生成的模拟引导序列；unshare/nsenter/ForkBomb/su/cron/权限拒绝等事件实时追加；`-c` 清空。
- **持久化与零侵入**：权限位（chmod/chmp/chown 的 mode/special/owner 与设备节点）与 crontab 条目实时落盘到目标机文件树根的 `/.csel-perms.db` / `/.csel-crontab.<user>` —— 随游戏存档序列化保存（读档自动恢复）、随联机存档共享（其他玩家装了 CoreutilsHN 就能看到同样的权限/定时任务）。这些 `.csel-*` 元数据文件对 `ls`（含 `-a`）、`find`、`du`、glob、`cat`、`rm` 全部不可见，且**不创建任何新文件夹**（`/var` 已移除）——未安装 CoreutilsHN 的玩家看到的文件系统与原版完全一致。
- **ForkBomb 蓝屏防护**：运行在 unshare RAM 层内的 ForkBomb 内存喷射被限制在该层容量内；层满时在该层内 OOM 终止 ForkBomb 并报 Insufficient Memory，不会触发主机 `crash` / 蓝屏。
