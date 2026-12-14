param([string]$File)
# Runs the extension's comment scanner over a file and prints each region it would hide.
$asm = [Reflection.Assembly]::LoadFrom((Resolve-Path (Join-Path $PSScriptRoot "..\src\MuteComments\bin\Release\net472\MuteComments.dll")).Path)
$scan = $asm.GetType("MuteComments.CommentScanner").GetMethod("Scan", [Reflection.BindingFlags]"Static,Public,NonPublic")
$format = $asm.GetType("MuteComments.CommentFormatter").GetMethod("Format", [Reflection.BindingFlags]"Static,Public,NonPublic")
$text = [IO.File]::ReadAllText($File)
$vb = $File.EndsWith(".vb")
$chars = $text.ToCharArray()
$regions = $scan.Invoke($null, @($chars, $chars.Length, $vb))
$flags = [Reflection.BindingFlags]"Instance,Public"
foreach ($r in $regions) {
    $t = $r.GetType()
    $kind = $t.GetField("Kind", $flags).GetValue($r)
    $delim = $t.GetField("IsDelimited", $flags).GetValue($r)
    $cs = $t.GetField("CommentStart", $flags).GetValue($r)
    $hs = $t.GetField("HiddenStart", $flags).GetValue($r)
    $end = $t.GetField("End", $flags).GetValue($r)
    $line = ($text.Substring(0, $cs) -split "`n").Count
    $hidden = $text.Substring($hs, $end - $hs).Replace("`r", "").Replace("`n", "\n").Replace("`t", "\t")
    $tip = $format.Invoke($null, @($text.Substring($cs, $end - $cs), $kind, $delim, $vb)).Replace("`n", " | ")
    "{0,3} {1,-5} off={2,2} hide=[{3}]" -f $line, $kind, ($hs - $cs), $hidden
    "          tip=[{0}]" -f $tip
}
"regions: $($regions.Count)"
