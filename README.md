# 大肥鱼 · OpenGD77 定制套件（MD-UV390 10W Plus 中文版）

基于 OpenGD77 汉化源码 `OpenGD77_MDUV380_DM1701_20240908(250326)` 的修改分支 + Windows 端配套工具。面向 **TYT MD-UV390 10W Plus**（`PLATFORM_MDUV380` + `PLATFORM_VARIANT_UV380_PLUS_10W` + `MDUV390_PLUS_BLACKLIGHT` + `LANGUAGE_BUILD_CHINESE`），其它平台/机型未验证。

> 「大肥鱼」= 代码/调试/构建的 AI 助手（Hermes）；电台实操、实测与需求来自 BG7JZI。
> 本仓库不包含任何救援队/内部频率表、码盘或联系人数据；请勿把内部资料提交到公开仓库。

## 这套东西包含什么

| 目录/文件 | 说明 |
|---|---|
| `firmware/` | 已编译固件（推荐最新 `..._Service_DCS036.bin`）+ md5 说明 |
| `tools/cps/OpenGD77CPS_fixed.exe` | 修复版 OpenGD77 CPS（CSV 中文导入 + 亚音表含 D036N/I） |
| `tools/cps/patch/` | CPS exe 的 dnlib 补丁源码（可复现） |
| `tools/win/OGD77Settings.exe` + `.cs` | Windows 图形设置编辑器（直接读/写手台设置区 + 备份/恢复） |
| `tools/ogd77_settings.py` + `ogd77_serial.ps1` | 命令行版设置读写工具 |
| `tools/run_loader.py` + `loader.py` | DFU 刷机脚本 |
| `docs/` | 刷机说明、CPS 修复/CSV 说明 |
| `OpenGD77_MDUV380_DM1701_20240908(250326)/` | 修改后的固件源码 |

## 固件改动

### 1. MDC1200 信令增强（模拟信道）
- **page（Call Alert）**：发送重试 3 次并按 1.5 秒等 ACK，显示 `ACK OK + ID` / `NO ACK`；被叫 ID == 本机 `MDC_ID` 时响铃 + 自动回 ACK + 常驻通知；非本机 CALL 忽略。
- **选呼（Voice SelCall）**：模拟信道按 `#` 输入 4 位 ID 后按住 PTT 发选呼帧并继续语音；被叫时响铃并自动解除静音（绕过接收亚音，直到载波消失）。
- **GP338 风格 MDC 发射设置**（声音设置菜单）：
  - `MDC 信令`：关 / 前置 / 后置 / 前后置
  - `MDC 前导`：0–8 周期（每周期 = 7 字节两音前导 ≈47 ms）
  - `MDC 预延迟`：0–500 ms（50 ms/档，仅前置/前后置生效）
- 寻呼 / 单呼 / 选呼 / RADIO CHECK 固定 28 字节（4 周期）前导。

### 2. 隐藏校准入口 + 服务模式
- 普通设置菜单不显示「校准」（工厂 RF 校准数据：功率 DAC、参考晶振等）。
- **服务模式**：关机后按住 `SK1 + SK2` 再开机 → 直接进入校准菜单；红键返回正常界面。
- 单按 `SK2` 开机仍恢复默认设置（`SK1+SK2` 不会触发复位）。

### 3. DCS D036 支持
- OpenGD77 原码表缺 `D036`（三位八进制 036 = 0x1E）。已补两处：
  - `source/hardware/AT1846S.c::DCS_PACKED_DATA`（83→84 项，加入 code `0x1E`，Golay parity `0x0BE`）
  - `source/functions/trx.c::TRX_DCSCodes`（83→84 项，加入 `0x036`，手台菜单 N/I 可选）
- 和 Motorola P8668i 在 431.2000 MHz / 25 kHz / DCS 036 N 双向实测通过。

### 4. 其他修复
- `.ccmram` 上电初始化（startup 补拷贝）；
- `dmr_codec/codec_interface.c` GCC 12 显式寄存器赋值被优化掉导致 DMR HardFault 的修复；
- `mdc1200.h` 补 `#include <stdint.h>`；
- 中文语言表补齐 MDC 菜单词条。

已编译固件见 `firmware/README.md`（推荐 `OpenMDUV390_10W_PLUS_Chinese_R250326_MDC_GP338_Service_DCS036.bin`，md5 `be34596fdcc4c72087b9e8e3f4dd7175`）。

## 修复版 CPS（`tools/cps/`）

原版 OpenGD77 CPS E2026.05.26.01 有两个问题，修复版已解决：
1. **CSV 导入中文被截断**：`DMR.CSVEML.Insertstring` 把每字符 `conv.u1` 取低字节；修复为 `Settings.smethod_23`（GB2312）编码写入。现在正常中文 UTF-8 CSV 可直接导入，保存 `.g77` 和再导出均为正常中文。
2. **亚音下拉缺 D036**：重建 `Settings.TONES_LIST` 为 218 项，按顺序在 `D032N`/`D032I` 后插入 `D036N`/`D036I`。

用法：优先下载 Release 附件 `OpenGD77CPS_fixed_portable.zip` **便携版**——解压后直接运行 `OpenGD77CPS.exe`，无需安装原版 CPS（需 Windows 自带 .NET Framework 4.8）；也可以把 `OpenGD77CPS_fixed.exe` 复制到已安装 CPS 的目录里替换原 exe。详见 `tools/cps/README.md`。
CSV 约定：UTF-8 无 BOM、CRLF；信道/区域/联系人正常中文即可。详见 `docs/CSV导入与CPS修复.md`。

## Windows 设置编辑器（`tools/win/`）

`OGD77Settings.exe`：串口读取/写入手台 `nonVolatileSettings`（112 字节，flash `0x604B` 扇区 6）。
- 修改 MDC 三项、时隙覆盖、声音/显示/DMR/扫描/省电等，以及高级位标志（枚举都做成中文下拉，dB/秒等按手台单位显示）；
- 每次读取自动备份到 `Documents\OGD77设置备份\latest.bin`；支持「回滚上次」「一键恢复…」；
- 写入走扇区读改写并回读校验，写完发送 `C 6 1` 不复位保存重启；
- `tools/ogd77_settings.py` 提供命令行 `show/backup/restore/set`（依赖 `tools/ogd77_serial.ps1` 访问 Windows COM 口）。
- 恢复只覆盖 112 字节设置区，不含码盘（信道/区域/联系人）。

## 刷机

1. 关机，按住 **SK1 + PTT** 开机进 DFU（LED 红绿交替）；
2. `python tools/run_loader.py -f "firmware/OpenMDUV390_10W_PLUS_Chinese_R250326_MDC_GP338_Service_DCS036.bin" -m MD-UV380 -s "MD9600-CSV(2571V5)-V26.45.bin"`；
3. 完成后拔电池重装、正常开机。详细见 `docs/刷机说明.md`。

## 构建（Linux / WSL）

工具链：xpack `arm-none-eabi-gcc 12.3.1-1.2`（或 ST gnu-tools-for-stm32 12.3.rel1）。

```bash
cd "OpenGD77_MDUV380_DM1701_20240908(250326)/MDUV380_firmware"
make -f Makefile.build -j$(nproc)   # 产出 build/MDUV380_FW_CHN_10W_PLUS.bin
./tools/codec_cleaner.Linux -i build/MDUV380_FW_CHN_10W_PLUS.bin -o out.bin
```

`Makefile.build` 里 `TOOLCHAIN` 改成自己的路径；链接需 `-Wl,--allow-multiple-definition`；后处理 `codec_cleaner` 把声码器区清 0xFF，刷机时由 loader 用官方 donor 固件补齐（donor 不随仓库分发）。
注意：改过头文件后 Makefile 不跟踪依赖，需 `rm -rf build` 全量重编，否则可能菜单错位/乱码。

## 许可 / 免责

- 原 OpenGD77 源码遵循其非商业许可（见 `OpenGD77_MDUV380_DM1701_20240908(250326)/license.txt`）：禁止商业用途。
- `OpenGD77CPS_fixed.exe` 是在 OpenGD77CPS E2026.05.26.01 基础上做本地补丁，原 CPS 版权/许可归原作者；补丁源码在 `tools/cps/patch/`。
- 修改：大肥鱼（Hermes，AI 助手，主刀代码/调试/构建）；需求提出、对讲机实操与测试：BG7JZI（zyxinchina621）。仅供业余无线电非商业使用；刷机/改频有风险，后果自负；请遵守当地无线电法规。
