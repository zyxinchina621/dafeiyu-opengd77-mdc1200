#!/usr/bin/env python3
"""Windows/Linux wrapper: run OpenGD77 firmware loader with libusb_package backend.

Usage (from repo root, after `pip install pyusb libusb-package`):
    python tools/run_loader.py -f "OpenMDUV390_10W_PLUS_Chinese_R250326_MDC_FINAL.bin" -m MD-UV380 -s "donor.bin"
"""
import os
import sys

import usb.backend.libusb1
import usb.core
import libusb_package

_be = usb.backend.libusb1.get_backend(find_library=libusb_package.find_library)
_orig_find = usb.core.find


def _find(*args, **kwargs):
    kwargs.setdefault("backend", _be)
    return _orig_find(*args, **kwargs)


usb.core.find = _find

import runpy

_here = os.path.dirname(os.path.abspath(__file__))
_loader = os.path.join(
    _here, "..", "OpenGD77_MDUV380_DM1701_20240908(250326)", "MDUV380_firmware",
    "tools", "opengd77_stm32_firmware_loader.py",
)
sys.argv = [_loader] + sys.argv[1:]
runpy.run_path(_loader, run_name="__main__")
