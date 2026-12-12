param(
    [switch] $Remove,
    [string] $Executable = (Join-Path $PSScriptRoot '..\plugins\codex-quota-dragon\bin\CodexQuotaWidget.exe')
)
$ErrorActionPreference = 'Stop'
$name = 'CodexQuotaDragon-FollowCodex'
$service = New-Object -ComObject Schedule.Service
$service.Connect()
$folder = $service.GetFolder('\')
if ($Remove) {
    $folder.DeleteTask($name, 0)
    return
}
$path = (Resolve-Path -LiteralPath $Executable).Path
$package = Get-AppxPackage -Name OpenAI.Codex | Select-Object -First 1
if (!$package) { throw 'Install the Windows Store version of Codex first.' }
$app = $package.PackageFamilyName + '!App'
$channel = 'Microsoft-Windows-AppModel-Runtime/Admin'
$query = "*[System[EventID=201] and EventData[Data[@Name='ApplicationName']='$app']]"
$task = $service.NewTask(0)
$task.Principal.UserId = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$task.Principal.LogonType = 3
$task.Settings.ExecutionTimeLimit = 'PT0S'
$task.Settings.DisallowStartIfOnBatteries = $false
$task.Settings.StopIfGoingOnBatteries = $false
$task.Settings.MultipleInstances = 2
$trigger = $task.Triggers.Create(0)
$trigger.Subscription = "<QueryList><Query Id='0' Path='$channel'><Select Path='$channel'>$query</Select></Query></QueryList>"
$action = $task.Actions.Create(0)
$action.Path = $path
$action.WorkingDirectory = Split-Path -Parent $path
$folder.RegisterTaskDefinition($name, $task, 6, $task.Principal.UserId, $null, 3) | Select-Object Name, State
