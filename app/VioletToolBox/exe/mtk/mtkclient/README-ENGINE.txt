MTK9400 deep-flash engine runtime (for OnePlus Ace 5 Ultra / MT6991)
===================================================================

Source / attribution
--------------------
This folder is a portable extraction of the engine embedded in the user-supplied
`MTK9400_Pro.exe` deep-flash package ("天玑9400系列mtk6991深刷.zip", publisher
"刷机匣"). The engine is based on mtkclient 2.1.4 by B.Kerler
(https://github.com/bkerler/mtkclient, MIT License) with custom DA-XML,
HeapBait/DA1 bypass and OPLUS auth handling added by that package's authors.

It is not an official upstream mtkclient release and is included here only to
run the user's own deep-flash package assets from VioletToolBox's MTK page.

Contents
--------
- python/          Python 3.12.10 embeddable runtime (from python.org)
- engine/          trimmed mtkclient runtime (mtk_engine.py launcher + pyc modules)
- ../mtkclient_assets/
    OPLUS_DA_mt6991.bin   complete V6 DA container (single hw_sub_code=0x8A00 entry)
    OPLUS_mt6991.auth     OPLUS GFH ToolAuth file (2,272 bytes)
    MT6991_preloader.bin  official OTA preloader from the same deep-flash package

How VioletToolBox calls it
--------------------------
python/python.exe engine/mtk_engine.py --skipmeid --loader <OPLUS_DA_mt6991.bin>
  [--preloader <MT6991_preloader.bin>] [--auth <OPLUS_mt6991.auth>] <command> ...

Supported commands used by VioletToolBox:
  printgpt              read partition table
  r <partition> <file>  read/backup one partition
  w <partition> <file>  write one partition
  e <partition>         erase one partition
  reset                 reboot device

Note: the engine is intended for MT6991 with the bundled OPLUS assets. Antumbra
(Penumbra) remains the default engine for general MediaTek V5/V6 devices and
Scatter full flashing.
