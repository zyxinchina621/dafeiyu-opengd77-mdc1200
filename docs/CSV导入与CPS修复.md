# 修复版 CPS 与 CSV 导入说明

## 一句话

用本仓库 `tools/cps/OpenGD77CPS_fixed.exe`，CSV 里所有中文名（信道/区域/联系人/TG 列表）写正常中文、文件保存为 **UTF-8（无 BOM）+ CRLF**，导入后保存 `.g77` 再写入手台即可。

## 原版 bug 是什么

原版 `OpenGD77CPS.exe`（E2026.05.26.01）的 `DMR.CSVEML.Insertstring(int offset,string text,byte len,byte fill)`：

```csharp
// 反编译后的行为（简化）
for (int i=0; i<len; i++) {
    char c = i < text.Length ? text[i] : (char)fill;
    Codeplug[offset+i] = (byte)c;   // 直接取低字节，非 GB2312 编码
}
```

因此：
- 正常中文（如 `关内-本地`）导入后每个字被截成一个字节 → 乱码；
- 联系人/区域导出本来是 GBK 字节被 Latin-1 看成字符串（如 `73±¾µØ`），截低字节反而还原，所以原版只能用「Latin-1 乱码式」CSV 勉强导入。
- 修复版改为 `Encoding.GetEncoding("gb2312").GetBytes(text)` 后按 `len` 填充/拷贝，正常中文 UTF-8 即可正确读写。

## 亚音 DCS D036

- 原版 `Settings.TONES_LIST` 只有 83 个 DCS 码 × 2 极性 = 216 项，没有 036；
- 修复版重建该数组为 218 项，并把 `D036N` 插在 `D032N` 后、`D036I` 插在 `D032I` 后；
- 手台侧还需要固件同时补两张表：`AT1846S.c::DCS_PACKED_DATA` 和 `trx.c::TRX_DCSCodes`（见 `firmware/README.md`）。

`CSVEML.EncodeTone()` 的格式是 `D[0-7]{3}[N|I]`，N=Normal、I=Inverted；写入码盘的字段：CTCSS 存频率×10 的 BCD，DCS 存 `0x8000 | code` / `0xC000 | code`。例如 D036N → `0x8036`，D036I → `0xC036`。

## 常见坑

- 不要把 CSV 存成 GBK 给修复版用（修复版内部按 UTF-8 读）。
- 联系方式/区域若用原版 CPS 导出，会出现 Latin-1 乱码形态（`73±¾µØ` 等）；用修复版重新导入/导出就会恢复干净中文。
- 写完 `.g77` 后记得在 CPS 里 `Write to Radio`；刷固件用 `run_loader.py`，DCS 功能需要配套 D036 固件。
- 救援队频率表/码盘等内部资料不要提交到公开仓库。
