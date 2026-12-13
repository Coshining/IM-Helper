#requires -Version 5.1
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$logs = [IO.Directory]::CreateDirectory((Join-Path $root 'logs'))
$log = Join-Path $logs.FullName 'quick-vision-reader.log'
function Report([string]$status) {
    $line = '{0:o} {1}' -f [DateTimeOffset]::Now, $status
    Add-Content -LiteralPath $log -Encoding UTF8 -Value $line
    Write-Host $line
}
Report "START PS=$($PSVersionTable.PSVersion) offline blank=640x480 dpi=96"
try {
    $uv = (Get-Command uv.exe -CommandType Application | Select-Object -First 1).Source
    $source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'QuickVisionReader.cs'))
    $probe = @"
internal static class QuickPaths {
    internal const string Root = @"$($root.Replace('"','""'))";
    internal const string Uv = @"$($uv.Replace('"','""'))";
}
public static class BlankReaderCheck {
    public static string Run() {
        using (var frame = new Bitmap(640, 480)) {
            using (var canvas = Graphics.FromImage(frame)) canvas.Clear(Color.White);
            var clock = Stopwatch.StartNew();
            long ready;
            using (var reader = new QuickVisionReader()) {
                ready = clock.ElapsedMilliseconds;
                if (reader.Read(frame, 96) != null) throw new InvalidDataException("Unexpected blank result");
            }
            if (frame.GetPixel(0, 0).ToArgb() != Color.White.ToArgb()) throw new InvalidDataException();
            return "PASS READY_ms=" + ready + " Read=null callerBitmap=valid total_ms=" + clock.ElapsedMilliseconds;
        }
    }
}
"@
    Add-Type -TypeDefinition ($source + "`n" + $probe) -ReferencedAssemblies 'System.Drawing.dll' -Language CSharp
    Report ([BlankReaderCheck]::Run())
} catch {
    Report ('FAIL ' + $_.Exception.GetBaseException().GetType().Name)
    throw
}
