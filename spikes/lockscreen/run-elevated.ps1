# Spike: run "lockscreen launch" once as SYSTEM via a temporary scheduled task, then delete the task.
$exe = Join-Path $PSScriptRoot 'bin\Debug\net10.0\lockscreen.exe'
$name = 'PCCLockSpike'
$action = New-ScheduledTaskAction -Execute $exe -Argument 'launch'
Register-ScheduledTask -TaskName $name -Action $action -User 'NT AUTHORITY\SYSTEM' -RunLevel Highest -Force | Out-Null
Start-ScheduledTask -TaskName $name
Start-Sleep -Seconds 5
Unregister-ScheduledTask -TaskName $name -Confirm:$false
