# 中国燃气 - Oracle EBS 专属工作台 (v1.1.5)

[![Release](https://img.shields.io/github/v/release/CFM503/BRW?include_prereleases&style=flat-square)](https://github.com/CFM503/BRW/releases)

专门针对中国燃气 Oracle EBS 业务定制的极简、轻量专用浏览器。单个独立 exe 运行，无多余依赖，专为稳定高效办公与长周期挂机打造。

---

## 🆕 v1.1.5 Java 稳定性根治与全天候无感续期

- **根治进入 Java Forms 时 `jvm.dll` 闪退**：移除主进程 `_JAVA_OPTIONS` 中的 `-Xmx/-Xms` 并清理重复 `JAVA_TOOL_OPTIONS`，让进程内 `jp2iexp.dll` 桥接 JVM 保持原生 `-Xmx32m`（避免 32 位 2GB 地址空间碎片化引发 `jvm.dll+0x5E4E2` 空指针崩溃），同时自动确保独立进程 `jp2launcher.exe` 的 `deployment.properties` 拥有 `-Xmx512m -XX:MaxPermSize=128m` 与 `NO_CHECK` OCSP 策略。
- **全天候免重登录（IAM 保温 + 后台无感换票）**：每次心跳周期同步保温 `iam.chinagasholdings.com` 会话；当达到 EBS 服务端 4 小时硬上限时，任意探针第一时间在后台静默执行 `/OA_HTML/ssologin` 换票（跨夜 IAM 同时过期且已存加密凭据时支持最多 1 次后台自动登录），全程无弹窗、不抢焦点；消除启动后未打开 EBS 时的残留 Cookie 误报。
- **Java AWT 与 Forms 宿主页签保护**：`PulseFormsActivity` 仅在用户空闲 ≥15 秒、目标为 32 位 JRE 6 `SunAwtFrame` 且无模态 `Dialog` 时发送微脉冲，停止向 `frmservlet` 页签注入 `eval()`；点击“燃气门户”或地址栏跳转时自动切换/新建页签，防止误卸载正在运行的 Java Forms 页签；仅清理 JRE 6 进程，不误杀本机 64 位 JDK。
- **主窗口防意外退出与退出崩溃修复**：结合 `WM_SYSCOMMAND(SC_CLOSE)` 与桌面活跃 Forms 窗口检测拦截非用户主动关闭请求；正常退出前提前还原 `ExitProcess` Hook，消除退出时的 `0xC0020001` 异常。

---

## 📜 v1.1.1 ~ v1.1.4 安全与体验演进

- **保活 Cookie 路径修复**：按完整路径读取 WinINet Cookie（含 `Path=/OA_HTML` 等子路径 Cookie），解决特定环境下会话探针漏读 Cookie 的误判风险；内部状态改用线程安全快照，关闭防超时后不被在途异步结果覆盖。
- **用户空闲检测（防打断录入）**：`SessionGuard` 自动点击前检查用户键鼠空闲时长（`forms-frame` 兜底需空闲 `>= 20s`，原生弹窗需 `>= 3s`），并增加同 URL 自动提交去重防抖。
- **凭据注入与 TLS 安全收紧**：自动填充与自动提交严格校验 `https` 与企业域名白名单（`*.chinagasholdings.com` 或已配置 `HomeUrl`/EBS 主机），完善 JS 字符串转义；HTTPS 证书豁免收窄至受信任企业域名。
- **底层稳定性与 CI 一致性**：用 `SetUnhandledExceptionFilter` 替代首轮 VEH 托管文件写入避免死锁，`crash.log` 增加 5 MB 轮转；修复多开启动误杀其他浏览器实例 Java 进程及 `TabControl` 粗体 `Font` 句柄泄漏；GitHub Actions 发布流水线补齐 `PatchPE` DEP/ASLR 补丁。

---

## 📜 v1.1.0 防掉线引擎重构

- **真实可验证的保活**：保活结果不再是写死的“成功”。每次心跳都会带上浏览器完整的 EBS Cookie（含 HttpOnly，缓冲区自动扩容），手动跟随重定向，一旦被跳到登录页即判定“会话已失效”。状态栏显示真实状态：🟢 在线 / 🟡 待确认 / 🔴 已失效，鼠标悬停可看详情。
- **自动识别 EBS 地址**：从页签导航中学习真实的 EBS 主机/端口，不再写死 `ebs.chinagasholdings.com`。
- **隐藏保活浏览器**：后台不可见的浏览器定时加载 EBS 首页，与 Forms 共用同一 Cookie 仓库刷新 `ICX_SESSIONS`；它会拦截任何跳出 EBS 的重定向，避免悄悄替换 Forms 正在使用的会话。
- **安全的自动恢复**（应对服务器硬性会话上限）：
  - 只有在保活**确认会话已失效**后才会动作，不再对任意“提示/Warning”窗口乱按 Y/回车。
  - 通过 AttachThreadInput 激活 Forms 窗口，确认前台确实是 Java 窗口后，再用真实键盘输入按下【是】（默认按钮）；屏幕锁定时不会动作，并给出提醒。
  - 点【是】后 5 分钟内，打开的登录页会自动填入工号和密码**并提交**（每次失效最多提交 2 次，防止密码错误导致账号被锁）。
  - 每次失效最多尝试 3 次，间隔 20 秒。可在 `config.ini` 里设 `AutoRescue=false` 关闭自动点击。
- **诊断日志**：`debug.log`（超过 5 MB 自动轮转）会记录每次保活结果、EBS 地址、Cookie 名称（不记录值）、每个 Java 窗口的类名/标题/尺寸，以及每次恢复动作。掉线时请保留这个文件。
- 移除了全局 Shift 按键脉冲，它会干扰你在其他程序里打字。保活间隔上限改为 10 分钟。

> ⚠️ 屏幕锁定期间无法模拟任何点击。如需长时间挂机，请保持桌面不锁屏（程序已阻止系统睡眠和关闭显示器）。

---

## 🌟 核心特色与更新日志 (v1.0.9)

1. **Java Forms (Java 6) 笔记本与高分屏深度兼容与修复**：
   - **JVM 启动参数校准**：移除导致 Java 1.6.0_27 HotSpot Client VM 致命崩溃的非法参数 `-XX:-UseImplicitNullChecks`，确保 `jp2launcher.exe` 进程秒级稳定拉起。
   - **双显卡/核显 Direct3D 安全隔离**：保持 `-Dsun.java2d.noddraw=true -Dsun.java2d.d3d=false -Dsun.java2d.dpiaware=false`，消除 Intel Iris Xe / NVIDIA 显卡在 Java 6 软件表面切换时的设备冲突与蓝屏/闪退。
   - **PE 头 DEP / ASLR 限制解除**：通过内置 `PatchPE` 工具自动剥离 `NX_COMPAT` 与 `DYNAMIC_BASE`（固定映像基址，`DllCharacteristics = 0x8400`），彻底杜绝 Windows 11 下 Java 6 JIT 动态代码执行违例。
   - **解锁 Java 安全授权提示框**：调整 `ScriptErrorsSuppressed = false`，让 Java 6 原生安全确认框（“是否运行此应用”）正常弹出供用户信任，避免静默拦截。
   - **受信任站点 (Zone 2) 策略加固**：自动注册中国燃气相关域名（`chinagasholdings.com`、`ebs`、`portal`）到 Zone 2，并注入 `1C00 = 0x00020000`（允许 Java 完全执行）及 `2500 = 3`（禁用保护模式）。

2. **多页签与弹窗调度引擎重构 (解决秒关与卡空白)**：
   - **彻底杜绝程序“秒关”**：拦截底层 MSHTML 的 `window.close()` / `WM_CLOSE` 级联关闭，主窗体强制免疫外部非正常关闭请求。
   - **NewWindow3 直接页签导航**：门户单点登录跳转 EBS 时，采用异步直接页签创建与目标 URL 导航，彻底解决 IE11 底层跨域 COM 弹窗传递丢失导致卡在空白页的问题。
   - **解除弹窗防抖限制**：移除 600ms 弹窗限制，确保 EBS Navigator 快速连续触发 `RF.jsp` 和 `frmservlet` 时顺利穿透。

3. **版本标识与界面自适应布局**：
   - **版本号显式展示**：在窗口标题栏与状态栏右下角明显显示当前运行版本号（如 `[版本: v1.0.9]`），方便排查与确认运行环境。
   - **高分屏笔记本设置窗口防错位**：采用 System DPI 模式及自适应流式排版，修复高分屏（125%/150%/200%）笔记本电脑与台式机显示不一致、设置面板按钮错位遮挡的问题。

4. **三重永久挂机防掉线引擎**：
   - **底层 C# 直接续订**：软件底层自动读取 EBS 会话 Cookie，直接向数据库后端发送原生 HTTP 保活包，无视页签关闭或切换，确保 `ICX_SESSIONS.LAST_CONNECT` 实时常青。
   - **画布级微脉冲**：深入 Java 内部真实渲染画布（`SunAwtCanvas`）投递底层消息，重置 Forms 客户端闲置计时器。
   - **智能会话看护（终极兜底）**：针对 EBS 系统的会话硬性上限，当触发“您的登录会话不再有效”决定弹窗时自动处理恢复（v1.1.0 已重写为“确认失效后才动作”的安全模式，详见上方说明）。

5. **门户账号密码安全记录与自动填充**：
   - 可以在“⚙ 设置”中保存您的工号和密码，密码采用 **Windows 原生 DPAPI 高强度数据保护加密**，仅限本机当前登录账户解密，绝非明文存储。
   - 每次打开燃气门户登录页，浏览器会自动将账号密码填入输入框，无需重复手动敲键盘，一键登录！

6. **保活心跳间隔自由设置**：
   - 在“⚙ 设置”中支持自由调整 **保活心跳间隔（1 ~ 10 分钟）**，保存后即刻热更新生效，适配不同网络环境。

7. **单窗口多页签（Tabbed UI）设计**：
   - 彻底摆脱多弹窗杂乱痛点！点击门户进入 EBS 时，**自动在同一窗口内新建标签页**，桌面与任务栏只保留一个整洁的主窗口。
   - 自定义现代化 Tab 标签栏，支持独立标题、`[×]` 一键关闭、中键关闭与 `[➕ 新页签]`。
   - **智能防误关保护**：关闭正在运行 Oracle EBS 的页签时会弹出二次防误关确认，避免丢失未保存的表单数据。

8. **白屏与未响应彻底免疫**：
   - 启动时自动禁用冲突的 DirectDraw 硬件加速（改为稳定软件渲染），并自动清理后台残留的假死 Java 僵尸进程。

9. **底层静默脚本语法报错**：
   - 底层 COM 接管语法错误拦截，彻底杜绝登录时弹出的 `base64.js 语法错误` 干扰框。

10. **数据导出原生支持**：
    - EBS 中导出的 Excel / CSV / 报表支持直接调用 Windows 系统的保存对话框进行下载保存。

---

## 🚀 启动与使用方式

- **桌面快捷方式**：双击桌面的 **“中国燃气-EBS专用浏览器”** 快捷方式即可启动。
- **程序文件位置**：`d:\SOFT\ai\github\BRW\EBSBrowser.exe`

### 常用快捷键：
* `Ctrl + T`：新建标签页
* `Ctrl + W`：关闭当前标签页
* `F5`：刷新当前标签页
* `Alt + ←` / `Alt + →`：后退 / 前进
* `Ctrl + +` / `Ctrl + -`：放大 / 缩小页面（支持 50% ~ 250%）
* `Ctrl + 0`：恢复 100% 原始大小
* `Ctrl + L`：快速定位并全选地址栏

---

## ⚙️ 配置文件 (config.ini)

如需修改门户默认网址或窗口标题，可直接在软件工具栏点击 **“⚙ 设置”**，或直接编辑同目录下的 `config.ini`：
```ini
AppTitle=中国燃气 - Oracle EBS 专用工作台
HomeUrl=https://portal.chinagasholdings.com/group/frontend
DefaultZoom=100
```

---

## 🛠 重新编译说明

若后续需要修改代码，直接双击运行目录下的 `build.bat` 即可利用 Windows 内置的编译器一键自动完成编译打包与 DEP 兼容性补丁优化。
