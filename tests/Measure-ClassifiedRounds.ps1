# SPDX-FileCopyrightText: 2026 CNKD
# SPDX-License-Identifier: Apache-2.0
# Read Unity server logs without requiring a game plugin or changing a running server.
# MirrorIgnoranceServer is the voice network marker, not proof of client readiness.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string[]] $Path,
    [ValidateRange(0,600)][int] $CountdownSeconds=15
)
$ErrorActionPreference='Stop'
function Get-IntervalSeconds([TimeSpan]$Start,[TimeSpan]$Finish) {
    $seconds=($Finish-$Start).TotalSeconds
    if($seconds -lt 0){$seconds+=86400}
    return [Math]::Round($seconds,3)
}
foreach($file in $Path){
    $item=Get-Item -LiteralPath $file
    $end=$null
    $disconnect=$null
    $listening=$false
    $started=$false
    $index=0
    $pending=$null
    $stream=[IO.File]::Open($item.FullName,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)
    $reader=[IO.StreamReader]::new($stream)
    try{
      while($null -ne ($line=$reader.ReadLine())){
        if($line -match '^Round started\.'){
            if($null -ne $pending){$pending.NextRoundStarted=$true;$pending;$pending=$null}
            $started=$true
            $end=$null
        }elseif($line -match '^\[Timer\] end (\d\d:\d\d:\d\d\.\d{3})'){
            $end=[TimeSpan]::Parse($Matches[1],[Globalization.CultureInfo]::InvariantCulture)
        }elseif($line -match '^Server listening on port '){
            $listening=$true
        }elseif($null -ne $disconnect -and $line -match '^\[Dissonance:Core\] \((\d\d:\d\d:\d\d\.\d{3})\) DissonanceComms: Starting'){
            $voice=[TimeSpan]::Parse($Matches[1],[Globalization.CultureInfo]::InvariantCulture)
        }elseif($null -ne $disconnect -and !$listening -and $line -match 'Resolving master server host'){
            $master=$true
        }elseif($null -ne $disconnect -and !$listening -and $line -match '^Curl error 6: Could not resolve host: api[1-5]\.alobgames\.com\s*$'){
            $dns++
        }elseif($null -ne $disconnect -and !$listening -and $line -match '^Curl error 28:'){
            # Requests can overlap. Count them, never sum their timeouts.
            $timeouts++
        }elseif($line -match '^\[Dissonance:Network\] \((\d\d:\d\d:\d\d\.\d{3})\) MirrorIgnoranceServer: (Disconnected|Connected)'){
            $stamp=[TimeSpan]::Parse($Matches[1],[Globalization.CultureInfo]::InvariantCulture)
            if($Matches[2] -eq 'Disconnected'){
                if($started -and $null -eq $disconnect){
                    $disconnect=$stamp
                    $listening=$false
                    $voice=$null
                    $master=$false
                    $dns=0
                    $timeouts=0
                }
            }elseif($null -ne $disconnect -and $listening){
                $index++
                $pending=[PSCustomObject]@{
                    File=$item.Name
                    Cycle=$index
                    DisconnectUTC=$disconnect.ToString()
                    CountdownObserved=if($null -ne $end){Get-IntervalSeconds $end $disconnect}
                    NetworkGap=Get-IntervalSeconds $disconnect $stamp
                    ToVoiceInit=if($null -ne $voice){Get-IntervalSeconds $disconnect $voice}
                    VoiceInitToConnected=if($null -ne $voice){Get-IntervalSeconds $voice $stamp}
                    MasterLookupLogged=$master
                    GameDnsFailuresBeforeListen=$dns
                    TimeoutsBeforeListen=$timeouts
                    AfterCountdown=if($null -ne $end){[Math]::Round((Get-IntervalSeconds $end $stamp)-$CountdownSeconds,3)}
                    NextRoundStarted=$false
                }
                $started=$false
                $disconnect=$null
                $end=$null
            }
        }
      }
    }finally{$reader.Dispose()}
    if($null -ne $pending){$pending}
    if($null -ne $disconnect){Write-Warning ($item.Name+' ended before the next listen/connection pair.')}
}
