#requires -Version 5.1
param([switch]$Generate)
$schema = Get-Content -LiteralPath 'sdk/v1.schema.json' -Raw -Encoding UTF8 | ConvertFrom-Json
function FieldType($Node) {
    if ($Node.PSObject.Properties['$ref']) { return $Node.'$ref'.Split('/')[-1] }
    switch ($Node.type -join '|') {
        'integer|null' { return 'int?' }
        'string' { return 'string' }
        'integer' { return 'int' }
        'boolean' { return 'bool' }
        'array' { return (FieldType $Node.items) + '[]' }
        default { throw 'Unsupported type' }
    }
}
function Bindings {
    'namespace IMHelper.Extensions.V1'
    '{'
    foreach ($definition in $schema.'$defs'.PSObject.Properties) {
        $node = $definition.Value
        if ($node.type -ne 'object' -or $node.additionalProperties) { throw 'Closed records required' }
        "    public sealed class $($definition.Name)"
        '    {'
        foreach ($prop in $node.properties.PSObject.Properties) {
            $rules = @()
            if ($node.required -notcontains $prop.Name) { $rules += 'Optional = true' }
            foreach ($key in $prop.Value.PSObject.Properties) {
                switch ($key.Name) {
                    'enum' { $rules += 'Values = "' + ($key.Value -join '|') + '"' }
                    'minimum' { $rules += "Min = $($key.Value)" }
                    'minLength' { $rules += "Min = $($key.Value)" }
                    'format' { $rules += 'Time = true' }
                    {$_ -in @('type','$ref','items')} { }
                    default { throw "Unsupported keyword $($key.Name)" }
                }
            }
            $attr = if ($rules.Count) { '[Rule(' + ($rules -join ', ') + ')] ' } else { '' }
            "        ${attr}public $(FieldType $prop.Value) @$($prop.Name);"
        }
        '    }'
    }
    '    internal static class Methods'
    '    {'
    '        internal static System.Type Payload(string method, bool response, bool notification)'
    '        {'
    '            switch (method)'
    '            {'
    foreach ($method in $schema.'x-methods'.PSObject.Properties) {
        $first = $method.Value[0]
        $expr = if ($method.Value.Count -eq 1) { "notification ? typeof($first) : null" } else {
            "notification ? null : response ? typeof($($method.Value[1])) : typeof($first)"
        }
        '                case "' + $method.Name + '": return ' + $expr + ';'
    }
    '                default: return null;'
    '            }'
    '        }'
    '    }'
    '}'
}
$dir = [IO.Directory]::CreateDirectory((Join-Path $PWD 'observer/Extensions/Wire'))
$file = Join-Path $dir.FullName 'Bindings.g.cs'
$text = ((Bindings) -join "`n") + "`n"
if ($Generate) { [IO.File]::WriteAllText($file,$text) }
elseif ([IO.File]::ReadAllText($file).Replace("`r`n","`n") -cne $text) { throw 'Run -Action Generate' }
