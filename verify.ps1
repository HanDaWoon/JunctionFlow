param(
    [string]$GamePath = "${env:ProgramFiles(x86)}\Steam\steamapps\common\Cities Skylines II",
    [string]$Dll = (Join-Path $PSScriptRoot 'dist\JunctionFlow\JunctionFlow.dll')
)
$ErrorActionPreference = 'Stop'
$managed = Join-Path $GamePath 'Cities2_Data\Managed'
foreach ($name in 'Unity.Mathematics','Colossal.Mathematics','Unity.Collections','Unity.Entities','Game') {
    $null = [Reflection.Assembly]::LoadFrom((Join-Path $managed "$name.dll"))
}
$mod = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Dll).Path)
$policy = $mod.GetType('JunctionFlow.Flow',$true)
$flags = [Reflection.BindingFlags]'Static,NonPublic'
$allow = $policy.GetMethod('CanRelease',$flags).CreateDelegate([Func[single,single,single,single,single,single,single,bool]])
$shape = $policy.GetMethod('ShortExit',$flags).CreateDelegate([Func[single,single,bool]])
$through = $policy.GetMethod('Through',$flags).CreateDelegate([Func[Game.Net.CarLaneFlags,bool]])
$script:checks = 0
function Assert-FlowRule([bool]$Pass,[string]$Label) {
    if (!$Pass) { throw $Label }
    ++$script:checks
}
$base = [Game.Net.CarLaneFlags]::Forward -bor [Game.Net.CarLaneFlags]::TrafficLights -bor [Game.Net.CarLaneFlags]::ForbidPassing
Assert-FlowRule $through.Invoke($base) 'Green straight movement'
foreach ($flag in 'Stop','Yield','LevelCrossing','Twoway','TurnLeft','TurnRight','Forbidden','Roundabout','Approach','Unsafe','UTurnLeft','SideConnection','GentleTurnRight','Runway') {
    Assert-FlowRule (!$through.Invoke($base -bor [Game.Net.CarLaneFlags]$flag)) $flag
}
Assert-FlowRule (!$through.Invoke([Game.Net.CarLaneFlags]::Forward)) 'No signal'
Assert-FlowRule (!$through.Invoke([Game.Net.CarLaneFlags]::TrafficLights)) 'No through movement'
Assert-FlowRule $shape.Invoke(39.34,13.86) 'Valid short exit'
Assert-FlowRule (!$shape.Invoke(15,13)) 'Short crossing'
Assert-FlowRule (!$shape.Invoke(39,40)) 'Long exit'
Assert-FlowRule (!$shape.Invoke(39,4)) 'Very short exit'
Assert-FlowRule (!$shape.Invoke(28,21)) 'Shape ratio'
Assert-FlowRule $allow.Invoke(39,13.8,6.8,11.8,12.25,13.34,1.5) 'Departing truck'
Assert-FlowRule (!$allow.Invoke(39,13.8,6.8,11.8,12.25,0,1.5)) 'Stopped lead'
Assert-FlowRule (!$allow.Invoke(39,13.8,6.8,11.8,6,13.34,1.5)) 'Small gap'
Assert-FlowRule (!$allow.Invoke(39,13.8,15,11.8,12.25,13.34,1.5)) 'Long vehicle'
Assert-FlowRule (!$allow.Invoke(39,13.8,6,5,12.25,8,1.5)) 'Incomplete clearance'
Assert-FlowRule (!$allow.Invoke(39,13.8,6,22,10,10,15)) 'Closing rapidly'
Assert-FlowRule (!$allow.Invoke(39,13.8,6,[single]::NaN,10,10,1.5)) 'Invalid distance'
Assert-FlowRule (!$allow.Invoke(39,13.8,6,11.8,12,[single]::NaN,1.5)) 'Invalid speed'
Assert-FlowRule (!$allow.Invoke(39,13.8,6.8,24,15,6,0)) 'Rear still occupying exit'
$checkSpace = [Game.Simulation.CarLaneSpeedIterator].GetMethod('CheckSpace',[Reflection.BindingFlags]'Instance,NonPublic')
Assert-FlowRule ($checkSpace.ReturnType -eq [bool] -and $checkSpace.GetParameters().Length -eq 4) 'Navigation signature'
$manual = $policy.GetMethod('ManualSignal',$flags).CreateDelegate(
    [Func[Game.Net.CarLaneFlags,Game.Net.LaneSignalType,Game.Net.LaneSignalFlags,bool,bool]])
$none = [Enum]::ToObject([Game.Net.LaneSignalFlags],0)
foreach ($turn in 'Forward','TurnLeft','TurnRight') {
    $movement = [Game.Net.CarLaneFlags]::TrafficLights -bor [Game.Net.CarLaneFlags]$turn
    Assert-FlowRule $manual.Invoke($movement,4,$none,$true) "Manual on green for $turn"
    Assert-FlowRule (!$manual.Invoke($movement,4,$none,$false)) "Different junction on green for $turn"
    Assert-FlowRule (!$manual.Invoke($movement,4,2,$true)) "Physical signal for $turn"
    foreach ($phase in 0,1,2,3) {
        Assert-FlowRule (!$manual.Invoke($movement,$phase,$none,$true)) "Closed phase $phase for $turn"
    }
    foreach ($f in 'LevelCrossing','Forbidden','Stop','Runway','Approach','Roundabout') {
        Assert-FlowRule (!$manual.Invoke(($movement -bor [Game.Net.CarLaneFlags]$f),4,$none,$true)) "Ineligible $f for $turn"
    }
}
$null = [Reflection.Assembly]::LoadFrom((Join-Path $managed 'Colossal.Core.dll'))
$saved = [Colossal.Serialization.Entities.IEmptySerializable]
Assert-FlowRule ($saved.IsAssignableFrom($mod.GetType('JunctionFlow.BypassExitCheck',$true))) 'Saved junction marker'
Assert-FlowRule (!$saved.IsAssignableFrom($mod.GetType('JunctionFlow.Recheck',$true))) 'Temporary vehicle marker'
Write-Output "Junction Flow passed $script:checks checks."
