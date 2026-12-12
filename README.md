# Codex Quota Dragon · 龙娘额度挂件

<p align="center">
  <img src="plugins/codex-quota-dragon/assets/character.png" width="28%" alt="默认状态的白发龙娘">
  <img src="plugins/codex-quota-dragon/assets/exhausted.png" width="28%" alt="额度用完，龙娘趴下休息">
  <img src="plugins/codex-quota-dragon/assets/sticker-recover.png" width="28%" alt="额度恢复，龙娘正在回血">
</p>

<p align="center">日常陪伴　·　额度用完　·　额度恢复</p>

点一下右下角的龙娘，查看 Codex 的 5 小时和 7 天剩余额度。再点气泡查看重置时间，连续点她还能触发表情。

[下载 Windows 挂件](https://github.com/jishu12345/Codex-Quota-Dragon/raw/refs/heads/main/plugins/codex-quota-dragon/bin/CodexQuotaWidget.exe) · [下载完整 ZIP](https://github.com/jishu12345/Codex-Quota-Dragon/archive/refs/heads/main.zip) · [安装为 Codex 插件](#方式二-安装成-codex-插件)

本项目基于 [MeteorNOX 的 DeepSeek Balance Whale Widget（小鲸鱼余额插件）](https://github.com/MeteorNOX/DeepSeek-Balance-Whale-Widget) 的交互设计制作，将按压回弹、分段气泡、贴边和音效切换适配为 Windows 上的 Codex 龙娘挂件。

**已安装的用户**可以继续使用现有挂件。原市场名 `jishu-codex` 和插件 ID `codex-quota-dragon@jishu-codex` 继续有效，原 Git 地址由 GitHub 自动转向新仓库。通过本地 ZIP 安装的用户请保留原目录。

## 下载与部署

### 方式一 · 直接运行 Windows 挂件

1. 确保已安装 Windows 版 Codex 并用 ChatGPT 账户登录。
2. 下载 [CodexQuotaWidget.exe](https://github.com/jishu12345/Codex-Quota-Dragon/raw/refs/heads/main/plugins/codex-quota-dragon/bin/CodexQuotaWidget.exe)，放到常用目录。
3. 打开 Codex，双击 EXE。龙娘出现在 Codex 右下角。点她显示额度。
4. 拖动可调整位置。把鼠标放在龙娘上滚动可调整大小。右键可以切换解压模式、配置提醒或退出。

这个方式适合直接使用挂件，下载的 EXE 包含角色图、表情包和内置提示音。

### 方式二 安装成 Codex 插件

#### 用 Codex 桌面界面安装

1. 在 Windows 版 Codex 打开「插件」，选择「添加插件市场」。
2. 按下表逐项填写。

| 界面字段 | 填写内容 |
| --- | --- |
| 来源 | `jishu12345/Codex-Quota-Dragon` |
| Git 引用 | `main` |
| 稀疏路径 | 留空 |

「来源」只填仓库名，也可以使用 Git URL `https://github.com/jishu12345/Codex-Quota-Dragon.git`。下方的 `codex plugin …` 命令请在 PowerShell 运行。若界面提示 `invalid marketplace source format`，先检查「来源」里是否粘贴了整段命令。

3. 点击「添加市场」，在插件页切换到「纪术的 Codex 插件」，找到「Codex 龙娘额度挂件」并安装。

#### 用 PowerShell 安装

打开 Windows PowerShell，在支持 `plugin` 命令的 Codex CLI 中逐行执行。

```powershell
codex plugin marketplace add jishu12345/Codex-Quota-Dragon --ref main
codex plugin add codex-quota-dragon@jishu-codex
```

#### GitHub 连接超时时，从 ZIP 本地安装

如果添加市场时 `git clone` 报 `Failed to connect to github.com`，可以在另一台能访问 GitHub 的电脑上下载[完整仓库 ZIP](https://github.com/jishu12345/Codex-Quota-Dragon/archive/refs/heads/main.zip)，再把文件传到目标电脑。后续的本地安装无需连接 GitHub。

1. 完整解压 ZIP，找到解压目录里同时包含 `.agents` 和 `plugins` 的仓库根目录。
2. 打开「添加插件市场」，在「来源」填该目录的完整 Windows 路径，例如 `D:\Downloads\Codex-Quota-Dragon-main`。Git 引用和稀疏路径都留空。
3. 点「添加市场」，在「纪术的 Codex 插件」里安装「Codex 龙娘额度挂件」。

如果只想运行挂件，直接双击解压目录里的 `plugins/codex-quota-dragon/bin/CodexQuotaWidget.exe`。

安装后，如果希望随 Codex 会话自动启动挂件，打开 `/hooks`，检查并信任 `codex-quota-dragon` 的 `SessionStart` 钩子，再打开或恢复一个会话。按需启动时可直接双击解压目录中的 `plugins/codex-quota-dragon/bin/CodexQuotaWidget.exe`。两种入口共享单实例。

插件负责注册 Codex 安装入口和会话启动钩子，龙娘窗口由独立的 Windows 透明程序绘制。首次显示等待额度时，保留 Codex 登录并在挂件右键选择「刷新额度」。

## 每次回复用了多少额度

从 1.2.0 开始，龙娘会在 Codex 桌面端回复完成后显示 5 秒气泡。点一下看两个周期的剩余额度变化，再点收起。例如从 86% 变为 83%，对应消耗 3 个百分点。两个周期分别计算。

- **右键 → 消耗统计** 查看今日完成次数、累计用时、可估算的消耗和最近 10 次记录。按本地完成日期统计，累计用时为各次回复耗时之和。
- **右键 → 提醒 → 单次消耗气泡** 可选每次完成、任一周期达到 1、3、5 或 10 个百分点，或关闭。原有长回复提醒可独立设置，同一时刻优先显示消耗气泡。
- 挂件使用任务开始前 90 秒内的最近快照和结束附近的快照估算。缺少结束数据时显示「等待同步」，最多等 90 秒，沿用现有刷新频率。百分比没有变化时显示「未检测到变化」，仍可能有低于显示精度的消耗。
- 检测到并行任务、缺少数据或跨重置时，相应周期不计入累计消耗。其他设备使用同一账户也会影响估算。统计只覆盖挂件运行且未手动隐藏期间观察到的回复。

记录保存在 `%LOCALAPPDATA%\CodexQuotaWidget\turn-costs.json`，包含时间、额度、统计值和状态，不保存对话正文。关闭消耗气泡后仍可查看统计。

## 常用操作

| 操作 | 效果 |
| --- | --- |
| 点击龙娘 | 查看缓存额度，触发按压回弹和音效 |
| 点击气泡 | 在额度、重置详情、吐槽表情和收起之间切换 |
| 拖动或悬停滚轮 | 调整位置、大小和贴边方向 |
| 右键 → 桌面常驻 | 切到其他应用时也能看到挂件。关闭后恢复跟随 Codex 主窗口 |
| `Ctrl+Alt+W` | 隐藏或恢复挂件。跟随模式下在 Codex 主窗口使用，桌面常驻时可在其他应用内使用。也可从 Windows 托盘恢复 |
| 右键 → 刷新额度 / 复制额度摘要 | 立即读取本地快照，接口间隔已满时也会查询接口。可以直接复制当前摘要和更新时间 |
| 右键 → 声音 → 静音 / 音量 | 静音设置会在重启后保留，取消静音时会试听一声。内置提示音和原声都支持音量调节 |
| 右键 → 提醒 → 低额度预警 | 启用预警，并给 5 小时和 7 天窗口各设 5%、10%、20% 或 30% 提醒线 |
| 右键 → 提醒 → 额度恢复时气泡提醒 | 接口确认低额度窗口重置并恢复后，冒泡一次。未静音时响一声 |
| 右键 → 提醒 → 长回复结束气泡 | 按设置的时长提醒正常完成的 Codex 回复，默认 2 分钟以上 |
| 右键 → 解压模式 | 点按触发动画、音效和本地连点表情 |

右键菜单会优先在挂件旁边打开。气泡停留时间与翻页设置在「气泡」，贴边和位置重置在「位置与大小」。

## 额度、表情和本地数据

开启「吐槽气泡」后，只要 5 小时或 7 天任一有效窗口的剩余额度在 0% 以上且不超过 40%，打开额度气泡或显示回复完成摘要时，龙娘就会举起「余额告急」贴纸。收起后恢复平常形象。额度用完时仍显示趴下的龙娘。点额度气泡查看重置详情，再点一次看吐槽贴纸。40% 只影响表情，声音预警仍按你设置的提醒线触发。

连续点击使用本地缓存和表情。自动刷新与右键刷新共用 60 秒接口查询间隔。同步通过 Codex 已登录账号的只读 `account/rateLimits/read` 获取额度，必要时回退到本机会话里的额度快照。开启桌面常驻后，切到其他应用时仍可查看缓存和手动刷新。自动查询沿用原有节奏，在 Codex 活动时执行。长回复结束提醒由本地文件事件触发。挂件的交互、提醒和表情均不调用模型。

手动隐藏会暂停读取。偏好保存在当前 Windows 用户的 `%LOCALAPPDATA%\CodexQuotaWidget\preferences.json`。

## 重启后显示与音效

会话钩子在新建或恢复会话时启动挂件。如果想跟随 Windows 商店版 Codex 应用启动，可将源码包解压到固定位置，在仓库根目录运行 `powershell.exe -NoProfile -File .\src\Follow-Codex.ps1`。该脚本为当前用户注册任务「CodexQuotaDragon-FollowCodex」，由 Codex 应用启动事件触发。运行同一命令并在末尾加 `-Remove` 可取消。移动或删除目录前先取消任务。

挂件启动后最多等待 90 秒寻找 Codex 主窗口。关闭最后一个主窗口后约 3 秒退出，最小化或切换应用时继续运行。

从 1.1.1 开始，插件版和独立版都能读取当前用户的 `%LOCALAPPDATA%\CodexQuotaWidget\whale-audio`。已有原声文件的用户可把小黄鸭的 `Ya1.mp3`、`Ya2.mp3` 或第二组的 `D1.mp3`、`D2.mp3` 成对放入该目录。每组优先读取 EXE 旁边的完整文件对，缺少时读取共享目录。右键退出旧挂件再启动新版，在「声音 → 按压音效」确认。

## 更新与卸载

独立运行版更新时，先从挂件右键退出，再替换 EXE。插件版可在 Codex 的插件页面管理。卸载前可先右键退出挂件，再运行以下命令。

```powershell
codex plugin remove codex-quota-dragon@jishu-codex
```

## 从源码构建与素材

在 Windows 上运行 `powershell.exe -NoProfile -File .\src\Build.ps1`。脚本使用系统内置的 .NET Framework 编译器，并把 EXE 写入插件的 `bin` 目录。

PNG 为用户提供的角色和表情。公开包的按压和松开音效为两段内置 WAV。程序成功加载完整的原声音效组后才显示原声选项。小鲸鱼项目的原音效按其素材说明管理。

[小鲸鱼素材说明](https://github.com/MeteorNOX/DeepSeek-Balance-Whale-Widget/blob/main/PROVENANCE.md) · [Codex 插件打包](https://developers.openai.com/plugins/build/plugins) · [Codex 额度协议](https://learn.chatgpt.com/docs/app-server#6-rate-limits-chatgpt)
