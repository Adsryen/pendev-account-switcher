using System.Text.Json;
using System.Text.Json.Nodes;

namespace PenAccounts;

internal sealed record PenProviderSnapshot(bool TakenOver, string? ProviderId, string? BaseUrl, string Detail);

/// <summary>
/// 接管 Pen 内置 designer agent 的模型出口。
/// Pen 的 PiAgent 每次运行都会重新读取 ~/.pencil/models.json 与 ~/.pencil/agent-auth，
/// 因此把这里的 baseUrl 与 key 换成网关即可让内置 agent 走本程序的模型网关，无需重启 Pen。
/// </summary>
internal static class PenProviderHandoff
{
    internal static string DefaultRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".pencil");

    /// <summary>自测用：把 ~/.pencil 重定向到临时目录，避免动到真实配置。</summary>
    internal static string? RootOverride { get; set; }

    private static string Root(string? root) => !string.IsNullOrWhiteSpace(root) ? root! : RootOverride ?? DefaultRoot;

    internal static string ModelsPath(string? root = null) => Path.Combine(Root(root), "models.json");
    internal static string AuthPath(string? root = null) => Path.Combine(Root(root), "agent-auth");

    internal static PenProviderSnapshot Inspect(string? root = null)
    {
        string modelsPath = ModelsPath(root);
        if (!File.Exists(modelsPath)) return new(false, null, null, "未找到 Pen 的模型配置（models.json）");
        try
        {
            var providers = JsonNode.Parse(File.ReadAllText(modelsPath))?["providers"] as JsonObject;
            if (providers == null || providers.Count == 0) return new(false, null, null, "Pen 尚未配置任何模型 provider");
            foreach (var (id, node) in providers)
            {
                string? baseUrl = node?["baseUrl"]?.GetValue<string>();
                if (baseUrl == null) continue;
                string host;
                try { host = new Uri(baseUrl).Host; }
                catch (UriFormatException) { continue; }
                bool loopback = host is "127.0.0.1" or "localhost" or "::1";
                if (loopback)
                    return new(true, id, baseUrl, $"已接管：provider「{id}」→ {baseUrl}");
            }
            var first = providers.First();
            string? current = first.Value?["baseUrl"]?.GetValue<string>();
            return new(false, first.Key, current, $"尚未接管：provider「{first.Key}」当前指向 {current}");
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException)
        {
            return new(false, null, null, "无法读取 Pen 的模型配置：" + e.Message);
        }
    }

    internal static (bool Ok, string Message) Takeover(string gatewayBaseUrl, string token, string? root = null)
    {
        string modelsPath = ModelsPath(root), authPath = AuthPath(root);
        string backupDir = Path.Combine(Root(root), ".pendev-gateway");
        string backupModels = Path.Combine(backupDir, "models.json");
        string backupAuth = Path.Combine(backupDir, "agent-auth");
        if (!File.Exists(modelsPath)) return (false, "未找到 " + modelsPath + "，请先在 Pen 中添加一个模型 provider。");
        try
        {
            var document = JsonNode.Parse(File.ReadAllText(modelsPath)) as JsonObject;
            var providers = document?["providers"] as JsonObject;
            if (providers == null || providers.Count == 0) return (false, "Pen 中还没有任何模型 provider，无法接管。");

            string providerId = providers.First().Key;
            foreach (var (id, node) in providers)
            {
                if (node?["baseUrl"]?.GetValue<string>() is { } existing && IsLoopback(existing)) { providerId = id; break; }
            }

            Directory.CreateDirectory(backupDir);
            if (!File.Exists(backupModels)) File.Copy(modelsPath, backupModels, false);
            if (File.Exists(authPath) && !File.Exists(backupAuth)) File.Copy(authPath, backupAuth, false);

            var provider = providers[providerId] as JsonObject ?? new JsonObject();
            provider["baseUrl"] = gatewayBaseUrl;
            providers[providerId] = provider;
            Write(modelsPath, document!.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            JsonObject auth = File.Exists(authPath)
                ? JsonNode.Parse(File.ReadAllText(authPath)) as JsonObject ?? new JsonObject()
                : new JsonObject();
            auth[providerId] = new JsonObject { ["type"] = "api_key", ["key"] = token };
            Write(authPath, auth.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            Write(Path.Combine(backupDir, "state.json"), JsonSerializer.Serialize(new {
                Version = 1, ProviderId = providerId, BaseUrl = gatewayBaseUrl, TakenOverAt = DateTimeOffset.Now
            }, new JsonSerializerOptions { WriteIndented = true }));

            return (true, $"已接管 provider「{providerId}」，Pen 的内置 agent 现在走 {gatewayBaseUrl}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or UriFormatException)
        {
            return (false, "接管失败：" + e.Message);
        }
    }

    internal static (bool Ok, string Message) Restore(string? root = null)
    {
        string modelsPath = ModelsPath(root), authPath = AuthPath(root);
        string backupDir = Path.Combine(Root(root), ".pendev-gateway");
        string backupModels = Path.Combine(backupDir, "models.json");
        string backupAuth = Path.Combine(backupDir, "agent-auth");
        try
        {
            if (!File.Exists(backupModels)) return (false, "没有找到接管前的备份，无需还原。");
            File.Copy(backupModels, modelsPath, true);
            if (File.Exists(backupAuth)) File.Copy(backupAuth, authPath, true);
            File.Delete(Path.Combine(backupDir, "state.json"));
            File.Delete(backupModels);
            File.Delete(backupAuth);
            try { Directory.Delete(backupDir, false); } catch (IOException) { }
            return (true, "已还原 Pen 原来的模型 provider 配置。");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (false, "还原失败：" + e.Message);
        }
    }

    private static bool IsLoopback(string baseUrl)
    {
        try { return new Uri(baseUrl).Host is "127.0.0.1" or "localhost" or "::1"; }
        catch (UriFormatException) { return false; }
    }

    private static void Write(string path, string content)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, content, new System.Text.UTF8Encoding(false));
            File.Move(temporary, path, true);
        }
        finally { try { File.Delete(temporary); } catch (IOException) { } }
    }
}