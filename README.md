# Codex 龙娘额度挂件

本项目基于 [MeteorNOX 的 DeepSeek Balance Whale Widget（小鲸鱼余额插件）](https://github.com/MeteorNOX/DeepSeek-Balance-Whale-Widget) 的交互设计制作，将按压回弹、分段气泡、贴边和音效切换适配为 Windows 上的 Codex 龙娘挂件。

挂件跟随 Codex 主窗口，显示 5 小时和 7 天订阅额度。常用功能包括额度预警、额度恢复提示、长回复结束提示，以及点按和贴图。

## 下载与部署

### 方式一 · 直接运行 Windows 挂件

1. 确保已安装 Windows 版 Codex 并用 ChatGPT 账户登录。
2. 下载 [CodexQuotaWidget.exe](https://github.com/jishu12345/codex-/raw/refs/heads/main/plugins/codex-quota-dragon/bin/CodexQuotaWidget.exe)，放到常用目录。
3. 打开 Codex，双击 EXE。龙娘出现在 Codex 右下角。点她显示额度。
4. 拖动可调整位置。把鼠标放在龙娘上滚动可调整大小。右键可以切换解压模式、配置提醒或退出。

这个方式适合直接使用挂件，下载的 EXE 包含角色图、表情包和内置提示音。

### 方式二 · 安装成 Codex 插件

#### 用 Codex 桌面界面安装

1. 在 Windows 版 Codex 打开「插件」，选择「添加插件市场」。
2. 按下表逐项填写。

| 界面字段 | 填写内容 |
| --- | --- |
| 来源 | `jishu12345/codex-`（保留末尾的 `-`） |
| Git 引用 | `main` |
| 稀疏路径 | 留空 |

「来源」只填仓库名，也可以使用 Git URL `https://github.com/jishu12345/codex-.git`。下方的 `codex plugin …` 命令请在 PowerShell 运行。若界面提示 `invalid marketplace source format`，先检查「来源」里是否粘贴了整段命令。

3. 点击「添加市场」，在插件页切换到「纪术的 Codex 插件」，找到「Codex 龙娘额度挂件」并安装。

#### 用 PowerShell 安装

打开 Windows PowerShell，在支持 `plugin` 命令的 Codex CLI 中逐行执行。

```powershell
codex plugin marketplace add jishu12345/codex- --ref main
codex plugin add codex-quota-dragon@jishu-codex
```

#### GitHub 连接超时时，从 ZIP 本地安装

如果添加市场时 `git clone` 报 `Failed to connect to github.com`，可以在另一台能访问 GitHub 的电脑上下载[完整仓库 ZIP](https://github.com/jishu12345/codex-/archive/refs/heads/main.zip)，再把文件传到目标电脑。后续的本地安装无需连接 GitHub。

1. 完整解压 ZIP，找到解压目录里同时包含 `.agents` 和 `plugins` 的仓库根目录。
2. 打开「添加插件市场」，在「来源」填该目录的完整 Windows 路径，例如 `D:\Downloads\codex--main`。Git 引用和稀疏路径都留空。
3. 点「添加市场」，在「纪术的 Codex 插件」里安装「Codex 龙娘额度挂件」。

如果只想运行挂件，直接双击解压目录里的 `plugins/codex-quota-dragon/bin/CodexQuotaWidget.exe`。

安装后，如果希望随 Codex 会话自动启动挂件，打开 `/hooks`，检查并信任 `codex-quota-dragon` 的 `SessionStart` 钩子，再打开或恢复一个会话。按需启动时可直接双击解压目录中的 `plugins/codex-quota-dragon/bin/CodexQuotaWidget.exe`。两种入口共享单实例。

插件负责注册 Codex 安装入口和会话启动钩子，龙娘窗口由独立的 Windows 透明程序绘制。首次显示等待额度时，保留 Codex 登录并在挂件右键选择「刷新额度」。

## 常用操作

| 操作 | 效果 |
| --- | --- |
| 点击龙娘 | 查看缓存额度，触发按压回弹和音效 |
| 点击气泡 | 在额度、重置详情、吐槽表情和收起之间切换 |
| 拖动或悬停滚轮 | 调整位置、大小和贴边方向 |
| `Ctrl+Alt+W` | 在 Codex 主窗口隐藏或恢复，也可从 Windows 托盘恢复 |
| 右键 → 低额度预警 | 启用预警，并给 5 小时和 7 天窗口各设 5%、10%、20% 或 30% 提醒线 |
| 右键 → 额度恢复时气泡提醒 | 接口确认低额度窗口重置并恢复后，冒泡一次 |
| 右键 → 长回复结束气泡 | 按设置的时长提醒正常完成的 Codex 回复，默认 2 分钟以上 |
| 右键 → 解压模式 | 点按触发动画、音效和本地连点表情 |

## 额度、表情和本地数据

连续点击使用本地缓存和表情。自动刷新与右键刷新共用 60 秒间隔。同步通过 Codex 已登录账号的只读 `account/rateLimits/read` 获取额度，必要时回退到本机会话里的额度快照。长回复结束提醒由本地文件事件触发。挂件的交互、提醒和表情均不调用模型。

手动隐藏会暂停读取。偏好保存在当前 Windows 用户的 `%LOCALAPPDATA%\CodexQuotaWidget\preferences.json`。

## 更新与卸载

独立运行版更新时，先从挂件右键退出，再替换 EXE。插件版可在 Codex 的插件页面管理。卸载前可先右键退出挂件，再运行以下命令。

```powershell
codex plugin remove codex-quota-dragon@jishu-codex
```

## 从源码构建与素材

在 Windows 上运行 `powershell.exe -NoProfile -File .\src\Build.ps1`。脚本使用系统内置的 .NET Framework 编译器，并把 EXE 写入插件的 `bin` 目录。

PNG 为用户提供的角色和表情，WAV 为内置提示音。小鲸鱼项目的原音效按其素材说明管理，公开包播放本项目内置音效。

[小鲸鱼素材说明](https://github.com/MeteorNOX/DeepSeek-Balance-Whale-Widget/blob/main/PROVENANCE.md) · [Codex 插件打包](https://developers.openai.com/plugins/build/plugins) · [Codex 额度协议](https://learn.chatgpt.com/docs/app-server#6-rate-limits-chatgpt)
