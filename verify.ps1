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
$guard = $mod.GetType('JunctionFlow.ExitGuard',$true)
$blocked = $guard.GetMethod('NoRoom',$flags).CreateDelegate([Func[single,single,single,single,bool,bool]])
Assert-FlowRule (!$blocked.Invoke(7,0,-12,15.78,$false)) 'Moving truck on the connector'
Assert-FlowRule (!$blocked.Invoke(7,0,4,7.28,$false)) 'Freely moving exit'
Assert-FlowRule ($blocked.Invoke(7,0,4,0,$false)) 'Stopped tail leaves too little space'
Assert-FlowRule (!$blocked.Invoke(7,0,8.5,0,$false)) 'Stopped tail with sufficient space'
Assert-FlowRule ($blocked.Invoke(7,0,8.49,0,$false)) 'Just short of the required gap'
Assert-FlowRule ($blocked.Invoke(7,0,6,1,$false)) 'Slow downstream obstruction'
Assert-FlowRule (!$blocked.Invoke(7,0,6,1.01,$false)) 'Single rolling vehicle'
Assert-FlowRule ($blocked.Invoke(7,0,6,1.8,$true)) 'Crawling pair with no room'
Assert-FlowRule (!$blocked.Invoke(7,0,6,2.01,$true)) 'Moving pair'
Assert-FlowRule (!$blocked.Invoke(7,0,20,1.8,$true)) 'Distant slow queue'
Assert-FlowRule ($blocked.Invoke(7,8.5,16,0,$false)) 'Already committed vehicle consumes available room'
Assert-FlowRule (!$blocked.Invoke(7,8.5,17,0,$false)) 'Room for both vehicles'
Assert-FlowRule ($blocked.Invoke(18,0,15,0,$false)) 'Long vehicle with trailer'
Assert-FlowRule (!$blocked.Invoke(5,0,15,0,$false)) 'Car fits the same exit'
Assert-FlowRule ($blocked.Invoke(7,0,-3,0,$false)) 'Tail already protrudes into junction'
Assert-FlowRule (!$blocked.Invoke(7,0,-3,9,$false)) 'Override resumes when tail accelerates'
Assert-FlowRule (!$blocked.Invoke(7,0,9,0,$false)) 'Override resumes as space opens'
$clear = $guard.GetMethod('ClearToSide',$flags).CreateDelegate([Func[single,single,single,single,single,single,bool]])
Assert-FlowRule ($clear.Invoke(3.6,0,1,1,3,1)) 'Fully clear adjacent vehicle'
Assert-FlowRule ($clear.Invoke(-3.6,-1,1,1,3,1)) 'Moving away on either side'
Assert-FlowRule (!$clear.Invoke(-3.6,0.1,1,1,3,1)) 'Returning to this lane'
Assert-FlowRule (!$clear.Invoke(3.49,0,1,1,3,1)) 'Partial lateral clearance'
Assert-FlowRule (!$clear.Invoke(3.6,0,0.99,1,7,1)) 'Angled truck overhang'
Assert-FlowRule (!$clear.Invoke(5,0,0.96,1,3,1)) 'Turning vehicle'
Assert-FlowRule (!$clear.Invoke(3.6,0,1,1,3,2)) 'Wide following vehicle'
Assert-FlowRule (!$clear.Invoke(5,0,1,0,3,1)) 'Unknown width'
Write-Output "Junction Flow passed $script:checks checks."
