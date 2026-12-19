# XECTool

XECTool 是一个 Windows 平台的 Android 刷机/救砖工具箱，基于开源项目 [VioletToolBox](https://github.com/Smart-Paocai/VioletToolBox) v3.7.0 改名与扩展，保留原有 EDL / Fastboot / ADB / 欧加线刷 / 隐藏环境 / 降级助手 / MTK 专区等功能，并加入：

- 启动时 **账号密码登录**（每次重新打开都必须输入，密码不落盘）
- **单文件 `XECTool.exe`**：内嵌完整运行环境，首次启动自动释放到 `%LocalAppData%\XECTool`
- **MTK 专区全授权包读取适配**：87 个授权包自动封装 DA，支持 Antumbra 与 mtkclient 两套引擎
- 内置配套的登录服务端参考实现（纯 Python 标准库 + SQLite + HTTPS 反向代理）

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
   - **账号 / 密码**：由管理员在登录服务器上创建的账号
   - **服务器**：你的 XECTool 登录服务器根地址，例如 `https://auth.example.com`
   - 首次填好服务器地址后会记住；也可以由管理员在构建时写入默认值（见下文）
4. 登录成功后才启动主界面。

注意：

- **每次启动 XECTool.exe 都要重新输入密码**；只记住账号（可取消勾选）和服务器地址。
- 密码不会保存在本机，也不会写日志；不会提供“跳过登录”。
- 主界面运行期间重复双击 `XECTool.exe` 会提示“已在运行”，不会多开窗口。
- **已禁用原版 `update.exe` 自动更新器**：不再在后台常驻上游更新进程/拉取上游版本，也不会因此阻挡运行目录缓存清理；XECTool 更新请通过本仓库 GitHub Release 手动下载新版 exe。
- 关闭主界面后，隐藏在后台的登录器进程也会退出；再次打开需要重新登录。
- 这是客户端登录门禁，不是强 DRM：运行环境会释放到本机磁盘；有权限的用户仍可能直接启动缓存中的主程序。不要把敏感授权/付费内容完全依赖此门禁保护。

---

## 登录服务端

服务端 API 协议见 [`docs/API.md`](docs/API.md)，参考实现位于 [`server/xectool_server.py`](server/xectool_server.py)。

### 快速启动

需要 Python 3.10+（只用标准库）。

```bash
# 1. 创建管理员/用户账号（密码至少 8 位；不传 --password 会交互输入）
python server/xectool_server.py useradd admin --display-name "管理员"

# 2. 启动服务端（生产环境请只监听 127.0.0.1，由 Caddy/Nginx 提供 HTTPS）
python server/xectool_server.py serve --host 127.0.0.1 --port 8787
```

先用 curl 检查：

```bash
curl -s http://127.0.0.1:8787/api/v1/health
curl -s -X POST http://127.0.0.1:8787/api/v1/auth/login \
  -H 'Content-Type: application/json' \
  -d '{"username":"admin","password":"你的密码","deviceId":"test","client":"XECTool","version":"1.0.0"}'
```

更多部署说明（Caddy HTTPS、systemd、账号管理、备份）见 [`server/README.md`](server/README.md)。

### 把服务器地址写进 exe

默认 `launcher/LauncherSettings.cs` 的 `BuiltInServerUrl` 为空，首次启动时在登录窗口填写并保存即可。

如果希望用户拿到 `XECTool.exe` 后**只需输入账号密码**，在 `launcher/LauncherSettings.cs` 中修改：

```csharp
public const string BuiltInServerUrl = "https://auth.example.com";
```

然后重新运行 `scripts/build-release.py`。登录窗口仍允许查看/修改服务器地址。

客户端要求正式服务器地址必须为 `https://`；只有 `127.0.0.1` / `localhost` 本机联调允许 HTTP。可用 `--server URL` 或环境变量 `XECT_SERVER_URL` 临时覆盖服务器地址，但依然必须登录成功。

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
  VioletToolBox/         WPF 主程序源码、MTK 专区、引擎资产与授权库
  docs/ tools/           上游文档与构建工具
launcher/                Windows 登录器 + 单文件启动器源码
  payload/               构建时生成的 XECToolPayload.zip（不入库）
runtime/                 主程序运行所需的额外二进制组件（platform-tools、驱动、7-Zip 等）
server/                  登录服务端参考实现与部署文档
docs/                    API 协议说明
scripts/                 构建脚本
```

### 单文件启动流程

```
XECTool.exe（self-contained single-file）
  ├─ 登录窗口（HTTPS POST /api/v1/auth/login）
  ├─ 校验通过后才进入下一步
  ├─ 内嵌 XECToolPayload.zip → %LocalAppData%\XECTool\runtime\<hash>\
  └─ 启动 XECToolApp.exe（工作目录为释放目录，正常主界面）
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
