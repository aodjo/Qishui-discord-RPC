Add-Type -AssemblyName System.Runtime.WindowsRuntime
$script:sodaManagerType = [Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager,Windows.Media.Control,ContentType=WindowsRuntime]
$script:sodaPropertiesType = [Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties,Windows.Media.Control,ContentType=WindowsRuntime]
$script:sodaAsTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.IsGenericMethod -and $_.GetParameters().Count -eq 1 -and
    $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
} | Select-Object -First 1
$script:sodaMediaManager = $null

function Get-SodaMediaSession {
    try {
        if (-not $script:sodaMediaManager) {
            $task = $script:sodaAsTask.MakeGenericMethod($script:sodaManagerType).Invoke($null, @($script:sodaManagerType::RequestAsync()))
            if (-not $task.Wait(1000)) { return @{ available=$false; error='Media manager timeout' } }
            $script:sodaMediaManager = $task.Result
        }
        foreach ($session in $script:sodaMediaManager.GetSessions()) {
            $appId = $session.SourceAppUserModelId
            # Match Qishui explicitly; another browser/player must not drive it.
            if ($appId -notmatch 'SodaMusic|Qishui|\u6c7d\u6c34\u97f3\u4e50') { continue }
            $info = $session.GetPlaybackInfo()
            $status = [int]$info.PlaybackStatus
            $timeline = $session.GetTimelineProperties()
            $task = $script:sodaAsTask.MakeGenericMethod($script:sodaPropertiesType).Invoke($null, @($session.TryGetMediaPropertiesAsync()))
            if (-not $task.Wait(200)) {
                return @{ available=$true; sourceAppId=$appId; playbackStatus=$status; title=''; artist='' }
            }
            $properties = $task.Result
            $rate = 0
            if ($status -eq 4) {
                $rate = 1
                if ($info.PlaybackRate -gt 0) { $rate = [double]$info.PlaybackRate }
            }
            return @{
                available=$true; sourceAppId=$appId; playbackStatus=$status
                title=$properties.Title; artist=$properties.Artist
                position=$timeline.Position.TotalSeconds; start=$timeline.StartTime.TotalSeconds
                end=$timeline.EndTime.TotalSeconds; updatedAt=$timeline.LastUpdatedTime.ToUnixTimeMilliseconds()
                rate=$rate
            }
        }
        return @{ available=$false }
    } catch {
        $script:sodaMediaManager = $null
        return @{ available=$false; error=$_.Exception.Message }
    }
}
