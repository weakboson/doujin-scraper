# ビルドして、ログオン時に起動するタスクを登録し、起動する。
#   .\install.ps1            登録して起動
#   .\install.ps1 -Uninstall 登録を消して止める (改名の記録や設定は残る)
param([switch]$Uninstall)
$ErrorActionPreference = 'Stop'
$taskName = 'DoujinTray'
$exe = Join-Path $PSScriptRoot 'app\DoujinTray.exe'

function Invoke-Checked([scriptblock]$command) {
    & $command
    if ($LASTEXITCODE -ne 0) { throw "失敗しました: $command" }
}

function Stop-App {
    Get-Process DoujinTray -ErrorAction SilentlyContinue | Where-Object Path -eq $exe | ForEach-Object {
        Stop-Process -Id $_.Id -Force
        $_.WaitForExit()
    }
}

if ($Uninstall) {
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
    Stop-App
    return
}

# インストール直後の端末でも見つかるようにする
$env:PATH += ";$env:ProgramFiles\nodejs;$env:ProgramFiles\dotnet"
Push-Location $PSScriptRoot
try {
    Invoke-Checked { npm ci --ignore-scripts --no-fund }
    Invoke-Checked { npm run build }
    Stop-App
    Invoke-Checked { dotnet publish tray -c Release -o app -nologo -v quiet }
} finally {
    Pop-Location
}

$user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$task = @{
    TaskName  = $taskName
    Action    = New-ScheduledTaskAction -Execute $exe -WorkingDirectory $PSScriptRoot
    Trigger   = New-ScheduledTaskTrigger -AtLogOn -User $user
    Principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
    Settings  = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
        -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew
}
Register-ScheduledTask @task -Force | Out-Null
Start-ScheduledTask -TaskName $taskName
Write-Host "登録して起動しました: $exe"
