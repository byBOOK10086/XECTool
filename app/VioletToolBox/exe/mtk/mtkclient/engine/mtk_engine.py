import os
import runpy
import sys

here = os.path.dirname(os.path.abspath(__file__))
os.chdir(here)
if hasattr(os, "add_dll_directory"):
    try:
        os.add_dll_directory(here)
    except OSError:
        pass
sys.path.insert(0, here)
target = os.path.join(here, "mtk.pyc")
sys.argv[0] = target

# Windows/libusb 兼容补丁：
# 某些 USB 设备（部分手机在特定驱动/模式、以及部分主机控制器）上
# pyusb 的 Device.get_active_configuration() 会调用 libusb_get_configuration()
# 并抛出 NotImplementedError("Operation not supported or unimplemented on this
# platform")。设备枚举阶段已经把配置描述符缓存在 Device.configurations() 里，
# 因此这里在读取活动配置失败时回退到已枚举的第一个配置，避免整个握手阶段被
# Port.wait_for_device 的 "USB enumeration error" 循环卡死。
try:
    import usb.core as _usb_core
    _xec_orig_get_active_configuration = _usb_core.Device.get_active_configuration

    def _xec_get_active_configuration(self):
        try:
            return _xec_orig_get_active_configuration(self)
        except NotImplementedError:
            configs = self.configurations()
            if configs:
                return configs[0]
            raise

    _usb_core.Device.get_active_configuration = _xec_get_active_configuration
except Exception:
    # 兼容补丁失败不应阻止引擎原本的流程。
    pass

runpy.run_path(target, run_name="__main__")
