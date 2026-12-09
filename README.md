# CoreutilsHN

Hacknet 终端 coreutils 扩展 BepInEx 插件（原版 Steam Hacknet / net472 / x86 / BepInEx 5 / 0Harmony）。
软依赖 CSEL：CSEL 存在时主菜单在其版本行正下方绘制品红 `+ Coreutils v1.0.0`，
且 CSV 命令与 CSEL 命令可在同一条管道/组合命令中混用；CSEL 缺失时独立工作。

## 构建

### 前置

游戏目录需已安装 BepInEx 5（`BepInEx/core/` 下有 `BepInEx.Core.dll`、`BepInEx.Hacknet.dll`、`0Harmony.dll`），
以及原版 Steam Hacknet 的 `Hacknet.exe` 和 `FNA.dll`。

### 编译

```bat
:: 将 ..\..\OriginalHacknet 指向你的 Hacknet 游戏目录
dotnet build CoreutilsHN.csproj

:: 或自定义路径
dotnet build CoreutilsHN.csproj -p:GameDir=D:\Games\Hacknet
```

输出 → `bin\net472\CoreutilsHN.dll`。

### 部署

```
<gameDir>/
  BepInEx/plugins/CoreutilsHN.dll
```

> 原版 HN 重建游戏时可能覆盖 `BepInEx/plugins/`，
> 建议同时放一份到 `BepInEx5/plugins/` 以防丢失。

## Shell 能力

- 管道 `|`，并列 `&&`、`||`、`;`
- 重定向 `>`、`>>`（写入游戏内当前目录的文件）
- 引号 `'...'`、`"..."` 与反斜杠转义
- `$VAR` / `${VAR}` 变量展开
- **`$(...)` 命令替换**：在参数位置直接执行子命令，结果作为参数传入。支持嵌套。
  - `analyze` 在 `$(...)` 中会同步刷新 delayer 动画，保证输出被捕获。
- 管道中间段输出完全静默；只有最后一段显示到终端
- 管道/组合中的非 coreutils 命令会委托给游戏原版（含 CSEL 的 `cxxx` 命令），输出被捕获后送入管道

## 命令（76 条）

| 分类 | 命令 |
|---|---|
| 文本处理 | cat head tail nl tac rev wc cut paste sort uniq comm cmp grep egrep fgrep sed strings tee count od xxd |
| 编码/哈希 | base32 base64 md5sum sha1sum sha224sum sha256sum sha384sum sha512sum sha3sum cksum crc32 uuencode uudecode iconv |
| 文件 | cd ls cp mv rm rmdir mkdir touch find file stat basename dirname pwd which ascii unicode |
| 系统 | echo printf seq yes true false test env printenv id whoami kill killall pkill pgrep pidof clear xargs |
| 网络 | ping nc netcat wget ftpget ftpput |

未实现（Hacknet 中无意义或与游戏重复）：install mcookie flock nohup nice taskset timeout patch mkfifo cpio tar hexedit login help catv expand fmt split mktemp mkpasswd passwd reset groups logname who nproc。

## 语义说明

- 命令作用于"当前连接的机器"（`connectedComp ?? thisComputer`），与游戏内置命令一致。
- 读文件内容需要管理员权限（与 `cat` 一致）；列目录需要已登录（与 `ls` 一致）；写操作需要管理员/本机（与 `rm/mv` 一致）。
- `find`、`mkdir`、`cat`、`ls`、`cp`、`mv`、`rm`、`kill`、`clear` 等裸命令由本 mod 接管（Linux 语义与参数）；CSEL 的 `cfind`、`cmkdir` 等 `c` 前缀命令不受影响。
- 网络模型：`Computer.links` 连通分量视为 LAN（ping 低延迟），其余 `netMap.nodes` 视为互联网可达。`wget/ftpget/ftpput` 直接操作游戏内主机的文件树。
- 游戏剧情/Daemon 通过 `os.execute(...)` 发起的命令不会被拦截（只处理玩家在终端输入的原始行）。

## 目录结构

```
CoreutilsHN/
  CoreutilsHN.csproj
  src/
    Plugin.cs                 # BepInPlugin 入口 + CSEL 检测 + 主菜单品红行
    Hooks/
      CaptureHooks.cs         # Terminal.writeLine/write Prefix 输出捕获
    Shell/
      Shell.cs               # 词法/语法/管道/命令替换/委托
      Fs.cs                  # 路径解析/文件读写/权限
    Commands/
      Commands.cs            # 注册表 + 权限等级
      TextCommands.cs        # 22 条文本命令
      EncodeHashCommands.cs  # 14 条编码/哈希命令
      FileCommands.cs        # 17 条文件命令
      SystemCommands.cs      # 18 条系统/进程/用户命令
      NetCommands.cs         # 6 条网络命令
```

## License

MIT
