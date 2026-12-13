#requires -Version 5.1
$files = @("$PSScriptRoot/Capacity.cs","$PSScriptRoot/Decisions.cs","$out/observer/Timeline.cs")
$desktop = Read 'App/DesktopHost'
$logic = 'using System; using System.Threading; using System.Collections.Generic; namespace IMHelper.App {' +
    (Slice (Read 'App/Ports') 'internal sealed class WindowProof' 'internal sealed class Suggestions') +
    'internal sealed partial class DesktopHost {' +
    (Slice $desktop 'private void Start()' 'private void Selected(') +
    (Slice $desktop 'private void ActivateScope(' 'private void Sample(') +
    (Slice $desktop 'internal void Poll()' 'private void Quit()') + '}}'
$files += Unit 'Sessions' $logic
$gate = Read 'App/DesktopGate'
$gate = $gate.Replace((Slice $gate '[StructLayout(' 'private readonly Func<uint?> input;'),'')
$gate = $gate.Replace('internal DesktopGate() : this(ReadInput) { }','')
$files += Unit 'Gate' $gate
foreach ($partName in @('Contracts','DecisionEngine','Submission','Policy')) {
    $files += "$out/observer/Decisions/$partName.cs"
}
$flow = Read 'Decisions/ReviewFlow'
$mark = 'Assessment review = Policy.Review(turn, null, target.Group, now, forbidden);'
if (!$flow.Contains($mark)) { throw 'Review boundary' }
$files += Unit 'Flow' ($flow.Replace($mark, "$mark Timing.Review(review);"))
$vault = Read 'Decisions/Vault'
$vault = $vault.Replace('ProtectedData.Protect(stream.ToArray(), entropy, DataProtectionScope.CurrentUser)','Timing.ForFixture(stream.ToArray(),entropy)')
$vault = $vault.Replace('ProtectedData.Unprotect(File.ReadAllBytes(path), entropy, DataProtectionScope.CurrentUser)','Timing.ForFixture(File.ReadAllBytes(path),entropy)')
$files += Unit 'Ledger' $vault
Log 'one DesktopHost; one DecisionEngine; synthetic account only; DPAPI omitted; actual serialization and Flush(true)'
Replay 'Desktop' $files
