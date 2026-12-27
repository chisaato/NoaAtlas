using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class CliBinaryEndToEndTests
{
    private sealed record CliResult(int ExitCode, string Stdout, string Stderr);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Noa.Atlas.slnx")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"未能从 {AppContext.BaseDirectory} 向上找到 Noa.Atlas.slnx");
    }

    private static async Task<string> BuildAtlasBinaryAsync(string tempDir)
    {
        var repoRoot = FindRepoRoot();
        var cliDir = Path.Combine(repoRoot, "cli");
        var binName = OperatingSystem.IsWindows() ? "atlas.exe" : "atlas";
        var binPath = Path.Combine(tempDir, binName);
        var ldflags =
            "-X noa-atlas/cli/internal/cli.Version=9.9.9-e2e " +
            "-X noa-atlas/cli/internal/cli.Commit=e2e1234 " +
            "-X noa-atlas/cli/internal/cli.Date=2026-12-24T00:00:00Z";

        var psi = new ProcessStartInfo("go")
        {
            WorkingDirectory = cliDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add("build");
        psi.ArgumentList.Add("-ldflags");
        psi.ArgumentList.Add(ldflags);
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add(binPath);
        psi.ArgumentList.Add("./cmd/atlas");

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 go build");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        Assert.True(proc.ExitCode == 0, $"go build 失败 ({proc.ExitCode}):\n{stdout}\n{stderr}");
        return binPath;
    }

    private static ProcessStartInfo CreateCliStartInfo(
        string binaryPath,
        string xdgRoot,
        string keyringService,
        IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(binaryPath)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardErrorEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        psi.Environment["HOME"] = Path.Combine(xdgRoot, "home");
        psi.Environment["XDG_CONFIG_HOME"] = Path.Combine(xdgRoot, "config");
        psi.Environment["XDG_CACHE_HOME"] = Path.Combine(xdgRoot, "cache");
        psi.Environment["ATLAS_KEYRING_SERVICE"] = keyringService;
        psi.Environment["ATLAS_NO_KEYRING"] = "1";
        psi.Environment["TERM"] = "dumb";
        psi.Environment.Remove("TERM_PROGRAM");
        psi.Environment.Remove("KITTY_WINDOW_ID");
        psi.Environment.Remove("ATLAS_TOKEN");
        psi.Environment.Remove("ATLAS_API_URL");
        psi.Environment.Remove("ATLAS_PROFILE");
        psi.Environment.Remove("ATLAS_FRONTEND_URL");
        psi.Environment.Remove("ATLAS_WORKSPACE");
        psi.Environment.Remove("ATLAS_HEADLESS");
        return psi;
    }

    private static async Task<CliResult> RunCliAsync(
        string binaryPath,
        string xdgRoot,
        string keyringService,
        string? stdin,
        params string[] args)
    {
        var psi = CreateCliStartInfo(binaryPath, xdgRoot, keyringService, args);
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 atlas 二进制");
        if (stdin is not null)
        {
            await proc.StandardInput.WriteAsync(stdin);
        }
        proc.StandardInput.Close();

        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        return new CliResult(proc.ExitCode, await stdoutTask, await stderrTask);
    }

    private static void AssertSuccess(CliResult result, string step)
    {
        Assert.True(
            result.ExitCode == 0,
            $"{step} 失败 (exit={result.ExitCode})\nSTDOUT:\n{result.Stdout}\nSTDERR:\n{result.Stderr}");
    }

    [Fact]
    public async Task CompiledAtlasBinary_EndToEndSmoke_AgainstRealKestrelAndPostgres()
    {
        var runId = Guid.CreateVersion7().ToString("N");
        var tempDir = Path.Combine(Path.GetTempPath(), $"noa-atlas-cli-e2e-{runId}");
        var keyringService = $"noa-atlas-cli-test-{runId}";
        var xdgRoot = Path.Combine(tempDir, "xdg");
        Directory.CreateDirectory(Path.Combine(xdgRoot, "home"));
        Directory.CreateDirectory(Path.Combine(xdgRoot, "config"));
        Directory.CreateDirectory(Path.Combine(xdgRoot, "cache"));

        try
        {
            var binaryPath = await BuildAtlasBinaryAsync(tempDir);

            await using var fixture = await AtlasTestFixture.CreateAsync();
            await using var factory = fixture.CreateFactory();
            factory.UseKestrel(0);
            factory.StartServer();

            var baseUrl = factory.ClientOptions.BaseAddress.ToString().TrimEnd('/');
            using var webClient = new HttpClient { BaseAddress = new Uri(baseUrl) };

            // 通过真实 HTTP 接口准备管理员会话、PAT 与测试项目
            var adminSession = await AuthTestHelpers.LoginAsync(webClient);
            AuthTestHelpers.SetBearer(webClient, adminSession.AccessToken);

            var patRes = await webClient.PostAsJsonAsync("/api/tokens", new
            {
                name = "cli-e2e-pat",
                expiresInDays = 7
            });
            Assert.Equal(HttpStatusCode.Created, patRes.StatusCode);
            using var patDoc = JsonDocument.Parse(await patRes.Content.ReadAsStringAsync());
            var patToken = patDoc.RootElement.GetProperty("plainTextToken").GetString()!;

            var projRes = await webClient.PostAsJsonAsync("/api/projects", new
            {
                name = "CLI Smoke Project",
                keyPrefix = "SMOKE",
                description = "Project for atlas binary end-to-end smoke test"
            });
            Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);

            // 1. version 元数据注入
            var versionRes = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "version");
            AssertSuccess(versionRes, "atlas version");
            Assert.Equal("atlas 9.9.9-e2e (e2e1234, 2026-12-24T00:00:00Z)", versionRes.Stdout.Trim());

            // 2. PAT 登录与状态检查
            var loginRes = await RunCliAsync(binaryPath, xdgRoot, keyringService, null,
                "auth", "login", "--api-url", baseUrl, "--token", patToken);
            AssertSuccess(loginRes, "atlas auth login --token");

            var statusRes = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "auth", "status");
            AssertSuccess(statusRes, "atlas auth status");
            Assert.Contains("pat", statusRes.Stdout, StringComparison.OrdinalIgnoreCase);

            // 3. 轻量 PKCE --no-browser 完整闭环
            var pkcePsi = CreateCliStartInfo(binaryPath, xdgRoot, keyringService, [
                "--profile", "pkce-e2e",
                "auth", "login",
                "--no-browser",
                "--api-url", baseUrl,
                "--frontend-url", AtlasWebApplicationFactory.FrontendOrigin
            ]);
            using (var pkceProc = Process.Start(pkcePsi) ?? throw new InvalidOperationException("无法启动 atlas auth login --no-browser"))
            {
                var stdoutBuf = new StringBuilder();
                string? requestId = null;
                while (true)
                {
                    var line = await pkceProc.StandardOutput.ReadLineAsync();
                    if (line is null)
                    {
                        break;
                    }
                    stdoutBuf.AppendLine(line);
                    var match = Regex.Match(line, @"request_id=([0-9a-fA-F-]+)");
                    if (match.Success)
                    {
                        requestId = match.Groups[1].Value;
                        break;
                    }
                }

                Assert.False(string.IsNullOrWhiteSpace(requestId), $"未在输出中找到 request_id:\n{stdoutBuf}");

                var approveRes = await webClient.PostAsync($"/api/auth/cli/authorize/{requestId}/approve", null);
                Assert.Equal(HttpStatusCode.OK, approveRes.StatusCode);
                var approved = await approveRes.Content.ReadFromJsonAsync<CliAuthController.CliAuthApproveResponseDto>();
                Assert.NotNull(approved);
                Assert.False(string.IsNullOrWhiteSpace(approved.Code));

                await pkceProc.StandardInput.WriteLineAsync(approved.Code);
                await pkceProc.StandardInput.FlushAsync();
                pkceProc.StandardInput.Close();

                var restOut = await pkceProc.StandardOutput.ReadToEndAsync();
                var pkceErr = await pkceProc.StandardError.ReadToEndAsync();
                await pkceProc.WaitForExitAsync();
                Assert.True(pkceProc.ExitCode == 0, $"PKCE login 失败:\n{stdoutBuf}{restOut}\n{pkceErr}");
                Assert.Contains("pkce-e2e", stdoutBuf.ToString() + restOut);
            }

            var pkceStatus = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "--profile", "pkce-e2e", "auth", "status");
            AssertSuccess(pkceStatus, "atlas --profile pkce-e2e auth status");
            Assert.Contains("pkce", pkceStatus.Stdout, StringComparison.OrdinalIgnoreCase);

            // 切回 default profile（PAT）继续业务烟雾测试
            var useDefault = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "profile", "use", "default");
            AssertSuccess(useDefault, "atlas profile use default");

            // 4. get projects|p
            var getProjectsRes = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "get", "projects");
            AssertSuccess(getProjectsRes, "atlas get projects");
            Assert.Contains("SMOKE", getProjectsRes.Stdout);

            var getPAliasRes = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "get", "p", "-o", "json");
            AssertSuccess(getPAliasRes, "atlas get p -o json");
            Assert.Contains("SMOKE", getPAliasRes.Stdout);

            // 5. create / mv / assign / comment / patch
            var createRes = await RunCliAsync(binaryPath, xdgRoot, keyringService, null,
                "create", "E2E Smoke Task",
                "-p", "SMOKE",
                "--priority", "High",
                "--body", "Body with image ![arch](https://example.com/arch.png)");
            AssertSuccess(createRes, "atlas create");
            var keyMatch = Regex.Match(createRes.Stdout, @"SMOKE-\d+");
            Assert.True(keyMatch.Success, $"无法从 create 输出解析 Task Key:\n{createRes.Stdout}");
            var taskKey = keyMatch.Value;

            var mvRes = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "mv", taskKey, "Active");
            AssertSuccess(mvRes, "atlas mv");

            var assignRes = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "assign", taskKey, AtlasWebApplicationFactory.AdminUsername);
            AssertSuccess(assignRes, "atlas assign");

            var commentRes = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "comment", taskKey, "Smoke comment body");
            AssertSuccess(commentRes, "atlas comment");

            var patchRes = await RunCliAsync(binaryPath, xdgRoot, keyringService, null,
                "patch", taskKey, "priority=Urgent", "title=E2E Smoke Task Updated");
            AssertSuccess(patchRes, "atlas patch");

            // 6. get tasks|t (-o json / table / md)
            var getTasksJson = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "get", "tasks", "-p", "SMOKE", "-o", "json");
            AssertSuccess(getTasksJson, "atlas get tasks -o json");
            Assert.Contains("E2E Smoke Task Updated", getTasksJson.Stdout);
            Assert.Contains("Urgent", getTasksJson.Stdout);

            var getTasksTable = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "get", "t", "-p", "SMOKE", "-o", "table");
            AssertSuccess(getTasksTable, "atlas get t -o table");
            Assert.Contains(taskKey, getTasksTable.Stdout);

            var getTasksMd = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "get", "t", taskKey, "-o", "md");
            AssertSuccess(getTasksMd, "atlas get t <KEY> -o md");
            Assert.Contains("---", getTasksMd.Stdout);
            Assert.Contains("E2E Smoke Task Updated", getTasksMd.Stdout);

            // 7. describe task / view（非 TTY 禁止 Kitty 控制转义序列泄漏）
            var describeRes = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "describe", "task", taskKey);
            AssertSuccess(describeRes, "atlas describe task");
            Assert.Contains("E2E Smoke Task Updated", describeRes.Stdout);
            Assert.Contains("Smoke comment body", describeRes.Stdout);
            Assert.DoesNotContain("\u001b_G", describeRes.Stdout);

            var viewRes = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "view", taskKey);
            AssertSuccess(viewRes, "atlas view");
            Assert.Contains("E2E Smoke Task Updated", viewRes.Stdout);
            Assert.DoesNotContain("\u001b_G", viewRes.Stdout);

            // 8. export Markdown（YAML frontmatter + 正文）
            var exportFile = Path.Combine(tempDir, $"{taskKey}.md");
            var exportRes = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "export", taskKey, "--to", exportFile);
            AssertSuccess(exportRes, "atlas export");
            Assert.True(File.Exists(exportFile), $"导出文件不存在: {exportFile}");
            var exportedContent = await File.ReadAllTextAsync(exportFile);
            Assert.StartsWith("---", exportedContent.TrimStart());
            Assert.Contains($"key: {taskKey}", exportedContent);
            Assert.Contains("title: E2E Smoke Task Updated", exportedContent);
            Assert.Contains("Body with image ![arch](https://example.com/arch.png)", exportedContent);

            // 9. completion zsh & __complete 动态补全
            var completionRes = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "completion", "zsh");
            AssertSuccess(completionRes, "atlas completion zsh");
            Assert.Contains("#compdef atlas", completionRes.Stdout);

            var completeTaskRes = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "__complete", "view", "SMOKE");
            AssertSuccess(completeTaskRes, "atlas __complete view SMOKE");
            Assert.Contains(taskKey, completeTaskRes.Stdout);

            var completeProjectRes = await RunCliAsync(binaryPath, xdgRoot, keyringService, null, "__complete", "get", "tasks", "-p", "SM");
            AssertSuccess(completeProjectRes, "atlas __complete get tasks -p SM");
            Assert.Contains("SMOKE", completeProjectRes.Stdout);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, recursive: true);
                }
                catch
                {
                    // 忽略临时目录清理异常
                }
            }
        }
    }
}
