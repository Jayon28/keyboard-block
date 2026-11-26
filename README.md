# Keyboard Block

一键屏蔽本机物理键盘的小工具 —— 猫狗踩键盘、熊孩子乱按的时候用。**专为串流玩家设计：屏蔽只拦物理键盘，Sunshine / Moonlight 的串流输入完全不受影响。**

A tiny one-click tool to block your local physical keyboard (cat-proof your PC) — **streaming-safe by design: Sunshine / Moonlight input is never blocked.**

## 为什么不会误伤串流 / How it works

不用系统级的 `BlockInput`，而是装一个低层键盘钩子（`WH_KEYBOARD_LL`），逐个检查按键的来源：

- 物理键盘的按键：没有注入标记 → **吞掉**
- Sunshine 等软件注入的输入：带 `LLKHF_INJECTED` 标记 → **放行**

所以远程串流那头打字、操作，一切照常；本地这张键盘则彻底安静。

## 功能 / Features

- 大按钮一键切换屏蔽 / 恢复，窗口置顶
- 点 X 不退出，缩到系统托盘；托盘右键菜单才是真退出
- 托盘图标按状态变身：**绿色键盘 = 未屏蔽**，**红色 + 禁止斜杠 = 已屏蔽**，瞟一眼就知道
- 鼠标完全不拦，随时能点按钮恢复
- `Ctrl+Alt+Del` 是 Windows 安全组合，任何程序都拦不住，永远是逃生门
- 带一个命名管道控制口（`KeyBlockPipe`），可发 `ON` / `OFF` / `TOGGLE` / `STATUS` 远程切换状态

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

- 对以管理员权限运行的窗口，本程序若未以管理员运行，可能拦不住发往那些窗口的按键（Windows UIPI 隔离）。在意的话右键“以管理员身份运行”即可。
- 只拦键盘，不拦鼠标 —— 这是故意的，留着鼠标才能一键恢复。

## License

MIT
