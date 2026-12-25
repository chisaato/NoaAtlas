using System.Reflection;
using Microsoft.Extensions.Configuration;

namespace Noa.Atlas.Modules.Issues.Features.Meta;

public sealed record ServerMetaResponse(
    string Service,
    string Version,
    string Commit,
    int ApiVersion,
    string MinCliVersion,
    IReadOnlyList<string> Capabilities);

public static class ServerMeta
{
    public const string ApiVersionHeader = "X-Atlas-Api-Version";
    public const string ServerVersionHeader = "X-Atlas-Server-Version";

    public const string ServiceName = "Noa.Atlas";
    public const int CurrentApiVersion = 2;
    public const string MinimumCliVersion = "0.1.0";

    // 已启用的服务端能力白名单；CLI 通过能力名而非硬编码版本号做兼容判断。
    public static readonly IReadOnlyList<string> CurrentCapabilities =
    [
        "jql.linked_issues_directional",
        "links.dag_cross_type",
        "links.extensible",
        "starmap.constellation",
        "tasks.parent_key",
        "workspaces"
    ];

    public static (string Version, string Commit) ResolveBuildInfo(IConfiguration? configuration = null)
    {
        var configuredVersion = configuration?["Atlas:Version"];
        var configuredCommit = configuration?["Atlas:Commit"];

        var entry = Assembly.GetEntryAssembly() ?? typeof(ServerMeta).Assembly;
        var infoVersion = entry
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        var parsedVersion = "dev";
        var parsedCommit = "unknown";

        if (!string.IsNullOrWhiteSpace(infoVersion))
        {
            var plusIdx = infoVersion.IndexOf('+');
            if (plusIdx >= 0)
            {
                parsedVersion = infoVersion[..plusIdx].Trim();
                parsedCommit = infoVersion[(plusIdx + 1)..].Trim();
            }
            else
            {
                parsedVersion = infoVersion.Trim();
            }
        }
        else if (entry.GetName().Version is { } asmVer)
        {
            parsedVersion = asmVer.ToString(3);
        }

        if (string.IsNullOrWhiteSpace(parsedVersion))
        {
            parsedVersion = "dev";
        }
        if (string.IsNullOrWhiteSpace(parsedCommit))
        {
            parsedCommit = "unknown";
        }

        var version = string.IsNullOrWhiteSpace(configuredVersion) ? parsedVersion : configuredVersion.Trim();
        var commit = string.IsNullOrWhiteSpace(configuredCommit) ? parsedCommit : configuredCommit.Trim();
        return (version, commit);
    }

    public static ServerMetaResponse Build(IConfiguration? configuration = null)
    {
        var (version, commit) = ResolveBuildInfo(configuration);
        return new ServerMetaResponse(
            ServiceName,
            version,
            commit,
            CurrentApiVersion,
            MinimumCliVersion,
            CurrentCapabilities);
    }
}
