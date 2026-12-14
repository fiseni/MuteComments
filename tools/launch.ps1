param([string]$File, [string]$DevEnv = "C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\devenv.exe")
# Starts the VS 2026 experimental instance on $File, waits until the document is up, closes the "What's new" tab.
$s = $PSScriptRoot
. "$s\dte.ps1"
$p = Start-Process -FilePath $DevEnv -ArgumentList '/RootSuffix', 'Exp', "`"$File`"" -PassThru
$deadline = (Get-Date).AddSeconds(120)
do { Start-Sleep -Seconds 3; $p.Refresh() } while (-not $p.HasExited -and $p.MainWindowTitle -notmatch 'Microsoft Visual Studio' -and (Get-Date) -lt $deadline)
Start-Sleep -Seconds 10
$dte = Get-Dte $p.Id
foreach ($w in $dte.Windows) { if ($w.Caption -eq "What's new") { $w.Close() } }
[void]$dte.ItemOperations.OpenFile($File)
Start-Sleep -Seconds 3
"PID: $($p.Id)  Active: $($dte.ActiveDocument.Name)"
