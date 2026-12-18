# 固件文件说明

适用：**TYT MD-UV390 10W Plus**（中文汉化 OpenGD77 R250326 基座，`PLATFORM_MDUV380` + `PLATFORM_VARIANT_UV380_PLUS_10W` + `MDUV390_PLUS_BLACKLIGHT` + `LANGUAGE_BUILD_CHINESE`）。

> 只刷本目录 MD-UV390 10W Plus 中文版固件；其它机型/原厂固件请勿刷。

| 文件 | 大小 | md5 | 内容 |
|---|---:|---|---|
| `OpenMDUV390_10W_PLUS_Chinese_R250326_MDC_GP338_Service_DCS036.bin` | 806,564 | `be34596fdcc4c72087b9e8e3f4dd7175` | **推荐/最新**：MDC1200 增强 + GP338 风格三项设置 + 隐藏校准入口/服务模式 + 完整 DCS D036（N/I 手台菜单可选） |
| `OpenMDUV390_10W_PLUS_Chinese_R250326_MDC_GP338_Service.bin` | 806,564 | `afb4aab9a887b54fe3f7246fb2350071` | 上一版：含服务模式，未加 DCS036 码表 |
| `OpenMDUV390_10W_PLUS_Chinese_R250326_MDC_GP338_NoCal.bin` | 806,564 | `3cb7fe64af0f833a3751ffcbd108cd64` | 设置菜单隐藏「校准」，无开机服务模式组合键 |
| `OpenMDUV390_10W_PLUS_Chinese_R250326_MDC_GP338.bin` | 806,564 | `b01f700a891440bc491413813ac886fe` | v1.1 Release 版（校准入口还在） |

## 主要改动

### MDC1200（模拟信道）
- page（Call Alert）重试 3 次、等 ACK、显示 `ACK OK` / `NO ACK`、被叫响铃 + 自动回 ACK + 常驻通知；
- 选呼（Voice SelCall）：`#` 输入 4 位 ID 后按住 PTT 发送；
- 声音设置新增：`MDC 信令`（关/前置/后置/前后置）、`MDC 前导`（0–8 周期，7 字节 ≈47 ms/档）、`MDC 预延迟`（0–500 ms，50 ms/档）；
- 寻呼/单呼/选呼/RADIO CHECK 固定 28 字节（4 周期）前导。

### 隐藏校准菜单 / 服务模式
- 普通设置菜单里不再显示「校准」（工厂 RF 校准：功率 DAC、参考晶振等）；
- 关机后按住 **SK1 + SK2** 再开机 = 进入服务模式（直接打开校准菜单），红键返回正常界面；
- 单独按住 **SK2** 开机仍恢复默认设置（`SK1+SK2` 不会触发复位）。

### DCS D036
- 固件两张 DCS 表都补了 `0x036`（`AT1846S.c::DCS_PACKED_DATA` 84 项、`trx.c::TRX_DCSCodes` 84 项）；
- 手台菜单 `D036N` / `D036I` 均可选；码盘 DCS 编码仍是 `0x8000|code`（I 为 `0xC000|code`）；
- 已用 Motorola P8668i 在 431.2000 MHz、25 kHz、DCS 036 N 双向实测开静噪通过。

### 其他
- `.ccmram` 上电初始化修复；
- `codec_interface.c` GCC 12 寄存器内联汇编修复（避免 DMR 收发 HardFault）；
- 中文语言表补齐 MDC 菜单项。

## 刷机

关机 → 按住 **SK1 + PTT** 开机进入 DFU（LED 红绿交替）→ 用仓库 `tools/run_loader.py` 刷入（详见 `docs/刷机说明.md`）。
