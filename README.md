# 大肥鱼的 MDC1200 信令增强版 OpenGD77

基于 OpenGD77 汉化源码 `OpenGD77_MDUV380_DM1701_20240908(250326)`（TYT MD-UV390 PLUS 10W 中文版）的修改分支。

> 「大肥鱼」= 负责写代码/调试/构建的 AI 助手（Hermes）；电台实操、实测与需求来自 BG7JZI。

- `main`：zip 原始源码，原样未改
- `mdc1200`：本分支 —— MDC1200 page（Call Alert）/ 选呼（Voice SelCall）增强 + 两处编译相关修复

> 仅适用于 TYT MD-UV390 10W Plus（`PLATFORM_MDUV380` + `PLATFORM_VARIANT_UV380_PLUS_10W` + `MDUV390_PLUS_BLACKLIGHT` + `LANGUAGE_BUILD_CHINESE`）的汉化版源码；其他平台/机型未验证。

## 功能改动（模拟信道 · MDC1200）

1. **page（Call Alert）增强**
   - 发送 page 自动重发 3 次（屏幕 `MDC CALL 1/3`、`2/3`、`3/3`），每次发完切回接收等 ACK 1.5 秒
   - 收到 ACK 显示 `ACK OK + ID`，3 次都没收到显示 `NO ACK`
   - 同时识别摩托罗拉单包 `opcode 0x03` ACK 与双包 `0x35 / A0 00` ACK
   - 收到发给自己的 page（被叫 ID == 本机 `MDC_ID`）：响铃 + 自动回 ACK + 通知常驻（按任意键清除，像未接来电）
   - 不是发给自己的 CALL 一律忽略（不回 ACK）
2. **选呼（Voice SelCall / 单呼，`ex1=0x80 ex2=0x15`）**
   - 发：模拟信道按 `#` 进 DTMF 数字输入，输满 4 位被叫 ID 后**直接按住 PTT** → 屏显 `MDC SEL` → 发选呼帧 → 保持 PTT 继续语音发射
   - 收：被叫 ID == 本机 `MDC_ID` 时显示「单呼」+ 响铃、**不回 ACK**；并强制打开接收音频直到载波消失（对齐摩托的「单呼解除静音」，绕过接收亚音校验）
   - 与 Call Alert（0x0d / 0x05 子类型）分开处理
3. **GP338 风格 MDC 发射设置（声音设置菜单）**
   - **MDC 信令**：关 / 前置 / 后置 / 前后置（PTT ID 发送时机；前置 = 按 PTT 后先发 MDC 再打开话筒）
   - **MDC 前导**：0–8（每档 1 个周期 = 7 字节两音方波 `00 00 00 00 FF FF FF` ≈ 47 ms；0 = 无前导，1 = 原版 7 字节，4 = 28 字节）
   - **MDC 预延迟**：0–500 ms（每档 50 ms，仅「前置/前后置」生效；按下 PTT 后先静音等待再发信令，对应摩托 CPS 的 Pretime）
   - 寻呼 / 单呼 / 选呼 / RADIO CHECK 固定使用 28 字节（4 周期）前导，不受以上三项影响
   - 旧 `ROGER_TONE`（MDC-1 / MDC-2 / MDC-1L / MDC-2L）设置自动迁移：前者 → 后置 + 1 周期，带 L 的 → 后置 + 4 周期；铃声档已删除

## 修复的两个坑

1. **`.ccmram` 上电未初始化**（启动文件只拷 `.data`、清 `.bss`，`.ccmram` 虽 `AT>FLASH` 有初值但没代码拷进 CCMRAM）
   - `STM32F405VGTX_FLASH.ld`：`.ccmram` 前加 `_siccmram = LOADADDR(.ccmram);`
   - `Core/Startup/startup_stm32f405vgtx.s`：清零 bss 后增加 `_siccmram → _sccmram.._eccmram` 的拷贝循环
2. **`application/source/dmr_codec/codec_interface.c` 的显式寄存器变量赋值被 GCC 12 当死代码删除**
   - 原代码靠 `register int r0 asm("r0") ...; r0 = ...;` + 无操作数内联汇编给 `AMBE_DECODE / AMBE_ENCODE / AMBE_ENCODE_ECC` 传参，GCC 12.3 会把赋值删掉 → DMR 收发立即 HardFault（PA 卡在发射）
   - 已把 r0/r1/r2 改成真正的中联汇编操作数（`register uint32_t r0v asm("r0") = ...;` + `"+r"(r0v)` 约束）
3. 另外给 `application/include/functions/mdc1200.h` 补了 `#include <stdint.h>`（否则干净树单独编译报 `unknown type name 'uint8_t'`）

## 构建（Linux / WSL，无 STM32CubeIDE）

工具链：xpack `arm-none-eabi-gcc 12.3.1-1.2`（官方 ST 用 `gnu-tools-for-stm32 12.3.rel1`；xpack 12.3.1 可复现工作）

```bash
cd OpenGD77_MDUV380_DM1701_20240908(250326)/MDUV380_firmware
make -f Makefile.build -j$(nproc)          # 产出 build/MDUV380_FW_CHN_10W_PLUS.bin
./tools/codec_cleaner.Linux -i build/MDUV380_FW_CHN_10W_PLUS.bin -o out.bin
```

- `Makefile.build` 里 `TOOLCHAIN` 改成自己的工具链路径；需 `-Wl,--allow-multiple-definition`（xpack newlib 的 `_write_r` 与 SEGGER_RTT syscalls 冲突）
- 后处理 `codec_cleaner`（把声码器区清成 0xFF，烧写时由 loader 用官方固件补）
- 烧写（真 bootloader：关机 → 按住 SK1+PTT → 开电源，LED 红绿交替）：

```bash
python3 tools/run_loader.py -f out.bin -m MD-UV380 -s "MD9600-CSV(2571V5)-V26.45.bin"
```

（`-m` 的模型列表：MD-9600 / MD-UV380 / DM-1701 / MD-2017 / MD-380；MD-UV390 10W Plus 属 MD-UV380 平台，别写成 MD-380。）

## 电脑端设置编辑器（不走 CPS）

- `tools/ogd77_settings.py`：WSL 命令行版（通过 Windows PowerShell 访问 COM 口），`show` / `backup` / `restore` / `set`（支持 MDC 三项、时隙覆盖、声音/显示/DMR/扫描等字段，见脚本 `FIELDS`）。配套 `tools/ogd77_serial.ps1`。
- `tools/win/OGD77Settings.exe`：Windows 图形界面版（C# WinForms，.NET Framework 4 自带，单文件 28 KB），源码 `tools/win/OGD77Settings.cs`，`build.ps1` 一键重编。
  功能：选择串口 → 读取手台 / 写入手台（自动按扇区读改写并回读校验，写完发 `C 6 1` 复位）、备份/打开设置文件；编辑 MDC 信令/前导/预延迟、时隙覆盖、声音/显示/DMR/扫描/省电等设置以及高级位标志。
  原理：`nonVolatileSettings` 位于 flash `0x604B`（`settingsStruct_t` 112 字节，扇区 6），CPS 的 `备份设置数据` 在中文版里未实现；固件 `usb_com.c` 支持 `R` 读 / `X` 扇区写 / `C 6 1` 不复位保存直接重启。

## 许可 / 免责

- 原 OpenGD77 源码遵循其非商业许可（见 `license.txt` 与 `license.txt` in firmware folder）：禁止商业用途。
- 修改：大肥鱼（Hermes，AI 助手，主刀代码/调试/构建）；需求提出、对讲机实操与测试：BG7JZI（zyxinchina621）。仅供业余无线电非商业使用，刷机有风险，后果自负。
