#nullable enable
using System.Diagnostics;
using System.IO;
using System.Text;

namespace TaskbarDrawer.Core.Updater;

/// <summary>
/// 生成独立 PowerShell 脚本完成替换：等旧进程退出 → 备份当前 exe →
/// 复制 staging 文件 → 启动新版本；失败时回滚。
/// 用独立脚本是为了让当前进程能安全退出，不覆盖自己正在运行的文件。
/// </summary>
public static class UpdateApplicator
{
    public const string ExeName = "TaskbarDrawer.exe";

    public static string AppDirectory()
    {
        string path = Environment.ProcessPath ?? "";
        if (string.IsNullOrWhiteSpace(path)) path = AppContext.BaseDirectory;
        return Path.GetDirectoryName(Path.GetFullPath(path)) ?? AppContext.BaseDirectory;
    }

    public static DirectoryInfo StagingDirectory() => new(Path.Combine(AppDirectory(), "update", "staging"));

    public static FileInfo WriteApplyScript(DirectoryInfo stagedFiles, string version)
    {
        string appDir = AppDirectory();
        string root = Path.Combine(appDir, "update");
        string scriptPath = Path.Combine(root, "apply.ps1");
        string logPath = Path.Combine(root, "update.log");

        string script = BuildScript(
            Q(appDir), Q(stagedFiles.FullName), Q(logPath), Environment.ProcessId, Q(version));
        Directory.CreateDirectory(root);
        File.WriteAllText(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return new FileInfo(scriptPath);
    }

    public static void Launch(FileInfo script)
    {
        var start = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script.FullName}\"",
            WorkingDirectory = script.DirectoryName ?? AppDirectory(),
            UseShellExecute = false,
            CreateNoWindow = true
        };
        Process.Start(start);
    }

    private static string Q(string value) => value.Replace("'", "''");

    private static string BuildScript(string appDir, string staged, string logPath, int oldPid, string version)
        => $$"""
$ErrorActionPreference = 'Stop'
$appDir = '{{appDir}}'
$staged = '{{staged}}'
$exe = '{{ExeName}}'
$oldPid = {{oldPid}}
$logPath = '{{logPath}}'

function Log([string]$m) {
  try { Add-Content -LiteralPath $logPath -Value ((Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + ' ' + $m) -Encoding UTF8 } catch {}
}
function Launch([string]$path) { Start-Process -FilePath $path -WorkingDirectory $appDir }

try {
  Log 'apply v{{version}}: waiting for old process'
  for ($i = 0; $i -lt 40; $i++) {
    if (-not (Get-Process -Id $oldPid -ErrorAction SilentlyContinue)) { break }
    Start-Sleep -Milliseconds 500
  }
  if (Get-Process -Id $oldPid -ErrorAction SilentlyContinue) {
    Stop-Process -Id $oldPid -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 500
  }

  $backup = Join-Path $appDir 'update\TaskbarDrawer.exe.bak'
  $current = Join-Path $appDir $exe
  if (Test-Path -LiteralPath $backup) { Remove-Item -LiteralPath $backup -Force }
  if (Test-Path -LiteralPath $current) { Copy-Item -LiteralPath $current -Destination $backup -Force }

  Log 'copy staged files'
  Copy-Item -Path (Join-Path $staged '*') -Destination $appDir -Recurse -Force
  if (-not (Test-Path -LiteralPath $current)) { throw '更新包缺少 TaskbarDrawer.exe' }

  Log 'launch new version'
  Launch $current
  Log 'apply done'
  Remove-Item -LiteralPath $staged -Recurse -Force -ErrorAction SilentlyContinue
}
catch {
  Log ('apply failed: ' + $_.Exception.Message)
  $backup = Join-Path $appDir 'update\TaskbarDrawer.exe.bak'
  $current = Join-Path $appDir $exe
  if (Test-Path -LiteralPath $backup) {
    Log 'rollback'
    Copy-Item -LiteralPath $backup -Destination $current -Force
    Launch $current
  }
  exit 1
}
""";
}
