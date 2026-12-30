# Generate an Editor-only copy of the current parser. Run with Unity idle.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$syntax = Join-Path $root 'Runtime/Postprocess/Parsing'
$runtime = Join-Path $syntax 'GeneratedGrammarProbe.cs'
$tests = Join-Path $root 'Tests/Editor/Parsing/GeneratedGrammarProbeTests.cs'
foreach ($path in @($runtime, $tests)) {
    if ((Test-Path -LiteralPath $path) -or (Test-Path -LiteralPath "$path.meta")) {
        throw "Probe output exists: $path"
    }
}

$parser = Get-Content -LiteralPath (Join-Path $syntax 'SyntaxParser.cs') -Encoding UTF8 -Raw
$replacements = [ordered]@{
    'public sealed class SyntaxParser' = 'internal sealed class SyntaxParser'
    'private readonly string source;' = 'private GrammarProbe grammar; private readonly string source;'
    'Parse(string characterStream)' = 'Parse(string characterStream, GrammarProbe probe)'
    'new SyntaxParser(characterStream).ParseDocument()' = 'new SyntaxParser(characterStream) { grammar = probe }.ParseDocument()'
    'MarkupGrammar.TagTail(' = 'grammar.TagTail('
    'MarkupGrammar.BlockEnd(' = 'grammar.BlockEnd('
    'MarkupGrammar.Name(' = 'grammar.Name('
}
foreach ($pair in $replacements.GetEnumerator()) {
    if ([regex]::Matches($parser, [regex]::Escape($pair.Key)).Count -ne 1) {
        throw "Check parser instrumentation for $($pair.Key)"
    }
    $parser = $parser.Replace($pair.Key, $pair.Value)
}
$parser = $parser.Replace('SyntaxParser', 'ProbeParser')
$probe = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'GrammarProbe.cs') -Encoding UTF8 -Raw
$fixture = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'GrammarProbeTests.cs') -Encoding UTF8 -Raw
@('#if UNITY_EDITOR', 'using Superpower;', $parser, $probe, '#endif') |
    Set-Content -LiteralPath $runtime -Encoding UTF8
Set-Content -LiteralPath $tests -Encoding UTF8 -Value $fixture
Write-Host $runtime
Write-Host $tests
