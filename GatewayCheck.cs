using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace PenAccounts;

/// <summary>
/// 模型网关与 provider 接管的自检：起一个假上游，验证网关会改写模型名、
/// 换成上游密钥、拒绝错误令牌，并验证接管/还原能字节级回滚 Pen 的配置文件。
/// 运行：PenAccountSwitcher.exe --gateway-check &lt;上游端口&gt; &lt;网关端口&gt;
/// </summary>
internal static class GatewayCheck
{
    internal static int Run(int upstreamPort, int gatewayPort, string report)
    {
        var logs = new List<string>();
        var temp = Directory.CreateTempSubdirectory("pendev-gateway-");
        try
        {
            string seenModel = "", seenAuth = "", seenPath = "";
            var upstream = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [], ContentRootPath = AppContext.BaseDirectory });
            upstream.Configuration.Sources.Clear();
            upstream.Logging.ClearProviders();
            upstream.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, upstreamPort));
            var upstreamApp = upstream.Build();
            upstreamApp.Run(async context =>
            {
                using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
                string body = await reader.ReadToEndAsync();
                seenPath = context.Request.Path.Value ?? "";
                seenAuth = context.Request.Headers.Authorization.ToString();
                try { seenModel = (JsonDocument.Parse(body).RootElement.GetProperty("model").GetString() ?? ""); }
                catch (Exception e) when (e is JsonException or KeyNotFoundException) { seenModel = ""; }
                context.Response.ContentType = "text/event-stream";
                await context.Response.WriteAsync("event: response.completed\ndata: {\"type\":\"response.completed\"}\n\n");
            });
            upstreamApp.StartAsync().GetAwaiter().GetResult();
            logs.Add($"PASS fake upstream listening on 127.0.0.1:{upstreamPort}");

            string pencilRoot = temp.CreateSubdirectory("pencil-spawn").FullName;
            File.WriteAllText(PenProviderHandoff.ModelsPath(pencilRoot), "{\"providers\":{\"joygov\":{\"name\":\"joygov\",\"baseUrl\":\"https://upstream.invalid/v1\",\"api\":\"openai-responses\",\"models\":[{\"id\":\"qwen3.8-flash\"}]}}}");
            File.WriteAllText(PenProviderHandoff.AuthPath(pencilRoot), "{\"joygov\":{\"type\":\"api_key\",\"key\":\"sk-original\"}}");
            PenProviderHandoff.RootOverride = pencilRoot;
            var gateway = new ModelGateway(line => logs.Add("  gateway: " + line));
            var settings = new GatewayConfig(gatewayPort, false, $"http://127.0.0.1:{upstreamPort}/v1", "openai-responses",
                "caller-model-1", "sk-upstream-secret", "PDG-TESTTOKEN");
            gateway.StartAsync(settings).GetAwaiter().GetResult();
            logs.Add($"PASS gateway started on {gateway.Endpoint}");

            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            using var request = new HttpRequestMessage(HttpMethod.Post, gateway.Endpoint + "/responses");
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer PDG-TESTTOKEN");
            request.Content = new StringContent("{\"model\":\"qwen3.8-flash\",\"input\":\"hi\"}", Encoding.UTF8, "application/json");
            using var response = client.SendAsync(request).GetAwaiter().GetResult();
            string payload = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            Check(response.IsSuccessStatusCode, "gateway forwarded request");
            Check(seenPath == "/v1/responses", $"upstream path was {seenPath}");
            Check(seenModel == "caller-model-1", $"model not rewritten, upstream saw '{seenModel}'");
            Check(seenAuth == "Bearer sk-upstream-secret", $"upstream auth was '{seenAuth}'");
            Check(payload.Contains("response.completed"), "streamed body lost");
            logs.Add("PASS model rewritten to the caller model and upstream key used");
            logs.Add("PASS SSE body streamed back unchanged");

            using var denied = new HttpRequestMessage(HttpMethod.Post, gateway.Endpoint + "/responses");
            denied.Headers.TryAddWithoutValidation("Authorization", "Bearer WRONG");
            denied.Content = new StringContent("{}", Encoding.UTF8, "application/json");
            using var deniedResponse = client.SendAsync(denied).GetAwaiter().GetResult();
            Check(deniedResponse.StatusCode == HttpStatusCode.Unauthorized, "wrong token accepted");
            logs.Add("PASS wrong gateway token rejected with 401");
            // 会话令牌：按调用方切上游 + spawn 互斥
            var callerA = settings with { Key = "sk-caller-A", Model = "caller-model-A" };
            var leaseA = gateway.BeginSpawnAsync(callerA).GetAwaiter().GetResult();
            var secondSpawn = gateway.BeginSpawnAsync(settings with { Key = "sk-caller-B", Model = "caller-model-B" });
            Check(!secondSpawn.Wait(300), "spawn gate did not serialize concurrent callers");
            logs.Add("PASS second caller queues behind the running spawn lease");

            using (var sessionRequest = new HttpRequestMessage(HttpMethod.Post, gateway.Endpoint + "/responses"))
            {
                sessionRequest.Headers.TryAddWithoutValidation("Authorization", "Bearer " + leaseA.Token);
                sessionRequest.Content = new StringContent("{\"model\":\"qwen3.8-flash\"}", Encoding.UTF8, "application/json");
                using var sessionResponse = client.SendAsync(sessionRequest).GetAwaiter().GetResult();
                Check(sessionResponse.IsSuccessStatusCode && seenModel == "caller-model-A" && seenAuth == "Bearer sk-caller-A",
                    $"session token did not route to the caller upstream (model={seenModel}, auth={seenAuth})");
            }
            Check(leaseA.WaitForPenAsync(TimeSpan.FromSeconds(1)).GetAwaiter().GetResult(), "first use not observed");
            logs.Add("PASS session token routes the request to the caller model and key");

            leaseA.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Check(secondSpawn.Wait(3000), "second spawn never acquired the gate");
            var leaseB = secondSpawn.Result;
            Check(leaseB.Upstream.Key == "sk-caller-B", "second lease bound to the wrong upstream");
            leaseB.DisposeAsync().AsTask().GetAwaiter().GetResult();
            logs.Add("PASS releasing the lease hands the gate to the queued caller");
            PenProviderHandoff.RootOverride = null;
            gateway.StopAsync().GetAwaiter().GetResult();
            upstreamApp.StopAsync().GetAwaiter().GetResult();
            upstreamApp.DisposeAsync().AsTask().GetAwaiter().GetResult();
            logs.Add("PASS gateway stopped");

            string root = temp.CreateSubdirectory("pencil").FullName;
            string modelsPath = PenProviderHandoff.ModelsPath(root);
            string authPath = PenProviderHandoff.AuthPath(root);
            string originalModels = "{\n  \"providers\": {\n    \"joygov\": {\n      \"name\": \"joygov\",\n      \"baseUrl\": \"https://upstream.invalid/v1\",\n      \"api\": \"openai-responses\",\n      \"models\": [ { \"id\": \"qwen3.8-flash\" } ]\n    }\n  }\n}";
            string originalAuth = "{\n  \"joygov\": {\n    \"type\": \"api_key\",\n    \"key\": \"sk-original\"\n  }\n}";
            File.WriteAllText(modelsPath, originalModels);
            File.WriteAllText(authPath, originalAuth);

            var before = PenProviderHandoff.Inspect(root);
            Check(!before.TakenOver, "fresh config reported as taken over");

            var takeover = PenProviderHandoff.Takeover("http://127.0.0.1:18777/v1", "PDG-GATEWAY", root);
            Check(takeover.Ok, "takeover failed: " + takeover.Message);
            var after = PenProviderHandoff.Inspect(root);
            Check(after.TakenOver && after.ProviderId == "joygov", "takeover not visible");
            Check(File.ReadAllText(modelsPath).Contains("http://127.0.0.1:18777/v1"), "models.json not rewritten");
            Check(File.ReadAllText(authPath).Contains("PDG-GATEWAY"), "agent-auth not rewritten");
            logs.Add("PASS takeover rewrites baseUrl and key, keeps provider id");

            var restore = PenProviderHandoff.Restore(root);
            Check(restore.Ok, "restore failed: " + restore.Message);
            Check(File.ReadAllText(modelsPath) == originalModels, "models.json not restored byte-for-byte");
            Check(File.ReadAllText(authPath) == originalAuth, "agent-auth not restored byte-for-byte");
            logs.Add("PASS restore returns both files byte-for-byte");

            // 上游配置必须能持久化，并且在重启后回填到输入框
            string uiSettings = Path.Combine(temp.FullName, "ui-gateway.json");
            using (var page = new GatewayPage(_ => { }, uiSettings, Path.Combine(temp.FullName, "ui-mcp.json")))
            {
                var boxes = Descendants(page).OfType<TextBox>().ToList();
                var address = boxes.Single(box => box.AccessibleName == "上游地址");
                var secret = boxes.Single(box => box.AccessibleName == "上游密钥");
                address.Text = "https://upstream.example.invalid/v1";
                secret.Text = "sk-persist-check";
                var deadline = DateTime.UtcNow.AddSeconds(3);
                while (DateTime.UtcNow < deadline) { Application.DoEvents(); Thread.Sleep(30); }
                page.Persist();
            }
            var saved = GatewaySettings.Load(uiSettings);
            Check(saved.BaseUrl == "https://upstream.example.invalid/v1" && saved.Key == "sk-persist-check",
                $"upstream settings not persisted: base={saved.BaseUrl} key={(saved.Key == null ? "null" : "set")}");
            using (var reopened = new GatewayPage(_ => { }, uiSettings, Path.Combine(temp.FullName, "ui-mcp.json")))
            {
                var boxes = Descendants(reopened).OfType<TextBox>().ToList();
                Check(boxes.Single(box => box.AccessibleName == "上游地址").Text == "https://upstream.example.invalid/v1" &&
                      boxes.Single(box => box.AccessibleName == "上游密钥").Text == "sk-persist-check",
                    "upstream settings not restored into the form");
            }
            logs.Add("PASS upstream address and key survive a restart and are shown again");
            var openai = GatewayPage.ParseModelIds("{\"data\":[{\"id\":\"model-a\"},{\"id\":\"model-b\"}]}");
            Check(openai.SequenceEqual(new[] { "model-a", "model-b" }), "openai model list parse");
            var anthropic = GatewayPage.ParseModelIds("{\"models\":[{\"id\":\"m1\"},{\"name\":\"m2\"}]}");
            Check(anthropic.SequenceEqual(new[] { "m1", "m2" }), "anthropic model list parse");
            var bare = GatewayPage.ParseModelIds("[\"x\",\"y\"]");
            Check(bare.SequenceEqual(new[] { "x", "y" }), "bare array model list parse");
            Check(GatewayPage.ParseModelIds("not json").Count == 0, "garbage model list tolerated");
            logs.Add("PASS remote model list parsing covers openai, anthropic and bare arrays");
            using (var page = new GatewayPage(_ => { }, Path.Combine(temp.FullName, "gateway.json"), Path.Combine(temp.FullName, "mcp.json")))
            {
                Check(page.Controls.Count > 0, "gateway page built no controls");
                logs.Add($"PASS gateway page constructs with {page.Controls.Count} child controls");
            }

            File.WriteAllLines(report, logs);
            return 0;
        }
        catch (Exception e)
        {
            logs.Add("FAIL " + e.GetType().Name + ": " + e.Message);
            try { File.WriteAllLines(report, logs); } catch (IOException) { }
            return 1;
        }
        finally
        {
            try { Directory.Delete(temp.FullName, true); } catch (IOException) { }
        }
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    private static void Check(bool value, string description)
    {
        if (!value) throw new InvalidOperationException(description);
    }
}
