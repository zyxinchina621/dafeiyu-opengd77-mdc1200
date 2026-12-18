# 修复版 OpenGD77 CPS（Windows）

`OpenGD77CPS_fixed.exe` = 对 OpenGD77 CPS **E2026.05.26.01** 打的本地补丁版（x86 .NET Framework 4.8 WinForms 程序）。原 `C:\Program Files (x86)\OpenGD77CPS\OpenGD77CPS.exe` 不动也可以；本目录是便携修复版，配套的 `Language/`、DLL 等直接用已安装 CPS 目录里的文件即可。

## 修了什么

### 1. CSV 导入中文被截断（`DMR.CSVEML.Insertstring`）
原版导入 CSV 时把每个字符 `conv.u1` 截成低字节（Chars → byte）写进码盘，中文信道名会变成一字节一个字的乱码；联系人/区域导出时是 GBK 字节的 Latin-1 乱码形态，截字节碰巧还原，但正常中文信道名一定坏。
修复：改用 `Settings.smethod_23(string)`（`Encoding.GetEncoding("gb2312").GetBytes`）编码后按 `len` 填充写入。
效果：正常中文 UTF-8 的 CSV 可直接导入；保存 `.g77`、再导出 CSV 都是正常中文。

### 2. 亚音下拉列表无 D036
原 `Settings.TONES_LIST` 是 216 项（50 CTCSS + 83 DCS N + 83 DCS I）。补丁把数组重建为 218 项，按顺序插入：
- `D032N` 后插入 `D036N`
- `D032I` 后插入 `D036I`

（不是追加到末尾；用户要求按顺序。）

## 便携版（推荐）

Release 附件 `OpenGD77CPS_fixed_portable.zip` 是完整便携版：解压到任意目录，双击 `OpenGD77CPS_fixed_portable\OpenGD77CPS.exe` 即可运行，**不需要先装原版 CPS**（Windows 10/11 自带 .NET Framework 4.8；首次运行 SmartScreen 选「更多信息」→「仍要运行」）。压缩包包含 `Language/`、DLL 和 `使用说明.txt`，不含任何个人码盘/频率表；解压后 CPS 的「新建/打开」会使用自己的空白模板。

## 单文件替换

- 已装原版 CPS 的机器：把本 exe 放到 CPS 安装目录，替换 `OpenGD77CPS.exe` 后运行；
- 或用 `firmware/OpenMDUV390_..._Service_DCS036.bin` 配套的 CSV 正常导入（UTF-8、无 BOM、CRLF）；
- DCS 需要手台也刷带 D036 的固件（见根目录 `firmware/README.md`）。

## 自己复现/重新打补丁

补丁源码在 `patch/`：

- `Dump.cs`：用 dnlib 列出类型/方法并反汇编 IL（调试反编译用）；
- `Patch.cs`：把 `DMR.CSVEML.Insertstring` 改成 GB2312 编码写入；
- `PatchTonesSorted.cs`：重建 `Settings::.cctor()` 里的 `TONES_LIST` 初始化 IL，按顺序插入 `D036N` / `D036I`。

依赖：`dnlib`（NuGet `dnlib 4.5.0` 的 `lib/net45/dnlib.dll`）；本机用 .NET Framework 自带的 64 位 csc 编译：

```cmd
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /out:Dump.exe /r:dnlib.dll Dump.cs
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /out:Patch.exe /r:dnlib.dll Patch.cs
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /out:PatchTonesSorted.exe /r:dnlib.dll PatchTonesSorted.cs

Dump.exe  original_OpenGD77CPS.exe set_Name 20
Patch.exe original_OpenGD77CPS.exe step1.exe
PatchTonesSorted.exe step1.exe OpenGD77CPS_fixed.exe
```

注意：先备份原 exe；CPS 是 x86 程序，32 位 PowerShell 反射验证时要用 `C:\Windows\SysWOW64\WindowsPowerShell\v1.0\powershell.exe`。
本修复版仅用于业余无线电非商业使用，原 CPS 版权/许可归 OpenGD77CPS 项目作者所有。
