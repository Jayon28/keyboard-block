# Keyboard Block

一键屏蔽本机物理键盘 / 鼠标的小工具 —— 猫狗踩键盘、熊孩子乱按的时候用。**专为串流玩家设计：屏蔽只拦物理设备，Sunshine / Moonlight 的串流输入完全不受影响。** 还支持网页远程控制：在手机上打开开关页，就能远程屏蔽 / 恢复家里的键盘鼠标。

A tiny one-click tool to block your local physical keyboard & mouse (cat-proof your PC) — **streaming-safe by design: Sunshine / Moonlight input is never blocked.** Optional web remote control included: flip a switch on your phone to block/unblock from anywhere.

## 为什么不会误伤串流 / How it works

不用系统级的 `BlockInput`，而是装一个低层键盘钩子（`WH_KEYBOARD_LL`），逐个检查按键的来源：

- 物理键盘的按键：没有注入标记 → **吞掉**
- Sunshine 等软件注入的输入：带 `LLKHF_INJECTED` 标记 → **放行**

所以远程串流那头打字、操作，一切照常；本地这张键盘则彻底安静。

## 功能 / Features

- 大按钮一键切换屏蔽 / 恢复（键盘、鼠标各一个开关，外加一个“全部屏蔽”总开关），窗口置顶
- 点 X 不退出，缩到系统托盘；托盘右键菜单才是真退出
- 托盘图标按状态变身：**绿色键盘 = 未屏蔽**，**红色 + 禁止斜杠 = 已屏蔽**（任一设备被屏蔽即变红），瞟一眼就知道
- 鼠标屏蔽同样只拦物理鼠标（移动 / 按键 / 滚轮），串流注入的鼠标照常
- `Ctrl+Alt+Del` 是 Windows 安全组合，任何程序都拦不住，永远是逃生门
- 带一个命名管道控制口（`KeyBlockPipe`），命令：`KBON` / `KBOFF` / `MSON` / `MSOFF` / `STATUS`（`STATUS` 回 `KB=ON/OFF MOUSE=ON/OFF`）
- **网页远程控制**（见下节）：程序通过 WebSocket 长连接实时接收云端状态推送，手机网页上拨开关，家里电脑立即跟随（不再轮询）

## 网页远程控制 / Web remote control

`worker.js` 是一个 Cloudflare Worker：它同时提供一个静态开关页和一个受密钥保护的状态变量（存在 Durable Object 里）。

- `GET /` — 开关页（键盘 / 鼠标 / 全部屏蔽三个开关）
- `GET /state` — 读变量：`{"kb":false,"mouse":false}`（需请求头 `X-Key: <密钥>`）
- `POST /set` — 改变量：请求体 `{"kb":true}` 等（需 `X-Key`）

部署：把 `worker.js` 作为模块型 Worker 上传，绑定一个 Durable Object 命名空间 `KBDO`（类 `StateDO`，首次部署带 `new_sqlite_classes` 迁移）和一个明文变量 `CONTROL_KEY`（自己生成一串随机密钥），再给它绑一个域名 / 路由即可。

电脑端：在 `KeyBlock.exe` 同目录放一个 `KeyBlock.ini`（参考 `KeyBlock.ini.example`）：

```ini
ENDPOINT=https://你的控制域名
KEY=你的控制密钥
```

程序保持一条 WebSocket 长连接，云端状态一变就推送过来立即跟随；断线自动重连，重连后服务器立即补推当前状态；在本机窗口点按钮时也会反向 `POST /set`，两边状态始终一致。没有 ini 时就是纯本地模式。断网时保留当前状态，不乱跳。

## 构建 / Build

零依赖，单个 C# 文件，用 .NET Framework 自带的编译器即可：

```bat
build.bat
```

或手动：

```bat
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /out:KeyBlock.exe /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll Program.cs
```

## 注意 / Notes

- 对以管理员权限运行的窗口，本程序若未以管理员运行，可能拦不住发往那些窗口的输入（Windows UIPI 隔离）。在意的话右键“以管理员身份运行”即可。
- 键盘和鼠标都屏蔽后，本机就只剩 `Ctrl+Alt+Del` 和串流 / 网页远程开关能恢复——这正是远程控制的用途。

## License

MIT
