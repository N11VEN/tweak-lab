# PROJECT: TWEAK LAB — Static Source Analyzer (Read-Only)
# Analyzes unpacked upstream repositories in research/src/ without executing any upstream code.

$ErrorActionPreference = "Stop"

$srcRoot = "c:\caustomtwiker\research\src"
$outPath = "c:\caustomtwiker\research\raw_inventory\projects_summary.json"

function Get-RepoRoot {
    param([string]$SlugDir)
    $children = Get-ChildItem -Path $SlugDir -Directory -ErrorAction SilentlyContinue
    if ($children.Count -eq 1) { return $children[0].FullName }
    return $SlugDir
}

function Get-LicenseInfo {
    param([string]$RepoRoot)
    $licFile = Get-ChildItem -Path $RepoRoot -File -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^(LICENSE|COPYING)' } | Select-Object -First 1
    if (-not $licFile) { return "Unknown / Not Found" }
    $head = (Get-Content -Path $licFile.FullName -TotalCount 12 -ErrorAction SilentlyContinue) -join " "
    if ($head -match 'MIT License') { return "MIT ($($licFile.Name))" }
    if ($head -match 'GNU AFFERO GENERAL PUBLIC LICENSE' -or $head -match 'AGPL') { return "AGPL-3.0 ($($licFile.Name))" }
    if ($head -match 'GNU GENERAL PUBLIC LICENSE' -and $head -match 'Version 3') { return "GPL-3.0 ($($licFile.Name))" }
    if ($head -match 'Apache License') { return "Apache-2.0 ($($licFile.Name))" }
    return "Custom / See $($licFile.Name)"
}

function Get-RegistryPathHits {
    param([string]$RepoRoot, [string[]]$Extensions)
    $files = Get-ChildItem -Path $RepoRoot -Recurse -File -ErrorAction SilentlyContinue |
        Where-Object { $Extensions -contains $_.Extension.ToLowerInvariant() }
    $hits = [System.Collections.Generic.HashSet[string]]::new()
    $patterns = @(
        'HKLM[:\\][^\s"''`\r\n]+',
        'HKCU[:\\][^\s"''`\r\n]+',
        'HKEY_LOCAL_MACHINE\\[^\s"''`\r\n]+',
        'HKEY_CURRENT_USER\\[^\s"''`\r\n]+'
    )
    foreach ($f in $files) {
        $text = Get-Content -Path $f.FullName -Raw -ErrorAction SilentlyContinue
        if (-not $text) { continue }
        foreach ($p in $patterns) {
            foreach ($m in [regex]::Matches($text, $p)) {
                [void]$hits.Add($m.Value.TrimEnd('"', "'", ',', ';', ')', '}'))
            }
        }
    }
    return @($hits | Sort-Object)
}

$results = @()

$projects = @(
    @{ id = "winutil"; name = "Chris Titus WinUtil"; repo = "https://github.com/ChrisTitusTech/winutil"; stack = "PowerShell / WPF (XAML) / JSON" },
    @{ id = "win11debloat"; name = "Win11Debloat"; repo = "https://github.com/Raphire/Win11Debloat"; stack = "PowerShell / .reg files" },
    @{ id = "sophia-script"; name = "Sophia Script for Windows"; repo = "https://github.com/farag2/Sophia-Script-for-Windows"; stack = "PowerShell Module (.psm1/.ps1)" },
    @{ id = "sophiapp"; name = "SophiApp"; repo = "https://github.com/Sophia-Community/SophiApp"; stack = "C# / .NET / WinUI 3 / JSON" },
    @{ id = "optimizer"; name = "Hellzerg Optimizer"; repo = "https://github.com/hellzerg/optimizer"; stack = "C# / .NET Framework / WinForms" },
    @{ id = "winhance"; name = "Winhance"; repo = "https://github.com/memstechtips/Winhance"; stack = "C# / .NET / WPF / PowerShell / JSON" },
    @{ id = "crapfixer"; name = "CrapFixer"; repo = "https://github.com/builtbybel/CrapFixer"; stack = "C# / .NET / WinForms / Signature INI/Plugins" },
    @{ id = "dsoptimizer"; name = "DSOptimizer"; repo = "https://github.com/ds99-01/DSOptimizer"; stack = "C# / .NET / WPF / JSON" },
    @{ id = "atlas"; name = "AtlasOS Playbook"; repo = "https://github.com/Atlas-OS/Atlas"; stack = "AME Wizard Playbook (YAML / PowerShell / Batch / Reg)" },
    @{ id = "revios"; name = "ReviOS Playbook"; repo = "https://github.com/meetrevision/playbook"; stack = "AME Wizard Playbook (YAML / PowerShell / Batch / Reg)" },
    @{ id = "privacy-sexy"; name = "privacy.sexy"; repo = "https://github.com/undergroundwires/privacy.sexy"; stack = "TypeScript / Vue / Electron / YAML Collections" }
)

foreach ($p in $projects) {
    $slugDir = Join-Path $srcRoot $p.id
    if (-not (Test-Path $slugDir)) {
        $results += [ordered]@{
            id = $p.id; name = $p.name; status = "missing"; repo_url = $p.repo
        }
        continue
    }
    $root = Get-RepoRoot $slugDir
    $license = Get-LicenseInfo $root
    $allFiles = Get-ChildItem -Path $root -Recurse -File -ErrorAction SilentlyContinue
    $regHits = Get-RegistryPathHits -RepoRoot $root -Extensions @('.ps1', '.psm1', '.json', '.yaml', '.yml', '.cs', '.reg', '.ini', '.txt', '.bat', '.cmd')

    $metrics = [ordered]@{}
    switch ($p.id) {
        "winutil" {
            $tweaksJson = Join-Path $root "config\tweaks.json"
            $featJson = Join-Path $root "config\feature.json"
            $appsJson = Join-Path $root "config\applications.json"
            if (Test-Path $tweaksJson) {
                $obj = Get-Content $tweaksJson -Raw | ConvertFrom-Json
                $metrics["tweaks_json_keys"] = ($obj.PSObject.Properties | Measure-Object).Count
                $metrics["tweak_ids"] = @($obj.PSObject.Properties.Name)
            }
            if (Test-Path $featJson) {
                $fobj = Get-Content $featJson -Raw | ConvertFrom-Json
                $metrics["feature_json_keys"] = ($fobj.PSObject.Properties | Measure-Object).Count
            }
            if (Test-Path $appsJson) {
                $aobj = Get-Content $appsJson -Raw | ConvertFrom-Json
                $metrics["applications_json_keys"] = ($aobj.PSObject.Properties | Measure-Object).Count
            }
        }
        "win11debloat" {
            $regFiles = Get-ChildItem -Path $root -Recurse -Filter "*.reg" -ErrorAction SilentlyContinue
            $undoRegs = $regFiles | Where-Object { $_.FullName -match 'Undo' }
            $applyRegs = $regFiles | Where-Object { $_.FullName -notmatch 'Undo' }
            $metrics["apply_reg_files"] = $applyRegs.Count
            $metrics["undo_reg_files"] = $undoRegs.Count
            $metrics["apply_reg_names"] = @($applyRegs | Select-Object -ExpandProperty Name)
            $appsList = Join-Path $root "Appslist.txt"
            if (Test-Path $appsList) {
                $appLines = Get-Content $appsList | Where-Object { $_ -and $_ -notmatch '^\s*#' }
                $metrics["appslist_entries"] = $appLines.Count
            }
        }
        "sophia-script" {
            $psm1 = Get-ChildItem -Path $root -Recurse -Filter "Sophia.psm1" -ErrorAction SilentlyContinue |
                Where-Object { $_.FullName -match 'Windows_11' } | Select-Object -First 1
            if (-not $psm1) {
                $psm1 = Get-ChildItem -Path $root -Recurse -Filter "Sophia.psm1" -ErrorAction SilentlyContinue | Select-Object -First 1
            }
            if ($psm1) {
                $content = Get-Content $psm1.FullName -Raw
                $funcs = [regex]::Matches($content, '(?m)^function\s+([A-Za-z0-9_-]+)') | ForEach-Object { $_.Groups[1].Value }
                $metrics["win11_module_path"] = $psm1.FullName.Substring($root.Length + 1)
                $metrics["exported_function_count"] = $funcs.Count
                $metrics["sample_functions"] = @($funcs | Select-Object -First 40)
            }
        }
        "sophiapp" {
            $csFiles = $allFiles | Where-Object { $_.Extension -eq '.cs' }
            $jsonFiles = $allFiles | Where-Object { $_.Extension -eq '.json' }
            $metrics["cs_files"] = $csFiles.Count
            $metrics["json_files"] = $jsonFiles.Count
            $customCs = $csFiles | Where-Object { $_.FullName -match 'Customizations' }
            $metrics["customization_files"] = $customCs.Count
            $modelJson = $jsonFiles | Where-Object { $_.Name -match 'UIMarkup|Models|Data' } | Select-Object -First 1
            if ($modelJson) { $metrics["ui_model_file"] = $modelJson.Name }
        }
        "optimizer" {
            $csFiles = $allFiles | Where-Object { $_.Extension -eq '.cs' }
            $metrics["cs_files"] = $csFiles.Count
            $optCs = $csFiles | Where-Object { $_.Name -match 'Optimize|Clean|Pinger|Hosts|Startup|Integrator' }
            $metrics["core_modules"] = @($optCs | Select-Object -ExpandProperty Name)
        }
        "winhance" {
            $csFiles = $allFiles | Where-Object { $_.Extension -eq '.cs' }
            $jsonFiles = $allFiles | Where-Object { $_.Extension -eq '.json' }
            $psFiles = $allFiles | Where-Object { $_.Extension -in @('.ps1', '.psm1') }
            $metrics["cs_files"] = $csFiles.Count
            $metrics["json_files"] = $jsonFiles.Count
            $metrics["ps_files"] = $psFiles.Count
            $metrics["json_names"] = @($jsonFiles | Select-Object -ExpandProperty Name -First 25)
        }
        "crapfixer" {
            $iniFiles = $allFiles | Where-Object { $_.Extension -eq '.ini' }
            $csFiles = $allFiles | Where-Object { $_.Extension -eq '.cs' }
            $metrics["ini_files"] = @($iniFiles | Select-Object -ExpandProperty Name)
            $metrics["cs_files"] = $csFiles.Count
            $pluginFiles = $allFiles | Where-Object { $_.FullName -match 'plugins|Plugins|Feature' }
            $metrics["plugin_or_feature_files"] = $pluginFiles.Count
        }
        "dsoptimizer" {
            $csFiles = $allFiles | Where-Object { $_.Extension -eq '.cs' }
            $jsonFiles = $allFiles | Where-Object { $_.Extension -eq '.json' }
            $metrics["cs_files"] = $csFiles.Count
            $metrics["json_files"] = $jsonFiles.Count
            $metrics["notable_files"] = @($allFiles | Where-Object { $_.Extension -in @('.cs', '.json') } | Select-Object -ExpandProperty Name -First 30)
        }
        "atlas" {
            $ymlFiles = $allFiles | Where-Object { $_.Extension -in @('.yml', '.yaml') }
            $tweakYmls = $ymlFiles | Where-Object { $_.FullName -match 'Configuration\\tweaks' }
            $metrics["total_yaml_files"] = $ymlFiles.Count
            $metrics["tweak_yaml_files"] = $tweakYmls.Count
            $metrics["tweak_categories"] = @($tweakYmls | ForEach-Object { Split-Path $_.DirectoryName -Leaf } | Sort-Object -Unique)
        }
        "revios" {
            $ymlFiles = $allFiles | Where-Object { $_.Extension -in @('.yml', '.yaml') }
            $tweakYmls = $ymlFiles | Where-Object { $_.FullName -match 'tweaks' }
            $metrics["total_yaml_files"] = $ymlFiles.Count
            $metrics["tweak_yaml_files"] = $tweakYmls.Count
            $metrics["tweak_categories"] = @($tweakYmls | ForEach-Object { Split-Path $_.DirectoryName -Leaf } | Sort-Object -Unique)
        }
        "privacy-sexy" {
            $winYaml = $allFiles | Where-Object { $_.Name -eq 'windows.yaml' } | Select-Object -First 1
            if ($winYaml) {
                $lines = Get-Content $winYaml.FullName
                $codeHits = ($lines | Where-Object { $_ -match '^\s*code:\s*' }).Count
                $revertHits = ($lines | Where-Object { $_ -match '^\s*revertCode:\s*' }).Count
                $metrics["windows_yaml_path"] = $winYaml.FullName.Substring($root.Length + 1)
                $metrics["windows_yaml_lines"] = $lines.Count
                $metrics["code_blocks"] = $codeHits
                $metrics["revert_blocks"] = $revertHits
            }
        }
    }

    $results += [ordered]@{
        id = $p.id
        name = $p.name
        repo_url = $p.repo
        license = $license
        stack = $p.stack
        total_files = $allFiles.Count
        unique_registry_paths_found = $regHits.Count
        sample_registry_paths = @($regHits | Select-Object -First 25)
        metrics = $metrics
    }
}

$results | ConvertTo-Json -Depth 6 | Set-Content -Path $outPath -Encoding UTF8
Write-Output "Analyzed $($results.Count) repositories -> $outPath"
