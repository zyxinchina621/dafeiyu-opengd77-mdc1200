#!/usr/bin/env python3
"""OpenGD77 settings editor over the radio's USB CDC port (no CPS needed).

The firmware stores its menu settings in SPI flash at 0x604B
(settingsStruct_t, 112 bytes, see settings.h).  The CPS write path is:
prep sector 6 -> modify bytes in sector buffer -> erase+write sector,
then send a reboot command that does NOT save RAM settings over flash.

Usage (WSL; talks to COM port via Windows PowerShell):
    ogd77_settings.py show                  # read + decode settings
    ogd77_settings.py backup out.bin        # read raw 112 bytes
    ogd77_settings.py restore in.bin        # write raw 112 bytes + reboot
    ogd77_settings.py set ts_channel=0      # clear TS manual override on channel mode
    ogd77_settings.py set mdc_ptt_id=post mdc_preamble_cycles=2 mdc_pretime_ms=150
"""
import argparse
import os
import struct
import subprocess
import sys

SETTINGS_ADDR = 0x604B
SETTINGS_LEN = 112
QUICKKEYS_ADDR = 0x7524
QUICKKEYS_LEN = 20
SECTOR = SETTINGS_ADDR // 4096
HELPER_WSL_SRC = os.path.join(os.path.dirname(os.path.abspath(__file__)), "ogd77_serial.ps1")
HELPER_WSL = "/mnt/c/Users/admin/Downloads/ogd77_serial.ps1"
HELPER_WIN = r"C:\Users\admin\Downloads\ogd77_serial.ps1"
PS = "/mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe"

# name: (offset, struct format)
FIELDS = {
    "timezone": (12, "B"),
    "beepOptions": (13, "B"),
    "overrideTG": (16, "I"),
    "bitfieldOptions": (36, "I"),
    "currentZone": (58, "h"),
    "userPower": (60, "H"),
    "tsManualOverride": (62, "H"),
    "MDC_ID": (64, "H"),
    "MDC_PTT_ID": (66, "B"),
    "MDC_PREAMBLE": (67, "B"),
    "txPowerLevel": (70, "B"),
    "txTimeoutBeepX5Secs": (71, "B"),
    "beepVolumeDivider": (72, "B"),
    "micGainDMR": (73, "B"),
    "micGainFM": (74, "B"),
    "backlightMode": (75, "B"),
    "backLightTimeout": (76, "B"),
    "displayContrast": (77, "b"),
    "displayBacklightPercentage0": (78, "b"),
    "displayBacklightPercentage1": (79, "b"),
    "displayBacklightPercentageOff": (80, "b"),
    "initialMenuNumber": (81, "B"),
    "extendedInfosOnScreen": (82, "B"),
    "txFreqLimited": (83, "B"),
    "scanModePause": (84, "B"),
    "scanDelay": (85, "B"),
    "DMR_RxAGC": (86, "B"),
    "hotspotType": (87, "B"),
    "scanStepTime": (88, "B"),
    "currentVFONumber": (89, "B"),
    "dmrDestinationFilter": (90, "B"),
    "dmrCaptureTimeout": (91, "B"),
    "dmrCcTsFilter": (92, "B"),
    "analogFilterLevel": (93, "B"),
    "privateCalls": (94, "B"),
    "contactDisplayPriority": (95, "B"),
    "splitContact": (96, "B"),
    "voxThreshold": (97, "B"),
    "voxTailUnits": (98, "B"),
    "audioPromptMode": (99, "B"),
    "temperatureCalibration": (100, "b"),
    "batteryCalibration": (101, "B"),
    "squelchVHF": (102, "B"),
    "squelch200": (103, "B"),
    "squelchUHF": (104, "B"),
    "ecoLevel": (105, "B"),
    "apo": (106, "B"),
    "keypadTimerLong": (107, "B"),
    "keypadTimerRepeat": (108, "B"),
    "autolockTimer": (109, "B"),
    "gps": (110, "B"),
}

BIT_NAMES = {
    0: "INVERSE_VIDEO(屏幕反色)", 1: "PTT_LATCH(PTT保持)", 3: "BATTERY_VOLTAGE_IN_HEADER(顶栏电压)",
    4: "SETTINGS_UPDATED(设置更新标志)", 5: "TX_RX_FREQ_LOCK(VFO收发不同步)",
    6: "ALL_LEDS_DISABLED(关LED)", 7: "SCAN_ON_BOOT_ENABLED(开机扫描)",
    9: "SATELLITE_MANUAL_AUTO(卫星自动)", 12: "DMR_CRC_IGNORED(忽略DMR CRC)",
    13: "APO_WITH_RF(自动关机+射频)", 14: "SAFE_POWER_ON(安全开机需按SK1)",
    15: "AUTO_NIGHT(自动夜间)", 16: "AUTO_NIGHT_OVERRIDE(夜间覆盖状态)",
    17: "AUTO_NIGHT_DAYTIME(夜间白天状态)", 18: "VISUAL_VOLUME(可视音量)",
    19: "SECONDARY_LANGUAGE(第二语言/中文)", 20: "SORT_CHANNEL_DISTANCE(距离排序)",
    21: "DISPLAY_CHANNEL_DISTANCE(显示距离)", 25: "DISPLAY_RSSI_METER(场强表)",
}
MDC_PTT = {0: "off", 1: "pre", 2: "post", 3: "both"}


def ensure_helper():
    src = open(HELPER_WSL_SRC, "rb").read()
    dst = open(HELPER_WSL, "rb").read() if os.path.exists(HELPER_WSL) else b""
    if src != dst:
        with open(HELPER_WSL, "wb") as f:
            f.write(src)


def detect_port():
    out = subprocess.check_output([
        PS, "-NoProfile", "-Command",
        "(Get-CimInstance Win32_SerialPort | Where-Object {$_.Name -like '*OpenGD77*'} | Select-Object -First 1).DeviceID"
    ], text=True, stderr=subprocess.DEVNULL).strip()
    if out.startswith("COM"):
        return out
    out = subprocess.check_output([
        PS, "-NoProfile", "-Command",
        "[System.IO.Ports.SerialPort]::GetPortNames()"
    ], text=True, stderr=subprocess.DEVNULL)
    ports = [x.strip() for x in out.splitlines() if x.strip().startswith("COM")]
    if not ports:
        raise SystemExit("未找到 OpenGD77 串口，请确认手台已用 USB 线连接并开机")
    return ports[-1]


def xfer(port, hexstr, expect, timeout_ms=2000):
    ensure_helper()
    out = subprocess.check_output([
        PS, "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", HELPER_WIN,
        "-Port", port, "-Hex", hexstr, "-Expect", str(expect), "-TimeoutMs", str(timeout_ms)
    ], text=True, stderr=subprocess.STDOUT)
    lines = [l.strip() for l in out.splitlines()]
    hexline = ""
    for l in lines:
        if l and all(c in "0123456789ABCDEFabcdef " for c in l):
            hexline = l
    data = bytes.fromhex(hexline)
    if len(data) < expect:
        raise SystemExit(f"串口回复太短：期望 {expect} 字节，收到 {len(data)}: {data.hex()}")
    return data[:expect]


def read_settings(port):
    req = "52 02 %02X %02X %02X %02X %02X %02X" % (
        0, 0, SETTINGS_ADDR >> 8 & 0xFF, SETTINGS_ADDR & 0xFF,
        (SETTINGS_LEN >> 8) & 0xFF, SETTINGS_LEN & 0xFF)
    r = xfer(port, req, 3 + SETTINGS_LEN, 2000)
    if r[0] != 0x52:
        raise SystemExit(f"读设置失败：{r.hex()}")
    return r[3:]


def read_quickkeys(port):
    req = "52 02 %02X %02X %02X %02X %02X %02X" % (
        0, 0, QUICKKEYS_ADDR >> 8 & 0xFF, QUICKKEYS_ADDR & 0xFF,
        (QUICKKEYS_LEN >> 8) & 0xFF, QUICKKEYS_LEN & 0xFF)
    r = xfer(port, req, 3 + QUICKKEYS_LEN, 2000)
    if r[0] != 0x52:
        raise SystemExit(f"读快捷设置失败：{r.hex()}")
    return r[3:]


def write_settings(port, data, reboot=True):
    if len(data) != SETTINGS_LEN:
        raise SystemExit(f"设置数据长度应为 {SETTINGS_LEN}，实际 {len(data)}")
    if struct.unpack_from("<I", data, 0)[0] != 0x477B:
        raise SystemExit("magic 不是 0x477B，拒绝写入")
    # 1. prepare sector
    r = xfer(port, "58 01 00 00 %02X" % SECTOR, 2, 3000)
    if r[0] != 0x58 or r[1] != 0x01:
        raise SystemExit(f"prepare sector 失败：{r.hex()}")
    # 2. send data
    req = "58 02 %02X %02X %02X %02X %02X %02X " % (
        0, 0, SETTINGS_ADDR >> 8 & 0xFF, SETTINGS_ADDR & 0xFF,
        (SETTINGS_LEN >> 8) & 0xFF, SETTINGS_LEN & 0xFF) + data.hex(" ").upper()
    r = xfer(port, req, 2, 3000)
    if r[0] != 0x58 or r[1] != 0x02:
        raise SystemExit(f"send data 失败：{r.hex()}")
    # 3. write sector
    r = xfer(port, "58 03", 2, 8000)
    if r[0] != 0x58 or r[1] != 0x03:
        raise SystemExit(f"write sector 失败：{r.hex()}")
    # verify readback (flash, before reboot)
    back = read_settings(port)
    if back != data:
        raise SystemExit("写入后回读不一致！请勿关机，先联系助手")
    if reboot:
        xfer(port, "43 06 01", 1, 1500)  # reboot without settingsSave
    return back


def decode(data):
    magic, lat, lon = struct.unpack_from("<III", data, 0)
    tz, beep = data[12], data[13]
    sweep = struct.unpack_from("<H", data, 14)[0]
    tg = struct.unpack_from("<I", data, 16)[0]
    bits = struct.unpack_from("<I", data, 36)[0]
    idx = struct.unpack_from("<3h", data, 52)
    zone = struct.unpack_from("<h", data, 58)[0]
    power = struct.unpack_from("<H", data, 60)[0]
    tso = struct.unpack_from("<H", data, 62)[0]
    mdcd = struct.unpack_from("<H", data, 64)[0]
    out = []
    out.append(f"magicNumber=0x{magic:04X}  locationLat=0x{lat:08X}  locationLon=0x{lon:08X}")
    out.append(f"timezone={tz} beepOptions={beep} vfoSweepSettings=0x{sweep:04X} overrideTG={tg}")
    out.append(f"bitfieldOptions=0x{bits:08X}")
    flags = [name for b, name in BIT_NAMES.items() if bits & (1 << b)]
    out.append("  flags: " + (", ".join(flags) if flags else "(none)"))
    out.append(f"currentIndexInTRxGroupList={idx} currentZone={zone} userPower={power}")
    out.append(f"tsManualOverride=0x{tso:04X}  VFO_A={tso & 3} VFO_B={(tso >> 2) & 3} CHANNEL={(tso >> 4) & 3}  (0=无覆盖,1=TS1,2=TS2)")
    out.append(f"MDC_ID=0x{mdcd:04X} ({mdcd})  MDC_PTT_ID={data[66]} ({MDC_PTT.get(data[66], '?')})")
    pre = data[67]
    out.append(f"MDC_PREAMBLE=0x{pre:02X}  cycles={max(0, (pre & 0xF) - 1) if (pre & 0xF) else 0}  pretime={(pre >> 4) * 50} ms")
    for name in [
        "txPowerLevel", "txTimeoutBeepX5Secs", "beepVolumeDivider", "micGainDMR", "micGainFM",
        "backlightMode", "backLightTimeout", "displayContrast", "displayBacklightPercentage0",
        "displayBacklightPercentage1", "displayBacklightPercentageOff",
        "scanModePause", "scanDelay", "DMR_RxAGC",
        "hotspotType", "scanStepTime", "currentVFONumber", "dmrDestinationFilter", "dmrCaptureTimeout",
        "dmrCcTsFilter", "analogFilterLevel", "privateCalls", "contactDisplayPriority", "splitContact",
        "voxThreshold", "voxTailUnits", "audioPromptMode", "temperatureCalibration", "batteryCalibration",
        "squelchVHF", "squelch200", "squelchUHF", "ecoLevel", "apo", "keypadTimerLong",
        "keypadTimerRepeat", "autolockTimer", "gps",
    ]:
        off, fmt = FIELDS[name]
        out.append(f"{name}={struct.unpack_from('<' + fmt, data, off)[0]}")
    out.append(f"DMR_mic_gain={(data[73] - 5) * 3} dB (raw {data[73]})")
    out.append(f"FM_mic_gain={(data[74] - 4) * 3} dB (raw {data[74]})")
    out.append(f"extendedInfosOnScreen={data[82]} (0=关,1=TS,2=PWR,3=TS+PWR)")
    out.append(f"txFreqLimited={data[83]} (0=关,1=开/旧默认业余频段,2=CPS)")
    return "\n".join(out)


def set_field(data, key, val):
    key = key.strip()
    val = val.strip()
    if key == "ts_channel":
        v = int(val, 0)
        if not 0 <= v <= 3:
            raise SystemExit("ts_channel 只能是 0(无覆盖)/1(TS1)/2(TS2)/3")
        tso = struct.unpack_from("<H", data, 62)[0]
        tso = (tso & ~(0x03 << 4)) | (v << 4)
        struct.pack_into("<H", data, 62, tso)
        return
    if key == "mic_gain_dmr_db":
        db = int(val, 0)
        if db % 3 or db < -15 or db > 30: raise SystemExit("mic_gain_dmr_db 只能是 -15..30 的 3 的倍数")
        data[73] = db // 3 + 5
        return
    if key == "mic_gain_fm_db":
        db = int(val, 0)
        if db % 3 or db < -12 or db > 33: raise SystemExit("mic_gain_fm_db 只能是 -12..33 的 3 的倍数")
        data[74] = db // 3 + 4
        return
    if key == "mdc_ptt_id":
        m = {"off": 0, "pre": 1, "post": 2, "both": 3}
        v = m[val.lower()] if val.lower() in m else int(val, 0)
        if not 0 <= v <= 3:
            raise SystemExit("mdc_ptt_id 只能是 off/pre/post/both 或 0-3")
        data[66] = v
        return
    if key == "mdc_preamble_cycles":
        v = int(val, 0)
        if not 0 <= v <= 8:
            raise SystemExit("mdc_preamble_cycles 只能是 0-8")
        data[67] = (data[67] & 0xF0) | ((v + 1) & 0x0F)
        return
    if key == "mdc_pretime_ms":
        v = int(val, 0)
        if v < 0 or v > 500 or v % 50:
            raise SystemExit("mdc_pretime_ms 只能是 0,50,...,500")
        data[67] = (data[67] & 0x0F) | (((v // 50) & 0x0F) << 4)
        return
    if key.startswith("bit:"):
        b = int(key[4:], 0)
        on = val.lower() not in ("0", "off", "false", "no")
        bits = struct.unpack_from("<I", data, 36)[0]
        bits = (bits | (1 << b)) if on else (bits & ~(1 << b))
        struct.pack_into("<I", data, 36, bits)
        return
    if key not in FIELDS:
        raise SystemExit(f"未知字段 {key}；可用字段见脚本 FIELDS 表，特殊字段: ts_channel, mdc_ptt_id, mdc_preamble_cycles, mdc_pretime_ms, bit:N")
    off, fmt = FIELDS[key]
    v = int(val, 0)
    struct.pack_into("<" + fmt, data, off, v)


def main():
    ap = argparse.ArgumentParser(description="OpenGD77 settings editor over USB CDC (WSL + Windows PowerShell)")
    ap.add_argument("--port", default=None, help="COM port (default: auto-detect OpenGD77)")
    ap.add_argument("--timeout", type=int, default=2000)
    sub = ap.add_subparsers(dest="cmd", required=True)
    sub.add_parser("show")
    p = sub.add_parser("backup")
    p.add_argument("file")
    p = sub.add_parser("restore")
    p.add_argument("file")
    p = sub.add_parser("set")
    p.add_argument("pairs", nargs="+")
    p.add_argument("--dry-run", action="store_true")
    sub.add_parser("quickkeys")
    args = ap.parse_args()
    port = args.port or detect_port()
    if args.cmd == "show":
        data = read_settings(port)
        print(f"port {port}\n{decode(data)}")
        qk = read_quickkeys(port)
        print("quickkeys raw (0x7524, 10 words LE): " + " ".join("%04X" % x for x in struct.unpack("<10H", qk)))
    elif args.cmd == "backup":
        data = read_settings(port)
        with open(args.file, "wb") as f:
            f.write(data)
        print(f"saved {len(data)} bytes -> {args.file}")
        print(decode(data))
    elif args.cmd == "restore":
        data = open(args.file, "rb").read()
        write_settings(port, data, reboot=True)
        print("written + rebooted; radio is reloading settings")
    elif args.cmd == "set":
        data = bytearray(read_settings(port))
        before = bytes(data)
        for pair in args.pairs:
            if "=" not in pair:
                raise SystemExit(f"参数格式应为 字段=值：{pair}")
            k, v = pair.split("=", 1)
            set_field(data, k, v)
        if args.dry_run:
            print("dry-run, diff:")
        else:
            write_settings(port, bytes(data), reboot=True)
            print("written + rebooted; radio is reloading settings")
        print(decode(before))
        print("---- after ----")
        print(decode(bytes(data)))
    elif args.cmd == "quickkeys":
        qk = read_quickkeys(port)
        print("quickkeys raw (0x7524, 10 words LE): " + " ".join("%04X" % x for x in struct.unpack("<10H", qk)))


if __name__ == "__main__":
    main()
