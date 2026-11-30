# Interchange Architect. Original work by TevBenji, 2026-11 (from Footbridge Builder). GPL-3.0.
# This loads managed types only; it creates no systems and never starts the game.
param(
    [string]$ManagedPath = 'D:/Steam/steamapps/common/Cities Skylines II/Cities2_Data/Managed',
    [string]$AssemblyPath = "$PSScriptRoot/../../InterchangeArchitect/bin/Release/InterchangeArchitect.dll"
)
$ErrorActionPreference = 'Stop'
$assemblyFile = (Resolve-Path -LiteralPath $AssemblyPath).Path
$outputDirectory = Split-Path -Parent $assemblyFile
$resolver = [System.ResolveEventHandler]{
    param($sender, $arguments)
    $name = ([Reflection.AssemblyName]::new($arguments.Name)).Name + '.dll'
    foreach ($directory in @($outputDirectory, $ManagedPath)) {
        $candidate = Join-Path $directory $name
        if (Test-Path -LiteralPath $candidate) { return [Reflection.Assembly]::LoadFrom($candidate) }
    }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)
try {
    $assembly = [Reflection.Assembly]::LoadFrom($assemblyFile)
    $panel = $assembly.GetType('InterchangeArchitect.Panel.PanelSystem', $true)
    $flags = [Reflection.BindingFlags]'Static,NonPublic'
    $stringWriter = $panel.GetMethod('String', $flags)
    [string[]]$samples = @('', 'Hill "Street"\North', ("line`r`n`t" + [char]1), 'Straße 台北 🏘️', ([string][char]0x2028))
    foreach ($sample in $samples) {
        $builder = [Text.StringBuilder]::new()
        $null = $stringWriter.Invoke($null, @($builder, $sample))
        $roundTrip = ConvertFrom-Json -InputObject $builder.ToString()
        if ($roundTrip -cne $sample) { throw 'Panel JSON text did not round-trip.' }
    }
    $previousCulture = [Globalization.CultureInfo]::CurrentCulture
    try {
        [Globalization.CultureInfo]::CurrentCulture = [Globalization.CultureInfo]::GetCultureInfo('fr-FR')
        $numberWriter = $panel.GetMethod('Number', $flags)
        foreach ($pair in @(@([single]1.5, '1.5'), @([single]::NaN, 'null'), @([single]::PositiveInfinity, 'null'))) {
            if ($numberWriter.Invoke($null, @($pair[0])) -cne $pair[1]) { throw 'Panel JSON number was invalid.' }
        }
    }
    finally { [Globalization.CultureInfo]::CurrentCulture = $previousCulture }
    # The design picker's object: every field it writes parses back, odd names included.
    $pickerType = $assembly.GetType('InterchangeArchitect.Tool.PickerState', $true)
    $core = $pickerType.GetField('Options').FieldType.GetElementType().Assembly
    $fitType = $core.GetType('InterchangeArchitect.Core.DesignFit', $true)
    $formType = $core.GetType('InterchangeArchitect.Core.TurnForm', $true)
    $picker = [Activator]::CreateInstance($pickerType)
    $fit = [Activator]::CreateInstance($fitType)
    $fit.Name = 'Mine "best"
ew'; $fit.Group = 'Custom'; $fit.Saved = $true; $fit.Applies = $true; $fit.Fits = $true
    $options = [Array]::CreateInstance($fitType, 1); $options[0] = $fit
    $picker.Options = $options
    $picker.Pick = 'saved:Mine "best"
ew'; $picker.Others = [string[]]@('Turbine', 'Stack'); $picker.Turns = [string[]]@('From the west to the north')
    $forms = [Array]::CreateInstance($formType, 1); $forms[0] = [Enum]::Parse($formType, 'Sweep'); $picker.Forms = $forms
    $choices = [Array]::CreateInstance($formType, 2); $choices[0] = [Enum]::Parse($formType, 'Loop'); $choices[1] = [Enum]::Parse($formType, 'Sweep'); $picker.Choices = $choices
    $builder = [Text.StringBuilder]::new()
    $null = $panel.GetMethod('PickerJson', $flags).Invoke($null, @($builder, $picker))
    $read = ConvertFrom-Json -InputObject $builder.ToString()
    if ($read.pick -cne $picker.Pick -or $read.options[0].name -cne $fit.Name -or -not $read.options[0].saved -or $read.turns[0].form -cne 'Sweep' -or
        $read.choices[1].label -cne 'Sweeping flyover' -or $read.others.Count -ne 2) { throw 'Panel JSON picker object did not round-trip.' }
    'Panel JSON self-check: 5 string cases, 3 numeric cases and the picker object passed.'
}
finally { [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver) }
