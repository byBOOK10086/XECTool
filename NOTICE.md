# XECTool 许可与第三方致谢

XECTool 是在 **VioletToolBox v3.7.0** 基础上改名并修改的衍生作品。原始项目地址：

- <https://github.com/Smart-Paocai/VioletToolBox>
- License: GNU GPL-3.0-or-later（见仓库根目录 `LICENSE`）

本项目按 GPL-3.0-or-later 发布。原项目的版权与许可声明保留在 `app/` 内。

## 主要组件

| 组件 | 来源 | 许可 / 说明 |
|---|---|---|
| VioletToolBox v3.7.0 | Smart-Paocai | GPL-3.0-or-later；XECTool 主程序、EDL/Fastboot/ADB/MTK 专区等基础 |
| Antumbra / Penumbra v2.0.0 | shomykohai/penumbra | AGPL-3.0-or-later；独立进程调用，未修改；见 `app/VioletToolBox/exe/mtk/LICENSE-AGPL-3.0.txt`、`SOURCE.txt` |
| mtkclient 2.1.4 派生引擎 | 用户提供的 MTK9400_Pro 深刷包（基于 bkerler/mtkclient） | 随包 Python 3.12.10 运行时；见 `app/VioletToolBox/exe/mtk/mtkclient/README-ENGINE.txt` |
| Python 3.12.10 embeddable | python.org | PSF License |
| 7-Zip | Igor Pavlov | LGPL / BSD-style；见 `runtime/bin/License.txt` |
| platform-tools (adb/fastboot) | Google / Android Open Source Project | Apache-2.0 等；见 `runtime/platform-tools/` 内声明 |
| HandyControl、SharpVectors、SharpCompress、SharpEDL、BouncyCastle、Newtonsoft.Json 等 | NuGet 开源项目 | 各自许可，见各项目仓库与构建产物 |
| MTK 授权文件库、OPLUS DA/Auth/Preloader | 用户提供 | 未修改；再分发权利由提供者/使用者自行确认 |

## 关于公开仓库与二进制资产

本仓库按仓库所有者要求公开，包含运行 MTK 专区所需的授权包索引/压缩档案、OPLUS 深刷资产及第三方二进制工具。这些资产的版权/许可并不因放入本仓库而变为 XECTool 所有；如需商用或大规模再分发，请自行确认权利与许可合规。

## 免责声明

刷机、解锁、写分区、全量刷写等操作可能导致数据丢失、设备变砖或失去保修。XECTool 按“现状”提供，不提供任何明示或暗示担保；使用风险由使用者自行承担。请只操作自己拥有或获授权的设备，并确认镜像、Scatter、授权包与机型完全匹配。
