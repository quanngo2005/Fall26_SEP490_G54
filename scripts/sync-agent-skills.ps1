<#
.SYNOPSIS
Synchronizes or verifies workspace agent skills and instruction files across Antigravity (.agents), Claude (.claude), and OpenCode (.opencode).
.DESCRIPTION
Canonical source of truth:
  - AGENTS.md -> mirrored to CLAUDE.md
  - .agents/skills/<name>/** -> mirrored 1-to-1 to .claude/skills/<name>/** and .opencode/skills/<name>/**
Use -VerifyOnly in codereview scripts and git hooks to block both missing/drifted files and extra orphan skills without mutating files.
#>
param(
    [switch]$VerifyOnly
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$agentsSkillsDir = Join-Path $root ".agents/skills"
$targetSkillRoots = @(
    (Join-Path $root ".claude/skills"),
    (Join-Path $root ".opencode/skills")
)
$agentsGuide = Join-Path $root "AGENTS.md"
$claudeGuide = Join-Path $root "CLAUDE.md"

function Get-NormalizedText([string]$FilePath) {
    if (-not (Test-Path -LiteralPath $FilePath)) { return $null }
    $raw = [System.IO.File]::ReadAllText($FilePath, [System.Text.Encoding]::UTF8)
    return ($raw -replace "`r`n", "`n").TrimEnd("`n")
}

function Get-RelativeSkillFiles([string]$SkillsRoot) {
    $map = [ordered]@{}
    if (-not (Test-Path -LiteralPath $SkillsRoot)) { return $map }
    foreach ($file in (Get-ChildItem -LiteralPath $SkillsRoot -Recurse -File | Sort-Object FullName)) {
        $rel = $file.FullName.Substring($SkillsRoot.Length).TrimStart('\', '/').Replace('\', '/')
        $map[$rel] = $file.FullName
    }
    return $map
}

if (-not $VerifyOnly) {
    New-Item -ItemType Directory -Force -Path $agentsSkillsDir | Out-Null

    # Seed gitnexus-* skills from .claude/skills into .agents/skills if absent there.
    $claudeSkillsDir = Join-Path $root ".claude/skills"
    if (Test-Path -LiteralPath $claudeSkillsDir) {
        foreach ($dir in Get-ChildItem -LiteralPath $claudeSkillsDir -Directory -Filter "gitnexus-*") {
            $destDir = Join-Path $agentsSkillsDir $dir.Name
            if (-not (Test-Path -LiteralPath (Join-Path $destDir "SKILL.md"))) {
                New-Item -ItemType Directory -Force -Path $destDir | Out-Null
                Copy-Item -Path (Join-Path $dir.FullName "*") -Destination $destDir -Recurse -Force
            }
        }
    }

    $canonicalFiles = Get-RelativeSkillFiles $agentsSkillsDir
    foreach ($targetRoot in $targetSkillRoots) {
        New-Item -ItemType Directory -Force -Path $targetRoot | Out-Null
        foreach ($rel in $canonicalFiles.Keys) {
            $destFile = Join-Path $targetRoot $rel
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destFile) | Out-Null
            Copy-Item -LiteralPath $canonicalFiles[$rel] -Destination $destFile -Force
        }
        # Remove orphan files and empty directories not present in canonical .agents/skills.
        $targetFiles = Get-RelativeSkillFiles $targetRoot
        foreach ($rel in $targetFiles.Keys) {
            if (-not $canonicalFiles.Contains($rel)) {
                Remove-Item -LiteralPath $targetFiles[$rel] -Force
            }
        }
        foreach ($dir in (Get-ChildItem -LiteralPath $targetRoot -Recurse -Directory | Sort-Object { $_.FullName.Length } -Descending)) {
            if (@(Get-ChildItem -LiteralPath $dir.FullName -Force).Count -eq 0) {
                Remove-Item -LiteralPath $dir.FullName -Force
            }
        }
    }

    Copy-Item -LiteralPath $agentsGuide -Destination $claudeGuide -Force
    Write-Host "Synchronized .agents/skills -> .claude/skills, .opencode/skills and AGENTS.md -> CLAUDE.md."
    exit 0
}

$drifted = New-Object System.Collections.Generic.List[string]

if (-not (Test-Path -LiteralPath $agentsSkillsDir)) {
    $drifted.Add(".agents/skills directory is missing - run ./scripts/sync-agent-skills.ps1")
}
else {
    $canonicalFiles = Get-RelativeSkillFiles $agentsSkillsDir
    foreach ($targetRoot in $targetSkillRoots) {
        $targetFiles = Get-RelativeSkillFiles $targetRoot
        $targetPrefix = $targetRoot.Substring($root.Length).TrimStart('\', '/').Replace('\', '/')

        foreach ($rel in $canonicalFiles.Keys) {
            $sourceText = Get-NormalizedText $canonicalFiles[$rel]
            if (-not $targetFiles.Contains($rel)) {
                $drifted.Add("$targetPrefix/$rel is missing (source: .agents/skills/$rel) - run ./scripts/sync-agent-skills.ps1")
                continue
            }
            $targetText = Get-NormalizedText $targetFiles[$rel]
            if ($sourceText -cne $targetText) {
                $drifted.Add("$targetPrefix/$rel differs from canonical .agents/skills/$rel - run ./scripts/sync-agent-skills.ps1")
            }
        }

        foreach ($rel in $targetFiles.Keys) {
            if (-not $canonicalFiles.Contains($rel)) {
                $drifted.Add("$targetPrefix/$rel is an orphan skill file not present in .agents/skills/ - add to .agents/skills/ or run ./scripts/sync-agent-skills.ps1")
            }
        }
    }
}

$agentsText = Get-NormalizedText $agentsGuide
$claudeText = Get-NormalizedText $claudeGuide
if ($null -eq $claudeText) {
    $drifted.Add("CLAUDE.md is missing - run ./scripts/sync-agent-skills.ps1")
}
elseif ($agentsText -cne $claudeText) {
    $drifted.Add("CLAUDE.md differs from AGENTS.md - run ./scripts/sync-agent-skills.ps1")
}

if ($drifted.Count -gt 0) {
    foreach ($msg in $drifted) { Write-Output $msg }
    exit 1
}

exit 0
