# CoreutilsHN

Hacknet 终端 coreutils 扩展 BepInEx 插件。

为原版 Steam Hacknet（net472 / x86 / BepInEx 5 / 0Harmony）提供 155 条 Linux coreutils 风格命令，
支持管道、并列操作符、重定向、变量展开、通配符 glob、控制流（if/for/while）、`$(...)` 命令替换（含嵌套）。

## 特性

- **管道** `|`、**并列** `&&` / `||` / `;`、**重定向** `>` / `>>`
- **引号** `'...'` / `"..."` 与反斜杠转义
- **变量展开** `$VAR` / `${VAR}`，位置参数 `$1..$9` / `$@` / `$*` / `$#`
- **通配符 glob** `*` / `?` / `[abc]` / `[a-z]` / `[^abc]`（作用于目标机当前目录）
- **控制流** `if … then … else … fi`、`for VAR in … do … done`、`while … do … done`（支持嵌套）
- **Shell 内建** `export` `unset` `set` `shift` `source`（`.`）`eval` `alias` `[` / `[[`
- **`sh` / `zsh` 会话**：`sh` 重新起终端（清空历史），`zsh` 启动时读取并执行 `/home/<user>/.zshrc`；`exit` 恢复上一层终端
- **`$(...)` 命令替换**：参数位置直接执行子命令，结果作为参数传入，支持多层嵌套
  - 例：`echo $(base64 -d $(cat file.enc))`
  - `analyze` 在 `$(...)` 中自动同步刷新 delayer 动画，保证输出被完整捕获
- **委托执行**：管道/组合中的非 coreutils 命令（含游戏内置、CSEL `cxxx` 命令）自动委托给游戏原版，
  输出被捕获后送入管道
- **输出静默**：管道中间段完全静默，只有最后一段显示到终端

## 命令列表（155 条）

| 分类 | 命令 |
|---|---|
| 文本处理 | `cat` `head` `tail` `nl` `tac` `rev` `wc` `cut` `paste` `sort` `uniq` `comm` `cmp` `grep` `egrep` `fgrep` `sed` `strings` `tee` `count` `od` `xxd` `tr` `fold` `expand` `unexpand` `fmt` |
| 文本/对比/拆分 | `awk` `diff` `split` `shuf` `expr` `sum` `dos2unix` `unix2dos` |
| 编码/哈希 | `base32` `base64` `md5sum` `sha1sum` `sha224sum` `sha256sum` `sha384sum` `sha512sum` `sha3sum` `cksum` `crc32` `uuencode` `uudecode` `iconv` |
| 文件 | `cd` `ls` `cp` `mv` `rm` `rmdir` `mkdir` `touch` `find` `file` `stat` `basename` `dirname` `pwd` `which` `ascii` `unicode` `readlink` `realpath` `ln` `du` `df` `truncate` `mktemp` `shred` |
| 归档/压缩 | `tar` `gzip` `gunzip` `zcat` `bzip2` `bunzip2` `bzcat` `xz` `unxz` `xzcat` `zip` `unzip` |
| 系统/进程 | `echo` `printf` `seq` `yes` `true` `false` `test` `env` `printenv` `id` `whoami` `kill` `killall` `pkill` `pgrep` `pidof` `clear` `xargs` `top` `ps` `pstree` `bc` `dc` `factor` `cal` `watch` `timeout` `nohup` `sleep` `time` `sync` `nproc` `uname` `hostname` `uptime` `date` `free` |
| 编辑器 | `nano` `pico` `vi` |
| Shell 会话/内建 | `sh` `zsh` `exit` `export` `unset` `set` `shift` `source` `.` `eval` `alias` `[` `[[` |
| 网络 | `ping` `nc` `netcat` `wget` `ftpget` `ftpput` `traceroute` `tracepath` `netstat` `ss` `nslookup` `host` `ifconfig` `route` |
| 容器 | `unshare` `nsenter` |

## 构建

### 前置条件

仓库 `dependencies/` 目录下已包含所需全部 DLL：

| 文件 | 说明 |
|---|---|
| `BepInEx.Core.dll` | BepInEx 5 核心 |
| `BepInEx.Hacknet.dll` | BepInEx 5 Hacknet 扩展 |
| `0Harmony.dll` | Harmony 2 运行时补丁 |
| `Hacknet.exe` | 原版 Steam Hacknet 主程序（作为编译引用） |
| `FNA.dll` | FNA 游戏框架 |

### 编译

```bat
dotnet build CoreutilsHN.csproj
```

输出 → `bin\net472\CoreutilsHN.dll`。

### 部署

将编译产物放入游戏目录：

```
<gameDir>/
  BepInEx/plugins/CoreutilsHN.dll
```

## 与 CSEL 的关系

- 软依赖：CSEL 存在时主菜单在其版本行正下方绘制品红 `+ Coreutils v1.0.0`；
  CSEL 缺失时显示 `* CSEL Not Found !` 并照常工作。
- 管道/组合命令中可直接混用 CSEL 的 `cxxx` 命令，例如：
  ```
  csysinfo | grep -i security
  cfind x && ls /bin
  ```
- 独立 GUID（`dev.csel.coreutils`）、独立程序集（`CoreutilsHN`）、独立 Harmony owner，
  与 CSEL 无代码耦合。

## 语义说明

- 命令作用于"当前连接的机器"（`connectedComp ?? thisComputer`），与游戏内置命令一致。
- 读文件内容需要管理员权限；列目录需要已登录；写操作需要管理员/本机。
- `find`、`mkdir`、`cat`、`ls`、`cp`、`mv`、`rm`、`kill`、`clear` 等裸命令由本 mod 接管（Linux 语义）；
  CSEL 的 `cfind`、`cmkdir` 等 `c` 前缀命令不受影响。
- 网络模型：`Computer.links` 连通分量视为 LAN（`ping` 低延迟），其余 `netMap.nodes` 视为互联网可达。
  `wget`/`ftpget`/`ftpput` 直接操作游戏内主机的文件树。
- 游戏剧情/Daemon 通过 `os.execute(...)` 发起的命令不会被拦截（只处理玩家在终端输入的原始行）。
- `unshare [--display|-d] [--ram|-r] [--netmap|-n] [--all|-a] [-- command...]`：OverlayFS 式容器层（进程占 34 RAM，在 `ps` 中可见）。`--display` 快照并回滚 Display 状态与 `displayCache`；`--ram` 为新进程提供独立 RAM 层（容量等于总 RAM，本层占满按正常 RAM 报 Insufficient Memory），层内新建进程在该层退出时全部销毁；`--netmap` 记录并回滚 `visibleNodes`，新 scan/connect 的节点在叠加层上高亮标记。支持嵌套（`unshare --ram -- unshare --ram -- unshare --ram` 为三层，按 L1/L2/L3 显示），子层退出只移除自身，父层退出级联移除子层；杀掉进程（`kill <PID>` / `pkill unshare` / `killall unshare`）即回滚到创建该层时的状态。
- `unshare <flags> -- <command>`：在前台 Upperdir 中运行命令；例如 `unshare --ram -- Decypher file.enc` 让 Decypher 进程运行在该 RAM 层内，执行完毕立刻销毁 Upperdir；`unshare --display -- sh` 在该 Display 层内启动新终端，终端产生的所有 Display 结果都体现在 Display Upperdir 中，退出 sh 或杀掉 unshare 时 Upperdir 销毁并回滚。
- `sh` / `exit`：`sh` 重新起一个终端（清空终端历史与命令历史，默认提示符 `> `），`exit` 退出当前终端层并恢复上一层终端状态。
- `nsenter -t <PID> [--display|-d] [--ram|-r] [--netmap|-n] [--all|-a] [-- command...]`：进入目标 `unshare` 进程已有的命名空间层（不新建层、不改变目标生命周期）。默认进入目标拥有的全部命名空间，也可只进入指定层（目标没有该层时报错）；运行期间在 `ps` 中显示为可 kill 的 `nsenter` 临时进程（占 24 RAM），进入的进程/终端会话共享目标层状态，退出或 kill nsenter 会终止其会话/子进程但不影响目标层；无子命令时默认启动 `sh` 新终端。在目标 RAM 层内启动的进程会归属该层，目标层销毁时 nsenter 及其会话一并终止。
- `nano` / `pico` / `vi`：GNU nano 风格交互式编辑器，以 Display 块可点击程序形式运行——在 Display 模块内渲染编辑器（文件头、行号、可移动光标、`^`帮助栏、`Ctrl-X` 关闭按钮）；键盘可编辑（增删、光标移动、分页、`^W` 查找、`^A/^K` 标记剪切、`^C/^V` 复制粘贴），`^O` 保存到目标机文件、`^X` 退出；支持 `nano [文件]` 打开现有文件或直接编辑目标机文件树。
- **ForkBomb 蓝屏防护**：运行在 unshare RAM 层内的 ForkBomb 内存喷射被限制在该层容量内；层满时在该层内 OOM 终止 ForkBomb 并报 Insufficient Memory，不会触发主机 `crash` / 蓝屏。

## 已知限制

- `;`（分号）在 Hacknet 终端键盘布局中可能无法直接输入（取决于 `TextBox.IsSpecialKey` 白名单）
- `$(...)` 内单独运行 `analyze`（不在管道中）时，delayer 动画同步刷新仅在替换上下文中生效
- 原版 HN 重建游戏时可能覆盖 `BepInEx/plugins/`，建议同时放一份到 `BepInEx5/plugins/` 以防丢失

## License

MIT
