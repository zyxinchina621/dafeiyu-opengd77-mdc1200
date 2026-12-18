param([string]$Port="COM49", [string]$Hex="52 02 00 00 60 4B 01 00", [int]$Expect=0, [int]$TimeoutMs=1500)
$ErrorActionPreference="Stop"
$sp = New-Object System.IO.Ports.SerialPort
$sp.PortName = $Port
$sp.BaudRate = 115200
$sp.Parity = 'None'
$sp.DataBits = 8
$sp.StopBits = 'One'
$sp.ReadTimeout = 500
$sp.WriteTimeout = 1000
$sp.DtrEnable = $true
$sp.RtsEnable = $true
try {
  $sp.Open()
  Start-Sleep -Milliseconds 60
  $sp.DiscardInBuffer()
  $bytes = $Hex.Split(' ') | Where-Object { $_ -ne '' } | ForEach-Object { [Convert]::ToByte($_,16) }
  $sp.DiscardInBuffer()
  $sp.Write([byte[]]$bytes, 0, $bytes.Length)
  $sw = [System.Diagnostics.Stopwatch]::StartNew()
  $ms = New-Object System.IO.MemoryStream
  $buf = New-Object byte[] 4096
  while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
    if ($Expect -gt 0) {
      if ($ms.Length -ge $Expect) { break }
    } else {
      if ($ms.Length -gt 0) {
        if ($sp.BytesToRead -eq 0) { Start-Sleep -Milliseconds 80; if ($sp.BytesToRead -eq 0) { break } }
      }
    }
    if ($sp.BytesToRead -gt 0) {
      $n = $sp.Read($buf, 0, [Math]::Min($buf.Length, $sp.BytesToRead))
      $ms.Write($buf, 0, $n)
    } else {
      Start-Sleep -Milliseconds 5
    }
  }
  $all = $ms.ToArray()
  Write-Output ("LEN=" + $all.Length)
  Write-Output ([BitConverter]::ToString($all).Replace('-',' '))
} finally { if ($sp.IsOpen) { $sp.Close() } }
