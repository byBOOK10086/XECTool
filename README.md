# XECTool

XECTool 是一个 Windows 平台的 Android 刷机/救砖工具箱，基于开源项目 [VioletToolBox](https://github.com/Smart-Paocai/VioletToolBox) v3.7.0 改名与扩展，保留原有 EDL / Fastboot / ADB / 欧加线刷 / 隐藏环境 / 降级助手 / MTK 专区等功能，并加入：

- 启动时 **账号密码登录**（每次重新打开都必须输入，密码不落盘）
- **单文件 `XECTool.exe`**：内嵌完整运行环境，首次启动自动释放到 `%LocalAppData%\XECTool`
- **MTK 专区全授权包读取适配**：87 个授权包自动封装 DA，支持 Antumbra 与 mtkclient 两套引擎
- **已对接 XEC Hub 登录**（`http://42.193.123.248:8010`，与 XEC 账号体系共用）；另附独立参考服务端
- **全新浅色外壳（v1.2.0 起）**：标题栏 + 顶部标签 + 卡片式主体 + 右侧执行日志 + 底部状态栏，MTK 专区已完全迁移到新界面；其余功能暂由“旧版功能”标签打开原紫罗兰界面

> 仅供学习、研究与自有设备维护使用。刷机有风险，使用前请自行确认机型、固件和分区匹配。

---

## 下载与使用

发布页：<https://github.com/byBOOK10086/XECTool/releases/latest>

只需下载一个文件：

```
XECTool.exe
```

### 第一次打开

1. 双击 `XECTool.exe`。
2. 首次会释放内置运行环境到：
   `%LocalAppData%\XECTool\runtime\<payload-hash>\`
   （约 160 MB，只需一次，之后直接复用；不会把引擎文件散落到桌面）。
3. 弹出登录窗口：
   - **账号 / 密码**：你的 XEC Hub 账号（与 XEC 管理器同一套账号）
   - 登录窗口不再显示服务器地址，默认直接连接内置的 XEC Hub（`http://42.193.123.248:8010`）
   - 每次启动仍需重新输入密码；只记住账号（可取消勾选）
4. 登录成功后才启动主界面。

注意：

- **每次启动 XECTool.exe 都要重新输入密码**；只记住账号（可取消勾选）。
- 密码不会保存在本机，也不会写日志；不会提供“跳过登录”。
- 主界面运行期间重复双击 `XECTool.exe` 会提示“已在运行”，不会多开窗口。
- **已禁用原版 `update.exe` 自动更新器**：不再在后台常驻上游更新进程/拉取上游版本，也不会因此阻挡运行目录缓存清理；XECTool 更新请通过本仓库 GitHub Release 手动下载新版 exe。
- 关闭主界面后，隐藏在后台的登录器进程也会退出；再次打开需要重新登录。
- 这是客户端登录门禁，不是强 DRM：运行环境会释放到本机磁盘；有权限的用户仍可能直接启动缓存中的主程序。不要把敏感授权/付费内容完全依赖此门禁保护。

---

## 界面说明（v1.2.0 新外壳）

登录成功后进入新的 XECTool 外壳，风格参考 KM Flash Tool 的浅色卡片布局（配色、图标、控件均为本项目自绘资源，未使用第三方素材）：

```
┌──────────────────────────────────────────────────────────────────────────┐
│ ⚡ XECTool  v1.2.0                                   –   ×               │
├──────────────────────────────────────────────────────────────────────────┤
│ [MTK专区] [旧版功能]                              设备  未检测到设备     │
├───────────────────────────────────────────┬──────────────────────────────┤
│ 分区表  全选 取消全选 指定镜像  搜索框     │ 执行日志        状态胶囊      │
│  选 | 分区 | 起始地址 | 大小 | 镜像 | 状态 │  [18:15:52] ...               │
│                                           │                              │
│ 授权包 [下拉]            引擎 [下拉]       │                              │
│ Preloader [路径]              [浏览]       │                              │
│ DA1 / DA2 / 授权 / Scatter   [浏览]       │                              │
│                                           │ 备份目录 [路径] [选择][打开]  │
│ [读取分区表][读取分区][擦除分区][写入分区] │ 87 个授权包 · 373 个文件      │
│ 当前操作：无   导出 校验 全量刷写 重启 停止│                    [清空日志] │
│ ▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓ │                              │
├───────────────────────────────────────────┴──────────────────────────────┤
│ 设备：未连接… | 引擎：Antumbra（通用）          用户：xxx   服务器：on    │
└──────────────────────────────────────────────────────────────────────────┘
```

- **MTK专区**：分区表、授权包/Preloader/DA1/DA2/授权/Scatter、引擎切换（Antumbra / mtkclient 深刷）、读取分区表/读取分区/擦除分区/写入分区/全量刷写/重启/停止、备份目录、授权包导出与校验、执行日志。功能与逻辑与旧版 MTK 专区完全一致，只是换了布局。
- **旧版功能**：打开原紫罗兰主窗口（标题为“XECTool · 旧版功能”），用于尚未迁移的 EDL / Fastboot / 欧加线刷 / 投屏 / 隐藏环境 / 降级助手 / 刷机资源等。旧窗口的关闭按钮只关闭旧窗口并返回外壳；关闭外壳才会执行退出清理并结束程序。
- 状态栏右侧显示登录用户与服务器连通状态（每 30 秒探测一次），登录器会把账号与服务器地址传给主界面（不传密码、不传 token）。
- 外壳按屏幕工作区自适应初始尺寸（最大 1280×880），支持拖动标题栏、拖边缩放、双击标题栏最大化。

> 迁移进度：新外壳 = MTK 专区；其余页面仍为旧版紫罗兰 UI，后续版本分批迁移。

---

## 登录服务器（已对接 XEC Hub）

客户端默认向你的 **XEC Hub** 验证账号密码：

- 地址：`http://42.193.123.248:8010`
- 接口：`POST /api/login`
- 请求：`{"username":"账号","password":"密码"}`
- 成功：`{"ok":true,"token":"...","username":"账号","is_admin":false}`
- 失败：`{"ok":false,"error":"用户名或密码错误"}`

账号就是 XEC Hub 的账号，和 XEC 管理器、短码/云端功能使用同一个用户数据库。已有账号直接登录；新账号可通过 XEC Hub 的 `POST /api/register`（`{"username":"...","password":"..."}`，用户名 2–32 位、密码至少 6 位）或 XEC 客户端注册。XECTool 只调用 `/api/login` 校验，不保存密码，也不保存服务端返回的 token。

> ⚠️ **传输安全**：当前 XEC Hub 只监听 HTTP `:8010`，没有 HTTPS。登录密码在公网上会明文传输；建议尽快给服务器配置域名 + HTTPS 反向代理（Caddy/Nginx），客户端已支持 `https://`。XECTool 只对内置的 `42.193.123.248:8010` 与本机回环地址允许 HTTP，其它自定义服务器地址强制 HTTPS。

### 登录服务器地址（界面已隐藏）

`launcher/LauncherSettings.cs` 中已写入：

```csharp
public const string BuiltInServerUrl = "http://42.193.123.248:8010";
```

登录窗口只显示账号、密码，不再显示服务器地址。仅开发/内网测试时可用启动参数 `--server URL` 或环境变量 `XECT_SERVER_URL` 临时覆盖；要永久更换服务器，请修改 `BuiltInServerUrl` 后重新构建。

### 独立参考服务端（可选）

仓库另附独立的登录服务端 [`server/xectool_server.py`](server/xectool_server.py) 与协议 [`docs/API.md`](docs/API.md)（`POST /api/v1/auth/login`，纯标准库 + SQLite）。客户端的登录流程是：先请求 `{server}/api/login`；**仅当返回 HTTP 404 时**回退到 `{server}/api/v1/auth/login`。所以 XEC Hub 是默认后端，独立参考服务端也可用。

参考服务端本机快速启动：

```bash
python server/xectool_server.py useradd admin       # 交互输入密码
python server/xectool_server.py serve --host 127.0.0.1 --port 8787
```

更多部署说明见 [`server/README.md`](server/README.md)。

---

## 单文件构建

### 环境

- Windows 10/11 x64
- .NET 8 SDK（用于构建 WPF 主程序 + 单文件启动器；自包含发布需要 NuGet 能拉取 .NET 8 win-x64 运行时包）
- Python 3.10+（仅用于打包脚本与参考服务端）
- 已安装 NSIS/驱动等外部工具不需要；本项目只生成 exe

### 构建

在仓库根目录：

```powershell
python scripts\build-release.py --dotnet "C:\Program Files\dotnet\dotnet.exe"
```

脚本会：

1. 构建 `app/VioletToolBox/SmartTool.csproj` → `XECToolApp.exe/.dll`
2. 把构建输出和 `runtime/` 中的额外运行组件（platform-tools、驱动、7-Zip 等）合成运行目录
3. 打包为 `launcher/payload/XECToolPayload.zip`
4. 自包含单文件发布 `launcher/XECToolLauncher.csproj` → `dist/XECTool.exe`
5. 输出 exe 的 SHA256

### 目录结构

```
app/                     XECToolApp 源码（基于 VioletToolBox v3.7.0，已改名与修改）
  VioletToolBox/         WPF 主程序源码、引擎资产与授权库
    XecShellWindow.*     新外壳（标题栏/标签/状态栏/旧版功能入口）
    MtkZoneView.*        新界面的 MTK 专区（逻辑与 MainWindow.MtkZone.cs 相同）
    XecTheme.xaml        新界面主题（浅色卡片、#0071E3 主色）
    MainWindow.*         旧版紫罗兰主窗口（“旧版功能”标签按需打开）
  docs/ tools/           上游文档与构建工具
launcher/                Windows 登录器 + 单文件启动器源码
  payload/               构建时生成的 XECToolPayload.zip（不入库）
runtime/                 主程序运行所需的额外二进制组件（platform-tools、驱动、7-Zip 等）
server/                  独立登录服务端参考实现（可选）与部署文档
docs/                    API 协议说明
scripts/                 构建脚本
```

### 单文件启动流程

```
XECTool.exe（self-contained single-file）
  ├─ 登录窗口（XEC Hub：POST /api/login；404 时回退参考服务端 /api/v1/auth/login）
  ├─ 校验通过后才进入下一步
  ├─ 内嵌 XECToolPayload.zip → %LocalAppData%\XECTool\runtime\<hash>\
  └─ 启动 XECToolApp.exe --xec-user <账号> --xec-server <地址> --xec-version <版本>
       └─ 新外壳 XecShellWindow（MTK 专区；可按需打开旧版主窗口）
```

登录器进程在主程序运行期间保持单实例互斥量；主程序退出后登录器退出。

---

## MTK 专区说明

详细说明见 [`docs/MTK.md`](docs/MTK.md)。

要点：

- 内置 87 个授权包 / 373 个文件，来自提供的 MTK 授权文件库
- 两套引擎：
  - **Antumbra（通用）**：V5/XFlash、V6/XML 读取/写入/擦除 + Scatter 全量刷写；不支持 Legacy
  - **mtkclient 深刷（通用）**：任意授权包自动封装 DA1+DA2、按包传入 Auth/Preloader；支持读取/写入/擦除/重启；暂不支持 Scatter 全量刷写
- XML 容器写入 `MTK_DA_v6` 标记；签名偏移、签名长度、旧 65xx 的 `mt6590` 命名、MT6880/MT6890 Modem 的 dacode 处理均已修正
- 87/87 个授权包已完成 DA 封装与 mtkclient `parse_da_loader` 离线解析验证（25 XML / 43 XFlash / 19 Legacy）
- 85/87 找到随包 mtkclient Chipconfig；**MT6725、MT6775** 不在引擎芯片表中，不能保证 mtkclient 可用
- 仅有 13 个授权包带 Auth、2 个带 Preloader；无 Auth 的包遇到 DAA/SLA 设备可能被拒；XFlash 建议载入 Scatter 自动匹配 Preloader
- 新的通用读取流程**尚未在真机上验证**；此前一加 MT6991 的实机测试均未跑通读取，详见说明文件
- 一加 MT6991 的 `mtkclient` 专用 OPLUS 资产已内置；此前 Antumbra 路径会卡在 DA SLA / I/O Error
- **Windows libusb 枚举兼容**：`mtk_engine.py` 内置兼容补丁，遇到
  `Device.get_active_configuration()` 抛出
  `NotImplementedError: Operation not supported or unimplemented on this platform`
  时回退到已枚举的配置描述符，避免 `USB enumeration error ... retrying...` 死循环
- 若设备已被 Windows 的 MediaTek VCOM 驱动占用、仍出现 `claim_interface`/访问错误：
  手机进 BROM 后在设备管理器找到 `MediaTek USB Port`，使用原深刷包中的
  `zadig-2.9.exe` 安装 WinUSB / libusbK 驱动（或改用可用的 USB 后端/预加载器模式）后重试

---

## 许可与致谢

- XECTool 基于 **VioletToolBox v3.7.0**（GPL-3.0-or-later）修改，保留原始 `LICENSE` 与版权声明；本项目同样以 GPL-3.0-or-later 发布。
- MTK 通用引擎 **Antumbra / Penumbra v2.0.0**：AGPL-3.0-or-later，见 `app/VioletToolBox/exe/mtk/LICENSE-AGPL-3.0.txt`、`SOURCE.txt`；作为独立进程调用，未修改。
- **mtkclient 2.1.4 派生引擎**：来自用户提供的 `MTK9400_Pro` 深刷包，随附 Python 3.12 运行时；说明见 `app/VioletToolBox/exe/mtk/mtkclient/README-ENGINE.txt`。
- 其它开源库与技术栈见程序内“关于”页与 `NOTICE.md`。

> 授权文件库、OPLUS Auth/DA/Preloader 以及第三方刷机工具的再分发权利由使用者自行确认；本项目按用户要求公开源码与发布包，不对此作额外授权或担保。
