XECTool V3.7.0 · MTK专区（全授权包读取适配版）
====================================================

本目录是在XECTool官方 v3.7.0 源码基础上构建的便携版，新增“MTK专区”。
本次更新把 mtkclient 深刷引擎从“仅自动配置 MT6991”扩展为“任意内置授权包均可
自动封装 DA 并尝试读取”，同时修正了此前导致其它机型匹配失败的芯片元数据、
DA 容器 XML 标记和签名偏移问题。

说明（v1.2.0 起）：MTK 专区的界面已迁移到新的浅色外壳——分区表卡片、文件选择卡片、
操作卡片、右侧执行日志、底部状态栏。功能与逻辑与下文完全一致；下文中提到的
“左栏/右栏”“橙色全量刷写按钮”等旧布局描述，请按新界面理解（全量刷写现为操作区的
蓝色“全量刷写”按钮，日志固定在右侧，备份目录在日志卡片底部）。

一、开源与版本
--------------
项目地址：https://github.com/Smart-Paocai/VioletToolBox
许可证：GNU GPL-3.0-or-later
本次使用版本：v3.7.0（tag v3.7.0；构建版本 V3.7-260814-R56）
原有 EDL刷写 / Fastboot / ADB 等功能保持不变。
原“XECTool V3.6.exe”未修改。


二、MTK专区功能（两栏布局）
----------------------------
1. 内置授权库：
   · 87 个授权包、373 个文件（约 123.25 MiB，压缩包 32.8 MB）
   · 来自提供的「授权文件..zip」，已原样嵌入 VioletToolBox.dll
   · 覆盖 3 个来源：通用（Comm）、OPPO、Realme
   · 选中“授权包”后自动提取并填入 Preloader / DA1 / DA2 / Auth
   · 提取位置：%LocalAppData%\VioletToolBox\MTK\bundles\<授权包ID>\

2. 两套引擎（右上角“引擎”下拉框）：
   · Antumbra（通用）：独立进程 antumbra.exe（Penumbra v2.0.0），支持
     V5/XFlash、V6/XML 平台的读取、写入、擦除与 Scatter 全量刷写。
     旧版 V3/Legacy 授权包会被此引擎拒绝，提示改用 mtkclient。
   · mtkclient 深刷（通用）：独立 Python 3.12 进程运行随包的 mtkclient 2.1.4
     派生引擎。任意内置授权包均可选用，读取/写入前会自动把该包的 DA1+DA2
     封装为完整 DA 容器，并传入包内 Auth/Preloader（或 Scatter 匹配的
     Preloader）。选择一加 MT6991 授权包时，自动改用内置的 OPLUS 深刷资产
     （OPLUS_DA_mt6991.bin / OPLUS_mt6991.auth / MT6991_preloader.bin）。
     支持读取分区表、读取分区、写入分区、擦除分区、重启；暂不支持 Scatter
     全量刷写。

3. 读取分区（连接设备）：
   · 手机进入 BROM 或 Preloader 模式并连接 USB 后，点“读取分区表”
   · 分区表支持搜索、全选、取消全选
   · 勾选分区后点“读取分区”，保存为 <分区名>.bin，默认目录：
     %UserProfile%\Documents\VioletToolBox\MTK\backup\MTK_backup_<平台>_<时间>\
   · 也可载入 Scatter，程序会按 Scatter 的 platform 自动匹配授权包，并优先
     使用固件包内 preloader（partition=preloader 或含 BOOTLOADER 操作）

4. 写入 / 擦除分区：
   · 载入 Scatter 后会把分区名、地址、大小与镜像路径合并进分区表
   · 可单击分区行后点“指定镜像”单独选择镜像
   · 勾选分区后点“写入分区”或“擦除分区”；写入前会校验镜像大小不超过分区
   · 换引擎会重新载入当前授权包默认资产；如手动指定过 DA/Auth/Preloader，
     换引擎后需重新指定

5. 全量刷写（救砖，仅 Antumbra）：
   · 在“Scatter”一行选择全量包的 Scatter；程序按 platform 自动匹配授权包，
     并校验全部 is_download: true 的镜像齐全
   · 点橙色“全量刷写”确认后调用 antumbra 的 scatter 命令，按 Scatter 的物理
     地址写入全部镜像，不依赖设备当前 GPT 是否完好
   · 会覆盖 preloader/boot/系统分区等，可能清除数据；旧版 V3/Legacy 平台
     不支持此功能

6. 其它：
   · “导出授权包”把当前内置授权包原样导出到备份目录旁的 MTK_Auth_* 目录
   · “校验授权库”核对内嵌授权库的 SHA256
   · 备份目录可修改；“打开”可直接打开该目录


三、为什么之前别的机型会失败 / 本次修复了什么
----------------------------------------------
1. 之前 mtkclient 模式被写死为只给 MT6991 填资产，其它授权包直接提示切回
   Antumbra；且 DA 容器只有“MTK_DOWNLOAD_AGENT”头，没有写入 mtkclient 识别
   XML/V6 所需的 “MTK_DA_v6” 标记。现在：
   · 任意授权包都可在 mtkclient 模式下自动封装、读取；
   · XML 授权包的 DA 容器头部包含 “MTK_DA_v6”，XFlash 包不包含；
   · 每个区域描述符的第 4 个字段改为官方格式的“签名绝对文件偏移”
     （= 数据偏移 + 长度 - 签名长度），并按芯片使用各自签名长度
     （例如 MT6993 的 DA1 签名长度为 276，其余多数为 256）；
   · 旧 0x65xx 平台的容器文件名自动带 “mt6590” 标记，满足 mtkclient
     parse_da_loader 对经典 65xx DA 的特殊识别条件。

2. 原内置 chipdb.json 的地址/协议生成存在两处问题：
   · 只保留了部分只有 hwcode/damode 的别名行，导致 MT6835、MT8195、
     MT8518 等解析到 0 地址或空协议；
   · 协议未跟随随包 mtkclient 的真实 damode，把 19 个 Legacy 包标成了
     XFlash，Antumbra 会误放行、mtkclient 也会用错 DA 加载器。
   · MT6880/MT6890 在普通 MT6885 家族与独立的 Modem 包中对应不同 dacode；
     带 Modem 的授权包现按专用别名解析到 0x0992，其余包仍解析到 0x6885。
   现在已根据随包 mtkclient 2.1.4 的 brom_config.hwconfig 重建 chipdb.json，
   并按旧的正确地址线索补齐 DA1/DA2 地址与签名长度。

3. 随包 mtkclient 引擎的芯片表（hwconfig）共覆盖 85/87 个授权包；只有
   MT6725、MT6775 两个旧平台不在其芯片表中（没有对应 Chipconfig）。
   这两个包可用 Antumbra 尝试，或在 mtkclient 中由引擎按未知 hwcode 的默认
   逻辑处理；不保证成功。


四、DA1/DA2 如何被使用
----------------------
授权包提供独立的 DA1.bin 与 DA2.bin，两个引擎都需要标准 V4
MTK_DOWNLOAD_AGENT 容器。程序会在“读取分区表/读取分区/写入/擦除/重启”前
按需封装：
  %LocalAppData%\VioletToolBox\MTK\run\MTK_DA_[mt6590_]<授权包ID>.bin

封装要点：
  · 每个芯片生成两个条目：hw_sub_code = 0x8A00 与 0x0000；实测 MT6895 与
    MT6991 的 BROM 子码均为 0x8A00，Penumbra 精确匹配子码
  · 芯片的 DA 条目 hw_code 使用 dacode（如 MT6768 用 0x6768，而不是 BROM
    hwconfig 键 0x0707）；这是 mtkclient DAconfig.setup 与 Penumbra
    SoC::to_dacode 的共同要求
  · XML/V6 包写入 “MTK_DA_v6” 标记；XFlash/Legacy 包不写
  · DA1 装载到 DA1 地址，DA2 装载到 DA2 地址；DA2 偏移 4 字节对齐
  · 信任签名长度优先取 chipdb 中的 da1sig/da2sig，缺省 256

如果授权包未收录或设备不接受自动封装：
  · 可在“DA1”行直接选择完整 DA 容器（文件头为 MTK_DOWNLOAD_AGENT），此时
    DA2 行忽略；若该容器头没有正确的 XML 标记，XML 设备可能仍无法使用
  · 也可在 Preloader / 授权 行手动选择文件


五、各引擎适用范围与限制（务必阅读）
------------------------------------
授权包按随包 mtkclient 的真实 damode 分类：XML 25 个、XFlash 43 个、
Legacy 19 个。

1. Antumbra（通用）
   · 支持 V5/XFlash、V6/XML；Legacy 包会提示不支持。
   · 13 个带 Auth 的授权包、2 个带 Preloader 的授权包可直接使用对应文件；
     无 Auth 的包若设备启用 DAA/SLA，校验可能被拒（例如红米 K60E 的
     BROM SLA=true，实测卡在 SLA challenge，不是软件能绕过）。
   · XFlash 设备在 BROM 模式通常需要 Preloader；可在 Scatter 行载入固件
     包，让程序自动取固件里的 preloader。

2. mtkclient 深刷（通用）
   · 适合读取/写入/擦除/重启；不提供 Scatter 全量刷写。
   · 会自动封装任意授权包的 DA；但设备若启用 DAA/SLA，仍需要匹配的 Auth。
     13 个包带 Auth；其中 MT6895/MT6983/MT6985/MT6989 等既有 Comm 也有
     OPPO/Realme 带 Auth 的包。授权包没有 Auth 时，程序会提示但不阻止尝试。
   · 仅 2 个授权包自带 Preloader（均为 MT6895）。其它 XFlash 包建议通过
     Scatter 行载入固件，自动取 preloader；否则 BROM 连接可能失败。
   · 旧版 Legacy 平台可尝试由 mtkclient 的 DALegacy 处理，但未实机验证。
   · MT6991 授权包本身不带 Auth/Preloader；选择 mtkclient 时会自动使用
     内置 OPLUS 深刷资产，不使用授权包自带的 OPPO 分体 DA。若改用
     Antumbra，仍会使用授权包自带 DA（此前实测会卡在 DA SLA 或 I/O Error）。

3. 重要：软件已把 87 个授权包全部接入读取流程并通过离线解析校验，但
   “接入/能封装”不等于“每一台真机都能读出”。实际能否读出还取决于：
   设备是否处于 BROM/Preloader、驱动、Auth 是否匹配、固件/安全状态、
   preloader 是否匹配，以及该旧平台是否被引擎支持。


六、已验证内容与未验证项（截至 2026-12-20 02:20）
------------------------------------------------
已完成验证：
  · v3.7.0 源码完整构建通过（0 errors）
  · 87/87 个授权包生成 DA 容器成功：每个容器 2 个条目，hw_sub_code 依次
    为 0x8A00/0x0000，DA1/DA2 装载地址、长度、签名绝对偏移均自洽
  · 用随包 mtkclient 的真实 daconfig.parse_da_loader 逐一解析 87 个容器：
    87/87 解析成功；25 个 XML 容器 v6=True，62 个 XFlash/Legacy 容器
    v6=False；解析出的 hwcode、hw_sub_code、装载地址、区域长度、签名偏移
    与封装清单完全一致
  · 协议与引擎芯片表核对：85/87 找到对应 Chipconfig 且协议一致；仅
    MT6725、MT6775 不在随包 mtkclient 的 hwconfig 中
  · Antumbra 对生成的 MT6983 XML 容器与 MT6768 XFlash 容器执行 patch-da
    均成功（exit 0），说明新头部/偏移/签名长度仍能被 Penumbra 正确解析
  · mtkclient 引擎在 C# 下的启动、日志转发、取消、无残留进程此前已烟测；
    引擎命令参数（--skipmeid --loader --preloader --auth）与 MTK9400_Pro
    界面一致
  · 内置授权库 87 包/373 文件与 SHA256 校验通过

尚未验证（不要当作已成功）：
  · 新的 mtkclient 读取流程尚未在任何真实 MTK 手机上跑通；一加 MT6991
    待复测，其它机型（如 MT6768/MT6983/MT6985/MT6989 等）也未实机测试
  · 红米 K60E（MT6895）：此前 Antumbra 在 BROM 卡 SLA challenge；未验证
    可用 Auth 后的刷写
  · 一加 MT6991（此前 Antumbra 实测记录）：
      - OPPO 包 DA1/DA2 可上传并启动 DA2，但 DA SLA 无 signer 被拒
      - 补丁 DA2 报 DA Hash mismatch；完整补丁 DA 报 DAA 0x7024
      - 原版 OPLUS DA（Antumbra）可启动 DA2，约 40 秒后 I/O error 31
    因而才集成 MTK9400_Pro 的 mtkclient 引擎；该引擎在本版仍未真机验证


七、建议的实测步骤
------------------
1. 一加 MT6991（优先）：
   · 使用完整文件夹或最新补丁覆盖旧版
   · 引擎选“mtkclient 深刷（通用）”，授权包选
     “OPPO · MT6991 · 9A98F2DA11615875”
   · 确认自动填入 OPLUS_DA_mt6991.bin / OPLUS_mt6991.auth /
     MT6991_preloader.bin
   · 手机进 BROM 后插线，点“读取分区表”；若失败，把日志最后一段发回
2. 其它 MTK 机型：
   · 先确认机型/芯片与授权包一致（建议载入对应 Scatter 自动匹配，或手动选
     同平台带 Auth 的包）
   · 先试 Antumbra；若提示 Legacy 或 Antumbra 不兼容，再切 mtkclient
   · 优先选择带 Auth 的包；XFlash 设备确保有匹配 Preloader
   · 记录日志；读取分区表成功后再试读取分区备份


八、版权与许可证
----------------
1) Antumbra（Penumbra v2.0.0）：
   https://github.com/shomykohai/penumbra ，GNU AGPL-3.0-or-later；
   见 exe\mtk\LICENSE-AGPL-3.0.txt 与 exe\mtk\SOURCE.txt。
2) mtkclient 派生引擎（来自提供的「天玑9400系列mtk6991深刷.zip /
   MTK9400_Pro.exe」）：基于 bkerler/mtkclient 2.1.4，随附 Python 3.12.10
   embeddable；说明见 exe\mtk\mtkclient\README-ENGINE.txt。
   内置 MT6991 资产：OPLUS_DA_mt6991.bin（1,373,364 字节）、
   OPLUS_mt6991.auth（2,272 字节）、MT6991_preloader.bin（1,101,824 字节）。
3) XECTool：https://github.com/Smart-Paocai/VioletToolBox ，
   GPL-3.0-or-later。
