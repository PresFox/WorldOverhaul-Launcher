param(
    [string]$SourceRoot = (Join-Path $PSScriptRoot '..\..'),
    [string]$Output = (Join-Path $PSScriptRoot 'strings.raw.json')
)
$ErrorActionPreference = 'Stop'
$SourceRoot = [IO.Path]::GetFullPath($SourceRoot)
# Use the compiler parser shipped with the selected .NET SDK. No NuGet/network
# package or application build is needed, and raw/interpolated C# strings retain
# their actual decoded values rather than being guessed with regular expressions.
$sdkLine = @(& dotnet --list-sdks)[-1]
if ($sdkLine -notmatch '^([^ ]+) \[(.+)\]$') { throw 'No .NET SDK found.' }
$roslyn = Join-Path (Join-Path $Matches[2] $Matches[1]) 'Roslyn\bincore'
Add-Type -Path (Join-Path $roslyn 'Microsoft.CodeAnalysis.dll')
Add-Type -Path (Join-Path $roslyn 'Microsoft.CodeAnalysis.CSharp.dll')

function TypeName($node) { if ($null -eq $node) { return '' }; return $node.GetType().Name }
function Template($node, $arguments) {
    switch (TypeName $node) {
        'LiteralExpressionSyntax' {
            if ($node.Token.Value -is [string]) { return $node.Token.ValueText }
        }
        'InterpolatedStringExpressionSyntax' {
            $pieces = foreach ($part in $node.Contents) {
                if ((TypeName $part) -eq 'InterpolatedStringTextSyntax') {
                    $part.TextToken.ValueText.Replace('{','{{').Replace('}','}}')
                } else {
                    $index = $arguments.Count
                    $arguments.Add($part.Expression.ToString()) | Out-Null
                    $alignment = if ($part.AlignmentClause) { ',' + $part.AlignmentClause.Value.ToString() } else { '' }
                    $format = if ($part.FormatClause) { ':' + $part.FormatClause.FormatStringToken.ValueText } else { '' }
                    '{' + $index + $alignment + $format + '}'
                }
            }
            return $pieces -join ''
        }
        'BinaryExpressionSyntax' {
            if ($node.OperatorToken.Text -eq '+') {
                return (Template $node.Left $arguments) + (Template $node.Right $arguments)
            }
        }
        'ParenthesizedExpressionSyntax' { return Template $node.Expression $arguments }
    }
    $index = $arguments.Count
    $arguments.Add($node.ToString()) | Out-Null
    return '{' + $index + '}'
}

$records = [Collections.Generic.List[object]]::new()
$files = [Collections.Generic.List[object]]::new()
foreach ($file in Get-ChildItem -LiteralPath $SourceRoot -Recurse -File -Filter '*.cs' | Sort-Object FullName) {
    $relative = [IO.Path]::GetRelativePath($SourceRoot,$file.FullName).Replace('\','/')
    if ($relative -match '(^|/)(obj|bin|artifacts|tests|tools)/|Tests?\.cs$') { continue }
    $source = [IO.File]::ReadAllText($file.FullName)
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($source)
    $root = $tree.GetRoot()
    $errors = @($tree.GetDiagnostics() | Where-Object Severity -eq Error | ForEach-Object ToString)
    $files.Add(@{path=$relative; kind='csharp'; parseErrors=$errors})
    $seen = [Collections.Generic.HashSet[int]]::new()
    foreach ($literal in $root.DescendantNodes()) {
        $type = TypeName $literal
        if ($type -ne 'InterpolatedStringExpressionSyntax' -and -not ($type -eq 'LiteralExpressionSyntax' -and $literal.Token.Value -is [string])) { continue }
        # Keep conditional words inside interpolation as their own candidates.
        # The outer message also retains the complete placeholder expression;
        # later localization wiring can combine grammatical sentence variants.
        $nested = $false
        for ($parent=$literal.Parent; $null -ne $parent; $parent=$parent.Parent) {
            if ((TypeName $parent) -eq 'InterpolatedStringExpressionSyntax') { $nested=$true; break }
        }
        $expression = $literal
        while ((TypeName $expression.Parent) -eq 'BinaryExpressionSyntax' -and $expression.Parent.OperatorToken.Text -eq '+') { $expression=$expression.Parent }
        if (-not $seen.Add($expression.Span.Start)) { continue }
        $arguments = [Collections.Generic.List[string]]::new()
        $value = Template $expression $arguments
        $position = $tree.GetLineSpan($expression.Span).StartLinePosition
        $contexts = [Collections.Generic.List[object]]::new()
        $scope = [IO.Path]::GetFileNameWithoutExtension($relative)
        for ($parent=$expression.Parent; $null -ne $parent; $parent=$parent.Parent) {
            $kind = TypeName $parent
            $detail = switch ($kind) {
                'InvocationExpressionSyntax' { $parent.Expression.ToString() }
                'ObjectCreationExpressionSyntax' { $parent.Type.ToString() }
                'AssignmentExpressionSyntax' { $parent.Left.ToString() }
                'VariableDeclaratorSyntax' { $parent.Identifier.ValueText }
                'PropertyDeclarationSyntax' { $scope=$parent.Identifier.ValueText; $parent.Identifier.ValueText }
                'MethodDeclarationSyntax' { $scope=$parent.Identifier.ValueText; $parent.Identifier.ValueText }
                'LocalFunctionStatementSyntax' { $parent.Identifier.ValueText }
                'ArgumentSyntax' {
                    $list=$parent.Parent
                    if ((TypeName $list) -eq 'ArgumentListSyntax') { [string]$list.Arguments.IndexOf($parent) }
                    else { '' }
                }
                default { '' }
            }
            if ($contexts.Count -lt 12) { $contexts.Add(@{kind=$kind; detail=$detail}) }
            if ($kind -in 'MethodDeclarationSyntax','PropertyDeclarationSyntax','ConstructorDeclarationSyntax') { break }
        }
        $records.Add(@{path=$relative; line=$position.Line+1; column=$position.Character+1; offset=$expression.Span.Start;
            scope=$scope; value=$value; arguments=@($arguments.ToArray()); expression=$expression.ToString(); nestedInterpolation=$nested; contexts=@($contexts.ToArray())})
    }
}

# XML/XAML attributes are decoded by the XML parser; only literal UI properties
# are candidates. Source lines are recovered from matching the attribute spelling.
foreach ($file in Get-ChildItem -LiteralPath $SourceRoot -Recurse -File -Filter '*.axaml' | Sort-Object FullName) {
    $relative=[IO.Path]::GetRelativePath($SourceRoot,$file.FullName).Replace('\','/')
    if ($relative -match '(^|/)(obj|bin|artifacts|tests|tools)/') { continue }
    $source=[IO.File]::ReadAllText($file.FullName)
    $xml=[xml]$source
    $files.Add(@{path=$relative; kind='xaml'; parseErrors=@()})
    foreach ($element in $xml.SelectNodes('//*')) {
        foreach ($attribute in $element.Attributes) {
            if ($attribute.LocalName -notin 'Text','Content','Header','Title','Watermark','PlaceholderText','Tip','ToolTip','Name','Selector','Value') { continue }
            $value=$attribute.Value
            if ($attribute.LocalName -eq 'Value' -and $element.GetAttribute('Property') -notin 'Text','Content','Header','Title','Watermark','PlaceholderText','ToolTip.Tip') { continue }
            $index=$source.IndexOf($attribute.Name+'="'+$value+'"',[StringComparison]::Ordinal)
            $line=if($index -ge 0){1+($source.Substring(0,$index).ToCharArray() | Where-Object {$_ -eq "`n"} | Measure-Object).Count}else{1}
            $records.Add(@{path=$relative;line=$line;column=1;offset=$index;scope=$element.LocalName;value=$value;arguments=@();expression=$value;
                contexts=@(@{kind='XamlAttribute';detail=$attribute.LocalName})})
        }
    }
}

foreach ($file in Get-ChildItem -LiteralPath (Join-Path $SourceRoot 'distribution') -File -Filter '*.ini' | Sort-Object FullName) {
    $relative=[IO.Path]::GetRelativePath($SourceRoot,$file.FullName).Replace('\','/')
    $files.Add(@{path=$relative;kind='configuration';parseErrors=@()})
    $line=0
    foreach ($text in [IO.File]::ReadAllLines($file.FullName)) {
        $line++
        if ($text -match '^\$PAGE\s+([^|]+)\|[^|]*\|([^|]+)\|') {
            $records.Add(@{path=$relative;line=$line;column=1;offset=$line;scope=$Matches[1];value=$Matches[2];arguments=@();expression=$text;
                contexts=@(@{kind='NavigationLabel';detail=$Matches[1]})})
        }
    }
}

[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Output))) | Out-Null
@{schemaVersion=1;files=@($files.ToArray());strings=@($records.ToArray())} | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $Output -Encoding utf8
Write-Output ("Parsed {0} files; extracted {1} string expressions -> {2}" -f $files.Count,$records.Count,$Output)
